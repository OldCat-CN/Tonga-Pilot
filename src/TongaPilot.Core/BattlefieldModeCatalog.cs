namespace TongaPilot.Core;

/// <summary>
/// Battlefield V game modes and the levels that ship with each mode.
/// The identifiers are the values accepted by the TONGA host command. The
/// catalog is intentionally kept in Core so room setup and map rotation use
/// the same mode-first validation rules.
/// </summary>
public sealed record BattlefieldModeDefinition(
    string ModeId,
    string ChineseName,
    IReadOnlySet<string> MapIds)
{
    public bool SupportsMap(BattlefieldMapDefinition map) =>
        MapIds.Contains(map.InternalId);
}

public static class BattlefieldModeCatalog
{
    private static readonly string[] AllRegularMaps =
    {
        "MP_ArcticFjell", "MP_ArcticFjord", "MP_Arras", "MP_Devastation",
        "MP_Rotterdam", "MP_Escaut", "MP_Escaut_US", "MP_Foxhunt", "MP_Halfaya",
        "MP_Bunker", "MP_Libya", "MP_Norway", "MP_Provence", "MP_Hannut",
        "MP_Hannut_US", "MP_Crete", "MP_Kalamas", "MP_IwoJima", "MP_Jungle",
        "MP_TropicIslands", "MP_WakeIsland", "MP_SandAndSea"
    };

    private static readonly string[] RushMaps =
    {
        "MP_ArcticFjord", "MP_Devastation", "MP_Escaut", "MP_Escaut_US",
        "MP_Rotterdam", "MP_Bunker", "MP_Crete", "MP_WakeIsland"
    };

    private static readonly string[] FrontlinesMediumMaps = AllRegularMaps
        .Where(id => !id.Equals("MP_ArcticFjell", StringComparison.OrdinalIgnoreCase) &&
                     !id.Equals("MP_Hannut", StringComparison.OrdinalIgnoreCase) &&
                     !id.Equals("MP_Hannut_US", StringComparison.OrdinalIgnoreCase))
        .ToArray();

    private static readonly string[] FrontlinesMaps =
    {
        "MP_Arras", "MP_Devastation", "MP_Kalamas"
    };

    private static readonly string[] FinalStandMaps =
    {
        "MP_ArcticFjell", "MP_Arras", "MP_Devastation", "MP_Foxhunt"
    };

    private static readonly string[] SquadConquestMaps =
    {
        "MP_ArcticFjell", "MP_ArcticFjord", "MP_Arras", "MP_Devastation",
        "MP_Rotterdam", "MP_Escaut", "MP_Escaut_US", "MP_Foxhunt", "MP_Halfaya",
        "MP_Bunker", "MP_Libya", "MP_Norway", "MP_Provence", "MP_Crete",
        "MP_Kalamas", "MP_IwoJima", "MP_Jungle", "MP_TropicIslands",
        "MP_WakeIsland", "MP_SandAndSea"
    };

    private static readonly string[] OutpostMaps =
    {
        "MP_ArcticFjord", "MP_Arras", "MP_Devastation", "MP_Escaut", "MP_Escaut_US",
        "MP_Halfaya", "MP_Libya", "MP_Provence", "MP_Hannut", "MP_Hannut_US",
        "MP_Kalamas", "MP_IwoJima", "MP_Jungle", "MP_TropicIslands", "MP_WakeIsland",
        "MP_SandAndSea"
    };

    private static readonly string[] AirborneMaps =
    {
        "MP_ArcticFjord", "MP_Rotterdam", "MP_Halfaya", "MP_Hannut", "MP_Hannut_US",
        "MP_Arras", "MP_Devastation", "MP_Crete", "MP_Kalamas", "MP_IwoJima",
        "MP_TropicIslands", "MP_WakeIsland"
    };

    private static readonly IReadOnlyList<BattlefieldModeDefinition> Modes =
        Array.AsReadOnly(new[]
        {
            Create("Conquest0", "征服", AllRegularMaps),
            Create("Breakthrough0", "突破", AllRegularMaps),
            Create("Rush0", "突袭", RushMaps),
            Create("RushLarge0", "突袭（大型）", RushMaps),
            Create("Frontlines0", "前线", FrontlinesMaps),
            Create("FrontlinesMedium0", "前线（中型）", FrontlinesMediumMaps),
            Create("FinalStand0", "最后一战", FinalStandMaps),
            Create("FinalStandAlone0", "最后一战（独立）", FinalStandMaps),
            Create("Domination0", "抢攻", AllRegularMaps),
            Create("TeamDeathMatch0", "团队死斗", AllRegularMaps),
            Create("SquadConquest0", "小队征服", SquadConquestMaps),
            Create("SquadConquestTMNT0", "小队征服（锦标赛）", SquadConquestMaps),
            Create("Outpost0", "哨站", OutpostMaps),
            Create("Airborne0", "空降", AirborneMaps),
            Create("DakarDuo0", "火风暴（双人）", new[] { "DK_Norway" }),
            Create("DakarSolo0", "火风暴（单人）", new[] { "DK_Norway" }),
            Create("DakarSquad0", "火风暴（小队）", new[] { "DK_Norway" })
        });

    private static readonly Dictionary<string, BattlefieldModeDefinition> ById =
        Modes.ToDictionary(mode => mode.ModeId, StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<BattlefieldModeDefinition> SelectableModes => Modes;

    public static bool IsSelectableMode(string? mode) =>
        !string.IsNullOrWhiteSpace(mode) && ById.ContainsKey(mode.Trim());

    public static BattlefieldModeDefinition? Find(string? mode)
    {
        if (string.IsNullOrWhiteSpace(mode))
            return null;
        return ById.GetValueOrDefault(mode.Trim());
    }

    public static string DisplayName(string? mode)
    {
        return Find(mode)?.ChineseName ?? string.Empty;
    }

    public static IReadOnlyList<BattlefieldMapDefinition> MapsForMode(string? mode)
    {
        var definition = Find(mode);
        if (definition is null)
            return Array.Empty<BattlefieldMapDefinition>();

        return BattlefieldMapCatalog.SelectableMaps
            .Where(definition.SupportsMap)
            .ToArray();
    }

    public static bool IsCompatible(string? mapPath, string? mode)
    {
        var map = BattlefieldMapCatalog.FindForDisplay(mapPath);
        var definition = Find(mode);
        return map is not null && definition is not null && definition.SupportsMap(map);
    }

    private static BattlefieldModeDefinition Create(
        string modeId,
        string chineseName,
        IEnumerable<string> mapIds)
    {
        return new BattlefieldModeDefinition(
            modeId,
            chineseName,
            new HashSet<string>(mapIds, StringComparer.OrdinalIgnoreCase));
    }
}
