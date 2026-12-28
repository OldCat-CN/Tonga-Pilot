using TongaPilot.Application.Launcher;
using TongaPilot.Core;

namespace TongaPilot.Application.Services;

/// <summary>
/// Shared online/LAN join command flows. A successful return only means the
/// local RCON command was sent; it never claims the game connected.
/// </summary>
public static class JoinFlows
{
    public static event EventHandler? JoinedRoomRequested;

    /// <summary>
    /// Reads the room's current public detail instead of trusting a cached list
    /// row. Callers use this before prompting for a join password so a room
    /// that has added or removed its password is handled with the latest state.
    /// </summary>
    public static async Task<OnlineServerRefreshResult> RefreshOnlineServerAsync(
        TongaApiClient api, int roomId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(api);
        try
        {
            var server = await api.GetServerAsync(roomId, cancellationToken).ConfigureAwait(false);
            return server is null
                ? new OnlineServerRefreshResult(OnlineServerRefreshStatus.Unavailable, null, null)
                : new OnlineServerRefreshResult(OnlineServerRefreshStatus.Available, server, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new OnlineServerRefreshResult(OnlineServerRefreshStatus.Failed, null, ex.Message);
        }
    }

    public static async Task<bool> JoinOnlineAsync(LauncherContext context, ServerInfo server, bool spectator,
        string password)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(server);
        if (context.JoinedRoom.Current is not null || context.LanJoinedRoom.Current is not null)
        {
            await context.Dialogs.ShowMessageAsync("Tonga-Pilot", LauncherLocalization.T("请先退出当前房间。"),
                UserMessageKind.Information);
            return false;
        }

        var target = server;
        if (string.IsNullOrWhiteSpace(target.EndpointIp) || target.EndpointPort <= 0)
        {
            try
            {
                target = await context.Api.GetServerAsync(server.Id, context.Lifetime) ?? server;
            }
            catch (Exception ex)
            {
                context.Log.Warn($"Could not refresh room #{server.Id} details: {ex.Message}");
            }
        }
        if (string.IsNullOrWhiteSpace(target.EndpointIp) || target.EndpointPort <= 0)
        {
            await context.Dialogs.ShowMessageAsync("Tonga-Pilot",
                LauncherLocalization.F("房间 #{0} 当前不可用。", server.Id), UserMessageKind.Warning);
            return false;
        }

        context.JoinedRoom.BeginJoining(target, spectator);
        try
        {
            if (!await context.Runtime.EnsureRuntimeAsync())
            {
                context.JoinedRoom.Clear();
                return false;
            }
            var command = RconCommands.Client(target.EndpointIp, target.EndpointPort, spectator, password);
            await context.Runtime.SendRconAsync(command, context.Lifetime);
            context.JoinedRoom.MarkJoinRequested();
            context.Log.Info($"Join command sent for room #{target.Id} ({target.EndpointIp}:{target.EndpointPort}), spectator={spectator}.");
            JoinedRoomRequested?.Invoke(context, EventArgs.Empty);
            return true;
        }
        catch (Exception ex)
        {
            context.JoinedRoom.Clear();
            context.Log.Error("Could not send the join command: " + ex.Message);
            await context.Dialogs.ShowMessageAsync("Tonga-Pilot",
                LauncherLocalization.T("操作失败，请确认游戏仍在运行后重试。"), UserMessageKind.Error);
            return false;
        }
    }

    public static async Task<bool> JoinLanAsync(LauncherContext context, LanRoom room, string password)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(room);
        if (context.JoinedRoom.Current is not null || context.LanJoinedRoom.Current is not null)
        {
            await context.Dialogs.ShowMessageAsync("Tonga-Pilot", LauncherLocalization.T("请先退出当前房间。"),
                UserMessageKind.Information);
            return false;
        }
        if (!room.IsDirectJoinable)
        {
            await context.Dialogs.ShowMessageAsync(LauncherLocalization.T("局域网房间"),
                LauncherLocalization.T("该房间当前不可直接加入。"), UserMessageKind.Information);
            return false;
        }
        if (!context.RuntimeSupportsLanMode)
        {
            await context.Dialogs.ShowMessageAsync(LauncherLocalization.T("加入局域网房间"),
                LauncherLocalization.T("当前 Tonga.dll 不支持 LAN 运行时模式。请使用随启动器分发的 Tonga.dll，或重启游戏后重试。"),
                UserMessageKind.Warning);
            return false;
        }

