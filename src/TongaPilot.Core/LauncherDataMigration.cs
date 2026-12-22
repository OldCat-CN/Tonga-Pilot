using System;
using System.Collections.Generic;
using System.IO;

namespace TongaPilot.Core;

/// <summary>
/// One-time import of launcher-owned files into
/// <c>%LOCALAPPDATA%\TongaPilot</c>. The previous portable directory (the
/// executable directory) and the older <c>%LOCALAPPDATA%\TongaLan</c>
/// directory are both considered. <c>Tonga.cfg</c>, <c>ServerSettings.txt</c>,
/// runtime logs and other TONGA files are never copied here.
/// </summary>
public static class LauncherDataMigration
{
    public static IReadOnlyList<string> ImportLegacyIfNeeded(AppPaths paths)
    {
        var imported = new List<string>();

        if (paths.CanImportPortableLauncherData)
            ImportFrom(paths.LegacyPortableLauncherDataDirectory, paths, imported);

        if (paths.CanImportLegacyLauncherData)
            ImportFrom(paths.LegacyLauncherDataDirectory, paths, imported);

        if (LauncherRoomProfileStore.MigrateFromLegacySettings(
                paths.LauncherSettingsPath,
                paths.RoomProfilePath))
        {
            imported.Add("profiles/room.json");
        }

        return imported;
    }

    private static void ImportFrom(string sourceDirectory, AppPaths paths, List<string> imported)
    {
        if (!Directory.Exists(sourceDirectory))
            return;

        ImportFile(sourceDirectory, "settings.json", paths.LauncherSettingsPath, "settings.json", imported);
        ImportFile(sourceDirectory, "launcher.log", paths.LauncherLogPath, "logs/launcher.log", imported);
        ImportFile(sourceDirectory, "launcher.log.old", paths.LauncherLogPath + ".old", "logs/launcher.log.old", imported);
    }

    private static void ImportFile(
        string sourceDirectory,
        string sourceName,
        string destination,
        string displayName,
        List<string> imported)
    {
        try
        {
            var source = Path.Combine(sourceDirectory, sourceName);
            if (!File.Exists(source) || File.Exists(destination))
                return;

            var destinationDirectory = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(destinationDirectory))
                Directory.CreateDirectory(destinationDirectory);

            // Copy rather than move: the legacy files stay as a backup and
            // are no longer read by the launcher.
            File.Copy(source, destination, overwrite: false);
            imported.Add(displayName);
        }
        catch
        {
            // Migration is best-effort and must never block startup.
        }
    }
}
