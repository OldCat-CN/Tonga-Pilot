using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TongaPilot.Core;

public static class JsonHelpers
{
    public static readonly JsonSerializerOptions CompactOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false
    };

    public static readonly JsonSerializerOptions PrettyOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true
    };

    public static string ToCompactJson(this JsonNode node) => node.ToJsonString(CompactOptions);

    public static string ToPrettyJson(this JsonNode node) => node.ToJsonString(PrettyOptions);

    public static string? GetString(this JsonObject root, string key)
    {
        if (!root.TryGetPropertyValue(key, out var node) || node is null)
            return null;

        if (node is JsonValue value)
        {
            if (value.TryGetValue<string>(out var s))
                return s;
            return value.ToString();
        }

        return node.ToJsonString(CompactOptions);
    }

    public static bool TryGetInt64(this JsonObject root, string key, out long value)
    {
        value = 0;
        if (!root.TryGetPropertyValue(key, out var node) || node is null)
            return false;

        if (node is JsonValue v)
        {
            if (v.TryGetValue<long>(out value))
                return true;
            if (v.TryGetValue<int>(out var i))
            {
                value = i;
                return true;
            }
            if (v.TryGetValue<string>(out var s))
                return long.TryParse(s, out value);
        }

        return false;
    }

    public static int GetInt32(this JsonObject root, string key, int fallback = 0)
    {
        return root.TryGetInt64(key, out var value) &&
               value >= int.MinValue && value <= int.MaxValue
            ? (int)value
            : fallback;
    }

    public static bool GetBool(this JsonObject root, string key, bool fallback = false)
    {
        if (!root.TryGetPropertyValue(key, out var node) || node is null)
            return fallback;

        if (node is JsonValue v)
        {
            if (v.TryGetValue<bool>(out var b))
                return b;
            if (v.TryGetValue<int>(out var i))
                return i != 0;
            if (v.TryGetValue<long>(out var l))
                return l != 0;
            if (v.TryGetValue<string>(out var s))
            {
                if (bool.TryParse(s, out var parsed))
                    return parsed;
                if (long.TryParse(s, out var numeric))
                    return numeric != 0;
            }
        }

        return fallback;
    }

    public static JsonValue JsonString(string? value) => JsonValue.Create(value ?? string.Empty);
    public static JsonValue JsonInt(int value) => JsonValue.Create(value);
    public static JsonValue JsonBool(bool value) => JsonValue.Create(value);
}
