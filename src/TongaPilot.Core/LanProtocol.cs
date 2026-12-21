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

/// <summary>A validated LL1 directory packet.</summary>
public sealed class LanPacket
{
    public LanPacketType Type { get; }
    public string Query { get; }
    public string Challenge { get; }
    public string RoomId { get; }
    public int GamePort { get; }
    public string Label { get; }
    public int OfficialRoomId { get; }

    internal LanPacket(
        LanPacketType type,
        string query,
        string challenge = "",
        string roomId = "",
        int gamePort = 0,
        string label = "",
        int officialRoomId = 0)
    {
        Type = type;
        Query = query;
        Challenge = challenge;
        RoomId = roomId;
        GamePort = gamePort;
        Label = label;
        OfficialRoomId = officialRoomId;
    }
}

/// <summary>A room published on the local TONGA LAN directory.</summary>
public sealed class LanRoom
{
    public IPAddress Host { get; }
    public string Id { get; }
    public string Label { get; }
    public int GamePort { get; }
    public int OfficialRoomId { get; }
    public string ShareCode => $"{LanWire.SharePrefix}/{Host}/{Id}";
    public bool IsDirectJoinable => GamePort == LanWire.GamePort;

    public LanRoom(
        IPAddress host,
        string id,
        string label,
        int gamePort,
        int officialRoomId = 0)
    {
        if (host is null || host.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
            throw new ArgumentException("A host IPv4 address is required.", nameof(host));
        if (!LanWire.IsHex(id, LanWire.RoomIdLength))
            throw new ArgumentException("A 12-character hexadecimal room id is required.", nameof(id));
        if (!LanWire.IsValidLabel(label))
            throw new ArgumentException("The room label is invalid.", nameof(label));
        if (gamePort is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(gamePort));
        if (officialRoomId < 0 || officialRoomId > 0 && gamePort != LanWire.GamePort)
            throw new ArgumentOutOfRangeException(nameof(officialRoomId));

        Host = host;
        Id = id.ToUpperInvariant();
        Label = label.Trim();
        GamePort = gamePort;
        OfficialRoomId = officialRoomId;
    }

    public override string ToString() => $"{Label} — {Host}:{GamePort}";
}

public sealed record LanDiscoveredRoom(LanRoom Room, DateTimeOffset LastSeenUtc);

public sealed record LanLookup(IPAddress Host, string? RoomId, bool Pinned)
{
    public string FilterRoomId => RoomId ?? string.Empty;
}

/// <summary>
/// LL1 wire-format helpers shared by the LAN directory host and browser. The
/// layout follows the reference LAN directory protocol: text fields are
/// printable ASCII, the room id and nonces are hexadecimal and the label is
/// strict UTF-8 encoded as Base64.
/// </summary>
public static class LanWire
{
    public const int DirectoryPort = 42618;
    public const int GamePort = 25200;
    public const int RoomIdLength = 12;
    public const int NonceLength = 16;
    public const string SharePrefix = "LL1";
    public const int MaxRoomIdDisplay = 10;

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

        foreach (var c in label)
        {
            var category = char.GetUnicodeCategory(c);
            if (char.IsControl(c) ||
                category is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
            {
                return false;
            }
        }

        try
        {
            return StrictUtf8.GetByteCount(label) <= 96;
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
    {
        var label = Convert.ToBase64String(StrictUtf8.GetBytes(room.Label));
        var text = $"{SharePrefix}|R|{query}|{challenge}|{room.Id}|{room.GamePort.ToString(CultureInfo.InvariantCulture)}|{label}";
        if (room.OfficialRoomId > 0)
            text += "|" + room.OfficialRoomId.ToString(CultureInfo.InvariantCulture);
        return text;
    }

    public static bool TryParse(byte[] data, int size, out LanPacket? packet)
    {
        packet = null;
        if (data is null || size < 22 || size > 216 || size > data.Length)
            return false;

        for (var i = 0; i < size; i++)
        {
            if (data[i] < 33 || data[i] > 126)
                return false;
        }

        var parts = Encoding.ASCII.GetString(data, 0, size).Split('|');
        if (parts.Length < 3 || parts[0] != SharePrefix || !IsHex(parts[2], NonceLength))
            return false;

        var kind = ParseType(parts[1]);
        if (kind is null)
            return false;

        if (kind == LanPacketType.Query)
        {
            if (parts.Length != 3)
                return false;
            packet = new LanPacket(LanPacketType.Query, parts[2]);
            return true;
        }

        if (parts.Length < 5 || !IsHex(parts[3], NonceLength) || !IsHex(parts[4], RoomIdLength))
            return false;

        if (kind == LanPacketType.Offer)
        {
            if (parts.Length is not (7 or 8))
                return false;
            if (!int.TryParse(parts[5], NumberStyles.None, CultureInfo.InvariantCulture, out var gamePort) ||
                gamePort is < 1 or > 65535)
                return false;
            if (!TryDecodeLabel(parts[6], out var label))
                return false;

            var officialRoomId = 0;
            if (parts.Length == 8 &&
                (!IsPositiveRoomNumber(parts[7]) ||
                 !int.TryParse(parts[7], NumberStyles.None, CultureInfo.InvariantCulture, out officialRoomId)))
            {
                return false;
            }

            if (officialRoomId > 0 && gamePort != GamePort)
                return false;

            packet = new LanPacket(LanPacketType.Offer, parts[2], parts[3], parts[4], gamePort, label, officialRoomId);
            return true;
        }

        if (parts.Length != 5)
            return false;
        packet = new LanPacket(kind.Value, parts[2], parts[3], parts[4]);
        return true;
    }

    public static bool TryDecodeOffer(IPAddress from, LanPacket packet, out LanRoom? room)
    {
        room = null;
        if (packet.Type != LanPacketType.Offer || packet.GamePort is < 1 or > 65535)
            return false;
        try
        {
            room = new LanRoom(from, packet.RoomId, packet.Label, packet.GamePort, packet.OfficialRoomId);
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
        if (adapter is null)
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
            !adapter.Contains(address))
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
            label = StrictUtf8.GetString(Convert.FromBase64String(value));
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

    private static bool IsPositiveRoomNumber(string value)
    {
        if (value.Length is < 1 or > MaxRoomIdDisplay || value[0] == '0')
            return false;
        foreach (var c in value)
        {
            if (c is < '0' or > '9')
                return false;
        }
        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0;
    }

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
