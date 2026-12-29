using System;
using System.Globalization;
using System.Net;
using System.Text;

namespace TongaPilot.Core;

public enum LanPacketType
{
    Query,
    Offer,
    Ack,
    Confirm,
    Leave,
    Withdraw
}

/// <summary>Optional room metadata carried by a version 2 LL1 offer.</summary>
public sealed record LanRoomPresence(
    string Level,
    string Mode,
    int CurrentPlayers,
    int MaxPlayers,
    int TickRate,
    bool PasswordRequired,
    bool PlayersKnown,
    bool SpectatorAllowed,
    string RulesToken = "")
{
    public static LanRoomPresence Unknown { get; } =
        new(string.Empty, string.Empty, 0, 0, 0, false, false, false);

    public bool IsFull => PlayersKnown && MaxPlayers > 0 && CurrentPlayers >= MaxPlayers;
}

/// <summary>A validated v2 LL1 directory packet.</summary>
public sealed class LanPacket
{
    public LanPacketType Type { get; }
    public string Query { get; }
    public string Challenge { get; }
    public string RoomId { get; }
    public int GamePort { get; }
    public string Label { get; }
    public LanRoomPresence Presence { get; }

    internal LanPacket(
        LanPacketType type,
        string query,
        string challenge = "",
        string roomId = "",
        int gamePort = 0,
        string label = "",
        LanRoomPresence? presence = null)
    {
        Type = type;
        Query = query;
        Challenge = challenge;
        RoomId = roomId;
        GamePort = gamePort;
        Label = label;
        Presence = presence ?? LanRoomPresence.Unknown;
    }
}

/// <summary>A room published on the local TONGA LAN directory.</summary>
public sealed class LanRoom
{
    public IPAddress Host { get; }
    public string Id { get; }
    public string Label { get; }
    public int GamePort { get; }
    public LanRoomPresence Presence { get; }
    public string ShareCode => $"{LanWire.SharePrefix}/{Host}/{Id}";
    public bool IsDirectJoinable => GamePort == LanWire.GamePort;

    public LanRoom(
        IPAddress host,
        string id,
        string label,
        int gamePort,
        LanRoomPresence? presence = null)
    {
        if (host is null || host.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
            throw new ArgumentException("A host IPv4 address is required.", nameof(host));
        if (!LanWire.IsHex(id, LanWire.RoomIdLength))
            throw new ArgumentException("A 12-character hexadecimal room id is required.", nameof(id));
        if (!LanWire.IsValidLabel(label))
            throw new ArgumentException("The room label is invalid.", nameof(label));
        if (gamePort is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(gamePort));

        Host = host;
        Id = id.ToUpperInvariant();
        Label = label.Trim();
        GamePort = gamePort;
        Presence = presence ?? LanRoomPresence.Unknown;
    }

    public override string ToString() => $"{Label} — {Host}:{GamePort}";
}

public sealed record LanDiscoveredRoom(LanRoom Room, DateTimeOffset FirstSeenUtc)
{
    /// <summary>
    /// LL1 Query-to-Offer latency captured when this room was first seen, in
    /// milliseconds. Later lease renewals keep this initial sample.
    /// </summary>
    public int? LatencyMs { get; init; }
}

public sealed record LanLookup(IPAddress Host, string? RoomId, bool Pinned)
{
    public string FilterRoomId => RoomId ?? string.Empty;
}

/// <summary>
/// LL1 wire-format helpers shared by the LAN directory host and browser.
/// Control messages keep their original nonce/room-id layout; room offers use
/// an explicitly versioned v2 layout with map, mode and host-observed metadata.
/// </summary>
public static class LanWire
{
    public const int DirectoryPort = 42618;
    public const int GamePort = 25200;
    public const int RoomIdLength = 12;
    public const int NonceLength = 16;
    public const string SharePrefix = "LL1";
    public const int MaxPacketBytes = 512;
    public const int MaxLabelBytes = 96;
    public const int MaxLevelBytes = 128;
    public const int MaxModeBytes = 64;

    private const string OfferVersion = "3";
    private const int FlagPassword = 1;
    private const int FlagPlayersKnown = 2;
    private const int FlagSpectatorAllowed = 4;

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static bool IsHex(string? value, int length)
    {
        if (value is null || value.Length != length)
            return false;
        foreach (var c in value)
        {
            if (!(c is >= '0' and <= '9' or >= 'A' and <= 'F' or >= 'a' and <= 'f'))
                return false;
        }
        return true;
    }

    public static bool IsValidLabel(string? label)
    {
        if (string.IsNullOrWhiteSpace(label) || label.Length > 32 || label.Trim() != label)
            return false;
        if (!IsPlainText(label))
            return false;

        try
        {
            return StrictUtf8.GetByteCount(label) <= MaxLabelBytes;
        }
        catch (EncoderFallbackException)
        {
            return false;
        }
    }

    public static string NewRoomId()
    {
        return Guid.NewGuid().ToString("N")[..RoomIdLength].ToUpperInvariant();
    }

