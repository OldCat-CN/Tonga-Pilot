using System;
using System.Threading.Tasks;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

/// <summary>
/// Shared online join command flow. It intentionally leaves navigation to the
/// caller: the room detail page stays open, while the link flow keeps its
/// existing console hand-off.
/// </summary>
internal static class OnlineRoomJoinFlow
{
    public static async Task<bool> JoinAsync(
        ILauncherHost host,
        Control owner,
        ServerInfo server,
        bool spectator,
        string password)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(server);

        if (host.JoinedRoom.Current is not null || host.LanJoinedRoom.Current is not null)
        {
            UiMessageBox.Show(owner, Loc.T("请先退出当前房间。"), "Tonga-Pilot",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }

        var target = server;
        if (string.IsNullOrWhiteSpace(target.EndpointIp) || target.EndpointPort <= 0)
        {
            try
            {
                target = await host.Api.GetServerAsync(server.Id, host.Lifetime) ?? server;
            }
            catch (Exception ex)
            {
                host.Log.Warn($"Could not refresh room #{server.Id} details: {ex.Message}");
            }
        }

        if (string.IsNullOrWhiteSpace(target.EndpointIp) || target.EndpointPort <= 0)
        {
            UiMessageBox.Show(owner, Loc.F("房间 #{0} 当前不可用。", server.Id),
                "Tonga-Pilot", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        host.JoinedRoom.BeginJoining(target, spectator);
        try
        {
            if (!await host.EnsureRuntimeAsync())
            {
                host.JoinedRoom.Clear();
                return false;
            }

            var command = RconCommands.Client(target.EndpointIp, target.EndpointPort, spectator, password);
            await host.SendRconAsync(command, host.Lifetime);
            host.JoinedRoom.MarkJoinRequested();
            host.Log.Info(
                $"Join command sent for room #{target.Id} ({target.EndpointIp}:{target.EndpointPort}), " +
                $"spectator={spectator}.");
            return true;
        }
        catch (Exception ex)
        {
            host.JoinedRoom.Clear();
            host.Log.Error("Could not send the join command: " + ex.Message);
            UiMessageBox.Show(owner, Loc.T("操作失败，请确认游戏仍在运行后重试。"),
                "Tonga-Pilot", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }
}
