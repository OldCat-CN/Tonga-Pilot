using TongaPilot.Core;

namespace TongaPilot.Application.Launcher;

public sealed class HostRoomSnapshot
{
    public HostRoomSnapshot(int revision, HostSettings hostSettings)
    {
        Revision = revision;
        HostSettings = hostSettings;
    }

    public int Revision { get; }
    public HostSettings HostSettings { get; }
}

/// <summary>Memory-only online host session. Never persisted, never shared with guests.</summary>
public sealed class HostRoomSession
{
    public event EventHandler? Changed;
    public HostRoomSnapshot? Current { get; private set; }
    public int Revision { get; private set; }

    public void SetHosting(HostSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Current = new HostRoomSnapshot(++Revision, HostSettingsCopy.Clone(settings));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void UpdateHosting(HostSettings settings)
    {
        if (Current is not null)
            SetHosting(settings);
    }

    public void Clear()
    {
        if (Current is null)
            return;
        Current = null;
        Revision++;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

public enum JoinedRoomState
{
    Joining,
    JoinRequested,
    Leaving
}

public sealed record JoinedRoomSnapshot(
    int RoomId,
    string Name,
    string Level,
    string Mode,
    string EndpointIp,
    int EndpointPort,
    bool Spectator,
    JoinedRoomState State);

/// <summary>
/// Memory-only state for an online room joined as a normal client. It is
/// separate from host sessions and never grants host-only capabilities.
/// </summary>
public sealed class JoinedRoomSession
{
    public event EventHandler? Changed;
    public JoinedRoomSnapshot? Current { get; private set; }

    public void BeginJoining(ServerInfo server, bool spectator)
    {
        ArgumentNullException.ThrowIfNull(server);
        Current = new JoinedRoomSnapshot(server.Id, server.Name, server.MapName, server.GameMode,
            server.EndpointIp, server.EndpointPort, spectator, JoinedRoomState.Joining);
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

public enum LanJoinedRoomState
{
    Joining,
    JoinRequested,
    Leaving
}

public sealed record LanJoinedRoomSnapshot(
    string RoomId,
    string Name,
    string Level,
    string Mode,
    string EndpointIp,
    int EndpointPort,
    LanJoinedRoomState State);

public sealed class LanJoinedRoomSession
{
    public event EventHandler? Changed;
    public LanJoinedRoomSnapshot? Current { get; private set; }

    public void BeginJoining(LanRoom room)
    {
        ArgumentNullException.ThrowIfNull(room);
        var presence = room.Presence;
        Current = new LanJoinedRoomSnapshot(room.Id, room.Label, presence.Level, presence.Mode,
            room.Host.ToString(), room.GamePort, LanJoinedRoomState.Joining);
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
            return;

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

public sealed record LanRoomSnapshot(
    HostSettings Settings,
    string RoomId,
    string ShareCode,
    string AdapterName,
    string HostAddress,
    int GamePort)
{
    /// <summary>The exact saved rule snapshot most recently sent for this LAN room.</summary>
    public ServerSettingsProfile Rules { get; init; } = ServerSettingsProfile.CreateDefault();
}

/// <summary>Memory-only LAN host session with a close callback owned by the broadcaster.</summary>
public sealed class LanRoomSession
{
    public event EventHandler? Changed;
    private Func<bool>? _closeRequest;
    private LanRoomSnapshot? _current;

    public LanRoomSnapshot? Current => Volatile.Read(ref _current);
    public int Revision { get; private set; }

    public void SetHosting(LanRoomSnapshot snapshot, Func<bool> closeRequest)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        Volatile.Write(ref _current, snapshot with
        {
            Settings = HostSettingsCopy.Clone(snapshot.Settings),
            Rules = snapshot.Rules.Clone()
        });
        _closeRequest = closeRequest ?? throw new ArgumentNullException(nameof(closeRequest));
        Revision++;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void UpdateHosting(HostSettings settings, ServerSettingsProfile? rules = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var current = Volatile.Read(ref _current);
        if (current is null)
            return;
        var updated = current with { Settings = HostSettingsCopy.Clone(settings) };
        if (rules is not null)
            updated = updated with { Rules = rules.Clone() };
        Volatile.Write(ref _current, updated);
        Revision++;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Clear()
    {
        _closeRequest = null;
        if (Volatile.Read(ref _current) is null)
            return;
        Volatile.Write(ref _current, null);
        Revision++;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public bool RequestClose()
    {
        var close = _closeRequest;
        if (Current is null || close is null)
            return false;
        var stopped = false;
        try
        {
            stopped = close();
        }
        finally
        {
            Clear();
        }
        return stopped;
    }
}

public static class HostSettingsCopy
{
    public static HostSettings Clone(HostSettings source) => new()
    {
        ServerName = source.ServerName,
        ServerPassword = source.ServerPassword,
        Level = source.Level,
        Mode = source.Mode,
        MaxPlayers = source.MaxPlayers,
        TicketCountScale = source.TicketCountScale,
        RoundTimeLimit = source.RoundTimeLimit,
        TickRate = source.TickRate,
        DisablePreRound = source.DisablePreRound,
        IsSpectator = source.IsSpectator,
        UseProxy = source.UseProxy
    };
}

public sealed class OnlineRoomDetailContext
{
    public ServerInfo? Current { get; private set; }
    public void Select(ServerInfo server) => Current = server ?? throw new ArgumentNullException(nameof(server));
    public void Clear() => Current = null;
}

public sealed record LanRoomDetailSnapshot(LanNetworkAdapter Adapter, LanDiscoveredRoom Discovered);

public sealed class LanRoomDetailContext
{
    public LanRoomDetailSnapshot? Current { get; private set; }

    public void Select(LanNetworkAdapter adapter, LanDiscoveredRoom discovered)
    {
        ArgumentNullException.ThrowIfNull(adapter);
        ArgumentNullException.ThrowIfNull(discovered);
        Current = new LanRoomDetailSnapshot(adapter, discovered);
    }

    public void Refresh(LanDiscoveredRoom discovered)
    {
        ArgumentNullException.ThrowIfNull(discovered);
        var current = Current;
        if (current is null ||
            !string.Equals(current.Discovered.Room.Id, discovered.Room.Id, StringComparison.OrdinalIgnoreCase) ||
            !current.Discovered.Room.Host.Equals(discovered.Room.Host))
            return;
        Current = current with { Discovered = discovered };
    }

    public void Clear() => Current = null;
}
