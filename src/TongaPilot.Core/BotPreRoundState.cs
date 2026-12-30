namespace TongaPilot.Core;

/// <summary>
/// Publishes the room-owned Firestorm pre-round policy to the local
/// Tonga-Bots instance. The file contains no credentials or player data.
/// </summary>
public static class BotPreRoundState
{
    public const string FileName = "tpv-firestorm-preround.txt";
    private const string Prefix = "TPV1";

    public static bool IsFirestormMode(string? mode) =>
        string.Equals(mode?.Trim(), "DakarSquad0", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(mode?.Trim(), "DakarDuo0", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(mode?.Trim(), "DakarSolo0", StringComparison.OrdinalIgnoreCase);

    public static string? ResolveDataDirectory(string? instanceDirectory)
    {
        if (string.IsNullOrWhiteSpace(instanceDirectory))
            return null;
        var instance = Path.GetFullPath(instanceDirectory.Trim());
        // BfvLocator.NormalizeGamePath returns the executable for the fallback
        // path. The plugin is a sibling of that executable.
        if (string.Equals(Path.GetFileName(instance), "bfv.exe", StringComparison.OrdinalIgnoreCase))
            instance = Path.GetDirectoryName(instance)!;
        var plugin = Path.Combine(instance, "plugins", "Tonga-Bots");
        var bridge = Path.Combine(plugin, "Server", "LauncherBridge.lua");
        return File.Exists(bridge) ? Path.Combine(plugin, "data") : null;
    }

    public static bool TryPublish(string? instanceDirectory, string? mode, bool disablePreRound)
    {
        var data = ResolveDataDirectory(instanceDirectory);
        if (data is null)
            return false;
        var normalizedMode = string.IsNullOrWhiteSpace(mode) ? "unknown" : mode.Trim();
        if (normalizedMode.Any(char.IsWhiteSpace) || normalizedMode.Any(c => c is '\r' or '\n'))
            return false;
        var path = Path.Combine(data, FileName);
        var enabled = disablePreRound && IsFirestormMode(normalizedMode);
        BotBehaviorBridge.AtomicWrite(path, $"{Prefix} {normalizedMode} {(enabled ? "1" : "0")}\n");
        return true;
    }

    public static bool TryClear(string? instanceDirectory)
    {
        var data = ResolveDataDirectory(instanceDirectory);
        if (data is null)
            return false;
        var path = Path.Combine(data, FileName);
        try
        {
            if (File.Exists(path))
                File.Delete(path);
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    public static bool TryParse(string? text, out string? mode, out bool disablePreRound)
    {
        mode = null;
        disablePreRound = false;
        var line = text?.Replace("\r", string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(line))
            return false;
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3 || parts[0] != Prefix ||
            parts[1].Any(char.IsWhiteSpace) || parts[1].Any(c => c is '\r' or '\n') ||
            parts[2] is not ("0" or "1"))
            return false;
        mode = parts[1];
        disablePreRound = parts[2] == "1";
        return true;
    }
}
