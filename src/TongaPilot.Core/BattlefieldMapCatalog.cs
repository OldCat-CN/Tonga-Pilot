namespace TongaPilot.Core;

public sealed record BattlefieldMapDefinition(string LevelPath, string InternalId, string ChineseName);

/// <summary>
/// The BFV maps supported by the launcher's fixed map selectors. The list
/// includes the two Battlefield V faction-swap levels as separate choices.
/// </summary>
public static class BattlefieldMapCatalog
{
    private static readonly IReadOnlyList<BattlefieldMapDefinition> Maps = Array.AsReadOnly(new[]
    {
        new BattlefieldMapDefinition("Levels/MP/MP_ArcticFjell/MP_ArcticFjell", "MP_ArcticFjell", "菲耶尔 652"),
        new BattlefieldMapDefinition("Levels/MP/MP_ArcticFjord/MP_ArcticFjord", "MP_ArcticFjord", "纳尔维克"),
        new BattlefieldMapDefinition("Levels/MP/MP_Arras/MP_Arras", "MP_Arras", "阿拉斯"),
        new BattlefieldMapDefinition("Levels/MP/MP_Devastation/MP_Devastation", "MP_Devastation", "毁灭"),
        new BattlefieldMapDefinition("Levels/MP/MP_Rotterdam/MP_Rotterdam", "MP_Rotterdam", "鹿特丹"),
        new BattlefieldMapDefinition("Levels/MP/MP_Escaut/MP_Escaut", "MP_Escaut", "钢铁熔炉"),
        new BattlefieldMapDefinition("Live/FactionSwap/MP_Escaut_US/MP_Escaut_US", "MP_Escaut_US", "钢铁熔炉"),
        new BattlefieldMapDefinition("Levels/MP/MP_Foxhunt/MP_Foxhunt", "MP_Foxhunt", "小型飞行场"),
        new BattlefieldMapDefinition("Levels/MP/MP_Halfaya/MP_Halfaya", "MP_Halfaya", "岩漠"),
        new BattlefieldMapDefinition("Live/Bunker/Levels/MP/MP_Bunker/MP_Bunker", "MP_Bunker", "地下行动"),
        new BattlefieldMapDefinition("Live/Cairo/Levels/CMP_Libya/MP_Libya", "MP_Libya", "迈尔季营地"),
        new BattlefieldMapDefinition("Live/Cairo/Levels/CMP_Norway/MP_Norway", "MP_Norway", "罗弗敦群岛"),
        new BattlefieldMapDefinition("Live/Cairo/Levels/CMP_Provence/MP_Provence", "MP_Provence", "普罗旺斯"),
        new BattlefieldMapDefinition("Live/FactionSwap/MP_Hannut_US/MP_Hannut_US", "MP_Hannut_US", "战车风暴"),
        new BattlefieldMapDefinition("Season1/Levels/MP/MP_Hannut/MP_Hannut", "MP_Hannut", "战车风暴"),
        new BattlefieldMapDefinition("Live/Greece/Crete/Levels/MP/MP_Crete/MP_Crete", "MP_Crete", "水星"),
        new BattlefieldMapDefinition("Live/Greece/Kalamas/Levels/MP/MP_Kalamas/MP_Kalamas", "MP_Kalamas", "玛莉塔"),
        new BattlefieldMapDefinition("Live/Pacific/Levels/MP/MP_IwoJima/MP_IwoJima", "MP_IwoJima", "硫磺岛"),
        new BattlefieldMapDefinition("Live/Pacific/Levels/MP/MP_Jungle/MP_Jungle", "MP_Jungle", "所罗门群岛"),
        new BattlefieldMapDefinition("Live/Pacific/Levels/MP/MP_TropicIslands/MP_TropicIslands", "MP_TropicIslands", "太平洋风暴"),
        new BattlefieldMapDefinition("Live/Pacific/Levels/MP/MP_WakeIsland/MP_WakeIsland", "MP_WakeIsland", "威克岛"),
        new BattlefieldMapDefinition("Live/SandAndSea/Levels/MP_SandAndSea/MP_SandAndSea", "MP_SandAndSea", "艾尔舒丹")
    });

    private static readonly HashSet<string> SelectablePaths = Maps
        .Select(map => map.LevelPath)
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, string> ChineseNames = Maps
        .ToDictionary(map => map.InternalId, map => map.ChineseName, StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<BattlefieldMapDefinition> SelectableMaps => Maps;

    public static bool IsSelectablePath(string? levelPath) =>
        !string.IsNullOrWhiteSpace(levelPath) && SelectablePaths.Contains(levelPath.Trim());

    public static bool TryGetChineseName(string? levelPath, out string chineseName)
    {
        var value = (levelPath ?? string.Empty).Trim().TrimEnd('/', '\\');
        var separator = Math.Max(value.LastIndexOf('/'), value.LastIndexOf('\\'));
        var internalId = separator >= 0 ? value[(separator + 1)..] : value;
        return ChineseNames.TryGetValue(internalId, out chineseName!);
    }
}
