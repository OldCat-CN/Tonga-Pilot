using System;
using TongaPilot.Core;

namespace TongaPilot;

internal enum JoinedRoomState
{
    Joining,
    JoinRequested,
    Leaving
}

internal sealed record JoinedRoomSnapshot(
    int RoomId,
    string Name,
    string Level,
    string Mode,
    string EndpointIp,
    int EndpointPort,
    bool Spectator,
    JoinedRoomState State);

/// <summary>
/// Neutral, memory-only state for a remote room joined by the local BFV
/// client. This is separate from HostRoomSession so a joined room can never
/// expose host-only gates such as the room console or server settings.
/// </summary>
internal sealed class JoinedRoomSession
{
    public event EventHandler? Changed;

    public JoinedRoomSnapshot? Current { get; private set; }

    public void BeginJoining(ServerInfo server, bool spectator)
    {
        ArgumentNullException.ThrowIfNull(server);
        Current = new JoinedRoomSnapshot(
            server.Id,
            server.Name,
            server.MapName,
            server.GameMode,
            server.EndpointIp,
            server.EndpointPort,
            spectator,
            JoinedRoomState.Joining);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void MarkJoinRequested()
    {
        if (Current is null || Current.State != JoinedRoomState.Joining)
            return;

        Current = Current with { State = JoinedRoomState.JoinRequested };
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void RefreshDirectoryInfo(ServerInfo server)
    {
        ArgumentNullException.ThrowIfNull(server);
        if (Current is null || Current.RoomId != server.Id)
            return;

        var updated = Current with
        {
            Name = server.Name,
            Level = server.MapName,
            Mode = server.GameMode,
            EndpointIp = server.EndpointIp,
            EndpointPort = server.EndpointPort
        };
        if (updated == Current)
            return;
        Current = updated;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void BeginLeaving()
    {
        if (Current is null || Current.State == JoinedRoomState.Leaving)
            return;

        Current = Current with { State = JoinedRoomState.Leaving };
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
