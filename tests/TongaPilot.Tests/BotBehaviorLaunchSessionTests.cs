using TongaPilot.Core;

namespace TongaPilot.Tests;

internal static partial class Program
{
    private static Task BotBehaviorLaunchSessionTests()
    {
        var root = Path.Combine(Path.GetTempPath(), "TongaPilot-session-" + Guid.NewGuid().ToString("N"));
        try
        {
            var first = new BotBehaviorLaunchSession();
            Check(!first.Prepare(root) && !Directory.Exists(root), "missing plugin leaves the instance untouched");
            var plugin = Path.Combine(root, "plugins", "Tonga-Bots");
            var server = Path.Combine(plugin, "Server");
            Directory.CreateDirectory(server);
            var bridge = Path.Combine(server, "LauncherBridge.lua");
            File.WriteAllText(bridge, "legacy");
            Check(!first.Prepare(root) && !Directory.Exists(Path.Combine(plugin, "data")),
                "old plugins are left untouched until explicitly updated");
            File.WriteAllText(bridge, BotBehaviorLaunchSession.Capability + "()");
            Check(first.Prepare(root), "integrated plugin supports restart reset");
            var marker = Path.Combine(plugin, "data", BotBehaviorLaunchSession.SessionFile);
            var original = File.ReadAllText(marker);
            Check(original == "TPV1 " + first.SessionId + "\n" && first.SessionId.Length == 32,
                "marker identifies this launcher lifetime");
            var settings = Path.Combine(plugin, "data", "settings.txt");
            File.WriteAllText(settings, "team1.AttackPressure 90\nMaxBots 40\n");
            var time = new DateTime(2020, 1, 2, 0, 0, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(marker, time);
            Check(first.Prepare(root + Path.DirectorySeparatorChar) &&
                File.GetLastWriteTimeUtc(marker) == time && File.ReadAllText(marker) == original,
                "repeated discovery and path spelling never reset the same launcher");
            Check(File.ReadAllText(settings) == "team1.AttackPressure 90\nMaxBots 40\n",
                "launcher does not rewrite plugin settings, configuration or population");
            var second = new BotBehaviorLaunchSession();
            Check(second.Prepare(root) && second.SessionId != first.SessionId &&
                File.ReadAllText(marker) == "TPV1 " + second.SessionId + "\n",
                "a new launcher lifetime publishes a new reset marker");
            File.Delete(marker);
            Check(second.Prepare(root) && File.Exists(marker), "explicit reinstallation can recreate the marker");
            var blocked = Path.Combine(root, "blocked");
            Directory.CreateDirectory(Path.Combine(blocked, "plugins", "Tonga-Bots", "Server"));
            File.WriteAllText(Path.Combine(blocked, "plugins", "Tonga-Bots", "Server", "LauncherBridge.lua"),
                BotBehaviorLaunchSession.Capability);
            File.WriteAllText(Path.Combine(blocked, "plugins", "Tonga-Bots", "data"), "not a directory");
            var failed = false;
            try { second.Prepare(blocked); } catch (IOException) { failed = true; }
            Check(failed, "file failures are reported instead of marking reset as prepared");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
        return Task.CompletedTask;
    }
}
