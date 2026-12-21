using System.IO;
using System.Text;

namespace TongaPilot.Core;

/// <summary>
/// File IO for TONGA's <c>ServerSettings.txt</c>. Kept in Core so the UI page
/// does not own filesystem semantics and the behavior can be tested offline.
/// </summary>
public static class ServerSettingsStore
{
    /// <summary>Returns null when the file does not exist; otherwise its text.</summary>
    public static string? TryLoad(string path)
    {
        if (!File.Exists(path))
            return null;
        return File.ReadAllText(path, Encoding.UTF8);
    }

    public static void Save(string path, string text)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(path, text ?? string.Empty, new UTF8Encoding(false));
    }
}
