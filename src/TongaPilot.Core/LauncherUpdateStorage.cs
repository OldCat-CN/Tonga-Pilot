using System.IO;

namespace TongaPilot.Core;

/// <summary>
/// Best-effort cleanup for the updater's own download and staging folders.
/// User data and the one-shot result file are outside these directories and
/// are never touched here. The cached release manifest sits beside these
/// directories and is preserved as well.
/// </summary>
public static class LauncherUpdateStorage
{
    public static void Cleanup(string downloadsDirectory, string stagingDirectory)
    {
        TryDelete(downloadsDirectory);
        TryDelete(stagingDirectory);
    }

    private static void TryDelete(string directory)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(directory) && Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
        catch
        {
            // A helper process may still be exiting or a file may be in use.
            // The next launcher startup tries again.
        }
    }
}
