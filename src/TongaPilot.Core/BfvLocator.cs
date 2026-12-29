using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace TongaPilot.Core;

public enum TongaModuleState
{
    NotLoaded,
    Loaded,
    Unknown
}

public sealed record RunningGame(
    int Pid,
    string Path,
    TongaModuleState TongaModuleState,
    bool InjectionReady = false)
{
    public bool HasTongaModule => TongaModuleState == TongaModuleState.Loaded;
}

public static class BfvLocator
{
    public const string InjectionReadyModuleName = "Extension.Twinkle.Codec.dll";

    private static readonly string[] ProbedModuleNames =
    {
        "Tonga.dll",
        InjectionReadyModuleName
    };

    private static readonly string[] CommonDirectories =
    {
        @"C:\Program Files (x86)\Origin Games\Battlefield V",
        @"C:\Program Files\EA Games\Battlefield V",
        @"C:\Program Files (x86)\EA Games\Battlefield V",
        @"D:\Program Files (x86)\Origin Games\Battlefield V",
        @"D:\EA Games\Battlefield V",
        @"E:\EA Games\Battlefield V",
        @"F:\EA Games\Battlefield V"
    };

    public static RunningGame? FindRunning()
    {
        RunningGame? best = null;
        foreach (var candidate in FindAllRunning())
        {
            if (best is null || Rank(candidate.TongaModuleState) > Rank(best.TongaModuleState))
                best = candidate;
        }

        return best;
    }

    /// <summary>
    /// Returns every running bfv.exe process. TONGA's injector scans the
    /// process list and picks the game that has Extension.Twinkle.Codec.dll;
    /// tracking only one process would miss the real game while a transient
    /// handoff process is still alive.
    /// </summary>
    public static IReadOnlyList<RunningGame> FindAllRunning()
    {
        var result = new List<RunningGame>();
        Process[] processes;
        try
        {
            processes = Process.GetProcessesByName("bfv");
        }
        catch
        {
            return result;
        }

        foreach (var process in processes)
        {
            try
            {
                var path = GetProcessImagePath(process);
                if (string.IsNullOrWhiteSpace(path))
                {
                    try { path = process.MainModule?.FileName; } catch { }
                }

                var (state, injectionReady) = ProbeModules(process);
                result.Add(new RunningGame(process.Id, path ?? string.Empty, state, injectionReady));
            }
            finally
            {
                process.Dispose();
            }
        }

        return result;
    }

    private static int Rank(TongaModuleState state) => state switch
    {
        TongaModuleState.Loaded => 2,
        TongaModuleState.Unknown => 1,
        _ => 0
    };

    /// <summary>
    /// Returns Unknown when Windows denies process-module inspection (for
    /// example an EA AntiCheat protected Battlefield V process). Callers must
    /// not interpret Unknown as "Tonga.dll is definitely not loaded".
    /// </summary>
    public static TongaModuleState GetTongaModuleState(Process process)
    {
        if (ProcessModuleProbe.TryHasModule(process, "Tonga.dll", out var loaded))
            return loaded ? TongaModuleState.Loaded : TongaModuleState.NotLoaded;

        return TongaModuleState.Unknown;
    }

    public static bool HasTongaModule(Process process) =>
        GetTongaModuleState(process) == TongaModuleState.Loaded;

    private static (TongaModuleState Tonga, bool InjectionReady) ProbeModules(Process process)
    {
        if (!ProcessModuleProbe.TryHasModules(process, ProbedModuleNames, out var loaded))
            return (TongaModuleState.Unknown, false);

        return (loaded[0] ? TongaModuleState.Loaded : TongaModuleState.NotLoaded, loaded[1]);
    }

    /// <summary>
    /// Checks whether a specific module is present in the process. Unlike
    /// GetTongaModuleState this is a simple yes/no probe; an unreadable module
    /// list is treated as "not observed yet". The original TONGA launcher waits
    /// for Extension.Twinkle.Codec.dll before injecting Tonga.dll.
    /// </summary>
    public static bool HasLoadedModule(Process process, string moduleName)
    {
        return ProcessModuleProbe.TryHasModule(process, moduleName, out var loaded) && loaded;
    }

    public static bool IsEaacActive() => GetEaacProcessNames().Count > 0;

