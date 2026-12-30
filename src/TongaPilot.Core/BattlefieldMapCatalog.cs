namespace TongaPilot.Core;

public enum BattlefieldTeams
{
    UnitedKingdomGermany,
    UnitedStatesGermany,
    UnitedStatesJapan
}

public sealed record BattlefieldMapDefinition(
    string LevelPath, string InternalId, string ChineseName, BattlefieldTeams Teams);

/// <summary>
/// The BFV maps supported by the launcher's fixed map selectors. The list
/// includes the two Battlefield V faction-swap levels as separate choices.
/// </summary>
public static class BattlefieldMapCatalog
{
    private static readonly IReadOnlyList<BattlefieldMapDefinition> Maps = Array.AsReadOnly(new[]
    {
        new BattlefieldMapDefinition("Levels/MP/MP_ArcticFjell/MP_ArcticFjell", "MP_ArcticFjell", "菲耶尔 652", BattlefieldTeams.UnitedKingdomGermany),
        new BattlefieldMapDefinition("Levels/MP/MP_ArcticFjord/MP_ArcticFjord", "MP_ArcticFjord", "纳尔维克", BattlefieldTeams.UnitedKingdomGermany),
        new BattlefieldMapDefinition("Levels/MP/MP_Arras/MP_Arras", "MP_Arras", "阿拉斯", BattlefieldTeams.UnitedKingdomGermany),
        new BattlefieldMapDefinition("Levels/MP/MP_Devastation/MP_Devastation", "MP_Devastation", "荒废之地", BattlefieldTeams.UnitedKingdomGermany),
        new BattlefieldMapDefinition("Levels/MP/MP_Rotterdam/MP_Rotterdam", "MP_Rotterdam", "鹿特丹", BattlefieldTeams.UnitedKingdomGermany),
        new BattlefieldMapDefinition("Levels/MP/MP_Escaut/MP_Escaut", "MP_Escaut", "扭曲钢铁", BattlefieldTeams.UnitedKingdomGermany),
        new BattlefieldMapDefinition("Live/FactionSwap/MP_Escaut_US/MP_Escaut_US", "MP_Escaut_US", "扭曲钢铁", BattlefieldTeams.UnitedStatesGermany),
        new BattlefieldMapDefinition("Levels/MP/MP_Foxhunt/MP_Foxhunt", "MP_Foxhunt", "小型机场", BattlefieldTeams.UnitedKingdomGermany),
        new BattlefieldMapDefinition("Levels/MP/MP_Halfaya/MP_Halfaya", "MP_Halfaya", "岩漠", BattlefieldTeams.UnitedKingdomGermany),
        new BattlefieldMapDefinition("Live/Bunker/Levels/MP/MP_Bunker/MP_Bunker", "MP_Bunker", "地下行动", BattlefieldTeams.UnitedKingdomGermany),
        new BattlefieldMapDefinition("Live/Cairo/Levels/CMP_Libya/MP_Libya", "MP_Libya", "迈尔季营地", BattlefieldTeams.UnitedStatesGermany),
        new BattlefieldMapDefinition("Live/Cairo/Levels/CMP_Norway/MP_Norway", "MP_Norway", "罗弗敦群岛", BattlefieldTeams.UnitedKingdomGermany),
        new BattlefieldMapDefinition("Live/Cairo/Levels/CMP_Provence/MP_Provence", "MP_Provence", "普罗旺斯", BattlefieldTeams.UnitedStatesGermany),
        new BattlefieldMapDefinition("Live/FactionSwap/MP_Hannut_US/MP_Hannut_US", "MP_Hannut_US", "战车风暴", BattlefieldTeams.UnitedStatesGermany),
        new BattlefieldMapDefinition("Season1/Levels/MP/MP_Hannut/MP_Hannut", "MP_Hannut", "战车风暴", BattlefieldTeams.UnitedKingdomGermany),
        new BattlefieldMapDefinition("Live/Greece/Crete/Levels/MP/MP_Crete/MP_Crete", "MP_Crete", "水星", BattlefieldTeams.UnitedKingdomGermany),
        new BattlefieldMapDefinition("Live/Greece/Kalamas/Levels/MP/MP_Kalamas/MP_Kalamas", "MP_Kalamas", "马瑞塔", BattlefieldTeams.UnitedKingdomGermany),
        new BattlefieldMapDefinition("Live/Pacific/Levels/MP/MP_IwoJima/MP_IwoJima", "MP_IwoJima", "硫磺岛", BattlefieldTeams.UnitedStatesJapan),
        new BattlefieldMapDefinition("Live/Pacific/Levels/MP/MP_Jungle/MP_Jungle", "MP_Jungle", "所罗门群岛", BattlefieldTeams.UnitedStatesJapan),
        new BattlefieldMapDefinition("Live/Pacific/Levels/MP/MP_TropicIslands/MP_TropicIslands", "MP_TropicIslands", "太平洋风暴", BattlefieldTeams.UnitedStatesJapan),
        new BattlefieldMapDefinition("Live/Pacific/Levels/MP/MP_WakeIsland/MP_WakeIsland", "MP_WakeIsland", "威克岛", BattlefieldTeams.UnitedStatesJapan),
        new BattlefieldMapDefinition("Live/SandAndSea/Levels/MP_SandAndSea/MP_SandAndSea", "MP_SandAndSea", "艾尔舒丹", BattlefieldTeams.UnitedStatesGermany),
        new BattlefieldMapDefinition("Dakar/Levels/DK_Norway/DK_Norway", "DK_Norway", "半岛", BattlefieldTeams.UnitedStatesGermany),
        new BattlefieldMapDefinition("WeeklyExperiences/Levels/MP/MP_GOps_Chapter2_Arras/MP_GOps_Chapter2_Arras", "MP_GOps_Chapter2_Arras", "阿拉斯", BattlefieldTeams.UnitedKingdomGermany),
        new BattlefieldMapDefinition("WeeklyExperiences/Levels/MP/MP_WE_Grind_ArcticFjord/MP_WE_Grind_ArcticFjord", "MP_WE_Grind_ArcticFjord", "纳尔维克", BattlefieldTeams.UnitedKingdomGermany),
        new BattlefieldMapDefinition("WeeklyExperiences/Levels/MP/MP_WE_Grind_Devastation/MP_WE_Grind_Devastation", "MP_WE_Grind_Devastation", "荒废之地", BattlefieldTeams.UnitedKingdomGermany),
        new BattlefieldMapDefinition("WeeklyExperiences/Levels/MP/MP_WE_Grind_Escaut/MP_WE_Grind_Escaut", "MP_WE_Grind_Escaut", "扭曲钢铁", BattlefieldTeams.UnitedKingdomGermany),
        new BattlefieldMapDefinition("WeeklyExperiences/Levels/MP/MP_WE_Grind_Rotterdam/MP_WE_Grind_Rotterdam", "MP_WE_Grind_Rotterdam", "鹿特丹", BattlefieldTeams.UnitedKingdomGermany),
        new BattlefieldMapDefinition("WeeklyExperiences/Levels/MP/MP_WE_Fortress_Devastation/MP_WE_Fortress_Devastation", "MP_WE_Fortress_Devastation", "荒废之地", BattlefieldTeams.UnitedKingdomGermany),
        new BattlefieldMapDefinition("WeeklyExperiences/Levels/MP/MP_WE_Fortress_Halfaya/MP_WE_Fortress_Halfaya", "MP_WE_Fortress_Halfaya", "岩漠", BattlefieldTeams.UnitedKingdomGermany)
    });

