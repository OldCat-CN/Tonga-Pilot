using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;

namespace TongaPilot.Core;

public sealed record LauncherUpdateFile(string RelativePath, long Size, string Sha256);

/// <summary>
/// Safely expands a verified update archive into a staging directory and
/// returns the exact file list that the helper process must verify again
/// before replacing installed files.
/// </summary>
public static class LauncherUpdatePackage
{
    public const string ExecutableName = "TongaPilotLauncher.exe";
    public const string RuntimeFileName = "Tonga.dll";
    public const string FrameworkDependentFlavor = "framework-dependent";
    public const string SelfContainedFlavor = "self-contained";
    public const string RuntimeV2RuntimePath = "runtime/Tonga.dll";
    public const string RuntimeV2ExecutablePath = "runtime/app/TongaPilotLauncher.exe";
    public const int MaxEntries = 4096;
    public const long MaxExpandedBytes = 512L * 1024 * 1024;

    private static readonly string[] RuntimeV2RequiredFiles =
    {
        ExecutableName,
        RuntimeV2RuntimePath,
        RuntimeV2ExecutablePath,
        "runtime/app/TongaPilotLauncher.dll",
        "runtime/app/TongaPilotLauncher.deps.json",
        "runtime/app/TongaPilotLauncher.runtimeconfig.json",
        "runtime/app/TongaPilotLauncher.pri",
        "runtime/app/TongaPilot.Core.dll",
        "runtime/app/TongaPilot.Application.dll",
        "runtime/app/Microsoft.WinUI.dll",
        "runtime/app/Microsoft.ui.xaml.dll",
        "runtime/app/Microsoft.WindowsAppRuntime.dll",
        "runtime/app/WinRT.Runtime.dll",
        "runtime/app/DWriteCore.dll",
        "runtime/app/Assets/launcher-icon.ico",
        "runtime/app/Frosty/TongaPilot.FrostyBuilder.exe",
        "runtime/app/Frosty/TongaPilot.FrostyBuilder.exe.config",
        "runtime/app/Frosty/FrostyCore.dll",
        "runtime/app/Frosty/FrostyModSupport.dll",
        "runtime/app/Frosty/FrostySdk.dll",
        "runtime/app/Frosty/Profiles/BFVSDK.dll",
        "runtime/app/Frosty/ThirdParty/CryptBase.dll"
    };

    private static readonly string[] SelfContainedRequiredFiles =
    {
        ExecutableName,
        RuntimeFileName,
        "Frosty/TongaPilot.FrostyBuilder.exe",
        "Frosty/TongaPilot.FrostyBuilder.exe.config",
        "Frosty/FrostyCore.dll",
        "Frosty/FrostyModSupport.dll",
        "Frosty/FrostySdk.dll",
        "Frosty/Profiles/BFVSDK.dll",
        "Frosty/ThirdParty/CryptBase.dll"
    };

    public static bool UsesRuntimeDirectoryLayout(string? flavor) =>
        string.Equals(flavor, FrameworkDependentFlavor, StringComparison.OrdinalIgnoreCase);

    public static void ValidatePayloadFiles(string flavor, IEnumerable<string> relativePaths)
    {
        string[] required;
        if (UsesRuntimeDirectoryLayout(flavor))
        {
            required = RuntimeV2RequiredFiles;
        }
        else if (string.Equals(flavor, SelfContainedFlavor, StringComparison.OrdinalIgnoreCase))
        {
            required = SelfContainedRequiredFiles;
        }
        else
        {
            throw new InvalidDataException($"Unsupported launcher update flavor: {flavor}.");
        }

        var files = new HashSet<string>(
            relativePaths.Select(path => path.Replace('\\', '/')),
            StringComparer.OrdinalIgnoreCase);
        foreach (var path in required)
        {
            if (!files.Contains(path))
                throw new InvalidDataException($"The update payload is missing required file: {path}.");
        }
    }

