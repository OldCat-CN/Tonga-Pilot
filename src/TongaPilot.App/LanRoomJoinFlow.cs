using System;
using System.Threading.Tasks;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

/// <summary>
/// Shared LAN join command flow. It arms the LAN runtime session, sends the
/// client command and records the requested join state; navigation stays with
/// the caller.
/// </summary>
internal static class LanRoomJoinFlow
{
    public static async Task<bool> JoinAsync(
        ILauncherHost host,
        Control owner,
        LanRoom room,
        string password)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(room);

        if (host.JoinedRoom.Current is not null || host.LanJoinedRoom.Current is not null)
        {
            UiMessageBox.Show(owner, Loc.T("请先退出当前房间。"), "Tonga-Pilot",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }

        if (!room.IsDirectJoinable)
        {
            UiMessageBox.Show(owner, Loc.T("该房间当前不可直接加入。"), Loc.T("局域网房间"),
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }

        if (!host.RuntimeSupportsLanMode)
        {
            UiMessageBox.Show(owner,
                Loc.T("当前 Tonga.dll 不支持 LAN 运行时模式。请使用随启动器分发的 Tonga.dll，或重启游戏后重试。"),
                Loc.T("加入局域网房间"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        host.LanJoinedRoom.BeginJoining(room);
        if (!await host.EnsureRuntimeAsync())
        {
            host.LanJoinedRoom.Clear();
            return false;
        }

        try
        {
            LanRuntimeMode.ArmClient(host.Paths, room.Id, room.Host, room.GamePort);
        }
        catch (Exception ex)
        {
            host.LanJoinedRoom.Clear();
            host.Log.Error("Could not arm the LAN runtime session: " + ex.Message);
            if (!owner.IsDisposed)
            {
                UiMessageBox.Show(owner, Loc.T("无法准备 LAN 运行时模式，请重试。"),
                    Loc.T("加入局域网房间"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            return false;
        }

        try
        {
            await host.SendRconAsync(
                RconCommands.Client(room.Host.ToString(), room.GamePort, spectator: false, password),
                host.Lifetime);
            host.LanJoinedRoom.MarkJoinRequested();
            host.Log.Info($"LAN join command sent for room {room.Id} ({room.Host}:{room.GamePort}).");
            host.Log.Info("LAN runtime mode armed for the client join.");
            return true;
        }
        catch (Exception ex)
        {
            try { LanRuntimeMode.Clear(host.Paths); } catch { }
            host.LanJoinedRoom.Clear();
            host.Log.Error("Could not send the LAN join command: " + ex.Message);
            if (!owner.IsDisposed)
            {
                UiMessageBox.Show(owner, Loc.T("操作失败，请确认游戏仍在运行后重试。"),
                    Loc.T("加入局域网房间"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            return false;
        }
    }
}
