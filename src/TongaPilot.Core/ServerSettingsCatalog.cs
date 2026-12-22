using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace TongaPilot.Core;

public enum ServerSettingGroup
{
    Classes,
    Gadgets,
    Other,
    Rules,
    Vehicles,
    Weapons
}

public enum ServerSettingAvailability
{
    Implemented,
    MappingUnverified,
    NotImplemented
}

public enum ServerSettingSource
{
    Official,
    TongaExtension,
    BfvHost
}

public enum ServerSettingValueKind
{
    Boolean,
    Percent,
    PercentFactor
}

public sealed class ServerSettingGroupInfo
{
    public ServerSettingGroupInfo(ServerSettingGroup group, string label)
    {
        Group = group;
        Label = label;
    }

    public ServerSettingGroup Group { get; }
    public string Label { get; }
}

/// <summary>
/// One entry in the launcher's BFV server-settings surface. The UI grouping
/// follows the official Community Games categories
/// (Classes/Gadgets/Additional Toggles/Toolbox/Vehicles/Weapons).
/// Runtime fields use the UI-facing names exposed by TONGA's structured
/// settings object; raw keys use the ServerSettings.txt spelling. Official
/// entries without a runtime field stay in the catalog as disabled
/// placeholders and are never persisted or sent.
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
        int defaultPercent = 100,
        ServerSettingAvailability availability = ServerSettingAvailability.Implemented,
        ServerSettingSource source = ServerSettingSource.Official)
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
        Availability = availability;
        Source = source;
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
    public ServerSettingAvailability Availability { get; }
    public ServerSettingSource Source { get; }

    public bool IsSupported => Availability != ServerSettingAvailability.NotImplemented;
    public bool IsOfficial => Source == ServerSettingSource.Official;
    public bool IsExtension => Source != ServerSettingSource.Official;
    public bool IsMappingUnverified => Availability == ServerSettingAvailability.MappingUnverified;

    public string? RuntimeKey => string.IsNullOrEmpty(RuntimeGroup) || string.IsNullOrEmpty(RuntimeField)
        ? null
        : RuntimeGroup + "/" + RuntimeField;
}

public static class ServerSettingsCatalog
{
    public const string TicketCountScaleKey = "SyncedBFSettings.TicketCountScale";
    public const string RoundTimeLimitKey = "SyncedBFSettings.RoundTimeLimit";
    public const string SoldierRespawnTimeScaleKey = "Server.SoldierRespawnTimeScale";
    public const string VehicleRespawnTimeScaleKey = "Server.VehicleRespawnTimeScale";
    public const string DisablePreRoundKey = "Game.DisablePreRound";

    private const ServerSettingGroup Classes = ServerSettingGroup.Classes;
    private const ServerSettingGroup Gadgets = ServerSettingGroup.Gadgets;
    private const ServerSettingGroup Other = ServerSettingGroup.Other;
    private const ServerSettingGroup Rules = ServerSettingGroup.Rules;
    private const ServerSettingGroup Vehicles = ServerSettingGroup.Vehicles;
    private const ServerSettingGroup Weapons = ServerSettingGroup.Weapons;

    private static readonly ServerSettingGroupInfo[] GroupList =
    {
        new(Classes, "兵种"),
        new(Gadgets, "配备"),
        new(Other, "其他"),
        new(Rules, "规则"),
        new(Vehicles, "载具"),
        new(Weapons, "武器")
    };