    public static string NewNonce()
    {
        return Guid.NewGuid().ToString("N")[..NonceLength].ToUpperInvariant();
    }

    public static string Request(string query)
    {
        return $"{SharePrefix}|Q|{query}";
    }

    public static string Message(LanPacketType type, string query, string challenge, string roomId)
    {
        return $"{SharePrefix}|{TypeCode(type)}|{query}|{challenge}|{roomId}";
    }

    public static string Offer(string query, string challenge, LanRoom room)
        => Offer(query, challenge, room, room.Presence);

    public static string Offer(
        string query,
        string challenge,
        LanRoom room,
        LanRoomPresence presence)
    {
        var label = Convert.ToBase64String(StrictUtf8.GetBytes(room.Label));
        var level = EncodeOptionalText(presence.Level, MaxLevelBytes);
        var mode = EncodeOptionalText(presence.Mode, MaxModeBytes);
        var rulesToken = presence.RulesToken;
        if (rulesToken.Length != 0 && !LanRoomRuleCodec.TryDecode(rulesToken, out _))
            throw new ArgumentException("The LAN room rule snapshot is invalid.", nameof(presence));
        var flags = (presence.PasswordRequired ? FlagPassword : 0) |
                    (presence.PlayersKnown ? FlagPlayersKnown : 0) |
                    (presence.SpectatorAllowed ? FlagSpectatorAllowed : 0);
        var text = $"{SharePrefix}|R|{OfferVersion}|{query}|{challenge}|{room.Id}|" +
                   $"{room.GamePort.ToString(CultureInfo.InvariantCulture)}|{label}|{level}|{mode}|" +
                   $"{Clamp(presence.CurrentPlayers, 0, 256).ToString(CultureInfo.InvariantCulture)}|" +
                   $"{Clamp(presence.MaxPlayers, 0, 256).ToString(CultureInfo.InvariantCulture)}|" +
                   $"{Clamp(presence.TickRate, ServerRefreshRate.MinHostRefreshRate, ServerRefreshRate.MaxHostRefreshRate).ToString(CultureInfo.InvariantCulture)}|" +
                   flags.ToString(CultureInfo.InvariantCulture) + "|" + rulesToken;
        if (text.Length <= MaxPacketBytes)
            return text;

        // Extremely large/custom metadata (and the room's maximum label) must
        // not make the room undiscoverable. Fall back to an unknown presence.
        return Offer(query, challenge, room, LanRoomPresence.Unknown);
    }

    public static bool TryParse(byte[] data, int size, out LanPacket? packet)
    {
        packet = null;
        if (data is null || size < 22 || size > MaxPacketBytes || size > data.Length)
            return false;

        for (var i = 0; i < size; i++)
        {
            if (data[i] < 33 || data[i] > 126)
                return false;
        }

        var parts = Encoding.ASCII.GetString(data, 0, size).Split('|');
        if (parts.Length < 3 || parts[0] != SharePrefix)
            return false;

        var kind = ParseType(parts[1]);
        if (kind is null)
            return false;

        if (kind == LanPacketType.Query)
        {
            if (parts.Length != 3 || !IsHex(parts[2], NonceLength))
                return false;
            packet = new LanPacket(LanPacketType.Query, parts[2]);
            return true;
        }

        if (kind == LanPacketType.Offer)
            return TryParseOffer(parts, out packet);

        if (parts.Length != 5 ||
            !IsHex(parts[2], NonceLength) ||
            !IsHex(parts[3], NonceLength) ||
            !IsHex(parts[4], RoomIdLength))
        {
            return false;
        }

        packet = new LanPacket(kind.Value, parts[2], parts[3], parts[4]);
        return true;
    }

    private static bool TryParseOffer(string[] parts, out LanPacket? packet)
    {
        packet = null;
        if (parts.Length != 15 || parts[2] != OfferVersion)
            return false;
        if (!IsHex(parts[3], NonceLength) ||
            !IsHex(parts[4], NonceLength) ||
            !IsHex(parts[5], RoomIdLength))
        {
            return false;
        }

        if (!TryParseBound(parts[6], 1, 65535, out var gamePort))
            return false;
        if (!TryDecodeLabel(parts[7], out var label))
            return false;
        if (!TryDecodeOptionalText(parts[8], MaxLevelBytes, out var level) ||
            !TryDecodeOptionalText(parts[9], MaxModeBytes, out var mode))
        {
            return false;
        }
        if (!TryParseBound(parts[10], 0, 256, out var currentPlayers) ||
            !TryParseBound(parts[11], 0, 256, out var maxPlayers) ||
            !TryParseBound(parts[12], ServerRefreshRate.MinHostRefreshRate, ServerRefreshRate.MaxHostRefreshRate, out var tickRate) ||
            !TryParseBound(parts[13], 0, 7, out var flags))
        {
            return false;
        }
        if (parts[14].Length != 0 && !LanRoomRuleCodec.TryDecode(parts[14], out _))
            return false;

        var presence = new LanRoomPresence(
            level,
            mode,
            currentPlayers,
            maxPlayers,
            tickRate,
            (flags & FlagPassword) != 0,
            (flags & FlagPlayersKnown) != 0,
            (flags & FlagSpectatorAllowed) != 0,
            parts[14]);
        packet = new LanPacket(
            LanPacketType.Offer,
            parts[3],
            parts[4],
            parts[5],
            gamePort,
            label,
            presence);
        return true;
    }

