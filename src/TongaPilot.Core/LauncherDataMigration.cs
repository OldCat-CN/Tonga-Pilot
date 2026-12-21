using System;
using System.Collections.Generic;
using System.IO;

namespace TongaPilot.Core;

/// <summary>
/// One-time import of launcher-owned files from the previous launcher data
/// location (<c>%LOCALAPPDATA%\TongaLan</c>) into the current data directory
/// (the portable launcher directory or the <c>%LOCALAPPDATA%\TongaPilot</c>
/// fallback). Tonga.cfg and ServerSettings.txt belong to TONGA itself and are
/// deliberately never moved here.
/// </summary>
public static class LauncherDataMigration
{
    private static readonly string[] PortableFileNames = { "settings.json", "launcher.log", "launcher.log.old" };

    public static IReadOnlyList<string> ImportLegacyIfNeeded(AppPaths paths)
    {
        var imported = new List<string>();
        if (!paths.CanImportLegacyLauncherData)
            return imported;

        if (!Directory.Exists(paths.LegacyLauncherDataDirectory))
            return imported;

        foreach (var name in PortableFileNames)
        {
            try
            {
                var source = Path.Combine(paths.LegacyLauncherDataDirectory, name);
                var destination = Path.Combine(paths.LauncherDataDirectory, name);
                if (!File.Exists(source) || File.Exists(destination))
                    continue;

                Directory.CreateDirectory(paths.LauncherDataDirectory);
                // Copy rather than move: the legacy files stay as a backup and
                // are no longer read by the launcher.
                File.Copy(source, destination, overwrite: false);
                imported.Add(name);
            }
            catch
            {
                // Migration is best-effort and must never block startup.
            }
        }

        return imported;
    }
}
