using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace TongaPilot.Core;

public enum ServerSettingGroup
{
    Advanced,
    Rules,
    Weapons,
    Vehicles,
    Classes
}

public enum ServerSettingValueKind
{
    Boolean,
    Percent,
    PercentFactor
}

/// <summary>
/// One entry in the original TONGA 41-item server-settings surface. Runtime
/// fields use the UI-facing names exposed by TONGA's structured settings
/// object; raw keys use the ServerSettings.txt spelling.
/// </summary>
public sealed class ServerSettingDefinition
{
    public ServerSettingDefinition(
        string key,
        ServerSettingGroup group,
        string label,
        ServerSettingValueKind kind,
        string runtimeGroup,
        string runtimeField,
        bool isInverted = false,
        bool polarityUnverified = false,
        bool isExperimental = false,
        bool defaultBoolean = false,
        int defaultPercent = 100)
    {
        Key = key;
        Group = group;
        Label = label;
        Kind = kind;
        RuntimeGroup = runtimeGroup;
        RuntimeField = runtimeField;
        IsInverted = isInverted;
        PolarityUnverified = polarityUnverified;
        IsExperimental = isExperimental;
        DefaultBoolean = defaultBoolean;
        DefaultPercent = defaultPercent;
    }

    public string Key { get; }
    public ServerSettingGroup Group { get; }
    public string Label { get; }
    public ServerSettingValueKind Kind { get; }
    public string RuntimeGroup { get; }
    public string RuntimeField { get; }
    public bool IsInverted { get; }
    public bool PolarityUnverified { get; }
    public bool IsExperimental { get; }
    public bool DefaultBoolean { get; }
    public int DefaultPercent { get; }

    public string RuntimeKey => RuntimeGroup + "/" + RuntimeField;
}

public static class ServerSettingsCatalog
{
    public const string TicketCountScaleKey = "SyncedBFSettings.TicketCountScale";
    public const string RoundTimeLimitKey = "SyncedBFSettings.RoundTimeLimit";
    public const string SoldierRespawnTimeScaleKey = "Server.SoldierRespawnTimeScale";
    public const string VehicleRespawnTimeScaleKey = "Server.VehicleRespawnTimeScale";
    public const string DisablePreRoundKey = "Game.DisablePreRound";

    private const ServerSettingGroup Advanced = ServerSettingGroup.Advanced;
    private const ServerSettingGroup Rules = ServerSettingGroup.Rules;
    private const ServerSettingGroup Weapons = ServerSettingGroup.Weapons;
    private const ServerSettingGroup Vehicles = ServerSettingGroup.Vehicles;
    private const ServerSettingGroup Classes = ServerSettingGroup.Classes;

