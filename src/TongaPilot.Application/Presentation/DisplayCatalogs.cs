using TongaPilot.Core;

namespace TongaPilot.Application.Presentation;

public static class MapCatalog
{
    // Faction-swap and Grand Operations variants keep their own level ids for
    // selection and team metadata, but reuse the base map's artwork.
    private static readonly Dictionary<string, string> ThumbnailAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["MP_Escaut_US"] = "MP_Escaut",
        ["MP_Hannut_US"] = "MP_Hannut",
        ["MP_GOps_Chapter2_Arras"] = "MP_Arras",
        ["MP_WE_Grind_ArcticFjord"] = "MP_ArcticFjord",
        ["MP_WE_Grind_Devastation"] = "MP_Devastation",
        ["MP_WE_Grind_Escaut"] = "MP_Escaut",
        ["MP_WE_Grind_Rotterdam"] = "MP_Rotterdam",
        ["MP_WE_Fortress_Devastation"] = "MP_Devastation",
        ["MP_WE_Fortress_Halfaya"] = "MP_Halfaya"
    };

    public static string DisplayName(string? levelPath)
    {
        if (string.IsNullOrWhiteSpace(levelPath))
            return string.Empty;
        var definition = BattlefieldMapCatalog.FindForDisplay(levelPath);
        if (definition is null)
            return LastSegment(levelPath);
        var display = LauncherLocalization.T(definition.ChineseName);
        var segment = LastSegment(levelPath.Replace('\\', '/'));
        var suffix = segment.Equals("MP_GOps_Chapter2_Arras", StringComparison.OrdinalIgnoreCase)
            ? "（大规模行动）"
            : segment.Contains("WE_Grind", StringComparison.OrdinalIgnoreCase) ||
              segment.Contains("WE_Fortress", StringComparison.OrdinalIgnoreCase)
                ? "（每周体验）"
                : definition.InternalId.EndsWith("_US", StringComparison.OrdinalIgnoreCase)
                    ? "（美军）"
                    : string.Empty;
        return suffix.Length == 0
            ? display
            : display + " " + LauncherLocalization.T(suffix);
    }

    public static string ModeDisplayName(string? modeId)
    {
        if (string.IsNullOrWhiteSpace(modeId))
            return string.Empty;
        var name = BattlefieldModeCatalog.DisplayName(modeId);
        return name.Length == 0 ? modeId : LauncherLocalization.T(name);
    }

    public static string LastSegment(string? value) =>
        string.IsNullOrWhiteSpace(value) ? string.Empty : value.TrimEnd('/').Split('/')[^1];

    public static string ThumbnailAssetName(string? levelPath)
    {
        if (string.IsNullOrWhiteSpace(levelPath))
            return string.Empty;
        var definition = BattlefieldMapCatalog.FindForDisplay(levelPath);
        var id = definition?.InternalId ?? LastSegment(levelPath);
        if (ThumbnailAliases.TryGetValue(id, out var thumbnailId))
            id = thumbnailId;
        return id + ".jpg";
    }
}

public static class ServerRegionCatalog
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
        return source.Length == 0 ? string.Empty : LauncherLocalization.T(source);
    }
}

public enum ServerBadgeTone
{
    Accent,
    Success,
    Warning,
    Danger,
    Muted
}

public sealed record ServerBadge(string Text, ServerBadgeTone Tone);

public static class ServerLatencyPresentation
{
    public const string Missing = "—";

    public static (string Text, ServerBadgeTone Tone) Format(int? milliseconds)
    {
        if (milliseconds is not int value)
            return (Missing, ServerBadgeTone.Muted);
        var tone = value < 50
            ? ServerBadgeTone.Success
            : value <= 100 ? ServerBadgeTone.Warning : ServerBadgeTone.Danger;
        return (LauncherLocalization.F("{0} ms", value), tone);
    }
}

public sealed record ServerNatSignal(int Bars, ServerBadgeTone Tone);

/// <summary>
/// Maps the server directory's natType to the original launcher's signal-bar
/// display: 0/1 is three success bars, 2 is two warning bars and 3 is one
/// danger bar. Unknown values stay missing instead of exposing the raw code.
/// </summary>
public static class ServerNatPresentation
{
    public const string Missing = ServerLatencyPresentation.Missing;

    public static ServerNatSignal? For(int? natType) =>
        natType switch
        {
            0 or 1 => new ServerNatSignal(3, ServerBadgeTone.Success),
            2 => new ServerNatSignal(2, ServerBadgeTone.Warning),
            3 => new ServerNatSignal(1, ServerBadgeTone.Danger),
            _ => null
        };
}

public static class ServerRowPresentation
{
    public static string Title(ServerInfo server) =>
        string.IsNullOrWhiteSpace(server.Name) ? $"#{server.Id}" : server.Name;

    public static string Subtitle(ServerInfo server)
    {
        var location = ServerRegionCatalog.DisplayName(ServerRegionCatalog.ServerLocation(server));
        return location.Length == 0 ? $"#{server.Id}" : LauncherLocalization.F("地区: {0} · #{1}", location, server.Id);
    }

