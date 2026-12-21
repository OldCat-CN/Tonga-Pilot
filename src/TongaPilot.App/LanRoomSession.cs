using System;

namespace TongaPilot;

internal sealed record LanRoomSnapshot(
    string ServerName,
    string Level,
    string Mode,
    int MaxPlayers,
    string ShareCode,
    string AdapterName,
    string HostAddress,
    int GamePort);

/// <summary>
/// Neutral state for the LAN room hosted by this launcher instance. The room
/// password and runtime session material never enter this snapshot. The shell
/// uses it for navigation and the dedicated LAN room control page reads it.
/// </summary>
internal sealed class LanRoomSession
{
    private Func<bool>? _closeRequest;

    public LanRoomSnapshot? Current { get; private set; }

    public int Revision { get; private set; }

    public void SetHosting(LanRoomSnapshot snapshot, Func<bool> closeRequest)
    {
        Current = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
        _closeRequest = closeRequest ?? throw new ArgumentNullException(nameof(closeRequest));
        Revision++;
    }

    public void Clear()
    {
        _closeRequest = null;
        if (Current is null)
            return;

        Current = null;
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
}
