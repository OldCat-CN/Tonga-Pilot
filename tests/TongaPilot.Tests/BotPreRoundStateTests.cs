using TongaPilot.Core;

namespace TongaPilot.Tests;

internal static partial class Program
{
    private static Task BotPreRoundStateTests()
    {
        var root = Path.Combine(Path.GetTempPath(), "tonga-pilot-preround-" + Guid.NewGuid().ToString("N"));
        var bridge = Path.Combine(root, "plugins", "Tonga-Bots", "Server", "LauncherBridge.lua");
        var data = Path.Combine(root, "plugins", "Tonga-Bots", "data");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(bridge)!);
            File.WriteAllText(bridge, "return {}\n");

            Check(BotPreRoundState.IsFirestormMode("DakarSquad0") &&
                  BotPreRoundState.IsFirestormMode("dakarduo0") &&
                  BotPreRoundState.IsFirestormMode("DakarSolo0") &&
                  !BotPreRoundState.IsFirestormMode("Conquest0"),
                "Firestorm mode detection must cover squad, duo and solo only");
            Check(BotPreRoundState.TryPublish(root, "DakarSquad0", true),
                "compatible Bot instance accepts the pre-round policy");
            var game = Path.Combine(root, "bfv.exe");
            File.WriteAllBytes(game, []);
            var fallback = BfvLocator.NormalizeGamePath(root);
            Check(fallback == game && BotPreRoundState.ResolveDataDirectory(fallback) == data,
                "the launcher fallback must resolve the plugin beside bfv.exe");
            Check(BotPreRoundState.TryClear(fallback) &&
                  !File.Exists(Path.Combine(data, BotPreRoundState.FileName)) &&
                  BotPreRoundState.TryPublish(fallback, "DakarSquad0", true),
                "the fallback path must support both cleanup and publication");
            var statePath = Path.Combine(data, BotPreRoundState.FileName);
            Check(File.ReadAllText(statePath) == "TPV1 DakarSquad0 1\n",
                "enabled Firestorm policy uses the strict wire format");
            Check(BotPreRoundState.TryParse(File.ReadAllText(statePath), out var mode, out var enabled) &&
                  mode == "DakarSquad0" && enabled,
                "enabled Firestorm policy parses back");

            Check(BotPreRoundState.TryPublish(root, "Conquest0", true) &&
                  BotPreRoundState.TryParse(File.ReadAllText(statePath), out mode, out enabled) &&
                  mode == "Conquest0" && !enabled,
                "regular mode clears Firestorm eligibility without changing the bridge");
            Check(BotPreRoundState.TryPublish(root, "DakarSolo0", false) &&
                  BotPreRoundState.TryParse(File.ReadAllText(statePath), out mode, out enabled) &&
                  mode == "DakarSolo0" && !enabled,
                "unchecked Firestorm policy remains explicitly ineligible");
            Check(!BotPreRoundState.TryParse("TPV1 DakarSolo0 2\n", out _, out _) &&
                  !BotPreRoundState.TryParse("TPV1 DakarSolo0\n", out _, out _),
                "malformed or unknown policy values fail closed");
            Check(BotPreRoundState.TryClear(root) && !File.Exists(statePath),
                "policy is removed when the room leaves the game");
            Check(!BotPreRoundState.TryPublish(Path.Combine(root, "missing"), "DakarSquad0", true),
                "missing Bot plugin does not create a policy file");
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
        return Task.CompletedTask;
    }
}
