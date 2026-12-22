using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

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
        foreach (var pair in document.Values)
        {
            if (ServerSettingsCatalog.ByKey.ContainsKey(pair.Key))
                profile.Values[pair.Key] = pair.Value;
        }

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
        Values[definition.Key] = ServerSettingsCatalog.SerializeBoolean(definition, value);
    }

    public void SetPercent(ServerSettingDefinition definition, int value)
    {
        ArgumentNullException.ThrowIfNull(definition);
        Values[definition.Key] = ServerSettingsCatalog.FormatPercentValue(definition, value);
    }

    public void ApplyDocument(ServerSettingsDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        foreach (var pair in document.Values)
        {
            if (ServerSettingsCatalog.ByKey.ContainsKey(pair.Key))
                Values[pair.Key] = pair.Value;
        }

        ExtraLines = new List<string>(document.ExtraLines);
    }

    public ServerSettingsDocument ToDocument() => ServerSettingsDocument.FromProfile(this);

    public string FormatText() => ToDocument().Format();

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
}
