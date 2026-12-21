using System;
using System.IO;
using System.Text;

namespace TongaPilot.Core;

public sealed class LauncherLog
{
    private readonly string _path;
    private readonly object _gate = new();

    public LauncherLog(string path)
    {
        _path = path;
    }

    public event Action<string>? LineWritten;

    public void Info(string message) => Write("INFO", message);
    public void Warn(string message) => Write("WARN", message);
    public void Error(string message) => Write("ERROR", message);

    private void Write(string level, string message)
    {
        var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{level}] {message}";
        lock (_gate)
        {
            try
            {
                var directory = Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);
                if (File.Exists(_path) && new FileInfo(_path).Length > 4 * 1024 * 1024)
                    File.Move(_path, _path + ".old", overwrite: true);
                File.AppendAllText(_path, line + Environment.NewLine, new UTF8Encoding(false));
            }
            catch
            {
                // The log must never break the launcher.
            }
        }

        try { LineWritten?.Invoke(line); } catch { }
    }
}