    public static IReadOnlyList<string> GetEaacProcessNames()
    {
        var names = new List<string>();
        try
        {
            foreach (var process in Process.GetProcesses())
            {
                try
                {
                    var name = process.ProcessName;
                    if (name.StartsWith("EAAntiCheat", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("EasyAntiCheat", StringComparison.OrdinalIgnoreCase))
                    {
                        names.Add(name);
                    }
                }
                catch
                {
                    // Ignore processes that disappear while enumerating.
                }
                finally
                {
                    process.Dispose();
                }
            }
        }
        catch
        {
        }

        return names.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private const uint ProcessQueryLimitedInformation = 0x1000;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageNameW(
        IntPtr process,
        int flags,
        StringBuilder name,
        ref int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    private static string? GetProcessImagePath(Process process)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, process.Id);
        if (handle == IntPtr.Zero)
            return null;

        try
        {
            var buffer = new StringBuilder(1024);
            var size = buffer.Capacity;
            return QueryFullProcessImageNameW(handle, 0, buffer, ref size)
                ? buffer.ToString()
                : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    /// <summary>
    /// Detects whether the selected game belongs to a Steam, EA or Epic
    /// installation. Epic installations use the EA launch protocol but keep
    /// their own kind so callers can report where they came from. Unknown means
    /// no reliable candidate could be matched; callers should keep both launch
    /// choices available instead of guessing a distribution.
    /// </summary>
    public static BfvInstallKind DetectInstallKind(string? bfvPath)
    {
        var normalized = NormalizeGamePath(bfvPath);
        if (normalized is null)
            return BfvInstallKind.Unknown;

        return ClassifyInstallKind(
            normalized,
            SteamCandidates(),
            RegistryInstallDirectories().Concat(CommonDirectories),
            EpicCandidates());
    }

    /// <summary>
    /// Pure path-classification helper used by DetectInstallKind and offline
    /// tests. Candidates may point at an installation directory or bfv.exe.
    /// Steam takes precedence over EA, and EA over Epic, when directories overlap.
    /// </summary>
    public static BfvInstallKind ClassifyInstallKind(
        string? bfvPath,
        IEnumerable<string> steamCandidates,
        IEnumerable<string> eaCandidates,
        IEnumerable<string>? epicCandidates = null)
    {
        var normalized = NormalizeGamePath(bfvPath);
        if (normalized is null)
            return BfvInstallKind.Unknown;

        var directory = Path.GetDirectoryName(normalized);
        if (directory is null)
            return BfvInstallKind.Unknown;

        foreach (var candidate in steamCandidates)
        {
            var candidateDirectory = CandidateDirectory(candidate);
            if (candidateDirectory is not null &&
                string.Equals(candidateDirectory, directory, StringComparison.OrdinalIgnoreCase))
            {
                return BfvInstallKind.Steam;
            }
        }

        foreach (var candidate in eaCandidates)
        {
            var candidateDirectory = CandidateDirectory(candidate);
            if (candidateDirectory is not null &&
                string.Equals(candidateDirectory, directory, StringComparison.OrdinalIgnoreCase))
            {
                return BfvInstallKind.Ea;
            }
        }

        foreach (var candidate in epicCandidates ?? Enumerable.Empty<string>())
        {
            var candidateDirectory = CandidateDirectory(candidate);
            if (candidateDirectory is not null &&
                string.Equals(candidateDirectory, directory, StringComparison.OrdinalIgnoreCase))
            {
                return BfvInstallKind.Epic;
            }
        }

        return BfvInstallKind.Unknown;
    }

    private static string? CandidateDirectory(string? candidate)
    {
        var normalized = NormalizeGamePath(candidate);
        return normalized is null ? null : Path.GetDirectoryName(normalized);
    }

    public static string? FindInstalled(string? requestedPath = null)
    {
        var normalized = NormalizeGamePath(requestedPath);
        if (normalized is not null)
            return normalized;

        normalized = NormalizeGamePath(FindRunning()?.Path);
        if (normalized is not null)
            return normalized;

        foreach (var candidate in CandidateDirectories())
        {
            normalized = NormalizeGamePath(candidate);
            if (normalized is not null)
                return normalized;
        }

        return null;
    }

    public static string? NormalizeGamePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        try
        {
            var full = Path.GetFullPath(path.Trim().Trim('"'));
            if (File.Exists(full) && string.Equals(Path.GetFileName(full), "bfv.exe", StringComparison.OrdinalIgnoreCase))
                return full;

            if (Directory.Exists(full))
            {
                var exe = Path.Combine(full, "bfv.exe");
                if (File.Exists(exe))
                    return exe;

                var nested = Path.Combine(full, "Battlefield V", "bfv.exe");
                if (File.Exists(nested))
                    return nested;
            }
        }
        catch
        {
            // Ignore malformed or inaccessible paths and keep searching.
        }

        return null;
    }

    private static IEnumerable<string> CandidateDirectories()
    {
        foreach (var path in SteamCandidates())
            yield return path;
        foreach (var path in RegistryInstallDirectories())
            yield return path;
        foreach (var path in EpicCandidates())
            yield return path;
        foreach (var path in CommonDirectories)
            yield return path;
    }

    private static IEnumerable<string> SteamCandidates()
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            if (key?.GetValue("SteamPath") is string steamPath && !string.IsNullOrWhiteSpace(steamPath))
                roots.Add(steamPath.Replace('/', '\\'));
        }
        catch { }

        roots.Add(@"C:\Program Files (x86)\Steam");
        roots.Add(@"C:\Program Files\Steam");

        foreach (var root in roots)
        {
            if (!Directory.Exists(root))
                continue;

            var libraryFolders = Path.Combine(root, "steamapps", "libraryfolders.vdf");
            var libraries = new List<string> { root };
            if (File.Exists(libraryFolders))
            {
                try
                {
                    libraries.AddRange(ParseSteamLibraryPaths(File.ReadAllText(libraryFolders)));
                }
                catch { }
            }

            foreach (var library in libraries.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var steamApps = Path.Combine(library, "steamapps");
                var installDir = "Battlefield V";
                var manifest = Path.Combine(steamApps, $"appmanifest_{BfvLaunchOptions.SteamAppId}.acf");
                if (File.Exists(manifest))
                {
                    try
                    {
                        var parsed = ParseSteamInstallDir(File.ReadAllText(manifest));
                        if (!string.IsNullOrWhiteSpace(parsed))
                            installDir = parsed;
                    }
                    catch { }
                }

                yield return Path.Combine(steamApps, "common", installDir);
            }
        }
    }

