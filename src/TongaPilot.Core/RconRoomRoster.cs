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
/// not expose a synchronous full-roster query. This type only parses those
/// observed messages and never invents missing team or player data.
/// </summary>
public sealed class RconRoomRoster
{
    private readonly object _gate = new();
    private readonly Dictionary<string, RconRoomPlayer> _players =
        new(StringComparer.OrdinalIgnoreCase);
    private DateTimeOffset? _lastUpdateUtc;

    public DateTimeOffset? LastUpdateUtc
    {
        get
        {
            lock (_gate)
                return _lastUpdateUtc;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _players.Clear();
            _lastUpdateUtc = null;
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

            if (applicable)
                _lastUpdateUtc = DateTimeOffset.UtcNow;
        }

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

    private static string? ReadText(JsonNode? node)
    {
        if (node is not JsonValue value)
            return null;

        if (value.TryGetValue<string>(out var text))
            return text;

        return value.ToJsonString().Trim('"');
    }
}
