using System;
using System.Collections.Generic;
using System.Linq;

namespace TongaPilot.Core;

public enum PublicRoomRuleKind
{
    Boolean,
    FactorPercent,
    Percent
}

public sealed record PublicRoomRuleDefinition(
    ServerSettingGroup Group,
    string Label,
    string GroupKey,
    string FieldKey,
    PublicRoomRuleKind Kind,
    int MaxPercent = 300);

/// <summary>
/// The subset of room settings published by the TONGA public directory detail
/// endpoint. Public field names remain separate from the RCON mapping. Four
/// scales use factors and round time uses a direct percentage through 500.
/// </summary>
public static class PublicRoomSettingsCatalog
{
    private static readonly PublicRoomRuleDefinition[] Definitions =
    {
        // V9 publishes BF1 labels for BFV Kit1..Kit4. Interpret by the
        // underlying offsets, matching the local legacy readback aliases.
        new(ServerSettingGroup.Classes, "突击兵", "kits", "scouts", PublicRoomRuleKind.Boolean),
        new(ServerSettingGroup.Classes, "医疗兵", "kits", "support", PublicRoomRuleKind.Boolean),
        new(ServerSettingGroup.Classes, "支援兵", "kits", "assault", PublicRoomRuleKind.Boolean),
        new(ServerSettingGroup.Classes, "侦察兵", "kits", "medic", PublicRoomRuleKind.Boolean),

        new(ServerSettingGroup.Gadgets, "兵种配备（总开关）", "weapons", "class gadgets", PublicRoomRuleKind.Boolean),

        new(ServerSettingGroup.Other, "抬头显示（HUD）", "misc", "hud", PublicRoomRuleKind.Boolean),
        new(ServerSettingGroup.Other, "名牌", "misc", "nametags", PublicRoomRuleKind.Boolean),
        new(ServerSettingGroup.Other, "3D 索敌", "misc", "3d spotting", PublicRoomRuleKind.Boolean),
        new(ServerSettingGroup.Other, "迷你地图标记", "misc", "minimap spotting", PublicRoomRuleKind.Boolean),
        new(ServerSettingGroup.Other, "瞄准辅助减速", "misc", "aim assist slowdown", PublicRoomRuleKind.Boolean),
        new(ServerSettingGroup.Other, "友军伤害", "misc", "friendly fire", PublicRoomRuleKind.Boolean),
        new(ServerSettingGroup.Other, "击杀镜头", "misc", "kill cam", PublicRoomRuleKind.Boolean),
        new(ServerSettingGroup.Other, "自动回复生命值", "misc", "regenerate health", PublicRoomRuleKind.Boolean),
        new(ServerSettingGroup.Other, "载具第三人称视角", "misc", "vehicle 3p camera", PublicRoomRuleKind.Boolean),
        new(ServerSettingGroup.Other, "只能在小队长附近重生", "misc", "only squad leader spawn", PublicRoomRuleKind.Boolean),
        new(ServerSettingGroup.Other, "载入填满弹匣", "misc", "reload full mags", PublicRoomRuleKind.Boolean),

        new(ServerSettingGroup.Rules, "子弹伤害", "scales", "bullet damage", PublicRoomRuleKind.FactorPercent),
        new(ServerSettingGroup.Rules, "兵力值", "scales", "ticket count", PublicRoomRuleKind.FactorPercent),
        new(ServerSettingGroup.Rules, "重生时间", "scales", "respawn time", PublicRoomRuleKind.FactorPercent),
        new(ServerSettingGroup.Rules, "载具重置时间", "scales", "vehicle respawn time", PublicRoomRuleKind.FactorPercent),
        new(ServerSettingGroup.Rules, "回合时限", "scales", "round time limit", PublicRoomRuleKind.Percent, 500),

        new(ServerSettingGroup.Vehicles, "空中载具", "vehicles", "air vehicles", PublicRoomRuleKind.Boolean),
        new(ServerSettingGroup.Vehicles, "地面载具", "vehicles", "land vehicles", PublicRoomRuleKind.Boolean),

        new(ServerSettingGroup.Weapons, "近战武器", "weapons", "melee", PublicRoomRuleKind.Boolean),
        new(ServerSettingGroup.Weapons, "手枪", "weapons", "handgun", PublicRoomRuleKind.Boolean),
        new(ServerSettingGroup.Weapons, "冲锋枪", "weapons", "smg", PublicRoomRuleKind.Boolean),
        new(ServerSettingGroup.Weapons, "轻机枪", "weapons", "lmg", PublicRoomRuleKind.Boolean),
        new(ServerSettingGroup.Weapons, "霰弹枪", "weapons", "shotgun", PublicRoomRuleKind.Boolean),
        new(ServerSettingGroup.Weapons, "半自动步枪", "weapons", "self-loading rifles", PublicRoomRuleKind.Boolean),
        new(ServerSettingGroup.Weapons, "栓动步枪", "weapons", "single-action rifles", PublicRoomRuleKind.Boolean),
        new(ServerSettingGroup.Weapons, "爆炸物", "weapons", "explosives", PublicRoomRuleKind.Boolean)
    };

    public static IReadOnlyList<PublicRoomRuleDefinition> All { get; } = Definitions;

    public static IEnumerable<PublicRoomRuleDefinition> InGroup(ServerSettingGroup group) =>
        Definitions.Where(definition => definition.Group == group);

    public static bool TryGetBoolean(PublicServerSettings? settings, PublicRoomRuleDefinition definition, out bool value)
    {
        value = false;
        if (settings is null ||
            definition.Kind != PublicRoomRuleKind.Boolean ||
            definition.GroupKey == "scales")
        {
            return false;
        }

        return settings.TryGetBoolean(definition.GroupKey, definition.FieldKey, out value);
    }

    public static bool TryGetPercent(PublicServerSettings? settings, PublicRoomRuleDefinition definition, out int percent)
    {
        percent = 0;
        if (settings is null ||
            definition.Kind is not (PublicRoomRuleKind.FactorPercent or PublicRoomRuleKind.Percent) ||
            !settings.TryGetScale(definition.FieldKey, out var factor) ||
            double.IsNaN(factor) ||
            double.IsInfinity(factor))
        {
            return false;
        }

        var normalized = definition.Kind == PublicRoomRuleKind.FactorPercent ? factor * 100d : factor;
        if (normalized < 0d || normalized > definition.MaxPercent)
            return false;

        percent = (int)Math.Round(normalized, MidpointRounding.AwayFromZero);
        return true;
    }
}
