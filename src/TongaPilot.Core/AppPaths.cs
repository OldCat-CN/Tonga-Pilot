using System;
using System.IO;

namespace TongaPilot.Core;

/// <summary>
/// Locations used by the original TONGA installation and by this launcher.
/// The launcher never writes game files; only its own local log directory is
/// created when it is needed.
/// </summary>
public sealed class AppPaths
{
    public const string TongaFolderName = "TONGA";
    public const string LauncherFolderName = "TongaPilot";

    // Previous launcher data location; only used as a one-time import source.
    private const string LegacyLauncherFolderName = "TongaLan";

    public AppPaths(
        string? roamingBase = null,
        string? localBase = null,
        string? baseDirectory = null,
        string? launcherDataDirectory = null)
    {
        var roaming = roamingBase ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var local = localBase ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        BaseDirectory = Path.GetFullPath(baseDirectory ?? ResolveBaseDirectory());
        LauncherRuntimeDllPath = Path.Combine(BaseDirectory, "Tonga.dll");

        RoamingDirectory = Path.Combine(roaming, TongaFolderName);
        ConfigPath = Path.Combine(RoamingDirectory, "Tonga.cfg");
        ServerSettingsPath = Path.Combine(RoamingDirectory, "ServerSettings.txt");
        LogDirectory = Path.Combine(RoamingDirectory, "logs");
        InstalledRuntimeDllPath = Path.Combine(RoamingDirectory, "Tonga.dll");

        // Launcher-owned settings/log default to a portable location next to the
        // launcher executable. If that directory is not writable (for example an
        // installation under Program Files), fall back to %LOCALAPPDATA%\TongaPilot.
        FallbackLauncherDataDirectory = Path.Combine(local, LauncherFolderName);
        LegacyLauncherDataDirectory = Path.Combine(local, LegacyLauncherFolderName);
        LauncherDataDirectory = launcherDataDirectory is null
            ? ResolveLauncherDataDirectory(BaseDirectory, FallbackLauncherDataDirectory)
            : Path.GetFullPath(launcherDataDirectory);
        LauncherLogPath = Path.Combine(LauncherDataDirectory, "launcher.log");
        LauncherSettingsPath = Path.Combine(LauncherDataDirectory, "settings.json");
    }

    public string RoamingDirectory { get; }
    public string ConfigPath { get; }
    public string ServerSettingsPath { get; }
    public string LogDirectory { get; }
    public string InstalledRuntimeDllPath { get; }

    public string LauncherRuntimeDllPath { get; }
    public string LauncherDataDirectory { get; }
    public string LauncherLogPath { get; }
    public string LauncherSettingsPath { get; }
    public string LegacyLauncherDataDirectory { get; }
    public string FallbackLauncherDataDirectory { get; }

    public string BaseDirectory { get; }

    public bool IsPortableLauncherData => PathsEqual(LauncherDataDirectory, BaseDirectory);

    public bool CanImportLegacyLauncherData => !PathsEqual(LauncherDataDirectory, LegacyLauncherDataDirectory);

    private static bool PathsEqual(string left, string right) =>
        string.Equals(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(left)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(right)),
            StringComparison.OrdinalIgnoreCase);

    private static string ResolveBaseDirectory()
    {
        // Single-file publishes run from the executable itself; prefer its
        // directory over any extraction directory.
        var processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath))
        {
            var fileName = Path.GetFileName(processPath);
            if (!fileName.Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase) &&
                !fileName.Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            {
                var directory = Path.GetDirectoryName(processPath);
                if (!string.IsNullOrEmpty(directory))
                    return directory;
            }
        }

        return AppContext.BaseDirectory;
    }

    private static string ResolveLauncherDataDirectory(string baseDirectory, string fallbackDirectory)
    {
        try
        {
            Directory.CreateDirectory(baseDirectory);
            var probe = Path.Combine(baseDirectory, ".tonga-pilot-write-test-" + Guid.NewGuid().ToString("N"));
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
            {
            }

            return baseDirectory;
        }
        catch
        {
            return fallbackDirectory;
        }
    }

    public static AppPaths Default => new();

    public string? FindRuntimeDll(string? explicitPath = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath) && File.Exists(explicitPath))
            return Path.GetFullPath(explicitPath);

        // Static runtime asset: prefer the copy shipped beside the launcher,
        // then fall back to the legacy %APPDATA%\TONGA installation.
        if (File.Exists(LauncherRuntimeDllPath))
            return LauncherRuntimeDllPath;

        if (File.Exists(InstalledRuntimeDllPath))
            return InstalledRuntimeDllPath;

        return null;
    }
}
