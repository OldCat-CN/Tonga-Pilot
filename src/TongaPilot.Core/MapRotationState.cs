using System.Globalization;

namespace TongaPilot.Core;

/// <summary>One upcoming map rotation item and the number of rounds to play.</summary>
public sealed record MapRotationEntry(string Level, string Mode, int Rounds)
{
    public int NormalizedRounds => Math.Clamp(Rounds, 1, 50);

    public string ToCommandLine() =>
        $"{BattlefieldMapCatalog.ResolveSelection(Level)};{Mode};{NormalizedRounds.ToString(CultureInfo.InvariantCulture)}";
}

public sealed record MapRotationSnapshot(
    MapRotationEntry Current,
    int CurrentRound,
    int CurrentMatch,
    IReadOnlyList<MapRotationEntry> Queue);

/// <summary>
/// Memory-only rotation state shared by the rotation page and both host
/// consoles. The active map is kept separate from upcoming queue entries.
/// </summary>
public sealed class MapRotationState
{
    private readonly object _gate = new();
    private readonly List<MapRotationEntry> _queue = new();
    private MapRotationEntry? _current;
    private int _currentRound = 1;
    private int _currentMatch = 1;
    private const int MatchesPerRound = 2;

    public event EventHandler? Changed;

    public MapRotationSnapshot? Snapshot
    {
        get
        {
            lock (_gate)
            {
                return _current is null
                    ? null
                    : new MapRotationSnapshot(_current, _currentRound, _currentMatch, _queue.ToArray());
            }
        }
    }

    public void SyncCurrent(HostSettings host)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (string.IsNullOrWhiteSpace(host.Level) || string.IsNullOrWhiteSpace(host.Mode))
            return;

        var changed = false;
        lock (_gate)
        {
            if (_current is null || !SameMap(_current, host.Level, host.Mode))
            {
                _current = new MapRotationEntry(host.Level, host.Mode, 1);
                _currentRound = 1;
                _currentMatch = 1;
                changed = true;
            }
        }
        if (changed)
            Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Enqueue(MapRotationEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (string.IsNullOrWhiteSpace(entry.Level) || string.IsNullOrWhiteSpace(entry.Mode))
            throw new ArgumentException("A map and mode are required.", nameof(entry));
        if (!BattlefieldModeCatalog.IsCompatible(entry.Level, entry.Mode))
            throw new ArgumentException("The map and mode are incompatible.", nameof(entry));

        lock (_gate)
            _queue.Add(entry with { Rounds = entry.NormalizedRounds });
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public bool RemoveAt(int index)
    {
        lock (_gate)
        {
            if (index < 0 || index >= _queue.Count)
                return false;
            _queue.RemoveAt(index);
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public void ClearQueue()
    {
        var changed = false;
        lock (_gate)
        {
            if (_queue.Count > 0)
            {
                _queue.Clear();
                changed = true;
            }
        }
        if (changed)
            Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Reset()
    {
        var changed = false;
        lock (_gate)
        {
            if (_queue.Count > 0 || _current is not null || _currentRound != 1 || _currentMatch != 1)
            {
                _queue.Clear();
                _current = null;
                _currentRound = 1;
                _currentMatch = 1;
                changed = true;
            }
        }
        if (changed)
            Changed?.Invoke(this, EventArgs.Empty);
    }

    public IReadOnlyList<MapRotationEntry> Queue
    {
        get
        {
            lock (_gate)
                return _queue.ToArray();
        }
    }

    /// <summary>Builds the first queued map as a host without changing rotation state.</summary>
    public bool TryPeekInitialHost(HostSettings baseHost, out HostSettings host)
    {
        ArgumentNullException.ThrowIfNull(baseHost);
        lock (_gate)
        {
            if (_queue.Count == 0)
            {
                host = baseHost;
                return false;
            }

            host = BuildHost(baseHost, _queue[0]);
            return true;
        }
    }

    /// <summary>Promotes the first queued map to the active map after a room starts.</summary>
    public bool CommitInitialHost()
    {
        lock (_gate)
        {
            if (_queue.Count == 0)
                return false;
            _current = _queue[0];
            _queue.RemoveAt(0);
            _currentRound = 1;
            _currentMatch = 1;
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Advances the active rotation item and returns the host settings for the
    /// next round. An exhausted queue repeats the active map and round cycle.
    /// </summary>
    public HostSettings NextHost(HostSettings baseHost)
    {
        ArgumentNullException.ThrowIfNull(baseHost);
        lock (_gate)
        {
            if (_current is null || !SameMap(_current, baseHost.Level, baseHost.Mode))
            {
                _current = new MapRotationEntry(baseHost.Level, baseHost.Mode, 1);
                _currentRound = 1;
            }
            else if (_currentMatch < MatchesPerRound)
            {
                _currentMatch++;
            }
            else if (_currentRound < _current.NormalizedRounds)
            {
                _currentRound++;
                _currentMatch = 1;
            }
            else if (_queue.Count > 0)
            {
                _current = _queue[0];
                _queue.RemoveAt(0);
                _currentRound = 1;
                _currentMatch = 1;
            }
            else
            {
                _currentRound = 1;
                _currentMatch = 1;
            }

            var next = BuildHost(baseHost, _current);
            Changed?.Invoke(this, EventArgs.Empty);
            return next;
        }
    }

    private static HostSettings BuildHost(HostSettings baseHost, MapRotationEntry entry) => new()
    {
        ServerName = baseHost.ServerName,
        ServerPassword = baseHost.ServerPassword,
        Level = entry.Level,
        Mode = entry.Mode,
        MaxPlayers = HostSettings.DefaultMaxPlayersForMode(entry.Mode),
        TicketCountScale = baseHost.TicketCountScale,
        RoundTimeLimit = baseHost.RoundTimeLimit,
        TickRate = baseHost.TickRate,
        DisablePreRound = baseHost.DisablePreRound,
        IsSpectator = baseHost.IsSpectator,
        UseProxy = baseHost.UseProxy
    };

    private static bool SameMap(MapRotationEntry entry, string? level, string? mode) =>
        string.Equals(entry.Level, level, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(entry.Mode, mode, StringComparison.OrdinalIgnoreCase);

    private static bool IsFirestorm(string? mode) =>
        string.Equals(mode, "DakarSquad0", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(mode, "DakarDuo0", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(mode, "DakarSolo0", StringComparison.OrdinalIgnoreCase);
}
