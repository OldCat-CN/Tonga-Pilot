using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace TongaPilot.Core;

/// <summary>One player reported by the local TONGA runtime.</summary>
public sealed record RconRoomPlayer(
    string Name,
    int? TeamId,
    string? Rank,
    string? Kills,
    string? Deaths,
    string? Score,
    string? Latency);

/// <summary>
/// Thread-safe cache of the host roster built from unsolicited TONGA control
/// messages. The runtime currently reports playerstats (name and player
/// counters), switchteam (name and team id) and removeplayer (name); it does
/// not expose a synchronous full-roster query. Clientstate retains the current
/// level/mode and, when the runtime supplies it, the real numeric BFFactionId
/// for each team. It never invents player data or a team assignment.
/// </summary>
public sealed class RconRoomRoster
{
    private readonly object _gate = new();
    private readonly Dictionary<string, RconRoomPlayer> _players =
        new(StringComparer.OrdinalIgnoreCase);
    private DateTimeOffset? _lastUpdateUtc;
    private string? _currentLevel;
    private string? _currentMode;
    private int? _team1FactionId;
    private int? _team2FactionId;

    public event EventHandler? Changed;

    public DateTimeOffset? LastUpdateUtc
    {
        get
        {
            lock (_gate)
                return _lastUpdateUtc;
        }
    }

