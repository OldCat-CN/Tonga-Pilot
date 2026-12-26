using System;
using System.Collections.Generic;
using System.Linq;

namespace TongaPilot;

internal enum ServerBadgeTone
{
    Accent,
    Success,
    Warning,
    Danger,
    Muted
}

internal sealed record ServerBadge(string Text, ServerBadgeTone Tone);

internal static class ServerLatencyPresentation
{
    public const string Missing = "—";

    public static (string Text, ServerBadgeTone Tone) Format(int? milliseconds)
    {
        if (milliseconds is not int value)
            return (Missing, ServerBadgeTone.Muted);

        var tone = value < 50
            ? ServerBadgeTone.Success
            : value <= 100
                ? ServerBadgeTone.Warning
                : ServerBadgeTone.Danger;
        return (Loc.F("{0} ms", value), tone);
    }
}

/// <summary>All text and visual data needed to paint one rich server row.</summary>
internal sealed class ServerRowPresentation
{
    public string MapPath { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Subtitle { get; init; } = string.Empty;
    public string MapName { get; init; } = string.Empty;
    public string ModeLine { get; init; } = string.Empty;
    public IReadOnlyList<ServerBadge> Badges { get; init; } = Array.Empty<ServerBadge>();
    public string PlayersPrimary { get; init; } = string.Empty;
    public string PlayersSecondary { get; init; } = string.Empty;
    public string LatencyText { get; init; } = ServerLatencyPresentation.Missing;
    public ServerBadgeTone LatencyTone { get; init; } = ServerBadgeTone.Muted;
    public int? NatType { get; init; }

    /// <summary>
    /// True when every input used by <see cref="ServerListPainter"/> is the
    /// same. Raw directory timestamps, probes and object identities do not
    /// participate, so identical refreshes can skip row invalidation.
    /// </summary>
    public bool HasSameVisuals(ServerRowPresentation other)
    {
        if (ReferenceEquals(this, other))
            return true;
        if (other is null)
            return false;

        return string.Equals(MapPath, other.MapPath, StringComparison.Ordinal) &&
               string.Equals(Title, other.Title, StringComparison.Ordinal) &&
               string.Equals(Subtitle, other.Subtitle, StringComparison.Ordinal) &&
               string.Equals(MapName, other.MapName, StringComparison.Ordinal) &&
               string.Equals(ModeLine, other.ModeLine, StringComparison.Ordinal) &&
               Badges.SequenceEqual(other.Badges) &&
               string.Equals(PlayersPrimary, other.PlayersPrimary, StringComparison.Ordinal) &&
               string.Equals(PlayersSecondary, other.PlayersSecondary, StringComparison.Ordinal) &&
               string.Equals(LatencyText, other.LatencyText, StringComparison.Ordinal) &&
               LatencyTone == other.LatencyTone &&
               NatType == other.NatType;
    }
}
