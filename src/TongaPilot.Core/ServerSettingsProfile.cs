using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace TongaPilot.Core;

/// <summary>Launcher-owned values for exactly 49 independent native fields.</summary>
public sealed class ServerSettingsProfile
{
    public const int CurrentSchemaVersion = 2;
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public Dictionary<string, string> Values { get; set; } = new(StringComparer.Ordinal);
    public List<string> ExtraLines { get; set; } = new();

    [JsonIgnore]
    public bool? LegacyDisablePreRound { get; private set; }

    public static ServerSettingsProfile CreateDefault()
    {
        var profile = new ServerSettingsProfile();
        profile.Normalize();
        return profile;
    }

    public static ServerSettingsProfile FromDocument(ServerSettingsDocument document)
    {
        var profile = new ServerSettingsProfile();
        profile.ApplyDocument(document);
        profile.Normalize();
        return profile;
    }

    public string GetRaw(ServerSettingDefinition definition) =>
        Values.TryGetValue(definition.Key, out var raw) && !string.IsNullOrWhiteSpace(raw)
            ? raw : ServerSettingsCatalog.DefaultRaw(definition);

    public bool GetBoolean(ServerSettingDefinition definition) =>
        ServerSettingsCatalog.TryParseBoolean(definition, GetRaw(definition), out var value) ? value : definition.DefaultBoolean;

    public int GetPercent(ServerSettingDefinition definition) =>
        ServerSettingsCatalog.TryParsePercent(definition, GetRaw(definition), out var value) ? value : definition.DefaultPercent;

    public void SetBoolean(ServerSettingDefinition definition, bool value) =>
        Values[definition.Key] = ServerSettingsCatalog.SerializeBoolean(definition, value);

    public void SetPercent(ServerSettingDefinition definition, int value) =>
        Values[definition.Key] = ServerSettingsCatalog.FormatPercentValue(definition, value);

    public void ApplyDocument(ServerSettingsDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var imported = new Dictionary<string, string>(StringComparer.Ordinal);
        ServerSettingsMigration.Import(imported, document.Values, textCommands: true);
        foreach (var pair in imported) Values[pair.Key] = pair.Value;
        LegacyDisablePreRound ??= ServerSettingsMigration.ReadPreRound(document.Values);
        ExtraLines = new List<string>(document.ExtraLines);
    }

    public ServerSettingsDocument ToDocument() => ServerSettingsDocument.FromProfile(this);
    public string FormatText() => ToDocument().Format();

    // TONGA's native request parser throws on the JSON false token. Keep all
    // request scalars as strings, including the nested 49-field snapshot.
    internal JsonObject CreateHostGameSettings()
    {
        var result = new JsonObject();
        foreach (var definition in ServerSettingsCatalog.All)
        {
            var raw = GetRaw(definition);
            if (definition.Kind == ServerSettingValueKind.Boolean &&
                ServerSettingsCatalog.TryParseBoolean(definition, raw, out var enabled))
                result.Add(definition.Key, enabled ? "1" : "0");
            else if (ServerSettingsCatalog.TryParsePercent(definition, raw, out var percent))
                result.Add(definition.Key, percent.ToString(CultureInfo.InvariantCulture));
            else
                throw new InvalidDataException($"Invalid server rule {definition.Key}.");
        }
        return result;
    }

    /// <summary>
    /// Only the native 49 fields are executed. Preserved comments and custom
    /// lines remain available for export and never override this snapshot.
    /// </summary>
    public string FormatRuntimeText()
    {
        _ = CreateHostGameSettings();
        var builder = new StringBuilder();
        foreach (var definition in ServerSettingsCatalog.All)
        {
            var raw = definition.Kind == ServerSettingValueKind.Boolean
                ? ServerSettingsCatalog.SerializeBoolean(definition, GetBoolean(definition))
                : ServerSettingsCatalog.FormatPercentValue(definition, GetPercent(definition));
            builder.Append(definition.Key).Append(' ').Append(raw).Append('\n');
        }
        return builder.ToString();
    }

