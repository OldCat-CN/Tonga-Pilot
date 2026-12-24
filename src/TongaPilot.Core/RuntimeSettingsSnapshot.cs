using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;

namespace TongaPilot.Core;

/// <summary>
/// Immutable view of a TONGA structured <c>settings</c> or
/// <c>mainsettings</c> message. Values are converted back to the
/// ServerSettings.txt raw representation while unknown fields stay explicit.
/// </summary>
public sealed class RuntimeSettingsSnapshot
{
    private readonly Dictionary<string, string> _values;

    private RuntimeSettingsSnapshot(
        DateTimeOffset capturedAt,
        string sourceCommand,
        Dictionary<string, string> values,
        List<string> unknownFields)
    {
        CapturedAt = capturedAt;
        SourceCommand = sourceCommand;
        _values = values;
        RawValues = new ReadOnlyDictionary<string, string>(values);
        UnknownFields = unknownFields.AsReadOnly();
    }

    public DateTimeOffset CapturedAt { get; }
    public string SourceCommand { get; }
    public IReadOnlyDictionary<string, string> RawValues { get; }
    public IReadOnlyList<string> UnknownFields { get; }
    public bool HasValues => _values.Count > 0;

    public static bool TryCreate(RconMessage? message, out RuntimeSettingsSnapshot snapshot)
        => TryCreate(message, out snapshot, confirmation: false);

    internal static bool TryCreateForConfirmation(RconMessage message, out RuntimeSettingsSnapshot snapshot)
        => TryCreate(message, out snapshot, confirmation: true);

    private static bool TryCreate(RconMessage? message, out RuntimeSettingsSnapshot snapshot, bool confirmation)
    {
        snapshot = null!;
        if (message is null)
            return false;

        var settings = FindSettingsObject(message.Payload);
        if (settings is null)
            return false;

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var legacyValues = new Dictionary<string, string>(StringComparer.Ordinal);
        var unknown = new List<string>();
        var roundPercent = !confirmation;

        foreach (var groupPair in settings)
        {
            if (groupPair.Value is not JsonObject group)
            {
                if (!IsKnownGroup(groupPair.Key))
                    unknown.Add(groupPair.Key);
                continue;
            }

            if (groupPair.Key == "official")
            {
                foreach (var categoryPair in group)
                {
                    if (categoryPair.Value is not JsonObject category)
                    {
                        unknown.Add("official/" + categoryPair.Key);
                        continue;
                    }

                    foreach (var fieldPair in category)
                    {
                        var runtimeKey = "official/" + categoryPair.Key + "/" + fieldPair.Key;
                        if (!ServerSettingsCatalog.ByRuntimeKey.TryGetValue(runtimeKey, out var definition))
                        {
                            unknown.Add(runtimeKey + " = " + RenderValue(fieldPair.Value));
                            continue;
                        }

                        if (TryConvertRuntimeValue(definition, fieldPair.Value, out var raw, roundPercent))
                            values[definition.Key] = raw;
                    }
                }

                continue;
            }

            foreach (var fieldPair in group)
            {
                var runtimeKey = groupPair.Key + "/" + fieldPair.Key;
                if (ServerSettingsCatalog.ByRuntimeKey.TryGetValue(runtimeKey, out var definition))
                {
                    if (TryConvertRuntimeValue(definition, fieldPair.Value, out var raw, roundPercent))
                        values[definition.Key] = raw;
                }
                else if (ServerSettingsCatalog.ByLegacyRuntimeKey.TryGetValue(runtimeKey, out var legacyDefinition))
                {
                    // A patched runtime also keeps TONGA's legacy groups for
                    // compatibility. Prefer official category values, but use
                    // the legacy alias when an older runtime has no official
                    // group (or as a fallback for a missing official field).
                    if (TryConvertRuntimeValue(legacyDefinition, fieldPair.Value, out var raw, roundPercent))
                        legacyValues[legacyDefinition.Key] = raw;
                }
                else
                {
                    unknown.Add(runtimeKey + " = " + RenderValue(fieldPair.Value));
                }
            }
        }

        // Legacy fields are useful for display on older runtimes. They cannot
        // confirm a missing BFV node, especially when disabling equipment.
        foreach (var legacyPair in legacyValues)
        {
            if (!confirmation && !values.ContainsKey(legacyPair.Key))
                values[legacyPair.Key] = legacyPair.Value;
        }

        if (values.Count == 0 && unknown.Count == 0)
            return false;

        snapshot = new RuntimeSettingsSnapshot(
            DateTimeOffset.Now,
            message.Command ?? "greeting",
            values,
            unknown);
        return values.Count > 0;
    }

    public bool Has(ServerSettingDefinition definition) => _values.ContainsKey(definition.Key);

