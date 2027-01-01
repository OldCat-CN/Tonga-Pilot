using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TongaPilot.Core;

public enum LanModRequestKind
{
    Manifest,
    Join
}

public sealed record LanModRequest(
    LanModRequestKind Kind,
    string Nonce,
    string RoomId,
    ModOrderPolicy Policy,
    ModManifest? Manifest);

public enum LanModResponseKind
{
    Manifest,
    Accepted,
    Rejected,
    Unavailable
}

public sealed record LanModResponse(
    LanModResponseKind Kind,
    string Nonce,
    string RoomId,
    ModOrderPolicy Policy,
    ModManifest? Manifest);

/// <summary>
/// Versioned UDP messages for the launcher-owned LAN MOD consistency check.
/// The prefix is independent from LL1 so older peers ignore these packets and
/// LL1 room discovery remains wire-compatible. The channel is not encrypted
/// and is not an authentication boundary.
/// </summary>
public static class LanModWire
{
    public const string Prefix = "LMP1";
    public const string Version = "1";
    public const int MaxPacketBytes = 48 * 1024;
    public const int MaxEncodedManifestLength = 46 * 1024;
    public const int MaxCompressedManifestBytes = 32 * 1024;
    public const int MaxManifestJsonBytes = 192 * 1024;
    public const ModOrderPolicy DefaultPolicy = ModOrderPolicy.RequireSameOrder;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static bool LooksLikeMessage(byte[] buffer, int count)
    {
        if (buffer is null || count < Prefix.Length + 1 || count > MaxPacketBytes)
            return false;
        for (var index = 0; index < Prefix.Length; index++)
        {
            if (buffer[index] != (byte)Prefix[index])
                return false;
        }

        return buffer[Prefix.Length] == (byte)'|';
    }

    public static string ManifestRequest(string nonce, string roomId)
    {
        ValidateRoute(nonce, roomId);
        return $"{Prefix}|M|{Version}|{nonce}|{roomId}";
    }

    public static bool TryCreateManifestRequest(string nonce, string roomId, out string? message)
    {
        message = null;
        if (!IsValidRoute(nonce, roomId))
            return false;
        message = ManifestRequest(nonce, roomId);
        return true;
    }

    public static bool TryCreateJoinRequest(
        string nonce,
        string roomId,
        ModOrderPolicy policy,
        ModManifest manifest,
        out string? message)
    {
        message = null;
        if (!IsValidRoute(nonce, roomId) || manifest is null ||
            !TryEncodeManifest(manifest, out var payload))
        {
            return false;
        }

        message = $"{Prefix}|J|{Version}|{nonce}|{roomId}|{PolicyToken(policy)}|{payload}";
        return message.Length <= MaxPacketBytes;
    }

    public static bool TryCreateManifestResponse(
        string nonce,
        string roomId,
        ModOrderPolicy policy,
        ModManifest manifest,
        out string? message)
    {
        message = null;
        if (!IsValidRoute(nonce, roomId) || manifest is null ||
            !TryEncodeManifest(manifest, out var payload))
        {
            return false;
        }

        message = $"{Prefix}|R|{Version}|{nonce}|{roomId}|{PolicyToken(policy)}|{payload}";
        return message.Length <= MaxPacketBytes;
    }

    public static string UnavailableResponse(string nonce, string roomId)
    {
        ValidateRoute(nonce, roomId);
        return $"{Prefix}|U|{Version}|{nonce}|{roomId}";
    }

    public static string AcceptedResponse(string nonce, string roomId)
    {
        ValidateRoute(nonce, roomId);
        return $"{Prefix}|A|{Version}|{nonce}|{roomId}";
    }

    public static string RejectedResponse(string nonce, string roomId)
    {
        ValidateRoute(nonce, roomId);
        return $"{Prefix}|D|{Version}|{nonce}|{roomId}";
    }

    public static bool TryParseRequest(byte[] data, int size, out LanModRequest? request)
    {
        request = null;
        if (data is null || size < 1 || size > MaxPacketBytes || size > data.Length)
            return false;
        var text = Encoding.ASCII.GetString(data, 0, size);
        return TryParseRequest(text, out request);
    }

    public static bool TryParseRequest(string? message, out LanModRequest? request)
    {
        request = null;
        if (!TrySplit(message, out var parts))
            return false;
        if (parts.Length == 5 && parts[1] == "M" &&
            TryParseRoute(parts[3], parts[4], out var nonce, out var roomId))
        {
            request = new LanModRequest(LanModRequestKind.Manifest, nonce, roomId, DefaultPolicy, null);
            return true;
        }

        if (parts.Length != 7 || parts[1] != "J" ||
            !TryParseRoute(parts[3], parts[4], out nonce, out roomId) ||
            !TryParsePolicy(parts[5], out var policy) ||
            !TryDecodeManifest(parts[6], out var manifest))
        {
            return false;
        }

        request = new LanModRequest(LanModRequestKind.Join, nonce, roomId, policy, manifest);
        return true;
    }

    public static bool TryParseResponse(byte[] data, int size, out LanModResponse? response)
    {
        response = null;
        if (data is null || size < 1 || size > MaxPacketBytes || size > data.Length)
            return false;
        var text = Encoding.ASCII.GetString(data, 0, size);
        return TryParseResponse(text, out response);
    }

