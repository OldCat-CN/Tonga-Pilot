using System.Drawing;
using TongaPilot.Core;

namespace TongaPilot;

internal readonly record struct TeamFaction(string Code, string NameSource, Color BadgeColor);

/// <summary>
/// The BFV level bundle determines the teams, including the two US variants.
/// Unknown levels use neutral labels.
/// </summary>
internal static class MapFactions
{
    private static readonly TeamFaction UnitedStates = new("US", "美军", Color.FromArgb(54, 104, 168));
    private static readonly TeamFaction UnitedKingdom = new("UK", "英军", Color.FromArgb(78, 88, 128));
    private static readonly TeamFaction Germany = new("DE", "德军", Color.FromArgb(94, 104, 112));
    private static readonly TeamFaction Japan = new("JP", "日军", Color.FromArgb(168, 52, 62));
    private static readonly TeamFaction Allies = new("AL", "同盟国", Color.FromArgb(28, 126, 143));
    private static readonly TeamFaction Axis = new("AX", "轴心国", Color.FromArgb(148, 112, 68));

    public static (TeamFaction Team1, TeamFaction Team2) ForMap(string? level) =>
        BattlefieldMapCatalog.FindForDisplay(level)?.Teams switch
        {
            BattlefieldTeams.UnitedStatesJapan => (UnitedStates, Japan),
            BattlefieldTeams.UnitedStatesGermany => (UnitedStates, Germany),
            BattlefieldTeams.UnitedKingdomGermany => (UnitedKingdom, Germany),
            _ => (Allies, Axis)
        };
}
