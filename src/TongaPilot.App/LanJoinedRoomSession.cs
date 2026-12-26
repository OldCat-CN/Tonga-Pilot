using System;
using TongaPilot.Core;

namespace TongaPilot;

internal enum LanJoinedRoomState
{
    Joining,
    JoinRequested,
    Leaving
}

internal sealed record LanJoinedRoomSnapshot(
    string RoomId,
    string Name,
    string Level,
    string Mode,
    string EndpointIp,
    int EndpointPort,
    LanJoinedRoomState State);

/// <summary>
/// Neutral, memory-only state for a LAN room joined by the local BFV client.
/// It is separate from LanRoomSession so a joined guest can never expose
/// host-only gates such as the LAN room control page or server settings.
/// </summary>
internal sealed class LanJoinedRoomSession
{
    public event EventHandler? Changed;

    public LanJoinedRoomSnapshot? Current { get; private set; }

    public void BeginJoining(LanRoom room)
    {
        ArgumentNullException.ThrowIfNull(room);
        var presence = room.Presence;
        Current = new LanJoinedRoomSnapshot(
            room.Id,
            room.Label,
            presence.Level,
            presence.Mode,
            room.Host.ToString(),
            room.GamePort,
            LanJoinedRoomState.Joining);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void MarkJoinRequested()
    {
        if (Current is null || Current.State != LanJoinedRoomState.Joining)
            return;

        Current = Current with { State = LanJoinedRoomState.JoinRequested };
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void RefreshRoomInfo(LanRoom room)
    {
        ArgumentNullException.ThrowIfNull(room);
        var current = Current;
        if (current is null ||
            !string.Equals(current.RoomId, room.Id, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(current.EndpointIp, room.Host.ToString(), StringComparison.Ordinal))
        {
            return;
        }

        var updated = current with
        {
            Name = room.Label,
            Level = room.Presence.Level,
            Mode = room.Presence.Mode,
            EndpointPort = room.GamePort
        };
        if (updated == current)
            return;

        Current = updated;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void BeginLeaving()
    {
        if (Current is null || Current.State == LanJoinedRoomState.Leaving)
            return;

        Current = Current with { State = LanJoinedRoomState.Leaving };
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Clear()
    {
        if (Current is null)
            return;

        Current = null;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