    /// <summary>Number of players currently observed in the host roster.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
                return _players.Count;
        }
    }

    /// <summary>The level carried by the latest clientstate push, when present.</summary>
    public string? CurrentLevel
    {
        get
        {
            lock (_gate)
                return _currentLevel;
        }
    }

    /// <summary>The mode carried by the latest clientstate push, when present.</summary>
    public string? CurrentMode
    {
        get
        {
            lock (_gate)
                return _currentMode;
        }
    }

    /// <summary>
    /// Numeric BFV BFFactionId for TeamId 1 from the latest clientstate push,
    /// or null when the runtime did not provide a match for the current level.
    /// </summary>
    public int? Team1FactionId
    {
        get
        {
            lock (_gate)
                return _team1FactionId;
        }
    }

    /// <summary>Numeric BFV BFFactionId for TeamId 2 from the latest clientstate push.</summary>
    public int? Team2FactionId
    {
        get
        {
            lock (_gate)
                return _team2FactionId;
        }
    }

    public void Clear()
    {
        var changed = false;
        lock (_gate)
        {
            changed = _players.Count > 0 || _lastUpdateUtc is not null ||
                _currentLevel is not null || _currentMode is not null ||
                _team1FactionId is not null || _team2FactionId is not null;
            _players.Clear();
            _lastUpdateUtc = null;
            _currentLevel = null;
            _currentMode = null;
            _team1FactionId = null;
            _team2FactionId = null;
        }
        if (changed)
            Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Drops only the cached team assignments so the panel stops presenting
    /// old teams while waiting for fresh runtime pushes. Player rows and their
    /// statistical fields remain available.
    /// </summary>
    public bool ClearTeamAssignments()
    {
        lock (_gate)
        {
            var changed = false;
            foreach (var name in _players.Keys.ToArray())
            {
                var player = _players[name];
                if (player.TeamId is null)
                    continue;
                _players[name] = player with { TeamId = null };
                changed = true;
            }

            return changed;
        }
    }

    /// <summary>
    /// Applies one runtime message and returns whether the player list or a
    /// visible player field changed. Non-roster messages are ignored.
    /// </summary>
    public bool Apply(RconMessage message)
    {
        if (message is null)
            return false;

        var command = message.Command;
        var payload = message.Payload;
        if (string.IsNullOrEmpty(command))
            return false;

        var changed = false;
        var applicable = false;
        lock (_gate)
        {
            if (string.Equals(command, "playerstats", StringComparison.OrdinalIgnoreCase))
            {
                var name = ReadText(payload["m_Name"]);
                if (!string.IsNullOrWhiteSpace(name))
                {
                    applicable = true;
                    var existing = Find(name);
                    var updated = new RconRoomPlayer(
                        existing?.Name ?? name.Trim(),
                        existing?.TeamId,
                        ReadOptional(payload, "m_Rank", existing?.Rank),
                        ReadOptional(payload, "m_Kills", existing?.Kills),
                        ReadOptional(payload, "m_Deaths", existing?.Deaths),
                        ReadOptional(payload, "m_Score", existing?.Score),
                        ReadOptional(payload, "m_Latency", existing?.Latency));
                    changed = existing is null || !Equals(existing, updated);
                    _players[updated.Name] = updated;
                }
            }
            else if (string.Equals(command, "switchteam", StringComparison.OrdinalIgnoreCase))
            {
                var name = ReadText(payload["m_Name"]);
                if (!string.IsNullOrWhiteSpace(name))
                {
                    applicable = true;
                    var existing = Find(name);
                    var teamId = ReadTeam(payload["m_TeamId"]) ?? existing?.TeamId;
                    var updated = (existing ?? new RconRoomPlayer(name.Trim(), null, null, null, null, null, null))
                        with { TeamId = teamId };
                    changed = existing is null || !Equals(existing, updated);
                    _players[updated.Name] = updated;
                }
            }
            else if (string.Equals(command, "removeplayer", StringComparison.OrdinalIgnoreCase))
            {
                var name = ReadText(payload["m_Name"]);
                if (!string.IsNullOrWhiteSpace(name))
                {
                    applicable = true;
                    changed = _players.Remove(name.Trim());
                }
            }
            else if (string.Equals(command, "clientstate", StringComparison.OrdinalIgnoreCase))
            {
                var level = ReadText(payload["m_Level"]);
                if (!string.IsNullOrWhiteSpace(level))
                {
                    var trimmed = level.Trim();
                    changed = !string.Equals(_currentLevel, trimmed, StringComparison.OrdinalIgnoreCase);
                    _currentLevel = trimmed;
                }
                var mode = ReadText(payload["m_Mode"]);
                if (!string.IsNullOrWhiteSpace(mode))
                {
                    var trimmed = mode.Trim();
                    changed |= !string.Equals(_currentMode, trimmed, StringComparison.OrdinalIgnoreCase);
                    _currentMode = trimmed;
                }
                var team1Faction = ReadFaction(payload["m_Team1Faction"]);
                var team2Faction = ReadFaction(payload["m_Team2Faction"]);
                changed |= _team1FactionId != team1Faction || _team2FactionId != team2Faction;
                _team1FactionId = team1Faction;
                _team2FactionId = team2Faction;
            }

            if (applicable)
                _lastUpdateUtc = DateTimeOffset.UtcNow;
        }

        if (changed)
            Changed?.Invoke(this, EventArgs.Empty);
        return changed;
    }

    public IReadOnlyList<RconRoomPlayer> Snapshot()
    {
        lock (_gate)
        {
            return _players.Values
                .OrderBy(player => player.TeamId ?? int.MaxValue)
                .ThenBy(player => player.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
    }

    private RconRoomPlayer? Find(string name) =>
        _players.TryGetValue(name.Trim(), out var player) ? player : null;

    private static string? ReadOptional(JsonObject payload, string key, string? previous)
    {
        if (!TryGetValue(payload, key, out var value))
            return previous;
        return ReadText(value) ?? previous;
    }

    private static bool TryGetValue(JsonObject payload, string key, out JsonNode? value)
    {
        if (payload.TryGetPropertyValue(key, out value))
            return true;
        value = null;
        return false;
    }

    private static int? ReadTeam(JsonNode? node)
    {
        var text = ReadText(node);
        return int.TryParse(text, out var team) ? team : null;
    }

    private static int? ReadFaction(JsonNode? node)
    {
        var text = ReadText(node);
        return int.TryParse(text, out var faction) && faction is > 0 and <= 255
            ? faction
            : null;
    }

    private static string? ReadText(JsonNode? node)
    {
        if (node is not JsonValue value)
            return null;

        if (value.TryGetValue<string>(out var text))
            return text;

        return value.ToJsonString().Trim('"');
    }
}
