using System;
using System.Collections.Generic;
using System.Globalization;

namespace TongaPilot.Core;

public sealed record TongaLink(long RoomId, bool Spectator, string Raw);

/// <summary>
/// Parser for the public TONGA URI form <c>tonga://&lt;room-number&gt;/0</c>.
/// The final path segment is the spectator flag used by the official protocol.
/// </summary>
public static class TongaUri
{
    public const string Scheme = "tonga";

    public static bool TryParse(string? text, out TongaLink link)
    {
        link = null!;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var raw = text.Trim();
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Scheme, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!long.TryParse(uri.Host, NumberStyles.None, CultureInfo.InvariantCulture, out var roomId) ||
            roomId <= 0 || roomId > 9_999_999_999L)
        {
            return false;
        }

        var spectator = false;
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length > 0)
        {
            if (!int.TryParse(segments[^1], NumberStyles.None, CultureInfo.InvariantCulture, out var flag) ||
                flag < 0 || flag > 1)
            {
                return false;
            }

            spectator = flag == 1;
        }

        link = new TongaLink(roomId, spectator, raw);
        return true;
    }

    public static string Format(long roomId, bool spectator = false)
    {
        if (roomId <= 0)
            throw new ArgumentOutOfRangeException(nameof(roomId));
        return $"tonga://{roomId.ToString(CultureInfo.InvariantCulture)}/{(spectator ? 1 : 0)}";
    }

    public static bool TryFind(IEnumerable<string> args, out TongaLink link)
    {
        link = null!;
        foreach (var arg in args)
        {
            if (TryParse(arg, out link))
                return true;
        }

        return false;
    }

    public static bool TryFind(IEnumerable<string> args, out string foundText)
    {
        foundText = string.Empty;
        foreach (var arg in args)
        {
            if (TryParse(arg, out var link))
            {
                foundText = link.Raw;
                return true;
            }
        }

        return false;
    }
}
