using System;
using System.Threading;
using TongaPilot.Core;

namespace TongaPilot;

internal sealed record LanRoomSnapshot(
    HostSettings Settings,
    string RoomId,
    string ShareCode,
    string AdapterName,
    string HostAddress,
    int GamePort);

/// <summary>
/// Neutral state for the LAN room hosted by this launcher instance. The room
/// password and runtime session material stay memory-only and are never
/// persisted by this type. The shell uses the snapshot for navigation and the
/// LAN room control page reads/updates its in-memory settings.
/// </summary>
internal sealed class LanRoomSession
{
    private Func<bool>? _closeRequest;
    private LanRoomSnapshot? _current;

    public LanRoomSnapshot? Current => Volatile.Read(ref _current);

    public int Revision { get; private set; }

    public void SetHosting(LanRoomSnapshot snapshot, Func<bool> closeRequest)
    {
        if (snapshot is null)
            throw new ArgumentNullException(nameof(snapshot));
        Volatile.Write(ref _current, Clone(snapshot));
        _closeRequest = closeRequest ?? throw new ArgumentNullException(nameof(closeRequest));
        Revision++;
    }

    public void UpdateHosting(HostSettings settings)
    {
        if (settings is null)
            throw new ArgumentNullException(nameof(settings));
        var current = Volatile.Read(ref _current);
        if (current is null)
            return;

        Volatile.Write(ref _current, current with { Settings = Clone(settings) });
        Revision++;
    }

    public void Clear()
    {
        _closeRequest = null;
        if (Volatile.Read(ref _current) is null)
            return;

        Volatile.Write(ref _current, null);
        Revision++;
    }

    /// <summary>
    /// Stops the launch-time LAN host session. The callback owns stopping the
    /// directory broadcast and clearing lan-mode.bin; it must not close BFV.
    /// </summary>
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

    private static LanRoomSnapshot Clone(LanRoomSnapshot snapshot) =>
        snapshot with { Settings = Clone(snapshot.Settings) };

    private static HostSettings Clone(HostSettings source) => new()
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