    private static readonly ServerSettingDefinition[] Definitions =
    {
        // Original TONGA "Advanced" page: 19 toggles.
        Bool("SyncedBFSettings.EnableMinimapSpotting", Advanced, "迷你地图标记", "misc", "minimap spotting", true),
        Bool("SyncedBFSettings.EnableNameTag", Advanced, "名牌", "misc", "nametags", true),
        Bool("SyncedBFSettings.NoHud", Advanced, "抬头显示", "misc", "hud", true, inverted: true),
        Bool("SyncedBFSettings.Enable3dSpotting", Advanced, "3D 索敌", "misc", "3d spotting"),
        Bool("Game.HasUnlimitedMags", Advanced, "无上限弹匣", "misc", "unlimited magazines", experimental: true),
        Bool("SyncedSoldierSettings.AimAssistSlowdownEnabled", Advanced, "瞄准辅助减速", "misc", "aim assist slowdown", true),
        Bool("BFServer.EnableAlwaysFog", Advanced, "永久迷雾", "misc", "always fog", experimental: true),
        Bool("SyncedGame.EnableFriendlyFire", Advanced, "友军伤害", "misc", "friendly fire"),
        Bool("SyncedGame.SpectatorDelay", Advanced, "停用观战延迟", "misc", "disable spectator delay", inverted: true, polarityUnverified: true),
        Bool("BFServer.EnableKillCam", Advanced, "击杀镜头", "misc", "kill cam", true),
        Bool("SyncedBFSettings.OnlySquadLeaderSpawn", Advanced, "只能在小队长附近重生", "misc", "only squad leader spawn"),
        Bool("Game.DisablePreRound", Advanced, "停用回合前就绪阶段", "misc", "disable pre-round"),
        Bool("SyncedBFSettings.EnableMapVoting", Advanced, "地图投票", "misc", "map voting", experimental: true),
        Bool("BFServer.AutoBalance", Advanced, "停用队伍平衡", "misc", "disable team balancer", inverted: true, polarityUnverified: true),
        Bool("SyncedGame.EnableRegenerateHealth", Advanced, "自动回复生命值", "misc", "regenerate health", true),
        Bool("SyncedGame.Enable3PVehicleCamera", Advanced, "载具第三人称视角", "misc", "vehicle 3p camera", true),
        Bool("SyncedGame.LockLatency", Advanced, "延迟锁定", "misc", "latency lock", experimental: true),
        Bool("BFServer.BehemothsEnabled", Advanced, "机械巨兽", "misc", "behemoths", experimental: true),
        Bool("SyncedGame.ForceReloadWholeMags", Advanced, "载入填满弹匣", "misc", "reload full mags"),

        // Original TONGA "Rules" page: 5 percentages.
        Factor("Server.VehicleRespawnTimeScale", Rules, "载具重置时间", "scales", "vehicle respawn time"),
        Percent("SyncedBFSettings.RoundTimeLimit", Rules, "回合时限", "scales", "round time limit"),
        Factor("SyncedGame.BulletDamageModifier", Rules, "子弹伤害", "scales", "bullet damage"),
        Factor("SyncedBFSettings.TicketCountScale", Rules, "兵力值", "scales", "ticket count", defaultPercent: 199),
        Factor("Server.SoldierRespawnTimeScale", Rules, "重生时间", "scales", "respawn time"),

        // Original TONGA "Weapons" page: 10 restrictions.
        Bool("SyncedBFSettings.EnableMeleeWeapons", Weapons, "近战武器", "weapons", "melee", true),
        Bool("SyncedBFSettings.EnableHandguns", Weapons, "手枪", "weapons", "handgun", true),
        Bool("SyncedBFSettings.EnableGadgets", Weapons, "兵种配备", "weapons", "class gadgets", true),
        Bool("SyncedBFSettings.EnableWeaponsForAll", Weapons, "制式步枪", "weapons", "standard issue rifles", true),
        Bool("SyncedBFSettings.EnableLightMachineGun", Weapons, "轻机枪", "weapons", "lmg", true),
        Bool("SyncedBFSettings.EnableSemiAutoRifle", Weapons, "半自动步枪", "weapons", "self-loading rifles", true),
        Bool("SyncedBFSettings.EnableShotguns", Weapons, "霰弹枪", "weapons", "shotgun", true),
        Bool("SyncedBFSettings.EnableSubMachineGun", Weapons, "冲锋枪", "weapons", "smg", true),
        Bool("SyncedBFSettings.EnableExplosives", Weapons, "爆炸物", "weapons", "explosives", true),
        Bool("SyncedBFSettings.EnableSingleActionRifle", Weapons, "单动式步枪", "weapons", "single-action rifles", true),

        // Original TONGA "Vehicles" page: 2 restrictions.
        Bool("SyncedBFSettings.EnableLandVehicles", Vehicles, "地面载具", "vehicles", "land vehicles", true),
        Bool("SyncedBFSettings.EnableAirVehicles", Vehicles, "空中载具", "vehicles", "air vehicles", true),

        // Original TONGA "Classes" page: 5 restrictions.
        Bool("BFServer.EliteKitEnabled", Classes, "精英兵种", "kits", "elite classes", experimental: true),
        Bool("SyncedBFSettings.Kit1Enabled", Classes, "侦查兵", "kits", "scouts", true),
        Bool("SyncedBFSettings.Kit2Enabled", Classes, "支援兵", "kits", "support", true),
        Bool("SyncedBFSettings.Kit3Enabled", Classes, "突击兵", "kits", "assault", true),
        Bool("SyncedBFSettings.Kit4Enabled", Classes, "医疗兵", "kits", "medic", true)
    };

    public static IReadOnlyList<ServerSettingDefinition> All { get; } = Definitions;
    public static IReadOnlyDictionary<string, ServerSettingDefinition> ByKey { get; } =
        Definitions.ToDictionary(definition => definition.Key, StringComparer.Ordinal);
    public static IReadOnlyDictionary<string, ServerSettingDefinition> ByRuntimeKey { get; } =
        Definitions.ToDictionary(definition => definition.RuntimeKey, StringComparer.Ordinal);

    public static IEnumerable<ServerSettingDefinition> InGroup(ServerSettingGroup group) =>
        Definitions.Where(definition => definition.Group == group);

