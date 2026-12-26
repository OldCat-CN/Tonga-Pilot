using System;
using System.Collections.Generic;

namespace TongaPilot;

/// <summary>
/// The single composition point for pages. Shell utility pages are created at
/// startup; RCON-gated feature pages are registered as factories and built
/// after the user starts the game (or just before the feature UI unlocks).
/// Adding a page normally touches this file plus its menu entry, not MainForm.
/// </summary>
internal static class PageCatalog
{
    /// <summary>Pages that must exist before the RCON-gated feature UI.</summary>
    public static IEnumerable<AppPage> CreateShellPages(ILauncherHost host)
    {
        yield return new HelpPage(host);
    }

    /// <summary>
    /// RCON-gated pages in their display order. The queue order is preserved
    /// when the pages are inserted into the tab container at unlock.
    /// </summary>
    public static IEnumerable<Func<AppPage>> CreateFeatureFactories(ILauncherHost host)
    {
        var roomDetailContext = new OnlineRoomDetailContext();
        var lanRoomDetailContext = new LanRoomDetailContext();
        yield return () => new MainMenuPage(host);
        yield return () => new OnlineHostPage(host);
        yield return () => new OnlineRoomPage(host);
        yield return () => new OnlineServersPage(host, roomDetailContext);
        yield return () => new OnlineRoomDetailPage(host, roomDetailContext);
        yield return () => new LanHostPage(host);
        yield return () => new LanRoomPage(host);
        yield return () => new LanBrowsePage(host, lanRoomDetailContext);
        yield return () => new LanRoomDetailPage(host, lanRoomDetailContext);
        yield return () => new RotationPage(host);
        yield return () => new ServerSettingsPage(host);
        yield return () => new BotBehaviorPage(host);
        yield return () => new ConsolePage(host);
    }
}
