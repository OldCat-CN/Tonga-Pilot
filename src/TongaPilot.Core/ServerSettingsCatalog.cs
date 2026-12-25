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
/// One independently writable BFV GameSettings field. Key, RawKey and the
/// request key are identical. Legacy names are accepted only during import.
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
    public const string TicketCountScaleKey = "GameSettings.Generic_TicketCountScale";
    public const string RoundTimeLimitKey = "GameSettings.Generic_RoundTimeLimit";
    public const string SoldierRespawnTimeScaleKey = "GameSettings.Generic_SetSoldierRespawnTimeScale";
    public const string VehicleRespawnTimeScaleKey = "GameSettings.Generic_SetVehicleRespawnTimeScale";

    private static readonly ServerSettingGroupInfo[] GroupList =
    {
        new(ServerSettingGroup.Classes, "兵种"),
        new(ServerSettingGroup.Gadgets, "配备"),
        new(ServerSettingGroup.Other, "其他"),
        new(ServerSettingGroup.Rules, "规则"),
        new(ServerSettingGroup.Vehicles, "载具"),
        new(ServerSettingGroup.Weapons, "武器")
    };

    private static readonly ServerSettingDefinition[] Definitions =
    {
        new("GameSettings.Generic_EnableAssaultKit", ServerSettingGroup.Classes, "突击兵",
            ServerSettingValueKind.Boolean, "official/classes", "Generic_EnableAssaultKit",
            defaultBoolean: true, legacyRuntimeKey: "kits/scouts"),
        new("GameSettings.Generic_EnableMedicKit", ServerSettingGroup.Classes, "医疗兵",
            ServerSettingValueKind.Boolean, "official/classes", "Generic_EnableMedicKit",
            defaultBoolean: true, legacyRuntimeKey: "kits/support"),
        new("GameSettings.Generic_EnableSupportKit", ServerSettingGroup.Classes, "支援兵",
            ServerSettingValueKind.Boolean, "official/classes", "Generic_EnableSupportKit",
            defaultBoolean: true, legacyRuntimeKey: "kits/assault"),
        new("GameSettings.Generic_EnableScoutKit", ServerSettingGroup.Classes, "侦察兵",
            ServerSettingValueKind.Boolean, "official/classes", "Generic_EnableScoutKit",
            defaultBoolean: true, legacyRuntimeKey: "kits/medic"),
        new("GameSettings.Generic_EnableAntiVehicleLaunchers", ServerSettingGroup.Gadgets, "反载具发射器",
            ServerSettingValueKind.Boolean, "official/gadgets", "Generic_EnableAntiVehicleLaunchers",
            defaultBoolean: true),
        new("GameSettings.Generic_EnableAntiInfantryLaunchers", ServerSettingGroup.Gadgets, "反步兵发射器",
            ServerSettingValueKind.Boolean, "official/gadgets", "Generic_EnableAntiInfantryLaunchers",
            defaultBoolean: true),
        new("GameSettings.Generic_EnableAmmoSupplyGadgets", ServerSettingGroup.Gadgets, "弹药补给",
            ServerSettingValueKind.Boolean, "official/gadgets", "Generic_EnableAmmoSupplyGadgets",
            defaultBoolean: true),
        new("GameSettings.Generic_EnableHealingSupplyGadget", ServerSettingGroup.Gadgets, "治疗补给",
            ServerSettingValueKind.Boolean, "official/gadgets", "Generic_EnableHealingSupplyGadget",
            defaultBoolean: true),
        new("GameSettings.Generic_EnableSelfHealGadgets", ServerSettingGroup.Gadgets, "自我治疗",
            ServerSettingValueKind.Boolean, "official/gadgets", "Generic_EnableSelfHealGadgets",
            defaultBoolean: true),
        new("GameSettings.Generic_EnableHandGranades", ServerSettingGroup.Gadgets, "手榴弹",
            ServerSettingValueKind.Boolean, "official/gadgets", "Generic_EnableHandGranades",
            defaultBoolean: true),
        new("GameSettings.Generic_EnableBuildTools", ServerSettingGroup.Gadgets, "建造工具",
            ServerSettingValueKind.Boolean, "official/gadgets", "Generic_EnableBuildTools",
            defaultBoolean: true),
        new("GameSettings.Generic_EnableReinforcementGadget", ServerSettingGroup.Gadgets, "增援",
            ServerSettingValueKind.Boolean, "official/gadgets", "Generic_EnableReinforcementGadget",
            defaultBoolean: true),
        new("GameSettings.Gadgets_EnableGadgets", ServerSettingGroup.Gadgets, "兵种配备（总开关）",
            ServerSettingValueKind.Boolean, "official/gadgets", "Gadgets_EnableGadgets",
            defaultBoolean: true, legacyRuntimeKey: "weapons/class gadgets"),
        new("GameSettings.Gadgets_EnableExplosives", ServerSettingGroup.Gadgets, "爆炸物",
            ServerSettingValueKind.Boolean, "official/gadgets", "Gadgets_EnableExplosives",
            defaultBoolean: true, legacyRuntimeKey: "weapons/explosives"),
        new("GameSettings.Generic_EnableAimAssistRotation", ServerSettingGroup.Other, "瞄准辅助自动旋转",
            ServerSettingValueKind.Boolean, "official/other", "Generic_EnableAimAssistRotation",
            defaultBoolean: true),
        new("GameSettings.Generic_EnableAimAssistSlowdown", ServerSettingGroup.Other, "瞄准辅助减速",
            ServerSettingValueKind.Boolean, "official/other", "Generic_EnableAimAssistSlowdown",
            defaultBoolean: true, legacyRuntimeKey: "misc/aim assist slowdown"),
        new("GameSettings.EnableCompass", ServerSettingGroup.Other, "指南针",
            ServerSettingValueKind.Boolean, "official/other", "EnableCompass",
            defaultBoolean: true, legacyRuntimeKey: "misc/compass"),
        new("GameSettings.EnableFriendlyFire", ServerSettingGroup.Other, "友军伤害",
            ServerSettingValueKind.Boolean, "official/other", "EnableFriendlyFire",
            defaultBoolean: false, legacyRuntimeKey: "misc/friendly fire"),
        new("GameSettings.Generic_EnableKillCam", ServerSettingGroup.Other, "击杀镜头",
            ServerSettingValueKind.Boolean, "official/other", "Generic_EnableKillCam",
            defaultBoolean: true, legacyRuntimeKey: "misc/kill cam"),
        new("GameSettings.EnableMinimap", ServerSettingGroup.Other, "小地图",
            ServerSettingValueKind.Boolean, "official/other", "EnableMinimap",
            defaultBoolean: true),
        new("GameSettings.Generic_EnableForceReloadWholeMags", ServerSettingGroup.Other, "载入填满弹匣",
            ServerSettingValueKind.Boolean, "official/other", "Generic_EnableForceReloadWholeMags",
            defaultBoolean: false, legacyRuntimeKey: "misc/reload full mags"),
        new("GameSettings.Generic_EnableRegenerateHealth", ServerSettingGroup.Other, "自动回复生命值",
            ServerSettingValueKind.Boolean, "official/other", "Generic_EnableRegenerateHealth",
            defaultBoolean: true, legacyRuntimeKey: "misc/regenerate health"),
        new("GameSettings.EnableNametags", ServerSettingGroup.Other, "名牌",
            ServerSettingValueKind.Boolean, "official/other", "EnableNametags",
            defaultBoolean: true, legacyRuntimeKey: "misc/nametags"),
        new("GameSettings.Squad_EnableOnlySquadLeaderSpawn", ServerSettingGroup.Other, "只能在小队长附近重生",
            ServerSettingValueKind.Boolean, "official/other", "Squad_EnableOnlySquadLeaderSpawn",
            defaultBoolean: false, legacyRuntimeKey: "misc/only squad leader spawn"),
        new("GameSettings.Generic_Enable3pVehicleCamera", ServerSettingGroup.Other, "载具第三人称视角",
            ServerSettingValueKind.Boolean, "official/other", "Generic_Enable3pVehicleCamera",
            defaultBoolean: true, legacyRuntimeKey: "misc/vehicle 3p camera"),
        new("GameSettings.EnableHUD", ServerSettingGroup.Other, "抬头显示",
            ServerSettingValueKind.Boolean, "official/other", "EnableHUD",
            defaultBoolean: true, legacyRuntimeKey: "misc/hud"),
        new("GameSettings.Generic_SetBulletDamageScale", ServerSettingGroup.Rules, "子弹伤害",
            ServerSettingValueKind.PercentFactor, "official/rules", "Generic_SetBulletDamageScale",
            defaultPercent: 100, maxPercent: 300, legacyRuntimeKey: "scales/bullet damage"),
        new("GameSettings.Generic_TicketCountScale", ServerSettingGroup.Rules, "兵力值",
            ServerSettingValueKind.PercentFactor, "official/rules", "Generic_TicketCountScale",
            defaultPercent: 199, maxPercent: 300, legacyRuntimeKey: "scales/ticket count"),
        new("GameSettings.Generic_SetSoldierRespawnTimeScale", ServerSettingGroup.Rules, "重生时间",
            ServerSettingValueKind.PercentFactor, "official/rules", "Generic_SetSoldierRespawnTimeScale",
            defaultPercent: 100, maxPercent: 300, legacyRuntimeKey: "scales/respawn time"),
        new("GameSettings.Generic_SetVehicleRespawnTimeScale", ServerSettingGroup.Rules, "载具重生时间",
            ServerSettingValueKind.PercentFactor, "official/rules", "Generic_SetVehicleRespawnTimeScale",
            defaultPercent: 100, maxPercent: 300, legacyRuntimeKey: "scales/vehicle respawn time"),
        new("GameSettings.Generic_RoundTimeLimit", ServerSettingGroup.Rules, "回合时限",
            ServerSettingValueKind.Percent, "official/rules", "Generic_RoundTimeLimit",
            defaultPercent: 100, maxPercent: 500, legacyRuntimeKey: "scales/round time limit"),
        new("GameSettings.Vehicle_AllowCombatAir", ServerSettingGroup.Vehicles, "空中战斗载具",
            ServerSettingValueKind.Boolean, "official/vehicles", "Vehicle_AllowCombatAir",
            defaultBoolean: true, legacyRuntimeKey: "vehicles/air vehicles"),
        new("GameSettings.Vehicle_AllowCombatLand", ServerSettingGroup.Vehicles, "地面战斗载具",
            ServerSettingValueKind.Boolean, "official/vehicles", "Vehicle_AllowCombatLand",
            defaultBoolean: true, legacyRuntimeKey: "vehicles/land vehicles"),
        new("GameSettings.Vehicle_AllowTransportLand", ServerSettingGroup.Vehicles, "陆上运输载具",
            ServerSettingValueKind.Boolean, "official/vehicles", "Vehicle_AllowTransportLand",
            defaultBoolean: true),
        new("GameSettings.Vehicle_AllowTransportSea", ServerSettingGroup.Vehicles, "水上运输载具",
            ServerSettingValueKind.Boolean, "official/vehicles", "Vehicle_AllowTransportSea",
            defaultBoolean: true),
        new("GameSettings.Vehicle_AllowCombatSea", ServerSettingGroup.Vehicles, "水上战斗载具",
            ServerSettingValueKind.Boolean, "official/vehicles", "Vehicle_AllowCombatSea",
            defaultBoolean: true, legacyRuntimeKey: "vehicles/water"),
        new("GameSettings.Generic_EnableAssaultRifles", ServerSettingGroup.Weapons, "突击步枪",
            ServerSettingValueKind.Boolean, "official/weapons", "Generic_EnableAssaultRifles",
            defaultBoolean: true),
        new("GameSettings.Generic_EnableSemiAutoRifles", ServerSettingGroup.Weapons, "半自动步枪",
            ServerSettingValueKind.Boolean, "official/weapons", "Generic_EnableSemiAutoRifles",
            defaultBoolean: true, legacyRuntimeKey: "weapons/self-loading rifles"),
        new("GameSettings.Generic_EnableBoltActionCarbines", ServerSettingGroup.Weapons, "手动枪机卡宾枪",
            ServerSettingValueKind.Boolean, "official/weapons", "Generic_EnableBoltActionCarbines",
            defaultBoolean: true),
        new("GameSettings.Generic_EnableSubmachineGuns", ServerSettingGroup.Weapons, "冲锋枪",
            ServerSettingValueKind.Boolean, "official/weapons", "Generic_EnableSubmachineGuns",
            defaultBoolean: true, legacyRuntimeKey: "weapons/smg"),
        new("GameSettings.Generic_EnableLightMachineGuns", ServerSettingGroup.Weapons, "轻机枪",
            ServerSettingValueKind.Boolean, "official/weapons", "Generic_EnableLightMachineGuns",
            defaultBoolean: true, legacyRuntimeKey: "weapons/lmg"),
        new("GameSettings.Generic_EnableMediumMachineGuns", ServerSettingGroup.Weapons, "中型机枪",
            ServerSettingValueKind.Boolean, "official/weapons", "Generic_EnableMediumMachineGuns",
            defaultBoolean: true),
        new("GameSettings.Generic_EnableShotguns", ServerSettingGroup.Weapons, "霰弹枪",
            ServerSettingValueKind.Boolean, "official/weapons", "Generic_EnableShotguns",
            defaultBoolean: true, legacyRuntimeKey: "weapons/shotgun"),
        new("GameSettings.Generic_EnableAntiMaterielRifles", ServerSettingGroup.Weapons, "反器材步枪",
            ServerSettingValueKind.Boolean, "official/weapons", "Generic_EnableAntiMaterielRifles",
            defaultBoolean: true),
        new("GameSettings.Generic_EnableSingleActionRifles", ServerSettingGroup.Weapons, "栓动步枪",
            ServerSettingValueKind.Boolean, "official/weapons", "Generic_EnableSingleActionRifles",
            defaultBoolean: true, legacyRuntimeKey: "weapons/single-action rifles"),
        new("GameSettings.Generic_EnablePistolCarbines", ServerSettingGroup.Weapons, "手枪卡宾枪",
            ServerSettingValueKind.Boolean, "official/weapons", "Generic_EnablePistolCarbines",
            defaultBoolean: true),
        new("GameSettings.Generic_EnableSelfLoadingRifles", ServerSettingGroup.Weapons, "自动装填步枪",
            ServerSettingValueKind.Boolean, "official/weapons", "Generic_EnableSelfLoadingRifles",
            defaultBoolean: true),
        new("GameSettings.Generic_EnableHandguns", ServerSettingGroup.Weapons, "副武器/手枪",
            ServerSettingValueKind.Boolean, "official/weapons", "Generic_EnableHandguns",
            defaultBoolean: true, legacyRuntimeKey: "weapons/handgun"),
        new("GameSettings.Generic_EnableMeleeWeapons", ServerSettingGroup.Weapons, "近战武器",
            ServerSettingValueKind.Boolean, "official/weapons", "Generic_EnableMeleeWeapons",
            defaultBoolean: true, legacyRuntimeKey: "weapons/melee"),
    };

    public static IReadOnlyList<ServerSettingGroupInfo> Groups { get; } = GroupList;
    public static IReadOnlyList<ServerSettingDefinition> All { get; } = Definitions;
    public static IReadOnlyList<ServerSettingDefinition> Supported { get; } = Definitions;
    public static IReadOnlyList<ServerSettingDefinition> Official { get; } = Definitions;
    public static IReadOnlyList<ServerSettingDefinition> Extensions { get; } = Array.Empty<ServerSettingDefinition>();
    public static IReadOnlyDictionary<string, ServerSettingDefinition> ByKey { get; } =
        Definitions.ToDictionary(d => d.Key, StringComparer.Ordinal);
    public static IReadOnlyDictionary<string, ServerSettingDefinition> ById => ByKey;
    public static IReadOnlyDictionary<string, ServerSettingDefinition> ByRawKey => ByKey;
    public static IReadOnlyDictionary<string, ServerSettingDefinition> ByRuntimeKey { get; } =
        Definitions.ToDictionary(d => d.RuntimeKey!, StringComparer.Ordinal);
    public static IReadOnlyDictionary<string, ServerSettingDefinition> ByLegacyRuntimeKey { get; } =
        Definitions.Where(d => d.LegacyRuntimeKey is not null)
            .ToDictionary(d => d.LegacyRuntimeKey!, StringComparer.Ordinal);

    public static IReadOnlyList<string> GameSettingKeysFor(ServerSettingDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return new[] { definition.Key };
    }

    public static IEnumerable<ServerSettingDefinition> InGroup(ServerSettingGroup group) =>
        Definitions.Where(d => d.Group == group);
    public static IEnumerable<ServerSettingDefinition> OfficialInGroup(ServerSettingGroup group) => InGroup(group);
    public static IEnumerable<ServerSettingDefinition> ExtensionsInGroup(ServerSettingGroup group) => Array.Empty<ServerSettingDefinition>();
    public static IEnumerable<ServerSettingDefinition> SupportedInGroup(ServerSettingGroup group) => InGroup(group);
    public static IEnumerable<ServerSettingDefinition> PanelInGroup(ServerSettingGroup group, bool roomSetup = false) =>
        InGroup(group).Where(d => !roomSetup || d.Key is not (TicketCountScaleKey or RoundTimeLimitKey));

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


}