    private static readonly ServerSettingDefinition[] Definitions =
    {
        // Official Classes (BFV order: Assault, Medic, Support, Recon).
        Bool("SyncedBFSettings.Kit3Enabled", Classes, "突击兵", "kits", "assault", true),
        Bool("SyncedBFSettings.Kit4Enabled", Classes, "医疗兵", "kits", "medic", true),
        Bool("SyncedBFSettings.Kit2Enabled", Classes, "支援兵", "kits", "support", true),
        Bool("SyncedBFSettings.Kit1Enabled", Classes, "侦察兵", "kits", "scouts", true,
            availability: ServerSettingAvailability.MappingUnverified),

        // Official Gadgets: the runtime only exposes a single class-gadgets switch.
        Placeholder("Official.Gadgets.AntiVehicleLauncher", Gadgets, "反载具发射器"),
        Placeholder("Official.Gadgets.AntiInfantryLauncher", Gadgets, "反步兵发射器"),
        Placeholder("Official.Gadgets.AmmoSupply", Gadgets, "弹药补给"),
        Placeholder("Official.Gadgets.HealingSupply", Gadgets, "治疗补给"),
        Placeholder("Official.Gadgets.SelfHeal", Gadgets, "自我治疗"),
        Placeholder("Official.Gadgets.HandGrenades", Gadgets, "手榴弹（配备）"),
        Placeholder("Official.Gadgets.BuildTool", Gadgets, "建造工具"),
        Placeholder("Official.Gadgets.Reinforcements", Gadgets, "增援"),
        Bool("SyncedBFSettings.EnableGadgets", Gadgets, "兵种配备（总开关）", "weapons", "class gadgets", true,
            source: ServerSettingSource.TongaExtension),

        // Official Additional Toggles (Fall Update list, including HUD).
        Placeholder("Official.Other.AimAssistAutoRotation", Other, "瞄准辅助自动旋转"),
        Bool("SyncedSoldierSettings.AimAssistSlowdownEnabled", Other, "瞄准辅助减速", "misc", "aim assist slowdown", true),
        Placeholder("Official.Other.Compass", Other, "指南针"),
        Bool("SyncedGame.EnableFriendlyFire", Other, "友军伤害", "misc", "friendly fire"),
        Bool("BFServer.EnableKillCam", Other, "击杀镜头", "misc", "kill cam", true),
        Placeholder("Official.Other.MiniMap", Other, "小地图"),
        Bool("SyncedGame.ForceReloadWholeMags", Other, "载入填满弹匣", "misc", "reload full mags"),
        Bool("SyncedGame.EnableRegenerateHealth", Other, "自动回复生命值", "misc", "regenerate health", true),
        Bool("SyncedBFSettings.EnableNameTag", Other, "名牌", "misc", "nametags", true),
        Bool("SyncedBFSettings.OnlySquadLeaderSpawn", Other, "只能在小队长附近重生", "misc", "only squad leader spawn"),
        Bool("SyncedGame.Enable3PVehicleCamera", Other, "载具第三人称视角", "misc", "vehicle 3p camera", true),
        Bool("SyncedBFSettings.NoHud", Other, "抬头显示", "misc", "hud", true, inverted: true),
        // Tonga/BFV extension fields kept separately from the official list.
        Bool("SyncedBFSettings.EnableMinimapSpotting", Other, "迷你地图标记", "misc", "minimap spotting", true,
            source: ServerSettingSource.TongaExtension),
        Bool("SyncedBFSettings.Enable3dSpotting", Other, "3D 索敌", "misc", "3d spotting",
            source: ServerSettingSource.TongaExtension),
        Bool("Game.DisablePreRound", Other, "禁用准备阶段", "misc", "disable pre-round", true,
            source: ServerSettingSource.BfvHost),

        // Official Toolbox scales (BFV order).
        Factor("SyncedGame.BulletDamageModifier", Rules, "子弹伤害", "scales", "bullet damage"),
        Factor("SyncedBFSettings.TicketCountScale", Rules, "兵力值", "scales", "ticket count", defaultPercent: 199),
        Factor("Server.SoldierRespawnTimeScale", Rules, "重生时间", "scales", "respawn time"),
        Factor("Server.VehicleRespawnTimeScale", Rules, "载具重置时间", "scales", "vehicle respawn time"),
        Percent("SyncedBFSettings.RoundTimeLimit", Rules, "回合时限", "scales", "round time limit"),

        // Official Vehicles (BFV order).
        Bool("SyncedBFSettings.EnableAirVehicles", Vehicles, "空中载具", "vehicles", "air vehicles", true),
        Bool("SyncedBFSettings.EnableLandVehicles", Vehicles, "地面载具", "vehicles", "land vehicles", true),
        Placeholder("Official.Vehicles.Transport", Vehicles, "运输载具"),
        Placeholder("Official.Vehicles.Water", Vehicles, "水上载具"),

        // Official Weapons. Self Loading Rifles remains a placeholder because the
        // only runtime field is already mapped to Semi-Auto Rifles (mapping
        // unverified pending real BFV inspection).
        Placeholder("Official.Weapons.AssaultRifles", Weapons, "突击步枪"),
        Bool("SyncedBFSettings.EnableSemiAutoRifle", Weapons, "半自动步枪", "weapons", "self-loading rifles", true,
            availability: ServerSettingAvailability.MappingUnverified),
        Placeholder("Official.Weapons.BoltActionCarbines", Weapons, "栓动卡宾枪"),
        Bool("SyncedBFSettings.EnableSubMachineGun", Weapons, "冲锋枪", "weapons", "smg", true),
        Bool("SyncedBFSettings.EnableLightMachineGun", Weapons, "轻机枪", "weapons", "lmg", true),
        Placeholder("Official.Weapons.MMGs", Weapons, "中型机枪"),
        Bool("SyncedBFSettings.EnableShotguns", Weapons, "霰弹枪", "weapons", "shotgun", true),
        Placeholder("Official.Weapons.AntiMaterielRifles", Weapons, "反器材步枪"),
        Placeholder("Official.Weapons.BoltActionRifles", Weapons, "栓动步枪"),
        Placeholder("Official.Weapons.PistolCarbines", Weapons, "手枪卡宾枪"),
        Placeholder("Official.Weapons.SelfLoadingRifles", Weapons, "自动装填步枪"),
        Bool("SyncedBFSettings.EnableHandguns", Weapons, "副武器/手枪", "weapons", "handgun", true),
        Placeholder("Official.Weapons.Grenades", Weapons, "手榴弹"),
        Bool("SyncedBFSettings.EnableMeleeWeapons", Weapons, "近战武器", "weapons", "melee", true),
        Bool("SyncedBFSettings.EnableExplosives", Weapons, "爆炸物", "weapons", "explosives", true,
            source: ServerSettingSource.TongaExtension)
    };

