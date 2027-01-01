using TongaPilot.Core;

namespace TongaPilot.Application.Launcher;

/// <summary>
/// Pure, UI-independent access rules shared by navigation and command gates.
/// Runtime commands still re-check live state inside the runtime service.
/// </summary>
public static class LauncherAccessPolicy
{
    public static bool CanUseFeature(bool featureUnlocked, bool rconAuthenticated) =>
        featureUnlocked && rconAuthenticated;

    public static bool IsHosting(HostRoomSession online, LanRoomSession lan) =>
        online.Current is not null || lan.Current is not null;

    public static bool CanManageHostCapabilities(bool rconAuthenticated, bool hosting) =>
        rconAuthenticated && hosting;

    public static bool CanManageBotBehavior(bool rconAuthenticated, bool hosting) =>
        rconAuthenticated && hosting;

    public static bool CanControlSelectedPlayer(bool hasSelectedPlayer, bool rconAuthenticated, bool hosting) =>
        hasSelectedPlayer && rconAuthenticated && hosting;

    public static bool CanRequestPlayerControl(bool busy, bool hasSelectedPlayer, bool rconAuthenticated, bool hosting) =>
        !busy && CanControlSelectedPlayer(hasSelectedPlayer, rconAuthenticated, hosting);

    /// <summary>
    /// The console shortcut belongs to page headers rather than the window
    /// command rail. Keep it on every feature page, except the console page
    /// itself, while a room is joined and the feature UI is unlocked.
    /// </summary>
    public static bool CanShowPageConsole(bool isFeaturePage, bool featureUiShown, bool hasJoinedRoom, string pageId) =>
        isFeaturePage && featureUiShown && hasJoinedRoom && !string.Equals(pageId, PageIds.Console, StringComparison.Ordinal);

    public static bool CanEnterPage(
        string pageId,
        bool featureUnlocked,
        bool rconAuthenticated,
        HostRoomSession onlineRoom,
        LanRoomSession lanRoom,
        OnlineRoomDetailContext onlineDetail,
        LanRoomDetailContext lanDetail,
        out string source,
        out string? blockedReason)
    {
        source = string.Empty;
        blockedReason = null;
        if (pageId is PageIds.Start or PageIds.Mods or PageIds.ModCatalog or PageIds.Settings or PageIds.Help)
            return true;
        if (!CanUseFeature(featureUnlocked, rconAuthenticated))
        {
            source = "请先启动游戏并连接 TONGA 运行时。";
            blockedReason = LauncherLocalization.T(source);
            return false;
        }
        switch (pageId)
        {
            case PageIds.RoomConsole when onlineRoom.Current is null:
                source = "房间控制台只能在创建房间并开服后进入。";
                blockedReason = LauncherLocalization.T(source);
                return false;
            case PageIds.LanRoom when lanRoom.Current is null:
                source = "局域网房间控制仅在创建并广播局域网房间后可用。";
                blockedReason = LauncherLocalization.T(source);
                return false;
            case PageIds.ServerSettings when !IsHosting(onlineRoom, lanRoom):
                source = "服务器设置页仅房主可以进入；请先创建并主持在线或局域网房间。";
                blockedReason = LauncherLocalization.T(source);
                return false;
            case PageIds.OnlineRoomDetail when onlineDetail.Current is null:
                source = "请先从在线房间列表选择一个房间。";
                blockedReason = LauncherLocalization.T(source);
                return false;
            case PageIds.LanRoomDetail when lanDetail.Current is null:
                source = "请先从局域网房间列表选择一个房间。";
                blockedReason = LauncherLocalization.T(source);
                return false;
            case PageIds.LanModList when lanDetail.Current is null:
                source = "请先从局域网房间列表选择一个房间。";
                blockedReason = LauncherLocalization.T(source);
                return false;
            default:
                return true;
        }
    }
}