        context.LanJoinedRoom.BeginJoining(room);
        if (!await context.Runtime.EnsureRuntimeAsync())
        {
            context.LanJoinedRoom.Clear();
            return false;
        }
        try
        {
            LanRuntimeMode.ArmClient(context.Paths, room.Id, room.Host, room.GamePort);
        }
        catch (Exception ex)
        {
            context.LanJoinedRoom.Clear();
            context.Log.Error("Could not arm the LAN runtime session: " + ex.Message);
            await context.Dialogs.ShowMessageAsync(LauncherLocalization.T("加入局域网房间"),
                LauncherLocalization.T("无法准备 LAN 运行时模式，请重试。"), UserMessageKind.Error);
            return false;
        }
        try
        {
            await context.Runtime.SendRconAsync(
                RconCommands.Client(room.Host.ToString(), room.GamePort, spectator: false, password),
                context.Lifetime);
            context.LanJoinedRoom.MarkJoinRequested();
            context.Log.Info($"LAN join command sent for room {room.Id} ({room.Host}:{room.GamePort}).");
            context.Log.Info("LAN runtime mode armed for the client join.");
            JoinedRoomRequested?.Invoke(context, EventArgs.Empty);
            return true;
        }
        catch (Exception ex)
        {
            try { LanRuntimeMode.Clear(context.Paths); } catch { }
            context.LanJoinedRoom.Clear();
            context.Log.Error("Could not send the LAN join command: " + ex.Message);
            await context.Dialogs.ShowMessageAsync(LauncherLocalization.T("加入局域网房间"),
                LauncherLocalization.T("操作失败，请确认游戏仍在运行后重试。"), UserMessageKind.Error);
            return false;
        }
    }
}

public enum OnlineServerRefreshStatus
{
    Available,
    Unavailable,
    Failed
}

public sealed record OnlineServerRefreshResult(
    OnlineServerRefreshStatus Status, ServerInfo? Server, string? Error);

public enum LinkOutcome
{
    NotARequest,
    Failed,
    JoinRequested
}

/// <summary>Resolves a tonga:// argument. It never registers the scheme.</summary>
public static class LinkFlow
{
    public static async Task<LinkOutcome> HandleAsync(LauncherContext context, TongaLink link)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(link);
        context.Log.Info($"Handling tonga:// link for room #{link.RoomId}.");
        context.DirectoryStatus.Set("目录: 正在解析链接...");
        ServerInfo? server;
        try
        {
            server = await context.Api.GetServerAsync(link.RoomId, context.Lifetime);
        }
        catch (Exception ex)
        {
            context.DirectoryStatus.Set("目录: 链接解析失败");
            context.Log.Warn($"Could not resolve room link #{link.RoomId}: {ex.Message}");
            await context.Dialogs.ShowMessageAsync(LauncherLocalization.T("打开 TONGA 链接"),
                LauncherLocalization.T("无法解析房间链接，请稍后重试。"), UserMessageKind.Warning);
            return LinkOutcome.Failed;
        }
        if (server is null)
        {
            context.DirectoryStatus.Set("目录: 房间未找到");
            await context.Dialogs.ShowMessageAsync(LauncherLocalization.T("打开 TONGA 链接"),
                LauncherLocalization.F("未找到房间 #{0}。", link.RoomId), UserMessageKind.Warning);
            return LinkOutcome.Failed;
        }

        var password = string.Empty;
        if (server.Password)
        {
            var entered = await context.Dialogs.PromptAsync(
                LauncherLocalization.T("服务器密码"),
                LauncherLocalization.F("房间 #{0} 需要密码。请输入服务器密码：", server.Id),
                password: true);
            if (entered is null)
                return LinkOutcome.Failed;
            password = entered;
        }
        var message = link.Spectator
            ? LauncherLocalization.F("以旁观者加入房间？\n\n#{0} {1}", server.Id, server.Name)
            : LauncherLocalization.F("加入房间？\n\n#{0} {1}", server.Id, server.Name);
        if (!await context.Dialogs.ConfirmAsync(
                LauncherLocalization.T("打开 TONGA 链接"), message,
                LauncherLocalization.T("加入"), LauncherLocalization.T("取消")))
            return LinkOutcome.Failed;

        return await JoinFlows.JoinOnlineAsync(context, server, link.Spectator, password)
            ? LinkOutcome.JoinRequested
            : LinkOutcome.Failed;
    }
}
