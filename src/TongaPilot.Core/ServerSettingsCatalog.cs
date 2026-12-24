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
/// Runtime fields for official entries use the official-category
/// mainsettings paths (official/&lt;category&gt;/&lt;field&gt;); legacy TONGA fields
/// remain as compatibility aliases. Raw keys use the ServerSettings.txt
/// spelling. Extension entries retain legacy runtime paths. Entries without a
/// runtime field still send raw keys; entries without either stay in the
/// catalog as disabled placeholders and are never persisted or sent.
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
        ServerSettingSource source = ServerSettingSource.Official,
        string? rawKey = null,
        bool? showInPanel = null,
        int maxPercent = 300,
        string? legacyRuntimeKey = null)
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
        RawKey = availability == ServerSettingAvailability.NotImplemented
            ? null
            : string.IsNullOrEmpty(rawKey) ? key : rawKey;
        ShowInPanel = showInPanel ?? source == ServerSettingSource.Official;
        MaxPercent = maxPercent;
        LegacyRuntimeKey = legacyRuntimeKey;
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
    public string? RawKey { get; }
    public bool ShowInPanel { get; }
    public int MaxPercent { get; }

    /// <summary>
    /// The pre-refactor TONGA runtime field path for official settings. The
    /// launcher still accepts it as a compatibility alias when talking to an
    /// older or unpatched Tonga.dll; canonical readback uses RuntimeKey.
    /// </summary>
    public string? LegacyRuntimeKey { get; }

    public bool IsSupported => Availability != ServerSettingAvailability.NotImplemented;
    public bool IsOfficial => Source == ServerSettingSource.Official;
    public bool IsExtension => Source != ServerSettingSource.Official;
    public bool IsMappingUnverified => Availability == ServerSettingAvailability.MappingUnverified;
    public bool HasRuntimeReadback => RuntimeKey is not null;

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

    // BFV's official Community Games UI writes these GameSetting nodes in
    // Gameplay/GameRemixerDatabase. Official readback now uses these nodes
    // through the official categories; legacy SyncedBFSettings keys remain as
    // compatibility aliases. The runtime patch handles the GameSettings.*
    // lines; the original Key Value lines continue to go to BFV's console.
    private static readonly Dictionary<string, string[]> GameSettingKeysByKey = new(StringComparer.Ordinal)
    {
        ["SyncedBFSettings.Kit3Enabled"] = new[] { "Generic_EnableAssaultKit" },
        ["SyncedBFSettings.Kit4Enabled"] = new[] { "Generic_EnableMedicKit" },
        ["SyncedBFSettings.Kit2Enabled"] = new[] { "Generic_EnableSupportKit" },
        ["SyncedBFSettings.Kit1Enabled"] = new[] { "Generic_EnableScoutKit" },
        ["SyncedBFSettings.EnableAntiVehicleLaunchers"] = new[] { "Generic_EnableAntiVehicleLaunchers" },
        ["SyncedBFSettings.EnableAntiInfantryLaunchers"] = new[] { "Generic_EnableAntiInfantryLaunchers" },
        ["SyncedBFSettings.EnableAmmoSupplyGadgets"] = new[] { "Generic_EnableAmmoSupplyGadgets" },
        ["SyncedBFSettings.EnableHealingSupplyGadgets"] = new[] { "Generic_EnableHealingSupplyGadget" },
        ["SyncedBFSettings.EnableSelfHealGadgets"] = new[] { "Generic_EnableSelfHealGadgets" },
        ["SyncedBFSettings.EnableHandGrenades"] = new[] { "Generic_EnableHandGranades" },
        ["SyncedBFSettings.EnableBuildTools"] = new[] { "Generic_EnableBuildTools" },
        ["SyncedBFSettings.EnableReinforcementGadget"] = new[] { "Generic_EnableReinforcementGadget" },
        ["SyncedBFSettings.EnableGadgets"] = new[] { "Gadgets_EnableGadgets" },
        ["SyncedSoldierSettings.AimAssistRotationEnabled"] = new[] { "Generic_EnableAimAssistRotation" },
        ["SyncedSoldierSettings.AimAssistSlowdownEnabled"] = new[] { "Generic_EnableAimAssistSlowdown" },
        ["Official.Other.Compass"] = new[] { "EnableCompass" },
        ["SyncedGame.EnableFriendlyFire"] = new[] { "EnableFriendlyFire" },
        ["BFServer.EnableKillCam"] = new[] { "Generic_EnableKillCam" },
        ["SyncedBFSettings.EnableMinimap"] = new[] { "EnableMinimap" },
        ["SyncedGame.ForceReloadWholeMags"] = new[] { "Generic_EnableForceReloadWholeMags" },
        ["SyncedGame.EnableRegenerateHealth"] = new[] { "Generic_EnableRegenerateHealth" },
        ["SyncedBFSettings.EnableNameTag"] = new[] { "EnableNametags" },
        ["SyncedBFSettings.OnlySquadLeaderSpawn"] = new[] { "Squad_EnableOnlySquadLeaderSpawn" },
        ["SyncedGame.Enable3PVehicleCamera"] = new[] { "Generic_Enable3pVehicleCamera" },
        ["SyncedBFSettings.NoHud"] = new[] { "EnableHUD" },
        ["SyncedGame.BulletDamageModifier"] = new[] { "Generic_SetBulletDamageScale" },
        ["SyncedBFSettings.TicketCountScale"] = new[] { "Generic_TicketCountScale" },
        ["Server.SoldierRespawnTimeScale"] = new[] { "Generic_SetSoldierRespawnTimeScale" },
        ["Server.VehicleRespawnTimeScale"] = new[] { "Generic_SetVehicleRespawnTimeScale" },
        ["SyncedBFSettings.RoundTimeLimit"] = new[] { "Generic_RoundTimeLimit" },
        ["SyncedBFSettings.EnableAirVehicles"] = new[] { "Vehicle_AllowCombatAir" },
        ["SyncedBFSettings.EnableLandVehicles"] = new[] { "Vehicle_AllowCombatLand" },
        ["Official.Vehicles.Transport"] = new[] { "Vehicle_AllowTransportLand", "Vehicle_AllowTransportSea" },
        ["Official.Vehicles.Water"] = new[] { "Vehicle_AllowCombatSea" },
        ["SyncedBFSettings.EnableAssaultRifles"] = new[] { "Generic_EnableAssaultRifles" },
        ["SyncedBFSettings.EnableSemiAutoRifle"] = new[] { "Generic_EnableSemiAutoRifles" },
        ["SyncedBFSettings.EnableBoltActionCarbines"] = new[] { "Generic_EnableBoltActionCarbines" },
        ["SyncedBFSettings.EnableSubMachineGun"] = new[] { "Generic_EnableSubmachineGuns" },
        ["SyncedBFSettings.EnableLightMachineGun"] = new[] { "Generic_EnableLightMachineGuns" },
        ["SyncedBFSettings.EnableMediumMachineGuns"] = new[] { "Generic_EnableMediumMachineGuns" },
        ["SyncedBFSettings.EnableShotguns"] = new[] { "Generic_EnableShotguns" },
        ["SyncedBFSettings.EnableAntiMaterielRifles"] = new[] { "Generic_EnableAntiMaterielRifles" },
        ["SyncedBFSettings.EnableSingleActionRifle"] = new[] { "Generic_EnableSingleActionRifles" },
        ["SyncedBFSettings.EnablePistolCarbines"] = new[] { "Generic_EnablePistolCarbines" },
        ["SyncedBFSettings.EnableSelfLoadingRifles"] = new[] { "Generic_EnableSelfLoadingRifles" },
        ["SyncedBFSettings.EnableHandguns"] = new[] { "Generic_EnableHandguns" },
        ["Official.Weapons.Grenades"] = new[] { "Generic_EnableHandGranades" },
        ["SyncedBFSettings.EnableMeleeWeapons"] = new[] { "Generic_EnableMeleeWeapons" },
        ["SyncedBFSettings.EnableExplosives"] = new[] { "Gadgets_EnableExplosives" }
    };

    private static readonly ServerSettingDefinition[] Definitions =
    {
        // Preserve profile IDs from earlier releases. BFV build 3635338 uses
        // Kit1=Assault, Kit2=Medic, Kit3=Support, Kit4=Recon. V9's legacy JSON
        // labels use BF1 names for those offsets, so its aliases also differ.
        Bool("SyncedBFSettings.Kit3Enabled", Classes, "突击兵", "kits", "scouts", true,
            rawKey: "SyncedBFSettings.Kit1Enabled"),
        Bool("SyncedBFSettings.Kit4Enabled", Classes, "医疗兵", "kits", "support", true,
            rawKey: "SyncedBFSettings.Kit2Enabled"),
        Bool("SyncedBFSettings.Kit2Enabled", Classes, "支援兵", "kits", "assault", true,
            rawKey: "SyncedBFSettings.Kit3Enabled"),
        Bool("SyncedBFSettings.Kit1Enabled", Classes, "侦察兵", "kits", "medic", true,
            rawKey: "SyncedBFSettings.Kit4Enabled"),

        // Official Gadgets: BFV exposes individual gadget toggles and a master
        // switch. Legacy TONGA only reported the master switch; official-category
        // readback reads each individual GameSetting node.
        Bool("SyncedBFSettings.EnableAntiVehicleLaunchers", Gadgets, "反载具发射器", "", "",
            defaultBoolean: true, availability: ServerSettingAvailability.MappingUnverified),
        Bool("SyncedBFSettings.EnableAntiInfantryLaunchers", Gadgets, "反步兵发射器", "", "",
            defaultBoolean: true, availability: ServerSettingAvailability.MappingUnverified),
        Bool("SyncedBFSettings.EnableAmmoSupplyGadgets", Gadgets, "弹药补给", "", "",
            defaultBoolean: true, availability: ServerSettingAvailability.MappingUnverified),
        Bool("SyncedBFSettings.EnableHealingSupplyGadgets", Gadgets, "治疗补给", "", "",
            defaultBoolean: true, availability: ServerSettingAvailability.MappingUnverified),
        Bool("SyncedBFSettings.EnableSelfHealGadgets", Gadgets, "自我治疗", "", "",
            defaultBoolean: true, availability: ServerSettingAvailability.MappingUnverified),
        Bool("SyncedBFSettings.EnableHandGrenades", Gadgets, "手榴弹（配备）", "", "",
            defaultBoolean: true, availability: ServerSettingAvailability.MappingUnverified),
        Bool("SyncedBFSettings.EnableBuildTools", Gadgets, "建造工具", "", "",
            defaultBoolean: true, availability: ServerSettingAvailability.MappingUnverified),
        Bool("SyncedBFSettings.EnableReinforcementGadget", Gadgets, "增援", "", "",
            defaultBoolean: true, availability: ServerSettingAvailability.MappingUnverified),
        Bool("SyncedBFSettings.EnableGadgets", Gadgets, "兵种配备（总开关）", "weapons", "class gadgets", true,
            source: ServerSettingSource.TongaExtension, showInPanel: true),

        // Official Additional Toggles (Fall Update list, including HUD).
        Bool("SyncedSoldierSettings.AimAssistRotationEnabled", Other, "瞄准辅助自动旋转", "", "",
            defaultBoolean: true, availability: ServerSettingAvailability.MappingUnverified),
        Bool("SyncedSoldierSettings.AimAssistSlowdownEnabled", Other, "瞄准辅助减速", "misc", "aim assist slowdown", true),
        Bool("Official.Other.Compass", Other, "指南针", "misc", "compass", defaultBoolean: true,
            rawKey: "GameSettings.EnableCompass"),
        Bool("SyncedGame.EnableFriendlyFire", Other, "友军伤害", "misc", "friendly fire"),
        Bool("BFServer.EnableKillCam", Other, "击杀镜头", "misc", "kill cam", true),
        Bool("SyncedBFSettings.EnableMinimap", Other, "小地图", "", "",
            defaultBoolean: true, availability: ServerSettingAvailability.MappingUnverified),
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

        // Official Toolbox scales (BFV order). The official round-time choices
        // include 500%, so that entry keeps its own upper bound.
        Factor("SyncedGame.BulletDamageModifier", Rules, "子弹伤害", "scales", "bullet damage"),
        Factor("SyncedBFSettings.TicketCountScale", Rules, "兵力值", "scales", "ticket count", defaultPercent: 199),
        Factor("Server.SoldierRespawnTimeScale", Rules, "重生时间", "scales", "respawn time"),
        Factor("Server.VehicleRespawnTimeScale", Rules, "载具重置时间", "scales", "vehicle respawn time"),
        Percent("SyncedBFSettings.RoundTimeLimit", Rules, "回合时限", "scales", "round time limit", maxPercent: 500),

        // Official Vehicles (BFV order).
        Bool("SyncedBFSettings.EnableAirVehicles", Vehicles, "空中载具", "vehicles", "air vehicles", true),
        Bool("SyncedBFSettings.EnableLandVehicles", Vehicles, "地面载具", "vehicles", "land vehicles", true),
        Bool("Official.Vehicles.Transport", Vehicles, "运输载具", "vehicles", "transport", defaultBoolean: true,
            rawKey: "GameSettings.Vehicle_AllowTransportLand"),
        Bool("Official.Vehicles.Water", Vehicles, "水上载具", "vehicles", "water", defaultBoolean: true,
            rawKey: "GameSettings.Vehicle_AllowCombatSea"),

        // Official Weapons. BFV has separate Semi-Auto and Self Loading rifle
        // categories. Legacy TONGA's "self-loading rifles" field follows
        // EnableSemiAutoRifle; official-category readback uses distinct
        // Generic_EnableSemiAutoRifles and Generic_EnableSelfLoadingRifles nodes.
        Bool("SyncedBFSettings.EnableAssaultRifles", Weapons, "突击步枪", "", "",
            defaultBoolean: true, availability: ServerSettingAvailability.MappingUnverified),
        Bool("SyncedBFSettings.EnableSemiAutoRifle", Weapons, "半自动步枪", "weapons", "self-loading rifles", true),
        Bool("SyncedBFSettings.EnableBoltActionCarbines", Weapons, "栓动卡宾枪", "", "",
            defaultBoolean: true, availability: ServerSettingAvailability.MappingUnverified),
        Bool("SyncedBFSettings.EnableSubMachineGun", Weapons, "冲锋枪", "weapons", "smg", true),
        Bool("SyncedBFSettings.EnableLightMachineGun", Weapons, "轻机枪", "weapons", "lmg", true),
        Bool("SyncedBFSettings.EnableMediumMachineGuns", Weapons, "中型机枪", "", "",
            defaultBoolean: true, availability: ServerSettingAvailability.MappingUnverified),
        Bool("SyncedBFSettings.EnableShotguns", Weapons, "霰弹枪", "weapons", "shotgun", true),
        Bool("SyncedBFSettings.EnableAntiMaterielRifles", Weapons, "反器材步枪", "", "",
            defaultBoolean: true, availability: ServerSettingAvailability.MappingUnverified),
        Bool("SyncedBFSettings.EnableSingleActionRifle", Weapons, "栓动步枪", "weapons", "single-action rifles", true),
        Bool("SyncedBFSettings.EnablePistolCarbines", Weapons, "手枪卡宾枪", "", "",
            defaultBoolean: true, availability: ServerSettingAvailability.MappingUnverified),
        Bool("SyncedBFSettings.EnableSelfLoadingRifles", Weapons, "自动装填步枪", "", "",
            defaultBoolean: true, availability: ServerSettingAvailability.MappingUnverified),
        Bool("SyncedBFSettings.EnableHandguns", Weapons, "副武器/手枪", "weapons", "handgun", true),
        // BFV exposes only EnableHandGrenades; the gadget and weapon entries
        // share that raw key and are kept in sync by ServerSettingsProfile.
        Bool("Official.Weapons.Grenades", Weapons, "手榴弹", "", "",
            defaultBoolean: true, availability: ServerSettingAvailability.MappingUnverified,
            rawKey: "SyncedBFSettings.EnableHandGrenades", showInPanel: false),
        Bool("SyncedBFSettings.EnableMeleeWeapons", Weapons, "近战武器", "weapons", "melee", true),
        Bool("SyncedBFSettings.EnableExplosives", Weapons, "爆炸物", "weapons", "explosives", true,
            source: ServerSettingSource.TongaExtension)
    };

    public static IReadOnlyList<ServerSettingGroupInfo> Groups { get; } = GroupList;
    public static IReadOnlyList<ServerSettingDefinition> All { get; } = Definitions;
    public static IReadOnlyList<ServerSettingDefinition> Supported { get; } =
        Definitions.Where(definition => definition.IsSupported).ToArray();

    public static IReadOnlyList<string> GameSettingKeysFor(ServerSettingDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (!GameSettingKeysByKey.TryGetValue(definition.Key, out var names))
            return Array.Empty<string>();

        var keys = new string[names.Length];
        for (var i = 0; i < names.Length; i++)
            keys[i] = "GameSettings." + names[i];
        return keys;
    }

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
    public static IReadOnlyDictionary<string, ServerSettingDefinition> ByLegacyRuntimeKey { get; } =
        Supported.Where(definition => definition.LegacyRuntimeKey is not null)
            .ToDictionary(definition => definition.LegacyRuntimeKey!, StringComparer.Ordinal);
    public static IReadOnlyDictionary<string, ServerSettingDefinition> ByRawKey { get; } =
        Supported.Where(definition => definition.RawKey is not null)
            .GroupBy(definition => definition.RawKey!, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
    public static IReadOnlyDictionary<string, IReadOnlyList<ServerSettingDefinition>> RawKeyGroups { get; } =
        Supported.Where(definition => definition.RawKey is not null)
            .GroupBy(definition => definition.RawKey!, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<ServerSettingDefinition>)group.ToArray(),
                StringComparer.Ordinal);

    public static IEnumerable<ServerSettingDefinition> InGroup(ServerSettingGroup group) =>
        Definitions.Where(definition => definition.Group == group);

    public static IEnumerable<ServerSettingDefinition> OfficialInGroup(ServerSettingGroup group) =>
        Definitions.Where(definition => definition.Group == group && definition.IsOfficial);

    public static IEnumerable<ServerSettingDefinition> ExtensionsInGroup(ServerSettingGroup group) =>
        Definitions.Where(definition => definition.Group == group && definition.IsExtension);

    public static IEnumerable<ServerSettingDefinition> PanelInGroup(ServerSettingGroup group, bool roomSetup = false) =>
        Definitions.Where(definition =>
            definition.Group == group && definition.ShowInPanel &&
            (!roomSetup || definition.Key is not (TicketCountScaleKey or RoundTimeLimitKey)) &&
            (definition.IsSupported || definition.IsOfficial));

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
        if (normalized < 0d || normalized > definition.MaxPercent)
            return false;

        percent = (int)Math.Round(normalized, MidpointRounding.AwayFromZero);
        return true;
    }

    public static string FormatPercent(ServerSettingDefinition definition, int percent)
    {
        if (definition.Kind != ServerSettingValueKind.Percent)
            throw new ArgumentException("The definition is not an integer percentage setting.", nameof(definition));

        return Math.Clamp(percent, 0, definition.MaxPercent).ToString(CultureInfo.InvariantCulture);
    }

    public static string FormatFactor(ServerSettingDefinition definition, int percent)
    {
        if (definition.Kind != ServerSettingValueKind.PercentFactor)
            throw new ArgumentException("The definition is not a factor percentage setting.", nameof(definition));

        var value = Math.Clamp(percent, 0, definition.MaxPercent) / 100d;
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

    private static string OfficialRuntimeGroup(ServerSettingGroup group) =>
        group switch
        {
            Classes => "official/classes",
            Gadgets => "official/gadgets",
            Other => "official/other",
            Rules => "official/rules",
            Vehicles => "official/vehicles",
            Weapons => "official/weapons",
            _ => throw new ArgumentOutOfRangeException(nameof(group))
        };

    private static string OfficialRuntimeField(string key)
    {
        if (key == "Official.Vehicles.Transport")
            return "Vehicle_AllowTransport";
        if (GameSettingKeysByKey.TryGetValue(key, out var names) && names.Length > 0)
            return names[0];
        return key;
    }

    private static string? LegacyRuntimeKey(string sourceRuntimeGroup, string sourceRuntimeField) =>
        !string.IsNullOrEmpty(sourceRuntimeGroup) && !string.IsNullOrEmpty(sourceRuntimeField)
            ? sourceRuntimeGroup + "/" + sourceRuntimeField
            : null;

    private static void ResolveRuntimeReadback(
        string key,
        ServerSettingGroup group,
        ServerSettingSource source,
        string sourceRuntimeGroup,
        string sourceRuntimeField,
        out string runtimeGroup,
        out string runtimeField,
        out string? legacyRuntimeKey)
    {
        if (source == ServerSettingSource.Official)
        {
            legacyRuntimeKey = LegacyRuntimeKey(sourceRuntimeGroup, sourceRuntimeField);
            runtimeGroup = OfficialRuntimeGroup(group);
            runtimeField = OfficialRuntimeField(key);
            return;
        }

        legacyRuntimeKey = null;
        runtimeGroup = sourceRuntimeGroup;
        runtimeField = sourceRuntimeField;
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
        ServerSettingSource source = ServerSettingSource.Official,
        string? rawKey = null,
        bool? showInPanel = null)
    {
        ResolveRuntimeReadback(
            key,
            group,
            source,
            runtimeGroup,
            runtimeField,
            out var effectiveRuntimeGroup,
            out var effectiveRuntimeField,
            out var legacyRuntimeKey);
        return new ServerSettingDefinition(
            key,
            group,
            label,
            ServerSettingValueKind.Boolean,
            effectiveRuntimeGroup,
            effectiveRuntimeField,
            isInverted: inverted,
            polarityUnverified: polarityUnverified,
            isExperimental: experimental,
            defaultBoolean: defaultBoolean,
            availability: availability,
            source: source,
            rawKey: rawKey,
            showInPanel: showInPanel,
            legacyRuntimeKey: legacyRuntimeKey);
    }

    private static ServerSettingDefinition Percent(
        string key,
        ServerSettingGroup group,
        string label,
        string runtimeGroup,
        string runtimeField,
        int defaultPercent = 100,
        ServerSettingAvailability availability = ServerSettingAvailability.Implemented,
        ServerSettingSource source = ServerSettingSource.Official,
        int maxPercent = 300)
    {
        ResolveRuntimeReadback(
            key,
            group,
            source,
            runtimeGroup,
            runtimeField,
            out var effectiveRuntimeGroup,
            out var effectiveRuntimeField,
            out var legacyRuntimeKey);
        return new ServerSettingDefinition(
            key,
            group,
            label,
            ServerSettingValueKind.Percent,
            effectiveRuntimeGroup,
            effectiveRuntimeField,
            defaultPercent: defaultPercent,
            availability: availability,
            source: source,
            maxPercent: maxPercent,
            legacyRuntimeKey: legacyRuntimeKey);
    }

    private static ServerSettingDefinition Factor(
        string key,
        ServerSettingGroup group,
        string label,
        string runtimeGroup,
        string runtimeField,
        int defaultPercent = 100,
        ServerSettingAvailability availability = ServerSettingAvailability.Implemented,
        ServerSettingSource source = ServerSettingSource.Official,
        int maxPercent = 300)
    {
        ResolveRuntimeReadback(
            key,
            group,
            source,
            runtimeGroup,
            runtimeField,
            out var effectiveRuntimeGroup,
            out var effectiveRuntimeField,
            out var legacyRuntimeKey);
        return new ServerSettingDefinition(
            key,
            group,
            label,
            ServerSettingValueKind.PercentFactor,
            effectiveRuntimeGroup,
            effectiveRuntimeField,
            defaultPercent: defaultPercent,
            availability: availability,
            source: source,
            maxPercent: maxPercent,
            legacyRuntimeKey: legacyRuntimeKey);
    }
}