    public static string DefaultRaw(ServerSettingDefinition definition)
    {
        return definition.Kind switch
        {
            ServerSettingValueKind.Boolean => SerializeBoolean(definition, definition.DefaultBoolean),
            ServerSettingValueKind.Percent => FormatPercent(definition, definition.DefaultPercent),
            ServerSettingValueKind.PercentFactor => FormatFactor(definition, definition.DefaultPercent),
            _ => throw new ArgumentOutOfRangeException(nameof(definition))
        };
    }

    public static string SerializeBoolean(ServerSettingDefinition definition, bool uiValue)
    {
        if (definition.Kind != ServerSettingValueKind.Boolean)
            throw new ArgumentException("The definition is not a boolean setting.", nameof(definition));

        var rawValue = definition.IsInverted ? !uiValue : uiValue;
        return rawValue ? "1" : "0";
    }

    public static bool TryParseBoolean(ServerSettingDefinition definition, string? raw, out bool uiValue)
    {
        uiValue = false;
        if (definition.Kind != ServerSettingValueKind.Boolean || !TryParseRawBoolean(raw, out var rawValue))
            return false;

        uiValue = definition.IsInverted ? !rawValue : rawValue;
        return true;
    }

    public static bool TryParsePercent(ServerSettingDefinition definition, string? raw, out int percent)
    {
        percent = 0;
        if (definition.Kind is not (ServerSettingValueKind.Percent or ServerSettingValueKind.PercentFactor) ||
            string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        if (!double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ||
            double.IsNaN(value) || double.IsInfinity(value))
        {
            return false;
        }

        var normalized = definition.Kind == ServerSettingValueKind.PercentFactor
            ? value * 100d
            : value;
        if (normalized is < 0d or > 300d)
            return false;

        percent = (int)Math.Round(normalized, MidpointRounding.AwayFromZero);
        return true;
    }

    public static string FormatPercent(ServerSettingDefinition definition, int percent)
    {
        if (definition.Kind != ServerSettingValueKind.Percent)
            throw new ArgumentException("The definition is not an integer percentage setting.", nameof(definition));

        return Math.Clamp(percent, 0, 300).ToString(CultureInfo.InvariantCulture);
    }

    public static string FormatFactor(ServerSettingDefinition definition, int percent)
    {
        if (definition.Kind != ServerSettingValueKind.PercentFactor)
            throw new ArgumentException("The definition is not a factor percentage setting.", nameof(definition));

        var value = Math.Clamp(percent, 0, 300) / 100d;
        return value.ToString("0.000000", CultureInfo.InvariantCulture);
    }

    public static string FormatPercentValue(ServerSettingDefinition definition, int percent)
    {
        return definition.Kind == ServerSettingValueKind.PercentFactor
            ? FormatFactor(definition, percent)
            : FormatPercent(definition, percent);
    }

    private static bool TryParseRawBoolean(string? raw, out bool value)
    {
        value = false;
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        var text = raw.Trim();
        if (text == "1" || text.Equals("true", StringComparison.OrdinalIgnoreCase))
        {
            value = true;
            return true;
        }

        if (text == "0" || text.Equals("false", StringComparison.OrdinalIgnoreCase))
        {
            value = false;
            return true;
        }

        return false;
    }

    private static ServerSettingDefinition Bool(
        string key,
        ServerSettingGroup group,
        string label,
        string runtimeGroup,
        string runtimeField,
        bool defaultBoolean = false,
        bool inverted = false,
        bool polarityUnverified = false,
        bool experimental = false)
    {
        return new ServerSettingDefinition(
            key,
            group,
            label,
            ServerSettingValueKind.Boolean,
            runtimeGroup,
            runtimeField,
            isInverted: inverted,
            polarityUnverified: polarityUnverified,
            isExperimental: experimental,
            defaultBoolean: defaultBoolean);
    }

    private static ServerSettingDefinition Percent(
        string key,
        ServerSettingGroup group,
        string label,
        string runtimeGroup,
        string runtimeField,
        int defaultPercent = 100)
    {
        return new ServerSettingDefinition(
            key,
            group,
            label,
            ServerSettingValueKind.Percent,
            runtimeGroup,
            runtimeField,
            defaultPercent: defaultPercent);
    }

    private static ServerSettingDefinition Factor(
        string key,
        ServerSettingGroup group,
        string label,
        string runtimeGroup,
        string runtimeField,
        int defaultPercent = 100)
    {
        return new ServerSettingDefinition(
            key,
            group,
            label,
            ServerSettingValueKind.PercentFactor,
            runtimeGroup,
            runtimeField,
            defaultPercent: defaultPercent);
    }
}
