using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace TongaPilot.Core;

public static class TongaLogReader
{
    private static readonly Regex RemoteControlPortRegex =
        new(@"Remote control is listening on port\s+(\d+)", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex GeneratedRconPasswordRegex =
        new(@"No RCON password is configured\.\s*Generated password:\s*""([^""]+)""",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static string? FindLatestLog(AppPaths paths)
    {
        if (!Directory.Exists(paths.LogDirectory))
            return null;

        FileInfo? latest = null;
        try
        {
            foreach (var file in new DirectoryInfo(paths.LogDirectory).EnumerateFiles("*TONGA.log", SearchOption.TopDirectoryOnly))
            {
                if (!file.Name.EndsWith("TONGA.log", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (latest is null || file.LastWriteTimeUtc > latest.LastWriteTimeUtc)
                    latest = file;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        return latest?.FullName;
    }

    public static int? ReadRemoteControlPort(string? logPath = null, string? logDirectory = null)
    {
        try
        {
            logPath ??= logDirectory is null
                ? null
                : FindLatestLogIn(logDirectory);

            if (string.IsNullOrEmpty(logPath) || !File.Exists(logPath))
                return null;

            var tail = ReadTail(logPath, 512 * 1024);
            int? port = null;
            foreach (Match match in RemoteControlPortRegex.Matches(tail))
            {
                if (int.TryParse(match.Groups[1].Value, out var parsed) && parsed is > 0 and <= 65535)
                    port = parsed;
            }

            return port;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? FindLatestLogIn(string directory)
    {
        if (!Directory.Exists(directory))
            return null;

        try
        {
            return new DirectoryInfo(directory)
                .EnumerateFiles("*TONGA.log", SearchOption.TopDirectoryOnly)
                .Where(f => f.Name.EndsWith("TONGA.log", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .FirstOrDefault()?.FullName;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Older/current runs can generate an RCON password when Tonga.cfg has no
    /// rcon_pass. The current runtime records it in the TONGA log. This is only
    /// used as a fallback when the config has no password.
    /// </summary>
    public static bool TryReadGeneratedRconPassword(string? logPath, out string password)
    {
        password = string.Empty;
        try
        {
            if (string.IsNullOrEmpty(logPath) || !File.Exists(logPath))
                return false;

            var tail = ReadTail(logPath, 512 * 1024);
            var match = GeneratedRconPasswordRegex.Matches(tail).Cast<Match>().LastOrDefault();
            if (match is null)
                return false;

            password = match.Groups[1].Value;
            return password.Length > 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static string ReadTail(string path, int maxBytes = 512 * 1024)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var length = (int)Math.Min(stream.Length, Math.Max(0, maxBytes));
        if (length <= 0)
            return string.Empty;

        stream.Seek(-length, SeekOrigin.End);
        var buffer = new byte[length];
        var read = 0;
        while (read < length)
        {
            var n = stream.Read(buffer, read, length - read);
            if (n == 0)
                break;
            read += n;
        }

        return Encoding.UTF8.GetString(buffer, 0, read);
    }
}