    public static IReadOnlyList<LauncherUpdateFile> Extract(
        string archivePath,
        string destinationDirectory,
        LauncherReleaseManifest manifest,
        string flavor)
    {
        if (!File.Exists(archivePath))
            throw new FileNotFoundException("Update archive not found.", archivePath);

        var destination = Path.GetFullPath(destinationDirectory);
        Directory.CreateDirectory(destination);

        var files = new List<LauncherUpdateFile>();
        var totalBytes = 0L;
        using var archive = ZipFile.OpenRead(archivePath);
        if (archive.Entries.Count > MaxEntries)
            throw new InvalidDataException("The update archive contains too many entries.");

        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.FullName) || entry.FullName.EndsWith("/", StringComparison.Ordinal))
                continue;

            var relative = NormalizePath(entry.FullName);
            if (relative is null)
                throw new InvalidDataException("The update archive contains an unsafe path.");

            if (IsUserManagedPath(relative))
                continue;

            if (IsSymbolicLink(entry))
                throw new InvalidDataException("The update archive contains a symbolic link.");

            if (entry.Length < 0 || totalBytes + entry.Length > MaxExpandedBytes)
                throw new InvalidDataException("The update archive expands beyond the safe size limit.");
            totalBytes += entry.Length;

            var target = SafeTargetPath(destination, relative);
            var parent = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(parent))
                Directory.CreateDirectory(parent);
            entry.ExtractToFile(target, overwrite: true);
            files.Add(new LauncherUpdateFile(relative, entry.Length, string.Empty));
        }

        var executable = files.FirstOrDefault(file =>
            string.Equals(file.RelativePath, ExecutableName, StringComparison.OrdinalIgnoreCase));
        if (executable is null)
            throw new InvalidDataException("The update archive does not contain TongaPilotLauncher.exe.");
        ValidatePayloadFiles(flavor, files.Select(file => file.RelativePath));

        var result = new List<LauncherUpdateFile>(files.Count);
        foreach (var file in files)
        {
            var path = SafeTargetPath(destination, file.RelativePath);
            var info = new FileInfo(path);
            var hash = ComputeSha256(path);
            result.Add(new LauncherUpdateFile(file.RelativePath, info.Length, hash));
        }

        var runtimeRelativePath = UsesRuntimeDirectoryLayout(flavor) ? RuntimeV2RuntimePath : RuntimeFileName;
        var runtimeFile = result.First(file =>
            string.Equals(file.RelativePath, runtimeRelativePath, StringComparison.OrdinalIgnoreCase));
        if (!string.Equals(runtimeFile.Sha256, manifest.RuntimeSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The update archive Tonga.dll does not match the manifest runtime hash.");

        var executablePath = SafeTargetPath(destination, ExecutableName);
        var productVersion = FileVersionInfo.GetVersionInfo(executablePath).ProductVersion;
        if (!LauncherSemanticVersion.TryParse(productVersion, out var executableVersion) ||
            executableVersion != manifest.Version)
        {
            throw new InvalidDataException(
                "The update archive launcher version does not match the manifest.");
        }
        if (UsesRuntimeDirectoryLayout(flavor))
        {
            var managedExecutablePath = SafeTargetPath(destination, RuntimeV2ExecutablePath);
            var managedVersion = FileVersionInfo.GetVersionInfo(managedExecutablePath).ProductVersion;
            if (!LauncherSemanticVersion.TryParse(managedVersion, out var parsedManagedVersion) ||
                parsedManagedVersion != manifest.Version)
            {
                throw new InvalidDataException(
                    "The update archive managed launcher version does not match the manifest.");
            }
        }

        return result;
    }

    public static string ComputeSha256(string path)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    public static bool IsSafeRelativePath(string? relative)
    {
        if (string.IsNullOrWhiteSpace(relative))
            return false;
        if (Path.IsPathRooted(relative) || relative.StartsWith("/", StringComparison.Ordinal) ||
            relative.StartsWith("\\", StringComparison.Ordinal))
        {
            return false;
        }

        var segments = relative.Replace('\\', '/').Split('/');
        if (segments.Length == 0)
            return false;
        return segments.All(segment =>
            segment.Length > 0 && segment is not ("." or "..") &&
            segment.IndexOfAny(Path.GetInvalidFileNameChars()) < 0);
    }

    public static string SafeTargetPath(string rootDirectory, string relativePath)
    {
        var root = Path.GetFullPath(rootDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var target = Path.GetFullPath(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        var prefix = root + Path.DirectorySeparatorChar;
        if (!target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("A path escapes its staging directory.");
        return target;
    }

    private static string? NormalizePath(string value)
    {
        if (string.IsNullOrEmpty(value) || value.StartsWith("/", StringComparison.Ordinal) ||
            value.StartsWith("\\", StringComparison.Ordinal))
        {
            return null;
        }
        var relative = value.Replace('\\', '/');
        if (relative.Length == 0 || relative.IndexOf(':') >= 0)
            return null;
        var segments = relative.Split('/');
        if (segments.Any(segment => segment is "" or "." or ".."))
            return null;
        return string.Join('/', segments);
    }

    /// <summary>
    /// Files that belong to the user or to a separately updatable component.
    /// The launcher self-updater never replaces portable user data.
    /// </summary>
    public static bool IsUserManagedPath(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
            return false;
        var normalized = relativePath.Replace('\\', '/');
        return normalized is "settings.json" or "launcher.log" or "update-result.json";
    }

    private static bool IsSymbolicLink(ZipArchiveEntry entry)
    {
        var mode = (entry.ExternalAttributes >> 16) & 0xF000;
        return mode == 0xA000;
    }
}