    public static bool TryParseResponse(string? message, out LanModResponse? response)
    {
        response = null;
        if (!TrySplit(message, out var parts) || parts.Length < 5 ||
            !TryParseRoute(parts[3], parts[4], out var nonce, out var roomId))
        {
            return false;
        }

        if (parts.Length == 5 && parts[1] is "A" or "D" or "U")
        {
            var kind = parts[1] switch
            {
                "A" => LanModResponseKind.Accepted,
                "D" => LanModResponseKind.Rejected,
                _ => LanModResponseKind.Unavailable
            };
            response = new LanModResponse(kind, nonce, roomId, DefaultPolicy, null);
            return true;
        }

        if (parts.Length != 7 || parts[1] != "R" ||
            !TryParsePolicy(parts[5], out var policy) ||
            !TryDecodeManifest(parts[6], out var manifest))
        {
            return false;
        }

        response = new LanModResponse(LanModResponseKind.Manifest, nonce, roomId, policy, manifest);
        return true;
    }

    public static bool TryParsePolicy(string? token, out ModOrderPolicy policy)
    {
        if (string.Equals(token, "unordered", StringComparison.Ordinal))
        {
            policy = ModOrderPolicy.IgnoreOrder;
            return true;
        }

        if (string.Equals(token, "ordered", StringComparison.Ordinal))
        {
            policy = ModOrderPolicy.RequireSameOrder;
            return true;
        }

        policy = ModOrderPolicy.IgnoreOrder;
        return false;
    }

    public static string PolicyToken(ModOrderPolicy policy) =>
        policy == ModOrderPolicy.RequireSameOrder ? "ordered" : "unordered";

    private static bool TrySplit(string? message, out string[] parts)
    {
        parts = Array.Empty<string>();
        if (string.IsNullOrEmpty(message) || message.Length > MaxPacketBytes)
            return false;
        parts = message.Split('|');
        return parts.Length >= 5 && parts[0] == Prefix && parts[2] == Version;
    }

    private static void ValidateRoute(string nonce, string roomId)
    {
        if (!IsValidRoute(nonce, roomId))
            throw new ArgumentException("The LAN MOD message route is invalid.");
    }

    private static bool IsValidRoute(string? nonce, string? roomId) =>
        LanWire.IsHex(nonce, LanWire.NonceLength) && LanWire.IsHex(roomId, LanWire.RoomIdLength);

    private static bool TryParseRoute(
        string nonce,
        string roomId,
        out string parsedNonce,
        out string parsedRoomId)
    {
        parsedNonce = string.Empty;
        parsedRoomId = string.Empty;
        if (!LanWire.IsHex(nonce, LanWire.NonceLength) ||
            !LanWire.IsHex(roomId, LanWire.RoomIdLength))
        {
            return false;
        }

        parsedNonce = nonce.ToUpperInvariant();
        parsedRoomId = roomId.ToUpperInvariant();
        return true;
    }

    private static bool TryEncodeManifest(ModManifest manifest, out string payload)
    {
        payload = string.Empty;
        try
        {
            var wire = new ManifestPayload
            {
                Version = 1,
                Entries = manifest.Entries.Select(entry => (EntryPayload?)new EntryPayload
                {
                    Title = entry.Title,
                    Author = entry.Author,
                    Version = entry.Version,
                    Sha256 = entry.Sha256
                }).ToList()
            };
            var json = JsonSerializer.SerializeToUtf8Bytes(wire, JsonOptions);
            using var compressed = new MemoryStream();
            using (var gzip = new GZipStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
                gzip.Write(json, 0, json.Length);

            if (compressed.Length <= 0 || compressed.Length > MaxCompressedManifestBytes)
                return false;
            payload = Convert.ToBase64String(compressed.GetBuffer(), 0, (int)compressed.Length);
            return payload.Length <= MaxEncodedManifestLength;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or JsonException)
        {
            return false;
        }
    }

    private static bool TryDecodeManifest(string payload, out ModManifest? manifest)
    {
        manifest = null;
        if (string.IsNullOrEmpty(payload) || payload.Length > MaxEncodedManifestLength)
            return false;

        try
        {
            var compressedBytes = Convert.FromBase64String(payload);
            if (compressedBytes.Length is <= 0 or > MaxCompressedManifestBytes)
                return false;

            using var compressed = new MemoryStream(compressedBytes, writable: false);
            using var gzip = new GZipStream(compressed, CompressionMode.Decompress);
            using var json = new MemoryStream();
            var buffer = new byte[8192];
            while (true)
            {
                var read = gzip.Read(buffer, 0, buffer.Length);
                if (read == 0)
                    break;
                if (json.Length + read > MaxManifestJsonBytes)
                    return false;
                json.Write(buffer, 0, read);
            }

            var wire = JsonSerializer.Deserialize<ManifestPayload>(json.ToArray(), JsonOptions);
            if (wire is null || wire.Version != 1 || wire.Entries is null ||
                wire.Entries.Count > ModManifest.MaxEntries)
            {
                return false;
            }

            var entries = new List<ModManifestEntry>(wire.Entries.Count);
            foreach (var entry in wire.Entries)
            {
                if (entry is null || entry.Title is null || entry.Author is null ||
                    entry.Version is null || entry.Sha256 is null)
                {
                    return false;
                }

                entries.Add(new ModManifestEntry(entry.Title, entry.Author, entry.Version, entry.Sha256));
            }

            return ModManifest.TryCreate(entries, out manifest, out _);
        }
        catch (Exception ex) when (ex is FormatException or IOException or InvalidDataException or JsonException)
        {
            return false;
        }
    }

    private sealed class ManifestPayload
    {
        [JsonPropertyName("version")]
        public int Version { get; set; }

        [JsonPropertyName("entries")]
        public List<EntryPayload?>? Entries { get; set; }
    }

    private sealed class EntryPayload
    {
        [JsonPropertyName("title")]
        public string? Title { get; set; }

        [JsonPropertyName("author")]
        public string? Author { get; set; }

        [JsonPropertyName("version")]
        public string? Version { get; set; }

        [JsonPropertyName("sha256")]
        public string? Sha256 { get; set; }
    }
}
