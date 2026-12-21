using System;
using TongaPilot.Core;

namespace TongaPilot;

/// <summary>
/// Immutable view of the hosted room owned by this launcher instance. It is
/// intentionally memory-only so the room password never reaches settings.json,
/// Tonga.cfg or the launcher log.
/// </summary>
internal sealed class HostRoomSnapshot
{
    public HostRoomSnapshot(int revision, HostSettings hostSettings)
    {
        Revision = revision;
        HostSettings = hostSettings;
    }

    public int Revision { get; }
    public HostSettings HostSettings { get; }
}

/// <summary>
/// Neutral, page-independent host-session state. The room console is only
/// enterable while Current is non-null; no joined/remote-room state lives here.
/// </summary>
internal sealed class HostRoomSession
{
    public HostRoomSnapshot? Current { get; private set; }

    public int Revision { get; private set; }

    public void SetHosting(HostSettings settings)
    {
        if (settings is null)
            throw new ArgumentNullException(nameof(settings));

        Current = new HostRoomSnapshot(++Revision, Clone(settings));
    }

    public void UpdateHosting(HostSettings settings)
    {
        if (Current is null)
            return;

        SetHosting(settings);
    }

    public void Clear()
    {
        if (Current is null)
            return;

        Current = null;
        Revision++;
    }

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
