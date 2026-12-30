using System.Collections.Frozen;

namespace TongaPilot.Core;

public sealed record BattlefieldModeDefinition(
    string ModeId,
    string ChineseName,
    IReadOnlySet<string> MapIds)
{
    public bool SupportsMap(BattlefieldMapDefinition map) =>
        MapIds.Contains(map.InternalId);
}

public sealed record BattlefieldModeGroup(string ChineseName, IReadOnlyList<BattlefieldModeDefinition> Modes);

public static class BattlefieldModeCatalog
{
    // LevelDescriptionAsset -> InclusionCategories[GameMode], restricted to
    // room levels and mode identifiers also present in the bundled runtime.
    private static readonly string[] RegularMaps =
    {
        "MP_ArcticFjell", "MP_ArcticFjord", "MP_Arras", "MP_Devastation",
        "MP_Rotterdam", "MP_Escaut", "MP_Escaut_US", "MP_Foxhunt", "MP_Halfaya",
        "MP_Bunker", "MP_Libya", "MP_Norway", "MP_Provence", "MP_Hannut",
        "MP_Hannut_US", "MP_Crete", "MP_Kalamas", "MP_IwoJima", "MP_Jungle",
        "MP_TropicIslands", "MP_WakeIsland", "MP_SandAndSea"
    };

    private static readonly string[] LargeMaps = RegularMaps.Where(id => id != "MP_Norway").ToArray();
    private const string OperationArras = "MP_GOps_Chapter2_Arras";
    private static readonly string[] GrindMaps =
    {
        "MP_WE_Grind_ArcticFjord", "MP_WE_Grind_Devastation",
        "MP_WE_Grind_Escaut", "MP_WE_Grind_Rotterdam"
    };
    private static readonly string[] FortressMaps =
    {
        "MP_WE_Fortress_Devastation", "MP_WE_Fortress_Halfaya"
    };

    // GrandOperation is an OverallGameMode. A single round needs a concrete
    // GameMode, so a group name is never used as the host or rotation ID.
    public static IReadOnlyList<BattlefieldModeGroup> Groups { get; } = Array.AsReadOnly(new[]
    {
        Group("大规模行动",
            Mode("Airborne0", "空降", "MP_ArcticFjord", "MP_Rotterdam", "MP_Escaut", "MP_Escaut_US",
                "MP_Halfaya", "MP_Hannut", "MP_Hannut_US"),
            Mode("FinalStand0", "最终之战", "MP_ArcticFjell", "MP_Arras", "MP_Devastation",
                "MP_Foxhunt", "MP_Crete", OperationArras),
            Mode("FinalStandAlone0", "最终孤战", "MP_ArcticFjell", "MP_Arras", "MP_Devastation", "MP_Foxhunt")),
        Group("前哨", Mode("Outpost0", "前哨", "MP_Arras", "MP_Escaut", "MP_Escaut_US",
            "MP_Foxhunt", "MP_Crete", "MP_IwoJima", "MP_TropicIslands")),
        Group("前线",
            Mode("FrontlinesMedium0", "前线（中型）", "MP_ArcticFjord", "MP_Arras", "MP_Devastation",
                "MP_Rotterdam", "MP_Escaut", "MP_Escaut_US", "MP_Foxhunt", "MP_Halfaya",
                "MP_Crete", "MP_Kalamas", "MP_SandAndSea"),
            Mode("Frontlines0", "前线", "MP_Arras", "MP_Devastation", "MP_Kalamas")),
        Group("抢攻", Mode("Domination0", "抢攻", "MP_ArcticFjell", "MP_ArcticFjord", "MP_Arras",
            "MP_Devastation", "MP_Rotterdam", "MP_Escaut", "MP_Escaut_US", "MP_Foxhunt", "MP_Halfaya",
            "MP_Libya", "MP_Norway", "MP_Provence", "MP_Hannut", "MP_Hannut_US", "MP_Crete", "MP_Kalamas")),
        Group("突破模式", Mode("Breakthrough0", "突破模式", LargeMaps.Concat(FortressMaps).ToArray())),
        Group("突袭",
            Mode("Rush0", "突袭", "MP_ArcticFjord", "MP_Devastation", "MP_Escaut", "MP_Escaut_US",
                "MP_Rotterdam", "MP_Bunker", "MP_Crete", "MP_WakeIsland", OperationArras),
            Mode("RushLarge0", "突袭模式（大型）", OperationArras)),
        Group("团队死斗", Mode("TeamDeathMatch0", "团队死斗", RegularMaps)),
        Group("小队征服",
            Mode("SquadConquest0", "小队征服", "MP_ArcticFjell", "MP_ArcticFjord", "MP_Arras",
                "MP_Devastation", "MP_Rotterdam", "MP_Halfaya", "MP_Bunker", "MP_Libya", "MP_Norway",
                "MP_Provence", "MP_Crete", "MP_Kalamas", "MP_IwoJima", "MP_Jungle", "MP_TropicIslands",
                "MP_WakeIsland", "MP_SandAndSea"),
            Mode("SquadConquestTMNT0", "小队征服锦标赛", "MP_Arras", "MP_Halfaya", "MP_Rotterdam")),
        Group("征服", Mode("Conquest0", "征服", LargeMaps.Concat(GrindMaps).ToArray())),
        Group("火线风暴",
            Mode("DakarSquad0", "火线风暴（小队）", "DK_Norway"),
            Mode("DakarSolo0", "火线风暴（单人）", "DK_Norway"),
            Mode("DakarDuo0", "火线风暴（双人）", "DK_Norway"))
    });

    public static IReadOnlyList<BattlefieldModeDefinition> SelectableModes { get; } =
        Array.AsReadOnly(Groups.SelectMany(group => group.Modes).ToArray());

    private static readonly FrozenDictionary<string, BattlefieldModeDefinition> ById =
        SelectableModes.ToFrozenDictionary(mode => mode.ModeId, StringComparer.OrdinalIgnoreCase);

    public static BattlefieldModeDefinition? Find(string? mode) =>
        mode is null ? null : ById.GetValueOrDefault(mode.Trim());

    public static bool IsSelectableMode(string? mode) => Find(mode) is not null;

    public static string DisplayName(string? mode) => Find(mode)?.ChineseName ?? string.Empty;

    public static IReadOnlyList<BattlefieldMapDefinition> MapsForMode(string? mode) =>
        Find(mode) is { } definition
            ? BattlefieldMapCatalog.SelectableMaps.Where(definition.SupportsMap).ToArray()
            : Array.Empty<BattlefieldMapDefinition>();

    public static bool IsCompatible(string? mapPath, string? mode) =>
        BattlefieldMapCatalog.IsSelectablePath(mapPath) &&
        BattlefieldMapCatalog.FindForDisplay(mapPath) is { } map &&
        Find(mode)?.SupportsMap(map) == true;

    public static string? ResolveMap(string? mode, string? preferredMap)
    {
        var path = BattlefieldMapCatalog.ResolveSelection(preferredMap);
        return IsCompatible(path, mode) ? path : MapsForMode(mode).FirstOrDefault()?.LevelPath;
    }

    private static BattlefieldModeGroup Group(string name, params BattlefieldModeDefinition[] modes) =>
        new(name, Array.AsReadOnly(modes));

    private static BattlefieldModeDefinition Mode(string id, string name, params string[] mapIds) =>
        new(id, name, mapIds.ToFrozenSet(StringComparer.OrdinalIgnoreCase));
}
