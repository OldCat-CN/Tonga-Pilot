using System;
using TongaPilot.Core;

namespace TongaPilot;

internal static class MapCatalog
{
    public static readonly string[] KnownMaps = BattlefieldMapCatalog.SelectableMaps
        .Select(map => map.LevelPath)
        .ToArray();

    public static string DisplayName(string mapPath)
    {
        if (string.IsNullOrWhiteSpace(mapPath))
            return Loc.T("未知地图");

        var segment = LastSegment(mapPath);
        if (BattlefieldMapCatalog.TryGetChineseName(mapPath, out var officialSource))
            return Loc.T(officialSource);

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
        if (segment.Equals("MP_GOps_Chapter2_Arras", StringComparison.OrdinalIgnoreCase))
            return display + " " + Loc.T("（大规模行动）");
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

        var id = BattlefieldModeCatalog.Find(mode)?.ModeId;
        if (id is "FrontlinesMedium0" or "Frontlines0")
            return Loc.F("前线（{0} 人）", id == "FrontlinesMedium0" ? 32 : 64);

        var source = BattlefieldModeCatalog.DisplayName(mode);
        return source.Length == 0 ? mode.Trim() : Loc.T(source);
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
        if (segment.Equals("DK_Norway", StringComparison.OrdinalIgnoreCase))
            return "DK_Norway";

        return BattlefieldMapCatalog.FindForDisplay(segment)?.InternalId switch
        {
            "MP_GOps_Chapter2_Arras" => "MP_Arras",
            "MP_Escaut_US" => "MP_Escaut",
            "MP_Hannut_US" => "MP_Hannut",
            var id => id ?? string.Empty
        };
    }
}

internal sealed class MapChoiceItem
{
    public MapChoiceItem(string value) => Value = value;

    public string Value { get; }

    public override string ToString() => MapCatalog.ChoiceDisplayName(Value);
}