    public static bool TryDecodeOffer(IPAddress from, LanPacket packet, out LanRoom? room)
    {
        room = null;
        if (packet.Type != LanPacketType.Offer || packet.GamePort is < 1 or > 65535)
            return false;
        try
        {
            room = new LanRoom(
                from,
                packet.RoomId,
                packet.Label,
                packet.GamePort,
                packet.Presence);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    public static bool TryParseLookup(LanNetworkAdapter adapter, string? input, out LanLookup? lookup)
    {
        lookup = null;
        if (adapter is null || !adapter.IsLanEligible)
            return false;

        var text = (input ?? string.Empty).Trim();
        if (text.Length == 0)
            return false;

        var parts = text.Split('/');
        var pinned = false;
        var roomId = string.Empty;
        string addressText;
        if (parts.Length == 3 && parts[0].Equals(SharePrefix, StringComparison.OrdinalIgnoreCase))
        {
            if (!IsHex(parts[2], RoomIdLength))
                return false;
            addressText = parts[1];
            roomId = parts[2].ToUpperInvariant();
            pinned = true;
        }
        else if (parts.Length == 1)
        {
            addressText = parts[0];
        }
        else
        {
            return false;
        }

        if (!IPAddress.TryParse(addressText, out var address) ||
            address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork ||
            address.ToString() != addressText ||
            (!adapter.Contains(address) &&
             (address.Equals(adapter.Address) ||
              !LanNetworkAdapter.IsPrivateOrOverlayHostAddress(address))))
        {
            return false;
        }

        lookup = new LanLookup(address, pinned ? roomId : null, pinned);
        return true;
    }

    public static string FormatShareCode(IPAddress host, string roomId)
    {
        return $"{SharePrefix}/{host}/{roomId.ToUpperInvariant()}";
    }

    private static bool TryDecodeLabel(string value, out string label)
    {
        label = string.Empty;
        try
        {
            var bytes = Convert.FromBase64String(value);
            if (bytes.Length == 0 || bytes.Length > MaxLabelBytes)
                return false;
            label = StrictUtf8.GetString(bytes);
            return IsValidLabel(label);
        }
        catch (FormatException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static string EncodeOptionalText(string? value, int maxBytes)
    {
        if (string.IsNullOrEmpty(value) || !IsPlainText(value))
            return string.Empty;
        try
        {
            var bytes = StrictUtf8.GetBytes(value);
            return bytes.Length > 0 && bytes.Length <= maxBytes
                ? Convert.ToBase64String(bytes)
                : string.Empty;
        }
        catch (EncoderFallbackException)
        {
            return string.Empty;
        }
    }

    private static bool TryDecodeOptionalText(string value, int maxBytes, out string text)
    {
        text = string.Empty;
        if (value.Length == 0)
            return true;

        try
        {
            var bytes = Convert.FromBase64String(value);
            if (bytes.Length == 0 || bytes.Length > maxBytes)
                return false;
            text = StrictUtf8.GetString(bytes);
            return IsPlainText(text);
        }
        catch (FormatException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static bool IsPlainText(string value)
    {
        foreach (var c in value)
        {
            var category = char.GetUnicodeCategory(c);
            if (char.IsControl(c) ||
                category is UnicodeCategory.Format or
                    UnicodeCategory.LineSeparator or
                    UnicodeCategory.ParagraphSeparator)
            {
                return false;
            }
        }
        return true;
    }

    private static bool TryParseBound(string value, int minimum, int maximum, out int result)
    {
        result = 0;
        return value.Length is > 0 and <= 10 &&
               int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out result) &&
               result >= minimum && result <= maximum;
    }

    private static int Clamp(int value, int minimum, int maximum)
        => Math.Max(minimum, Math.Min(maximum, value));

    private static LanPacketType? ParseType(string value) => value switch
    {
        "Q" => LanPacketType.Query,
        "R" => LanPacketType.Offer,
        "A" => LanPacketType.Ack,
        "C" => LanPacketType.Confirm,
        "L" => LanPacketType.Leave,
        "W" => LanPacketType.Withdraw,
        _ => null
    };

    private static string TypeCode(LanPacketType type) => type switch
    {
        LanPacketType.Query => "Q",
        LanPacketType.Offer => "R",
        LanPacketType.Ack => "A",
        LanPacketType.Confirm => "C",
        LanPacketType.Leave => "L",
        LanPacketType.Withdraw => "W",
        _ => throw new ArgumentOutOfRangeException(nameof(type))
    };
}