    public bool TryGetRaw(ServerSettingDefinition definition, out string raw) =>
        _values.TryGetValue(definition.Key, out raw!);

    public bool TryGetBoolean(ServerSettingDefinition definition, out bool value)
    {
        value = false;
        return definition.Kind == ServerSettingValueKind.Boolean &&
               TryGetRaw(definition, out var raw) &&
               ServerSettingsCatalog.TryParseBoolean(definition, raw, out value);
    }

    public bool TryGetPercent(ServerSettingDefinition definition, out int value)
    {
        value = 0;
        return definition.Kind is ServerSettingValueKind.Percent or ServerSettingValueKind.PercentFactor &&
               TryGetRaw(definition, out var raw) &&
               ServerSettingsCatalog.TryParsePercent(definition, raw, out value);
    }

    private static JsonObject? FindSettingsObject(JsonObject payload)
    {
        if (payload["settings"] is JsonObject settings)
            return settings;

        if (IsKnownGroupContainer(payload))
            return payload;

        if (payload["mainsettings"] is JsonObject main)
        {
            if (main["settings"] is JsonObject nested)
                return nested;
            if (IsKnownGroupContainer(main))
                return main;
        }

        return null;
    }

    private static bool IsKnownGroupContainer(JsonObject candidate) =>
        candidate.Any(pair => IsKnownGroup(pair.Key) && pair.Value is JsonObject);

    private static bool IsKnownGroup(string name) =>
        name is "misc" or "scales" or "weapons" or "vehicles" or "kits" or "official";

    private static string RenderValue(JsonNode? value) =>
        value?.ToJsonString(JsonHelpers.CompactOptions) ?? "null";

    private static bool TryConvertRuntimeValue(
        ServerSettingDefinition definition,
        JsonNode? node,
        out string raw,
        bool roundPercent)
    {
        raw = string.Empty;

        if (definition.Kind == ServerSettingValueKind.Boolean)
        {
            if (!TryGetBoolean(node, out var value))
                return false;
            raw = ServerSettingsCatalog.SerializeBoolean(definition, value);
            return true;
        }

        if (!TryGetDouble(node, out var number) || double.IsNaN(number) || double.IsInfinity(number))
            return false;

        double percent;
        if (definition.Kind == ServerSettingValueKind.PercentFactor)
        {
            // Runtime scale fields are factors (1.0 = 100%). Accept values
            // that are already percentages as well so a future runtime change
            // does not silently clamp every setting.
            percent = Math.Abs(number) > 10d ? number : number * 100d;
        }
        else
        {
            percent = number;
        }

        if (percent < 0d || percent > definition.MaxPercent)
            return false;

        if (!roundPercent)
        {
            var rawNumber = definition.Kind == ServerSettingValueKind.PercentFactor ? percent / 100d : percent;
            raw = rawNumber.ToString("G17", CultureInfo.InvariantCulture);
            return true;
        }

        var rounded = (int)Math.Round(percent, MidpointRounding.AwayFromZero);
        raw = ServerSettingsCatalog.FormatPercentValue(definition, rounded);
        return true;
    }

    private static bool TryGetBoolean(JsonNode? node, out bool value)
    {
        value = false;
        if (node is not JsonValue jsonValue)
            return false;

        if (jsonValue.TryGetValue<bool>(out var boolean))
        {
            value = boolean;
            return true;
        }

        if (jsonValue.TryGetValue<int>(out var integer))
        {
            value = integer != 0;
            return true;
        }

        if (jsonValue.TryGetValue<long>(out var longInteger))
        {
            value = longInteger != 0;
            return true;
        }

        if (jsonValue.TryGetValue<string>(out var text))
        {
            if (bool.TryParse(text, out var parsed))
            {
                value = parsed;
                return true;
            }

            if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var numeric))
            {
                value = numeric != 0;
                return true;
            }
        }

        return false;
    }

    private static bool TryGetDouble(JsonNode? node, out double value)
    {
        value = 0d;
        if (node is not JsonValue jsonValue)
            return false;

        if (jsonValue.TryGetValue<double>(out var doubleValue))
        {
            value = doubleValue;
            return true;
        }

        if (jsonValue.TryGetValue<decimal>(out var decimalValue))
        {
            value = (double)decimalValue;
            return true;
        }

        if (jsonValue.TryGetValue<int>(out var integer))
        {
            value = integer;
            return true;
        }

        if (jsonValue.TryGetValue<long>(out var longInteger))
        {
            value = longInteger;
            return true;
        }

        if (jsonValue.TryGetValue<string>(out var text))
        {
            text = text.Trim().TrimEnd('%').Trim();
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        return false;
    }
}
