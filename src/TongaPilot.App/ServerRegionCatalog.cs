using System;
using System.Collections.Generic;
using TongaPilot.Core;

namespace TongaPilot;

/// <summary>
/// Maps the public directory's region codes/names to launcher-localized
/// display names. Unknown values stay as supplied by the directory.
/// </summary>
internal static class ServerRegionCatalog
{
    private static readonly Dictionary<string, string> SourceByRegion = new(StringComparer.OrdinalIgnoreCase)
    {
        ["OC"] = "大洋洲",
        ["Oceania"] = "大洋洲",
        ["Asia"] = "亚洲",
        ["AS"] = "亚洲",
        ["EU"] = "欧洲",
        ["Europe"] = "欧洲",
        ["NA"] = "北美洲",
        ["North America"] = "北美洲",
        ["SA"] = "南美洲",
        ["South America"] = "南美洲",
        ["AF"] = "非洲",
        ["Africa"] = "非洲",
        ["ME"] = "中东",
        ["Middle East"] = "中东"
    };

    public static string ServerLocation(ServerInfo server) =>
        string.IsNullOrWhiteSpace(server.Region) ? server.Country : server.Region;

    /// <summary>
    /// Stable grouping key/source for filtering; known aliases share one key,
    /// and unknown regions keep their original text.
    /// </summary>
    public static string DisplaySource(string region)
    {
        if (string.IsNullOrWhiteSpace(region))
            return string.Empty;
        var value = region.Trim();
        return SourceByRegion.TryGetValue(value, out var source) ? source : value;
    }

    public static string DisplayName(string region)
    {
        var source = DisplaySource(region);
        return source.Length == 0 ? string.Empty : Loc.T(source);
    }
}
