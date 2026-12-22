using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;

namespace TongaPilot;

internal static class MapCatalog
{
    public static readonly string[] KnownMaps =
    {
        @"Levels/MP/MP_ArcticFjell/MP_ArcticFjell",
        @"Levels/MP/MP_ArcticFjord/MP_ArcticFjord",
        @"Levels/MP/MP_Arras/MP_Arras",
        @"Levels/MP/MP_Devastation/MP_Devastation",
        @"Levels/MP/MP_Rotterdam/MP_Rotterdam",
        @"Levels/MP/MP_Escaut/MP_Escaut",
        @"Levels/MP/MP_Foxhunt/MP_Foxhunt",
        @"Levels/MP/MP_Halfaya/MP_Halfaya",
        @"Levels/MP/MP_Amiens/MP_Amiens",
        @"Live/Bunker/Levels/MP/MP_Bunker/MP_Bunker",
        @"Live/Cairo/Levels/CMP_Libya/MP_Libya",
        @"Live/Cairo/Levels/CMP_Norway/MP_Norway",
        @"Live/Cairo/Levels/CMP_Provence/MP_Provence",
        @"Live/FactionSwap/MP_Hannut_US/MP_Hannut_US",
        @"Live/Greece/Crete/Levels/MP/MP_Crete/MP_Crete",
        @"Live/Pacific/Levels/MP/MP_IwoJima/MP_IwoJima",
        @"Live/Pacific/Levels/MP/MP_Jungle/MP_Jungle",
        @"Live/Pacific/Levels/MP/MP_TropicIslands/MP_TropicIslands",
        @"Live/Pacific/Levels/MP/MP_WakeIsland/MP_WakeIsland",
        @"Live/SandAndSea/Levels/MP_SandAndSea/MP_SandAndSea",
        @"Season1/Levels/MP/MP_Hannut/MP_Hannut",
        @"WeeklyExperiences/Levels/MP/MP_WE_Grind_ArcticFjord/MP_WE_Grind_ArcticFjord",
        @"WeeklyExperiences/Levels/MP/MP_WE_Grind_Rotterdam/MP_WE_Grind_Rotterdam"
    };

    public static readonly string[] KnownModes =
    {
        "Conquest0",
        "Breakthrough0",
        "Rush0",
        "RushLarge0",
        "Frontlines0",
        "FrontlinesMedium0",
        "FinalStand0",
        "FinalStandAlone0",
        "Domination0",
        "TeamDeathMatch0",
        "SquadConquest0",
        "SquadConquestTMNT0",
        "Outpost0",
        "Airborne0"
    };