    public static IReadOnlyList<string> ParseSteamLibraryPaths(string text)
    {
        var result = new List<string>();
        var matches = Regex.Matches(text, "\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase);
        foreach (Match match in matches)
        {
            var path = match.Groups[1].Value.Replace(@"\\", @"\").Replace('/', '\\');
            if (!string.IsNullOrWhiteSpace(path))
                result.Add(path);
        }

        return result;
    }

    public static string? ParseSteamInstallDir(string text)
    {
        var match = Regex.Match(text, "\"installdir\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value : null;
    }

    private static IEnumerable<string> RegistryInstallDirectories()
    {
        foreach (var keyPath in new[]
                 {
                     @"SOFTWARE\WOW6432Node\EA Games\Battlefield V",
                     @"SOFTWARE\EA Games\Battlefield V",
                     @"SOFTWARE\WOW6432Node\Electronic Arts\Battlefield V",
                     @"SOFTWARE\Electronic Arts\Battlefield V"
                 })
        {
            foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
            {
                string? value = null;
                try
                {
                    using var key = hive.OpenSubKey(keyPath);
                    value = key?.GetValue("Install Dir") as string
                            ?? key?.GetValue("InstallDir") as string
                            ?? key?.GetValue("InstallLocation") as string;
                }
                catch { }

                if (!string.IsNullOrWhiteSpace(value))
                    yield return value;
            }
        }

        foreach (var uninstallPath in new[]
                 {
                     @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
                     @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
                 })
        {
            foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
            {
                using var uninstall = hive.OpenSubKey(uninstallPath);
                if (uninstall is null)
                    continue;

                foreach (var subName in uninstall.GetSubKeyNames())
                {
                    string? displayName = null;
                    string? installLocation = null;
                    try
                    {
                        using var sub = uninstall.OpenSubKey(subName);
                        displayName = sub?.GetValue("DisplayName") as string;
                        installLocation = sub?.GetValue("InstallLocation") as string;
                    }
                    catch { }

                    if (!string.IsNullOrWhiteSpace(displayName) &&
                        displayName.Contains("Battlefield V", StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrWhiteSpace(installLocation))
                    {
                        yield return installLocation;
                    }
                }
            }
        }
    }

    /// <summary>
    /// Epic Games Store records each installed game in a launcher manifest.
    /// Epic-installed BFV is started through the EA launch protocol.
    /// </summary>
    private static IEnumerable<string> EpicCandidates()
    {
        var manifestDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Epic", "EpicGamesLauncher", "Data", "Manifests");

        if (Directory.Exists(manifestDirectory))
        {
            foreach (var file in Directory.EnumerateFiles(manifestDirectory, "*.item", SearchOption.TopDirectoryOnly))
            {
                string? location = null;
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(file));
                    if (doc.RootElement.TryGetProperty("InstallLocation", out var loc) &&
                        loc.GetString() is { Length: > 0 } path &&
                        doc.RootElement.TryGetProperty("DisplayName", out var name) &&
                        (name.GetString() ?? string.Empty).Contains("Battlefield V", StringComparison.OrdinalIgnoreCase))
                    {
                        location = path;
                    }
                }
                catch { }

                if (!string.IsNullOrWhiteSpace(location))
                    yield return location;
            }
        }
    }
}
