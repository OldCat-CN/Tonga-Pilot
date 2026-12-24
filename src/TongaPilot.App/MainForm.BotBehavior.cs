using System.IO;
using TongaPilot.Core;

namespace TongaPilot;

public sealed partial class MainForm
{
    private readonly BotBehaviorLaunchSession _botBehaviorLaunchSession = new();

    void ILauncherHost.PrepareBotBehaviorSession(string instanceDirectory) =>
        PrepareBotBehaviorSession(instanceDirectory);

    private void PrepareBotBehaviorSession(string instanceDirectory)
    {
        if (!_uiSmokeTest)
            _botBehaviorLaunchSession.Prepare(instanceDirectory);
    }

    private void PrepareBotBehaviorSessions()
    {
        if (_uiSmokeTest)
            return;
        var instance = ResolveBotInstanceDirectory();
        if (instance is not null)
            PrepareBotBehaviorSession(instance);
        var game = BfvLocator.NormalizeGamePath(_gamePath);
        if (game is not null)
            PrepareBotBehaviorSession(Path.GetDirectoryName(game)!);
    }
}
