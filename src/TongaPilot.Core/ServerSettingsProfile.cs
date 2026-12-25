using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TongaPilot.Core;

/// <summary>
/// Launcher-owned persistence model for the original TONGA 41 server rules.
/// It is independent from the runtime ServerSettings.txt; that file can be
/// imported into or exported from this model explicitly.
/// </summary>
public sealed class ServerSettingsProfile
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public Dictionary<string, string> Values { get; set; } = new(StringComparer.Ordinal);
    public List<string> ExtraLines { get; set; } = new();

    public static ServerSettingsProfile CreateDefault()
    {
        var profile = new ServerSettingsProfile();
        foreach (var definition in ServerSettingsCatalog.Supported)
            profile.Values[definition.Key] = ServerSettingsCatalog.DefaultRaw(definition);
        return profile;
    }

    public static ServerSettingsProfile FromDocument(ServerSettingsDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var profile = CreateDefault();
        ApplyDocumentValues(profile, document.Values);
        profile.ExtraLines = new List<string>(document.ExtraLines);
        return profile;
    }

    public string GetRaw(ServerSettingDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        return Values.TryGetValue(definition.Key, out var raw) && !string.IsNullOrWhiteSpace(raw)
            ? raw
            : ServerSettingsCatalog.DefaultRaw(definition);
    }

    public bool GetBoolean(ServerSettingDefinition definition)
    {
        return ServerSettingsCatalog.TryParseBoolean(definition, GetRaw(definition), out var value)
            ? value
            : definition.DefaultBoolean;
    }

    public int GetPercent(ServerSettingDefinition definition)
    {
        return ServerSettingsCatalog.TryParsePercent(definition, GetRaw(definition), out var value)
            ? value
            : definition.DefaultPercent;
    }

    public void SetBoolean(ServerSettingDefinition definition, bool value)
    {
        ArgumentNullException.ThrowIfNull(definition);
        foreach (var target in ResolveRawKeyGroup(definition))
            Values[target.Key] = ServerSettingsCatalog.SerializeBoolean(target, value);
    }

    public void SetPercent(ServerSettingDefinition definition, int value)
    {
        ArgumentNullException.ThrowIfNull(definition);
        foreach (var target in ResolveRawKeyGroup(definition))
            Values[target.Key] = ServerSettingsCatalog.FormatPercentValue(target, value);
    }

    public void ApplyDocument(ServerSettingsDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        ApplyDocumentValues(this, document.Values);
        ExtraLines = new List<string>(document.ExtraLines);
    }

    private static void ApplyDocumentValues(ServerSettingsProfile profile, IReadOnlyDictionary<string, string> values)
    {
        foreach (var pair in values)
        {
            if (!ServerSettingsCatalog.ByRawKey.TryGetValue(pair.Key, out var definition))
                continue;
            foreach (var target in ResolveRawKeyGroup(definition))
                profile.Values[target.Key] = pair.Value;
        }
    }

    private static IReadOnlyList<ServerSettingDefinition> ResolveRawKeyGroup(ServerSettingDefinition definition)
    {
        if (definition.RawKey is { } rawKey &&
            ServerSettingsCatalog.RawKeyGroups.TryGetValue(rawKey, out var group))
        {
            return group;
        }

        return new[] { definition };
    }

    public ServerSettingsDocument ToDocument() => ServerSettingsDocument.FromProfile(this);

    public string FormatText() => ToDocument().Format();

    // TONGA's request parser requires string scalars, including nested rules.
    // In particular, its native JSON false token path throws parse_error.101.
    // Keep percentages integral and only send catalogued settings.
    internal JsonObject CreateHostGameSettings()
    {
        var result = new JsonObject();
        foreach (var definition in ServerSettingsCatalog.Supported)
        {
            foreach (var key in ServerSettingsCatalog.GameSettingKeysFor(definition))
            {
                if (result.ContainsKey(key)) continue; // Shared grenade setting.
                var raw = GetRaw(definition);
                if (definition.Kind == ServerSettingValueKind.Boolean &&
                    ServerSettingsCatalog.TryParseBoolean(definition, raw, out var enabled))
                    result.Add(key, enabled ? "1" : "0");
                else if (ServerSettingsCatalog.TryParsePercent(definition, raw, out var percent))
                    result.Add(key, percent.ToString(CultureInfo.InvariantCulture));
                else
                    throw new InvalidDataException($"Invalid server rule {definition.Key}.");
            }
        }
        return result;
    }

    /// <summary>
    /// TONGA transport text: the legacy SyncedBFSettings/Game lines used for the
    /// structured readback, followed by the official GameSettings lines handled
    /// by the runtime patch. FormatText remains the persisted/UI representation.
    /// </summary>
    public string FormatRuntimeText()
    {
        var builder = new StringBuilder(FormatText());
        var emitted = new HashSet<string>(StringComparer.Ordinal);
        foreach (var definition in ServerSettingsCatalog.Supported)
        {
            if (definition.RawKey is { } rawKey)
                emitted.Add(rawKey);
        }

        foreach (var definition in ServerSettingsCatalog.Supported)
        {
            var keys = ServerSettingsCatalog.GameSettingKeysFor(definition);
            if (keys.Count == 0)
                continue;

            var value = FormatGameSettingValue(definition);
            foreach (var key in keys)
            {
                if (!emitted.Add(key))
                    continue;
                builder.Append(key).Append(' ').Append(value).Append('\n');
            }
        }

        return builder.ToString();
    }

    private string FormatGameSettingValue(ServerSettingDefinition definition)
    {
        return definition.Kind switch
        {
            ServerSettingValueKind.Boolean => GetBoolean(definition) ? "1" : "0",
            ServerSettingValueKind.Percent or ServerSettingValueKind.PercentFactor =>
                ServerSettingsCatalog.FormatPercentValue(definition, GetPercent(definition)),
            _ => throw new ArgumentOutOfRangeException(nameof(definition))
        };
    }

    public void Normalize()
    {
        SchemaVersion = CurrentSchemaVersion;
        Values ??= new Dictionary<string, string>(StringComparer.Ordinal);
        ExtraLines ??= new List<string>();
        foreach (var definition in ServerSettingsCatalog.Supported)
        {
            if (!Values.TryGetValue(definition.Key, out var raw) || string.IsNullOrWhiteSpace(raw))
                Values[definition.Key] = ServerSettingsCatalog.DefaultRaw(definition);
        }

        // Keep shared raw keys (for example the gadget and weapon forms of
        // EnableHandGrenades) on one value. The document writer emits each raw
        // key once, so independent values would make one UI field stale.
        foreach (var group in ServerSettingsCatalog.RawKeyGroups.Values)
        {
            var primary = group[0];
            if (!Values.TryGetValue(primary.Key, out var raw) || string.IsNullOrWhiteSpace(raw))
                continue;
            foreach (var definition in group)
                Values[definition.Key] = raw;
        }

        // Drop keys that belonged to the removed Battlefield 1 catalog so an
        // old profile cannot keep transmitting BF1-only settings.
        foreach (var key in Values.Keys.Where(key => !ServerSettingsCatalog.ByKey.ContainsKey(key)).ToArray())
            Values.Remove(key);
    }

    public ServerSettingsProfile Clone()
    {
        var clone = new ServerSettingsProfile
        {
            SchemaVersion = SchemaVersion,
            Values = new Dictionary<string, string>(Values, StringComparer.Ordinal),
            ExtraLines = new List<string>(ExtraLines)
        };
        return clone;
    }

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
/// The single synchronization point for the three settings shared by the host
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
        host.DisablePreRound = rules.GetBoolean(
            ServerSettingsCatalog.ByKey[ServerSettingsCatalog.DisablePreRoundKey]);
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
        rules.SetBoolean(
            ServerSettingsCatalog.ByKey[ServerSettingsCatalog.DisablePreRoundKey],
            host.DisablePreRound);
    }

    /// <summary>
    /// Creates the rules profile used for a room/map start: a clone of the
    /// saved rules with the host editor's ticket count, round time and
    /// pre-round values applied.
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
