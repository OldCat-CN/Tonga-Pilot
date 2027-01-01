using System;
using System.IO;

namespace TongaPilot.Core;

/// <summary>
/// Locations used by the original TONGA installation and by this launcher.
/// Launcher-owned data defaults to <c>%LOCALAPPDATA%\TongaPilot</c>; runtime
/// files stay under <c>%APPDATA%\TONGA</c>. A caller may still request an
/// explicit portable data directory (for example an existing portable
/// installation or a test).
/// </summary>
public sealed class AppPaths
{
    public const string TongaFolderName = "TONGA";
    public const string LauncherFolderName = "TongaPilot";

    // Previous launcher data locations; only used as one-time import sources.
    private const string LegacyLauncherFolderName = "TongaLan";

    public AppPaths(
        string? roamingBase = null,
        string? localBase = null,
        string? baseDirectory = null,
        string? launcherDataDirectory = null,
        bool useRuntimeDirectoryLayout = false)
    {
        var roaming = roamingBase ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var local = localBase ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        if (baseDirectory is null)
        {
            BaseDirectory = Path.GetFullPath(ResolveBaseDirectory(out useRuntimeDirectoryLayout));
        }
        else
        {
            BaseDirectory = Path.GetFullPath(baseDirectory);
        }
        LauncherRuntimeDllPath = useRuntimeDirectoryLayout
            ? Path.Combine(BaseDirectory, "runtime", "Tonga.dll")
            : Path.Combine(BaseDirectory, "Tonga.dll");

        RoamingDirectory = Path.Combine(roaming, TongaFolderName);
        ConfigPath = Path.Combine(RoamingDirectory, "Tonga.cfg");
        ServerSettingsPath = Path.Combine(RoamingDirectory, "ServerSettings.txt");
        LogDirectory = Path.Combine(RoamingDirectory, "logs");
        InstalledRuntimeDllPath = Path.Combine(RoamingDirectory, "Tonga.dll");

        // Launcher-owned data is machine-local user data. The executable's
        // directory is no longer probed for writability: portable storage is
        // an explicit choice, not an accidental fallback.
        LegacyPortableLauncherDataDirectory = BaseDirectory;
        LegacyLauncherDataDirectory = Path.Combine(local, LegacyLauncherFolderName);
        LauncherDataDirectory = launcherDataDirectory is null
            ? Path.Combine(local, LauncherFolderName)
            : Path.GetFullPath(launcherDataDirectory);
        LauncherLogDirectory = Path.Combine(LauncherDataDirectory, "logs");
        LauncherLogPath = Path.Combine(LauncherLogDirectory, "launcher.log");
        LauncherSettingsPath = Path.Combine(LauncherDataDirectory, "settings.json");
        RoomProfilePath = Path.Combine(LauncherDataDirectory, "profiles", "room.json");
        ServerSettingsProfilePath = Path.Combine(LauncherDataDirectory, "profiles", "server-settings.json");
        BotBehaviorProfilePath = Path.Combine(LauncherDataDirectory, "profiles", "bot-behavior.json");
        LauncherUpdatesDirectory = Path.Combine(LauncherDataDirectory, "updates");
        LauncherUpdateDownloadsDirectory = Path.Combine(LauncherUpdatesDirectory, "downloads");
        LauncherUpdateStagingDirectory = Path.Combine(LauncherUpdatesDirectory, "staging");
        LauncherUpdateResultPath = Path.Combine(LauncherUpdatesDirectory, "update-result.json");
        LauncherUpdateCachePath = Path.Combine(LauncherUpdatesDirectory, "manifest-cache.json");
        ModsDirectory = Path.Combine(LauncherDataDirectory, "mods");
        ModProfilePath = Path.Combine(LauncherDataDirectory, "profiles", "mods.json");
        ModActiveBuildPath = Path.Combine(LauncherDataDirectory, "profiles", "active-mod-build.json");
        ModGameLoaderStatePath = ModGameLoader.GetStatePath(LauncherDataDirectory);
        ModGameLoaderBackupDirectory = ModGameLoader.GetBackupDirectory(LauncherDataDirectory);
        ModBuildsDirectory = Path.Combine(LauncherDataDirectory, "mod-builds");
        ModIconsDirectory = Path.Combine(LauncherDataDirectory, "mod-icons");
        ModFrostyCacheDirectory = Path.Combine(LauncherDataDirectory, "cache", "frosty");
        ModCatalogDirectory = Path.Combine(LauncherDataDirectory, "catalog");
        ModCatalogCachePath = Path.Combine(ModCatalogDirectory, "snapshot.json");
        ModCatalogCategoriesPath = Path.Combine(ModCatalogDirectory, "categories.json");
        ModCatalogDetailsDirectory = Path.Combine(ModCatalogDirectory, "details");
        ModCatalogIconsDirectory = Path.Combine(ModCatalogDirectory, "icons");
        ModCatalogDownloadsDirectory = Path.Combine(LauncherDataDirectory, "cache", "catalog");
        ModRuntimeDirectory = useRuntimeDirectoryLayout
            ? Path.Combine(BaseDirectory, "runtime", "app", "Frosty")
            : Path.Combine(BaseDirectory, "Frosty");
        ModBuilderPath = Path.Combine(ModRuntimeDirectory, "TongaPilot.FrostyBuilder.exe");
    }

