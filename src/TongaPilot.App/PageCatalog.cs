using System.Collections.Generic;

namespace TongaPilot;

/// <summary>
/// The single composition point for feature pages. Adding a page normally
/// touches this file plus its menu entry, not MainForm.
/// </summary>
internal static class PageCatalog
{
    public static IEnumerable<AppPage> Create(ILauncherHost host)
    {
        yield return new MainMenuPage(host);
        yield return new OnlineHostPage(host);
        yield return new OnlineRoomPage(host);
        yield return new OnlineServersPage(host);
        yield return new LanHostPage(host);
        yield return new LanRoomPage(host);
        yield return new LanBrowsePage(host);
        yield return new RotationPage(host);
        yield return new ServerSettingsPage(host);
        yield return new BotBehaviorPage(host);
        yield return new ConsolePage(host);
        yield return new AdminPage(host);
        yield return new HelpPage(host);
    }
}