    public static IReadOnlyList<ServerBadge> Badges(ServerInfo server)
    {
        var badges = new List<ServerBadge>();
        var full = server.MaxPlayers > 0 && server.CurrentPlayers >= server.MaxPlayers;
        badges.Add(full
            ? new ServerBadge(LauncherLocalization.T("已满"), ServerBadgeTone.Warning)
            : new ServerBadge(LauncherLocalization.T("可加入"), ServerBadgeTone.Success));
        if (server.Password)
            badges.Add(new ServerBadge(LauncherLocalization.T("密码"), ServerBadgeTone.Warning));
        if (server.IsModded)
            badges.Add(new ServerBadge(LauncherLocalization.T("Mod"), ServerBadgeTone.Muted));
        if (server.NeedSameMods)
            badges.Add(new ServerBadge(LauncherLocalization.T("需相同Mod"), ServerBadgeTone.Warning));
        if (server.AllowMoreMods)
            badges.Add(new ServerBadge(LauncherLocalization.T("允许更多Mod"), ServerBadgeTone.Muted));
        if (server.IsProxied)
            badges.Add(new ServerBadge(LauncherLocalization.T("代理"), ServerBadgeTone.Accent));
        return badges;
    }

    public static string PlayersPrimary(ServerInfo server) =>
        $"{server.CurrentPlayers}/{server.MaxPlayers}";

    public static string PlayersSecondary(ServerInfo server) =>
        LauncherLocalization.F("Bot {0} · 旁观 {1}", server.BotCount, server.CurrentSpectators);

    public static string ModeLine(ServerInfo server)
    {
        var mode = MapCatalog.ModeDisplayName(server.GameMode);
        var hz = ServerRefreshRate.GetDisplayHertz(server.TickRate);
        return hz is int value && mode.Length > 0
            ? $"{mode} · {value} Hz"
            : mode.Length > 0 ? mode : server.GameMode;
    }
}

public static class MapFactions
{
    /// <summary>
    /// Turns a numeric BFFactionId reported by the runtime into a country label.
    /// Team 1 and Team 2 are not fixed to one side of the war, so the level name
    /// must never be used to guess this mapping. Unknown or missing ids fall back
    /// to the neutral team number.
    /// </summary>
    public static string FactionName(int? factionId, int teamId)
    {
        var faction = factionId switch
        {
            1 => "日军",
            2 => "英军",
            3 => "德军",
            4 or 5 => "美军",
            _ => null
        };
        return faction is null ? TeamName(teamId) : LauncherLocalization.T(faction);
    }

    /// <summary>
    /// Team selector labels for the add/remove Bot dialogs: balance plus the
    /// two current factions. Missing or unknown ids fall back to neutral team
    /// numbers, and identical labels (for example both ids map to the same
    /// country) also fall back so every option remains unambiguous.
    /// </summary>
    public static IReadOnlyList<string> BotTeamOptionNames(int? team1FactionId, int? team2FactionId)
    {
        var team1 = FactionName(team1FactionId, 1);
        var team2 = FactionName(team2FactionId, 2);
        if (string.Equals(team1, team2, StringComparison.Ordinal))
        {
            team1 = TeamName(1);
            team2 = TeamName(2);
        }
        return new[]
        {
            LauncherLocalization.T("均衡分配"),
            team1,
            team2
        };
    }

    /// <summary>
    /// Returns the embedded flag asset for a recognized runtime faction id.
    /// Missing or unknown ids have no national flag and use the neutral
    /// placeholder in the host roster panel instead.
    /// </summary>
    public static string? FactionFlagAssetName(int? factionId) => factionId switch
    {
        1 => "faction-jp.png",
        2 => "faction-uk.png",
        3 => "faction-de.png",
        4 or 5 => "faction-us.png",
        _ => null
    };

    public static string TeamName(int teamId) => teamId switch
    {
        1 => LauncherLocalization.T("队伍 1"),
        2 => LauncherLocalization.T("队伍 2"),
        _ => LauncherLocalization.T("未知")
    };
}

public sealed record MapChoice(string? Value, string Display)
{
    public override string ToString() => Display;
}

public static class MapChoices
{
    public static IReadOnlyList<MapChoice> Groups()
    {
        var result = new List<MapChoice>();
        for (var i = 0; i < BattlefieldModeCatalog.Groups.Count; i++)
        {
            var group = BattlefieldModeCatalog.Groups[i];
            result.Add(new MapChoice(i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                LauncherLocalization.T(group.ChineseName)));
        }
        return result;
    }

    public static IReadOnlyList<MapChoice> ModesForGroup(int groupIndex)
    {
        if (groupIndex < 0 || groupIndex >= BattlefieldModeCatalog.Groups.Count)
            return Array.Empty<MapChoice>();
        var group = BattlefieldModeCatalog.Groups[groupIndex];
        var groupLabel = LauncherLocalization.T(group.ChineseName);
        return group.Modes
            .Select(mode =>
            {
                var label = ModeLabel(mode);
                return new MapChoice(
                    mode.ModeId,
                    string.Equals(label, groupLabel, StringComparison.Ordinal) ? "——" : label);
            })
            .ToList();
    }

    public static IReadOnlyList<MapChoice> MapsForMode(string? modeId) =>
        BattlefieldModeCatalog.MapsForMode(modeId)
            .Select(map => new MapChoice(map.LevelPath, MapCatalog.DisplayName(map.LevelPath)))
            .ToList();

    public static int GroupIndexForMode(string? modeId)
    {
        for (var i = 0; i < BattlefieldModeCatalog.Groups.Count; i++)
        {
            if (BattlefieldModeCatalog.Groups[i].Modes.Any(mode =>
                    string.Equals(mode.ModeId, modeId, StringComparison.OrdinalIgnoreCase)))
                return i;
        }
        return 0;
    }

    private static string ModeLabel(BattlefieldModeDefinition mode) =>
        LauncherLocalization.T(mode.ChineseName);
}
