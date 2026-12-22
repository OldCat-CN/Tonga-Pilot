using System;
using System.Collections.Generic;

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
}