    private static readonly Dictionary<string, BattlefieldMapDefinition> ByPath = Maps
        .ToDictionary(map => map.LevelPath, StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, BattlefieldMapDefinition> ById = Maps
        .ToDictionary(map => map.InternalId, StringComparer.OrdinalIgnoreCase);

    // Directory aliases share titles and artwork, never the list of hostable paths.
    private static readonly Dictionary<string, string> DisplayAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["MP_Narvik"] = "MP_ArcticFjord",
        ["MP_TwistedSteel"] = "MP_Escaut",
        ["MP_AfricanFox"] = "MP_Foxhunt",
        ["MP_Aerodrome"] = "MP_Foxhunt",
        ["MP_Hamada"] = "MP_Halfaya",
        ["MP_Underground"] = "MP_Bunker",
        ["MP_AlMarj"] = "MP_Libya",
        ["MP_Lofoten"] = "MP_Norway",
        ["MP_Panzerstorm"] = "MP_Hannut",
        ["MP_Mercury"] = "MP_Crete",
        ["MP_Marita"] = "MP_Kalamas",
        ["MP_PacificStorm"] = "MP_TropicIslands",
        ["Halvoy"] = "DK_Norway",
    };

    public static IReadOnlyList<BattlefieldMapDefinition> SelectableMaps => Maps;

    public static bool IsSelectablePath(string? levelPath) =>
        !string.IsNullOrWhiteSpace(levelPath) && ByPath.ContainsKey(levelPath.Trim());

    // A saved alias may be migrated to the official path. Never append raw
    // profile values (e.g. a legacy BF1 level) to a fixed selector.
    public static string? ResolveSelection(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        return (ByPath.GetValueOrDefault(value.Trim()) ?? FindForDisplay(value))?.LevelPath;
    }

    public static BattlefieldMapDefinition? FindForDisplay(string? levelPath)
    {
        var value = (levelPath ?? string.Empty).Trim().TrimEnd('/', '\\');
        var separator = Math.Max(value.LastIndexOf('/'), value.LastIndexOf('\\'));
        var internalId = separator >= 0 ? value[(separator + 1)..] : value;
        return ById.GetValueOrDefault(DisplayAliases.GetValueOrDefault(internalId, internalId));
    }

    public static bool TryGetChineseName(string? levelPath, out string chineseName)
    {
        chineseName = FindForDisplay(levelPath)?.ChineseName ?? string.Empty;
        return chineseName.Length != 0;
    }
}