    public static IReadOnlyList<ServerSettingGroupInfo> Groups { get; } = GroupList;
    public static IReadOnlyList<ServerSettingDefinition> All { get; } = Definitions;
    public static IReadOnlyList<ServerSettingDefinition> Supported { get; } =
        Definitions.Where(definition => definition.IsSupported).ToArray();
    public static IReadOnlyList<ServerSettingDefinition> Official { get; } =
        Definitions.Where(definition => definition.IsOfficial).ToArray();
    public static IReadOnlyList<ServerSettingDefinition> Extensions { get; } =
        Definitions.Where(definition => definition.IsExtension).ToArray();
    public static IReadOnlyDictionary<string, ServerSettingDefinition> ByKey { get; } =
        Supported.ToDictionary(definition => definition.Key, StringComparer.Ordinal);
    public static IReadOnlyDictionary<string, ServerSettingDefinition> ById { get; } =
        Definitions.ToDictionary(definition => definition.Key, StringComparer.Ordinal);
    public static IReadOnlyDictionary<string, ServerSettingDefinition> ByRuntimeKey { get; } =
        Supported.Where(definition => definition.RuntimeKey is not null)
            .ToDictionary(definition => definition.RuntimeKey!, StringComparer.Ordinal);

    public static IEnumerable<ServerSettingDefinition> InGroup(ServerSettingGroup group) =>
        Definitions.Where(definition => definition.Group == group);

    public static IEnumerable<ServerSettingDefinition> OfficialInGroup(ServerSettingGroup group) =>
        Definitions.Where(definition => definition.Group == group && definition.IsOfficial);

    public static IEnumerable<ServerSettingDefinition> ExtensionsInGroup(ServerSettingGroup group) =>
        Definitions.Where(definition => definition.Group == group && definition.IsExtension);

    public static IEnumerable<ServerSettingDefinition> SupportedInGroup(ServerSettingGroup group) =>
        Supported.Where(definition => definition.Group == group);

    public static string DefaultRaw(ServerSettingDefinition definition)
    {
        if (!definition.IsSupported)
            throw new InvalidOperationException("Unsupported settings have no persisted raw value.");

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
        bool experimental = false,
        ServerSettingAvailability availability = ServerSettingAvailability.Implemented,
        ServerSettingSource source = ServerSettingSource.Official)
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
            defaultBoolean: defaultBoolean,
            availability: availability,
            source: source);
    }

    private static ServerSettingDefinition Placeholder(
        string key,
        ServerSettingGroup group,
        string label)
    {
        return new ServerSettingDefinition(
            key,
            group,
            label,
            ServerSettingValueKind.Boolean,
            string.Empty,
            string.Empty,
            defaultBoolean: true,
            availability: ServerSettingAvailability.NotImplemented,
            source: ServerSettingSource.Official);
    }

    private static ServerSettingDefinition Percent(
        string key,
        ServerSettingGroup group,
        string label,
        string runtimeGroup,
        string runtimeField,
        int defaultPercent = 100,
        ServerSettingAvailability availability = ServerSettingAvailability.Implemented,
        ServerSettingSource source = ServerSettingSource.Official)
    {
        return new ServerSettingDefinition(
            key,
            group,
            label,
            ServerSettingValueKind.Percent,
            runtimeGroup,
            runtimeField,
            defaultPercent: defaultPercent,
            availability: availability,
            source: source);
    }

    private static ServerSettingDefinition Factor(
        string key,
        ServerSettingGroup group,
        string label,
        string runtimeGroup,
        string runtimeField,
        int defaultPercent = 100,
        ServerSettingAvailability availability = ServerSettingAvailability.Implemented,
        ServerSettingSource source = ServerSettingSource.Official)
    {
        return new ServerSettingDefinition(
            key,
            group,
            label,
            ServerSettingValueKind.PercentFactor,
            runtimeGroup,
            runtimeField,
            defaultPercent: defaultPercent,
            availability: availability,
            source: source);
    }
}
