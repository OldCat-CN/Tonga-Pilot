using System.Text.Json;
using System.Text.Json.Serialization;

namespace TongaPilot.Core;

/// <summary>
/// The directory normally publishes playerList as an array, but some detail
/// responses use an empty string when no list is available. Treat non-array
/// shapes as no list so optional player data cannot fail the whole room detail.
/// </summary>
public sealed class PublicPlayerListJsonConverter : JsonConverter<List<PublicServerPlayer>?>
{
    public override List<PublicServerPlayer>? Read(
        ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            reader.Skip();
            return null;
        }
        return JsonSerializer.Deserialize<List<PublicServerPlayer>>(ref reader, options);
    }

    public override void Write(
        Utf8JsonWriter writer, List<PublicServerPlayer>? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }
        JsonSerializer.Serialize(writer, value, options);
    }
}
