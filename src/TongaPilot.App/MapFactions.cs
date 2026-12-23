using System;
using System.Collections.Generic;
using System.Drawing;

namespace TongaPilot;

internal readonly record struct TeamFaction(string Code, string NameSource, Color BadgeColor);

/// <summary>
/// Maps a BFV level and mode to the two factions that fight on it. Team 1 is
/// the Allied team and team 2 is the Axis team, matching the runtime's team
/// IDs. Unknown maps fall back to generic Allied/Axis labels rather than
/// guessing. Twisted Steel and Panzerstorm use the US in standard modes but
/// keep the UK in Grand Operations.
/// </summary>
internal static class MapFactions
{
    private static readonly TeamFaction UnitedStates = new("US", "美军", Color.FromArgb(54, 104, 168));
    private static readonly TeamFaction UnitedKingdom = new("UK", "英军", Color.FromArgb(78, 88, 128));
    private static readonly TeamFaction Germany = new("DE", "德军", Color.FromArgb(94, 104, 112));
    private static readonly TeamFaction Japan = new("JP", "日军", Color.FromArgb(168, 52, 62));
    private static readonly TeamFaction Allies = new("AL", "同盟国", Color.FromArgb(28, 126, 143));
    private static readonly TeamFaction Axis = new("AX", "轴心国", Color.FromArgb(148, 112, 68));

    private static readonly HashSet<string> PacificMaps = new(StringComparer.OrdinalIgnoreCase)
    {
        "MP_IwoJima", "MP_TropicIslands", "MP_WakeIsland", "MP_PacificStorm"
    };

    private static readonly HashSet<string> UnitedStatesMaps = new(StringComparer.OrdinalIgnoreCase)
    {
        "MP_SandAndSea", "MP_Provence", "MP_Libya", "MP_Hannut_US", "MP_Escaut_US", "MP_Escaut", "MP_Hannut"
    };

    private static readonly HashSet<string> UnitedKingdomMaps = new(StringComparer.OrdinalIgnoreCase)
    {
        "MP_ArcticFjell", "MP_ArcticFjord", "MP_Narvik", "MP_Arras", "MP_Devastation",
        "MP_Rotterdam", "MP_Foxhunt", "MP_AfricanFox", "MP_Aerodrome", "MP_Halfaya",
        "MP_Hamada", "MP_Norway", "MP_Lofoten", "MP_Crete", "MP_Mercury",
        "MP_Kalamas", "MP_Marita", "MP_Bunker", "MP_Underground"
    };

    public static (TeamFaction Team1, TeamFaction Team2) ForMap(string? level, string? mode = null)
    {
        var suffix = MapCatalog.LastSegment(level ?? string.Empty);
        if (suffix.StartsWith("MP_WE_Grind_", StringComparison.OrdinalIgnoreCase))
            suffix = "MP_" + suffix["MP_WE_Grind_".Length..];

        if (PacificMaps.Contains(suffix))
            return (UnitedStates, Japan);

        var grandOperations = !string.IsNullOrWhiteSpace(mode) &&
                              mode.Contains("GrandOperations", StringComparison.OrdinalIgnoreCase);
        if (grandOperations &&
            (suffix.Equals("MP_Escaut", StringComparison.OrdinalIgnoreCase) ||
             suffix.Equals("MP_Hannut", StringComparison.OrdinalIgnoreCase)))
        {
            return (UnitedKingdom, Germany);
        }

        if (UnitedStatesMaps.Contains(suffix))
            return (UnitedStates, Germany);
        if (UnitedKingdomMaps.Contains(suffix))
            return (UnitedKingdom, Germany);
        return (Allies, Axis);
    }
}