    public void Normalize()
    {
        Values ??= new(StringComparer.Ordinal);
        ExtraLines ??= new();
        LegacyDisablePreRound ??= ServerSettingsMigration.ReadPreRound(Values);
        var canonical = new Dictionary<string, string>(StringComparer.Ordinal);
        ServerSettingsMigration.Import(canonical, Values, textCommands: false);
        var extras = ServerSettingsDocument.Parse(ExtraLines.Count == 0 ? string.Empty : string.Join("\n", ExtraLines) + "\n");
        var extraValues = new Dictionary<string, string>(StringComparer.Ordinal);
        ServerSettingsMigration.Import(extraValues, extras.Values, textCommands: true);
        foreach (var pair in extraValues)
            if (!canonical.ContainsKey(pair.Key)) canonical[pair.Key] = pair.Value;
        ExtraLines = extras.ExtraLines;
        foreach (var definition in ServerSettingsCatalog.All)
        {
            if (!canonical.TryGetValue(definition.Key, out var raw) || string.IsNullOrWhiteSpace(raw))
                canonical[definition.Key] = ServerSettingsCatalog.DefaultRaw(definition);
            else if (definition.Kind == ServerSettingValueKind.Boolean &&
                     ServerSettingsCatalog.TryParseBoolean(definition, raw, out var enabled))
                canonical[definition.Key] = ServerSettingsCatalog.SerializeBoolean(definition, enabled);
            else if (ServerSettingsCatalog.TryParsePercent(definition, raw, out var percent))
                canonical[definition.Key] = ServerSettingsCatalog.FormatPercentValue(definition, percent);
        }
        Values = canonical;
        SchemaVersion = CurrentSchemaVersion;
    }

    public ServerSettingsProfile Clone() => new()
    {
        SchemaVersion = SchemaVersion,
        Values = new(Values, StringComparer.Ordinal),
        ExtraLines = new(ExtraLines),
        LegacyDisablePreRound = LegacyDisablePreRound
    };

    public int UnknownLineCount => ExtraLines.Count;
}

public static class ServerSettingsProfileStore
{
    public static ServerSettingsProfile? Load(string path)
    {
        if (!File.Exists(path))
            return null;

        var text = File.ReadAllText(path, Encoding.UTF8);
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var profile = JsonSerializer.Deserialize<ServerSettingsProfile>(text, JsonHelpers.PrettyOptions)
            ?? throw new InvalidDataException($"Server settings profile is empty: {path}");
        profile.Normalize();
        return profile;
    }

    public static void Save(string path, ServerSettingsProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var temp = path + ".tmp";
        File.WriteAllText(temp,
            JsonSerializer.Serialize(profile, JsonHelpers.PrettyOptions) + Environment.NewLine,
            new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
    }
}

/// <summary>
/// The single synchronization point for the two settings shared by the host
/// form and the server-rules profile.
/// </summary>
public static class HostSettingsRuleSync
{
    public static void ApplyRulesToHost(ServerSettingsProfile rules, HostSettings host)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(host);

        host.TicketCountScale = rules.GetPercent(
            ServerSettingsCatalog.ByKey[ServerSettingsCatalog.TicketCountScaleKey]);
        host.RoundTimeLimit = rules.GetPercent(
            ServerSettingsCatalog.ByKey[ServerSettingsCatalog.RoundTimeLimitKey]);
    }

    public static void ApplyHostToRules(HostSettings host, ServerSettingsProfile rules)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(rules);

        rules.SetPercent(
            ServerSettingsCatalog.ByKey[ServerSettingsCatalog.TicketCountScaleKey],
            host.TicketCountScale);
        rules.SetPercent(
            ServerSettingsCatalog.ByKey[ServerSettingsCatalog.RoundTimeLimitKey],
            host.RoundTimeLimit);
    }

    /// <summary>
    /// Creates the rules profile used for a room/map start: a clone of the
    /// saved rules with the host editor's ticket count and round-time values applied.
    /// </summary>
    public static ServerSettingsProfile PrepareForHost(HostSettings host, ServerSettingsProfile rules)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(rules);
        var prepared = rules.Clone();
        ApplyHostToRules(host, prepared);
        return prepared;
    }
}
