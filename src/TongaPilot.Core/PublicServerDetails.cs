using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace TongaPilot.Core;

public sealed class PublicServerPlayer
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("team")]
    public int Team { get; set; }
}

public sealed class PublicServerDetails
{
    [JsonPropertyName("settings")]
    public PublicServerSettings? Settings { get; set; }

    [JsonPropertyName("playerList")]
    [JsonConverter(typeof(PublicPlayerListJsonConverter))]
    public List<PublicServerPlayer>? PlayerList { get; set; }
}

/// <summary>
/// The public directory's room detail settings. These fields come from the
/// detail endpoint only and use plain public names instead of the RCON runtime
/// field names. Keep this separate from the runtime profile parsing.
/// </summary>
public sealed class PublicServerSettings
{
    [JsonPropertyName("misc")]
    public Dictionary<string, bool>? Misc { get; set; }

    [JsonPropertyName("weapons")]
    public Dictionary<string, bool>? Weapons { get; set; }

    [JsonPropertyName("vehicles")]
    public Dictionary<string, bool>? Vehicles { get; set; }

    [JsonPropertyName("kits")]
    public Dictionary<string, bool>? Kits { get; set; }

    [JsonPropertyName("scales")]
    public Dictionary<string, double>? Scales { get; set; }

    public bool TryGetBoolean(string group, string key, out bool value)
    {
        var values = group switch
        {
            "misc" => Misc,
            "weapons" => Weapons,
            "vehicles" => Vehicles,
            "kits" => Kits,
            _ => null
        };
        return TryGetValue(values, key, out value);
    }

    public bool TryGetScale(string key, out double value) => TryGetValue(Scales, key, out value);

    private static bool TryGetValue<T>(Dictionary<string, T>? values, string key, out T value)
    {
        value = default!;
        if (values is null || string.IsNullOrWhiteSpace(key))
            return false;

        if (values.TryGetValue(key, out var exact))
        {
            value = exact;
            return true;
        }

        foreach (var pair in values)
        {
            if (!string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase))
                continue;

            value = pair.Value;
            return true;
        }

        value = default!;
        return false;
    }
}