    // Official Simplified Chinese names from the BFV / EA localization.
    // Matching by the final path component tolerates the different DLC
    // prefixes used by BFV and the public TONGA directory.
    private static readonly Dictionary<string, string> MapNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["MP_ArcticFjell"] = "菲耶尔 652",
        ["MP_ArcticFjord"] = "纳尔维克",
        ["MP_Narvik"] = "纳尔维克",
        ["MP_Arras"] = "阿拉斯",
        ["MP_Devastation"] = "毁灭",
        ["MP_Rotterdam"] = "鹿特丹",
        ["MP_Escaut"] = "钢铁熔炉",
        ["MP_Escaut_US"] = "钢铁熔炉",
        ["MP_TwistedSteel"] = "钢铁熔炉",
        ["MP_Foxhunt"] = "小型飞行场",
        ["MP_AfricanFox"] = "小型飞行场",
        ["MP_Aerodrome"] = "小型飞行场",
        ["MP_Halfaya"] = "岩漠",
        ["MP_Hamada"] = "岩漠",
        ["MP_Amiens"] = "亚眠",
        ["MP_Bunker"] = "地下行动",
        ["MP_Underground"] = "地下行动",
        ["MP_Libya"] = "迈尔季营地",
        ["MP_AlMarj"] = "迈尔季营地",
        ["MP_Norway"] = "罗弗敦群岛",
        ["MP_Lofoten"] = "罗弗敦群岛",
        ["MP_Provence"] = "普罗旺斯",
        ["MP_Hannut"] = "战车风暴",
        ["MP_Hannut_US"] = "战车风暴",
        ["MP_Panzerstorm"] = "战车风暴",
        ["MP_Crete"] = "水星",
        ["MP_Mercury"] = "水星",
        ["MP_Kalamas"] = "玛莉塔",
        ["MP_Marita"] = "玛莉塔",
        ["MP_IwoJima"] = "硫磺岛",
        ["MP_Jungle"] = "所罗门群岛",
        ["MP_TropicIslands"] = "太平洋风暴",
        ["MP_WakeIsland"] = "威克岛",
        ["MP_SandAndSea"] = "艾尔舒丹",
        ["MP_PacificStorm"] = "太平洋风暴",
        ["MP_GOps_Chapter2_Arras"] = "阿拉斯",
        ["MP_WE_Fortress_Devastation"] = "毁灭",
        ["MP_WE_Fortress_Halfaya"] = "岩漠",
        ["MP_WE_Grind_ArcticFjord"] = "纳尔维克",
        ["MP_WE_Grind_Devastation"] = "毁灭",
        ["MP_WE_Grind_Escaut"] = "钢铁熔炉",
        ["MP_WE_Grind_Rotterdam"] = "鹿特丹"
    };

    // Canonical names of the map images embedded from the MARNE/TONGA site
    // (see Assets/maps/SOURCE.md). The alias table mirrors the site's
    // normalization for weekly experiences, regional variants and older
    // internal names used by the public directory.
    private static readonly Dictionary<string, string> ThumbnailKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["DK_Norway"] = "DK_Norway",
        ["MP_ArcticFjell"] = "MP_ArcticFjell",
        ["MP_ArcticFjord"] = "MP_ArcticFjord",
        ["MP_Narvik"] = "MP_ArcticFjord",
        ["MP_Arras"] = "MP_Arras",
        ["MP_GOps_Chapter2_Arras"] = "MP_Arras",
        ["MP_Devastation"] = "MP_Devastation",
        ["MP_WE_Fortress_Devastation"] = "MP_Devastation",
        ["MP_WE_Grind_Devastation"] = "MP_Devastation",
        ["MP_Escaut"] = "MP_Escaut",
        ["MP_Escaut_US"] = "MP_Escaut",
        ["MP_TwistedSteel"] = "MP_Escaut",
        ["MP_WE_Grind_Escaut"] = "MP_Escaut",
        ["MP_Foxhunt"] = "MP_Foxhunt",
        ["MP_AfricanFox"] = "MP_Foxhunt",
        ["MP_Aerodrome"] = "MP_Foxhunt",
        ["MP_Halfaya"] = "MP_Halfaya",
        ["MP_Hamada"] = "MP_Halfaya",
        ["MP_WE_Fortress_Halfaya"] = "MP_Halfaya",
        ["MP_Rotterdam"] = "MP_Rotterdam",
        ["MP_WE_Grind_Rotterdam"] = "MP_Rotterdam",
        ["MP_Bunker"] = "MP_Bunker",
        ["MP_Underground"] = "MP_Bunker",
        ["MP_Libya"] = "MP_Libya",
        ["MP_AlMarj"] = "MP_Libya",
        ["MP_Norway"] = "MP_Norway",
        ["MP_Lofoten"] = "MP_Norway",
        ["MP_Provence"] = "MP_Provence",
        ["MP_Hannut"] = "MP_Hannut",
        ["MP_Hannut_US"] = "MP_Hannut",
        ["MP_Panzerstorm"] = "MP_Hannut",
        ["MP_Crete"] = "MP_Crete",
        ["MP_Mercury"] = "MP_Crete",
        ["MP_Kalamas"] = "MP_Kalamas",
        ["MP_Marita"] = "MP_Kalamas",
        ["MP_IwoJima"] = "MP_IwoJima",
        ["MP_Jungle"] = "MP_Jungle",
        ["MP_TropicIslands"] = "MP_TropicIslands",
        ["MP_PacificStorm"] = "MP_TropicIslands",
        ["MP_WakeIsland"] = "MP_WakeIsland",
        ["MP_SandAndSea"] = "MP_SandAndSea",
        ["MP_WE_Grind_ArcticFjord"] = "MP_ArcticFjord"
    };

    private static readonly Dictionary<string, string> ModeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Conquest0"] = "征服",
        ["ConquestLarge0"] = "征服（大型）",
        ["Breakthrough0"] = "突破",
        ["Rush0"] = "突袭",
        ["RushLarge0"] = "突袭（大型）",
        ["Frontlines0"] = "前线",
        ["FrontlinesMedium0"] = "前线（中型）",
        ["FinalStand0"] = "最后一战",
        ["FinalStandAlone0"] = "最后一战（独立）",
        ["Domination0"] = "抢攻",
        ["TeamDeathMatch0"] = "团队死斗",
        ["SquadConquest0"] = "小队征服",
        ["SquadConquestTMNT0"] = "小队征服（TMNT）",
        ["Outpost0"] = "哨站",
        ["Airborne0"] = "空降"
    };

    public static string DisplayName(string mapPath)
    {
        if (string.IsNullOrWhiteSpace(mapPath))
            return Loc.T("未知地图");

        var segment = LastSegment(mapPath);
        if (MapNames.TryGetValue(segment, out var source))
            return Loc.T(source);

        // Keep unknown maps distinguishable instead of hiding them behind a
        // guessed official name. The host form still shows the raw value in
        // its "will send" hint.
        var fallback = segment;
        if (fallback.StartsWith("CMP_", StringComparison.OrdinalIgnoreCase))
            fallback = fallback[4..];
        else if (fallback.StartsWith("MP_", StringComparison.OrdinalIgnoreCase))
            fallback = fallback[3..];
        return fallback.Replace('_', ' ');
    }

    public static string ChoiceDisplayName(string mapPath)
    {
        var display = DisplayName(mapPath);
        var segment = LastSegment(mapPath);
        if (segment.Contains("WE_Grind", StringComparison.OrdinalIgnoreCase))
            return display + " " + Loc.T("（每周体验）");
        if (segment.EndsWith("_US", StringComparison.OrdinalIgnoreCase))
            return display + " " + Loc.T("（美军）");
        return display;
    }

    public static string ModeDisplayName(string mode)
    {
        if (string.IsNullOrWhiteSpace(mode) || string.Equals(mode.Trim(), "0", StringComparison.Ordinal))
            return Loc.T("未知模式");

        var key = mode.Trim();
        if (ModeNames.TryGetValue(key, out var source))
            return Loc.T(source);
        return key;
    }

    public static MapChoiceItem? FindMapItem(ComboBox combo, string value)
    {
        foreach (var item in combo.Items)
        {
            if (item is MapChoiceItem choice &&
                string.Equals(choice.Value, value, StringComparison.OrdinalIgnoreCase))
                return choice;
        }
        return null;
    }

    public static ModeChoiceItem? FindModeItem(ComboBox combo, string value)
    {
        foreach (var item in combo.Items)
        {
            if (item is ModeChoiceItem choice &&
                string.Equals(choice.Value, value, StringComparison.OrdinalIgnoreCase))
                return choice;
        }
        return null;
    }

    public static string ReadMapValue(ComboBox combo)
    {
        // Fixed-list map selectors keep the internal value on the selected
        // item. The displayed text is localized and may still be the previous
        // language during a language switch, so never parse it back.
        if (combo.DropDownStyle == ComboBoxStyle.DropDownList &&
            combo.SelectedItem is MapChoiceItem fixedChoice)
        {
            return fixedChoice.Value;
        }

        var text = combo.Text.Trim();
        if (text.Length == 0)
            return string.Empty;

        if (combo.SelectedItem is MapChoiceItem selected &&
            string.Equals(selected.ToString(), text, StringComparison.CurrentCultureIgnoreCase))
            return selected.Value;

        foreach (var item in combo.Items)
        {
            if (item is not MapChoiceItem choice)
                continue;
            if (string.Equals(choice.Value, text, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(choice.ToString(), text, StringComparison.CurrentCultureIgnoreCase))
                return choice.Value;
        }

        return text;
    }

    public static string ReadModeValue(ComboBox combo)
    {
        if (combo.DropDownStyle == ComboBoxStyle.DropDownList &&
            combo.SelectedItem is ModeChoiceItem fixedChoice)
        {
            return fixedChoice.Value;
        }

        var text = combo.Text.Trim();
        if (text.Length == 0)
            return string.Empty;

        if (combo.SelectedItem is ModeChoiceItem selected &&
            string.Equals(selected.ToString(), text, StringComparison.CurrentCultureIgnoreCase))
            return selected.Value;

        foreach (var item in combo.Items)
        {
            if (item is not ModeChoiceItem choice)
                continue;
            if (string.Equals(choice.Value, text, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(choice.ToString(), text, StringComparison.CurrentCultureIgnoreCase))
                return choice.Value;
        }

        return text;
    }

    public static MapChoiceItem GetOrAddMapItem(ComboBox combo, string value)
    {
        var existing = FindMapItem(combo, value);
        if (existing is not null)
            return existing;
        var item = new MapChoiceItem(value);
        combo.Items.Add(item);
        return item;
    }

    public static ModeChoiceItem GetOrAddModeItem(ComboBox combo, string value)
    {
        var existing = FindModeItem(combo, value);
        if (existing is not null)
            return existing;
        var item = new ModeChoiceItem(value);
        combo.Items.Add(item);
        return item;
    }

    public static void SelectMapValue(ComboBox combo, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            combo.SelectedIndex = -1;
            combo.Text = string.Empty;
            return;
        }

        var item = GetOrAddMapItem(combo, value);
        SelectItem(combo, item);
    }

    public static void SelectModeValue(ComboBox combo, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            combo.SelectedIndex = -1;
            combo.Text = string.Empty;
            return;
        }

        var item = GetOrAddModeItem(combo, value);
        SelectItem(combo, item);
    }

    private static void SelectItem(ComboBox combo, object item)
    {
        var index = combo.Items.IndexOf(item);
        if (index < 0)
            return;

        if (combo.SelectedIndex == index)
            combo.SelectedIndex = -1;
        combo.SelectedIndex = index;
        UiFactory.ClearComboBoxSelection(combo);
    }

    public static string LastSegment(string mapPath)
    {
        if (string.IsNullOrWhiteSpace(mapPath))
            return string.Empty;
        var normalized = mapPath.Replace('\\', '/').TrimEnd('/');
        var slash = normalized.LastIndexOf('/');
        return slash >= 0 ? normalized[(slash + 1)..] : normalized;
    }

    /// <summary>
    /// Returns the embedded thumbnail key for a map path, or an empty string
    /// when no image is available. Unknown and custom maps use the fallback
    /// tile drawn by <see cref="MapThumbnailCache"/>.
    /// </summary>
    public static string ThumbnailKey(string mapPath)
    {
        var segment = LastSegment(mapPath);
        return !string.IsNullOrEmpty(segment) &&
               ThumbnailKeys.TryGetValue(segment, out var key)
            ? key
            : string.Empty;
    }
}

internal sealed class MapChoiceItem
{
    public MapChoiceItem(string value) => Value = value;

    public string Value { get; }

    public override string ToString() => MapCatalog.ChoiceDisplayName(Value);
}

internal sealed class ModeChoiceItem
{
    public ModeChoiceItem(string value) => Value = value;

    public string Value { get; }

    public override string ToString() => MapCatalog.ModeDisplayName(Value);
}