    public string RoamingDirectory { get; }
    public string ConfigPath { get; }
    public string ServerSettingsPath { get; }
    public string LogDirectory { get; }
    public string InstalledRuntimeDllPath { get; }

    public string LauncherRuntimeDllPath { get; }
    public string LauncherDataDirectory { get; }
    public string LauncherLogDirectory { get; }
    public string LauncherLogPath { get; }
    public string LauncherSettingsPath { get; }
    public string RoomProfilePath { get; }
    public string ServerSettingsProfilePath { get; }
    public string BotBehaviorProfilePath { get; }
    public string LauncherUpdatesDirectory { get; }
    public string LauncherUpdateDownloadsDirectory { get; }
    public string LauncherUpdateStagingDirectory { get; }
    public string LauncherUpdateResultPath { get; }
    public string LauncherUpdateCachePath { get; }
    public string ModsDirectory { get; }
    public string ModProfilePath { get; }
    public string ModActiveBuildPath { get; }
    public string ModGameLoaderStatePath { get; }
    public string ModGameLoaderBackupDirectory { get; }
    public string ModBuildsDirectory { get; }
    public string ModIconsDirectory { get; }
    public string ModFrostyCacheDirectory { get; }
    public string ModCatalogDirectory { get; }
    public string ModCatalogCachePath { get; }
    public string ModCatalogCategoriesPath { get; }
    public string ModCatalogDetailsDirectory { get; }
    public string ModCatalogIconsDirectory { get; }
    public string ModCatalogDownloadsDirectory { get; }
    public string ModRuntimeDirectory { get; }
    public string ModBuilderPath { get; }
    public string LegacyPortableLauncherDataDirectory { get; }
    public string LegacyLauncherDataDirectory { get; }

    public string BaseDirectory { get; }

    public bool IsPortableLauncherData => PathsEqual(LauncherDataDirectory, BaseDirectory);

    public bool CanImportPortableLauncherData => !PathsEqual(LauncherDataDirectory, LegacyPortableLauncherDataDirectory);

    public bool CanImportLegacyLauncherData => !PathsEqual(LauncherDataDirectory, LegacyLauncherDataDirectory);

    private static bool PathsEqual(string left, string right) =>
        string.Equals(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(left)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(right)),
            StringComparison.OrdinalIgnoreCase);

    private static string ResolveBaseDirectory(out bool useRuntimeDirectoryLayout)
    {
        useRuntimeDirectoryLayout = false;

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
                {
                    // The framework-dependent release places its managed WinUI
                    // payload under <install-root>\runtime\app. Keep the install
                    // root separate from that payload directory.
                    var payloadDirectory = new DirectoryInfo(directory);
                    if (string.Equals(payloadDirectory.Name, "app", StringComparison.OrdinalIgnoreCase) &&
                        payloadDirectory.Parent is { } runtimeDirectory &&
                        string.Equals(runtimeDirectory.Name, "runtime", StringComparison.OrdinalIgnoreCase) &&
                        runtimeDirectory.Parent is not null)
                    {
                        useRuntimeDirectoryLayout = true;
                        return runtimeDirectory.Parent.FullName;
                    }

                    return directory;
                }
            }
        }

        return AppContext.BaseDirectory;
    }

    public static AppPaths Default => new();

    public string? FindConfiguredRuntimeDll(string? savedPath, bool explicitlySelected)
        => FindRuntimeDll(explicitlySelected ? savedPath : null);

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
