using System.Globalization;

namespace TongaPilot.Core;

/// <summary>One rotation item: its map, game mode and configured round count.</summary>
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
/// A non-mutating preview of the next round. The caller sends Host and commits
/// the plan only after the runtime accepted it.
/// </summary>
public sealed record MapRotationPlan(
    long Revision,
    MapRotationSnapshot Next,
    HostSettings Host);

/// <summary>
/// Memory-only rotation state shared by the rotation page and both host
/// consoles. The primary slot is always present and editable; the queue only
/// holds optional follow-up maps. A queued map becomes primary only after a
/// successful advance that completes the primary's configured cycle.
/// </summary>
public sealed class MapRotationState
{
    private readonly object _gate = new();
    private readonly List<MapRotationEntry> _queue = new();
    private MapRotationEntry _current;
    private int _currentRound = 1;
    private int _currentMatch = 1;
    private long _revision;
    private const int MatchesPerRound = 2;

    public MapRotationState(MapRotationEntry primary)
    {
        _current = NormalizeEntry(primary);
    }

    public event EventHandler? Changed;

    public MapRotationSnapshot Snapshot
    {
        get
        {
            lock (_gate)
                return BuildSnapshot();
        }
    }

    public IReadOnlyList<MapRotationEntry> Queue
    {
        get
        {
            lock (_gate)
                return _queue.ToArray();
        }
    }

    /// <summary>Builds the initial host from the primary slot without touching the queue.</summary>
    public HostSettings BuildInitialHost(HostSettings baseHost)
    {
        ArgumentNullException.ThrowIfNull(baseHost);
        lock (_gate)
            return BuildHost(baseHost, _current);
    }

    public void Enqueue(MapRotationEntry entry)
    {
        var normalized = NormalizeEntry(entry);
        lock (_gate)
        {
            _queue.Add(normalized);
            _revision++;
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public bool RemoveAt(int index)
    {
        lock (_gate)
        {
            if (index < 0 || index >= _queue.Count)
                return false;
            _queue.RemoveAt(index);
            _revision++;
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
                _revision++;
                changed = true;
            }
        }
        if (changed)
            Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Replaces the mandatory primary slot and clears the follow-up queue.</summary>
    public void Reset(MapRotationEntry primary)
    {
        var normalized = NormalizeEntry(primary);
        lock (_gate)
        {
            _queue.Clear();
            _current = normalized;
            _currentRound = 1;
            _currentMatch = 1;
            _revision++;
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Edits the primary slot. A map or mode change starts a new cycle; a
    /// round-count-only change keeps the current progress and clamps it to the
    /// new total. The follow-up queue is never changed.
    /// </summary>
    public bool UpdateCurrent(MapRotationEntry entry)
    {
        var normalized = NormalizeEntry(entry);
        var changed = false;
        lock (_gate)
        {
            var mapChanged = !SameMap(_current, normalized.Level, normalized.Mode);
            var nextRound = mapChanged
                ? 1
                : Math.Clamp(_currentRound, 1, normalized.NormalizedRounds);
            if (mapChanged ||
                _current.NormalizedRounds != normalized.NormalizedRounds ||
                _currentRound != nextRound ||
                !string.Equals(_current.Level, normalized.Level, StringComparison.Ordinal) ||
                !string.Equals(_current.Mode, normalized.Mode, StringComparison.Ordinal))
            {
                _current = normalized;
                _currentRound = nextRound;
                if (mapChanged)
                    _currentMatch = 1;
                _revision++;
                changed = true;
            }
        }
        if (changed)
            Changed?.Invoke(this, EventArgs.Empty);
        return changed;
    }

    /// <summary>
    /// Computes the next host without changing this state. If the primary slot
    /// was edited to a different map or mode, that edit is applied on this next
    /// round instead of being advanced again.
    /// </summary>
    public MapRotationPlan PrepareNextHost(HostSettings baseHost)
    {
        ArgumentNullException.ThrowIfNull(baseHost);
        lock (_gate)
        {
            var current = _current;
            var round = _currentRound;
            var match = _currentMatch;
            var queue = new List<MapRotationEntry>(_queue);

            if (SameMap(current, baseHost.Level, baseHost.Mode))
            {
                if (match < MatchesPerRound)
                {
                    match++;
                }
                else if (round < current.NormalizedRounds)
                {
                    round++;
                    match = 1;
                }
                else if (queue.Count > 0)
                {
                    current = queue[0];
                    queue.RemoveAt(0);
                    round = 1;
                    match = 1;
                }
                else
                {
                    round = 1;
                    match = 1;
                }
            }

            var next = new MapRotationSnapshot(current, round, match, queue.ToArray());
            return new MapRotationPlan(_revision, next, BuildHost(baseHost, current));
        }
    }

    /// <summary>Commits a prepared plan only when no rotation edit happened in between.</summary>
    public bool CommitNextHost(MapRotationPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        lock (_gate)
        {
            if (plan.Revision != _revision)
                return false;
            _current = plan.Next.Current;
            _currentRound = plan.Next.CurrentRound;
            _currentMatch = plan.Next.CurrentMatch;
            _queue.Clear();
            _queue.AddRange(plan.Next.Queue);
            _revision++;
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private MapRotationSnapshot BuildSnapshot() =>
        new(_current, _currentRound, _currentMatch, _queue.ToArray());

    private static MapRotationEntry NormalizeEntry(MapRotationEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (string.IsNullOrWhiteSpace(entry.Level) || string.IsNullOrWhiteSpace(entry.Mode))
            throw new ArgumentException("A map and mode are required.", nameof(entry));
        var level = BattlefieldMapCatalog.ResolveSelection(entry.Level);
        if (level is null || !BattlefieldModeCatalog.IsCompatible(level, entry.Mode))
            throw new ArgumentException("The map and mode are incompatible.", nameof(entry));
        return entry with { Level = level, Mode = entry.Mode.Trim(), Rounds = entry.NormalizedRounds };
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
}
