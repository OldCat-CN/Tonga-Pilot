namespace TongaPilot.Core;

/// <summary>Publishes one launcher lifetime to each selected local integrated plugin.</summary>
public sealed class BotBehaviorLaunchSession
{
    public const string SessionFile = "tpv-launch-session.txt";
    public const string Capability = "Commands.BeginLauncherSession";
    private readonly object _gate = new();
    public string SessionId { get; } = Guid.NewGuid().ToString("N");

    public bool Prepare(string instanceDirectory)
    {
        var plugin = Path.Combine(Path.GetFullPath(instanceDirectory), "plugins", "Tonga-Bots");
        var bridge = Path.Combine(plugin, "Server", "LauncherBridge.lua");
        RejectLinks(bridge);
        if (!File.Exists(bridge) || !File.ReadAllText(bridge).Contains(Capability, StringComparison.Ordinal))
            return false;
        var data = Path.Combine(plugin, "data");
        var marker = Path.Combine(data, SessionFile);
        RejectLinks(marker);
        lock (_gate)
        {
            var body = "TPV1 " + SessionId + "\n";
            if (File.Exists(marker) && File.ReadAllText(marker) == body)
                return true;
            Directory.CreateDirectory(data);
            BotBehaviorBridge.AtomicWrite(marker, body);
            return true;
        }
    }

    private static void RejectLinks(string path)
    {
        for (var current = path; current is not null; current = Path.GetDirectoryName(current))
            if ((File.Exists(current) || Directory.Exists(current)) &&
                (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Linked Bot plugin session paths are not supported.");
    }
}
