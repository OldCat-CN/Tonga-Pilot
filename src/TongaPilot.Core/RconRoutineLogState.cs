using System.Text.Json.Nodes;

namespace TongaPilot.Core;

public readonly record struct RconRoutineLogDecision(bool ShouldLog, bool Changed, int Suppressed);

/// <summary>
/// Decides which routine TONGA push messages deserve a persisted log line.
/// The first message per command in a runtime session is recorded; after that
/// only meaningful session state or payload-shape changes are recorded. Player
/// statistics and team-switch updates are UI data and stay first-only so they
/// cannot flood the launcher log.
/// </summary>
public sealed class RconRoutineLogState
{
    private static readonly HashSet<string> RoutineCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "clientstate", "modlist", "playerstats", "switchteam"
    };

    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);

    public static bool IsRoutine(string? command) =>
        !string.IsNullOrEmpty(command) && RoutineCommands.Contains(command);

    public void Reset()
    {
        lock (_gate)
            _entries.Clear();
    }

    public RconRoutineLogDecision Observe(RconMessage message)
    {
        var command = message.Command;
        if (!IsRoutine(command))
            return new RconRoutineLogDecision(true, false, 0);

        var signature = CreateSignature(message, command!);
        lock (_gate)
        {
            if (!_entries.TryGetValue(command!, out var previous))
            {
                _entries[command!] = new Entry(signature, 0);
                return new RconRoutineLogDecision(true, false, 0);
            }

            if (!string.Equals(previous.Signature, signature, StringComparison.Ordinal))
            {
                _entries[command!] = new Entry(signature, 0);
                return new RconRoutineLogDecision(true, true, previous.Suppressed);
            }

            _entries[command!] = previous with { Suppressed = previous.Suppressed + 1 };
            return new RconRoutineLogDecision(false, false, 0);
        }
    }

    private static string CreateSignature(RconMessage message, string command)
    {
        var payload = message.Payload;
        var keys = string.Join(",", payload.Select(pair => pair.Key));
        var state = command.ToLowerInvariant() switch
        {
            "clientstate" => JoinFields(payload,
                "m_ClientState", "m_Level", "m_Mode", "m_Team1Faction", "m_Team2Faction"),
            "modlist" => Field(payload, "m_List"),
            _ => string.Empty
        };
        return command.ToLowerInvariant() + "|" + keys + "|" + state;
    }

    private static string JoinFields(JsonObject payload, params string[] names) =>
        string.Join("\u001f", names.Select(name => Field(payload, name)));

    private static string Field(JsonObject payload, string name) =>
        payload[name]?.ToJsonString() ?? "<missing>";

    private sealed record Entry(string Signature, int Suppressed);
}
