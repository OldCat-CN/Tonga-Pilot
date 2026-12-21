using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;

namespace TongaPilot.Core;

public static class RconFraming
{
    public const int MaxFrameBytes = 8 * 1024 * 1024;

    /// <summary>
    /// The official launcher sends a little-endian 32-bit size followed by
    /// compact JSON. The size includes the terminating NUL byte.
    /// </summary>
    public static byte[] Encode(JsonNode payload)
    {
        var json = payload.ToJsonString(JsonHelpers.CompactOptions);
        var jsonBytes = Encoding.UTF8.GetBytes(json);
        var frame = new byte[4 + jsonBytes.Length + 1];
        BinaryPrimitives.WriteInt32LittleEndian(frame, jsonBytes.Length + 1);
        jsonBytes.CopyTo(frame.AsSpan(4));
        frame[^1] = 0;
        return frame;
    }

    public static bool TryDecodeHeader(ReadOnlySpan<byte> header, out int length)
    {
        length = BinaryPrimitives.ReadInt32LittleEndian(header);
        return length is > 0 and <= MaxFrameBytes;
    }

    public static JsonNode? TryParse(ReadOnlySpan<byte> payload)
    {
        var end = payload.Length;
        while (end > 0 && payload[end - 1] == 0)
            end--;
        if (end == 0)
            return null;

        try
        {
            return JsonNode.Parse(payload[..end]);
        }
        catch
        {
            return null;
        }
    }
}
