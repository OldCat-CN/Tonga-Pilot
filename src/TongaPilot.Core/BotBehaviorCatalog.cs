using System.Globalization;

namespace TongaPilot.Core;

public sealed record BotBehaviorParameterDetail(string Label, string ValueText, string RangeText);

public sealed record BotBehaviorDefinition(string Key, string Title, string Description, string Group,
    string DefaultValue, double Maximum = 100, string EffectUp = "", string EffectDown = "")
{
    public bool IsSeconds => Key is "RespawnDelay" or "GiveUpSeconds";
    public bool IsOrder => Key == "DefaultOrder";
    public bool IsPlainPercent => !IsSeconds && !IsOrder && Key != "SquadSpawnChance";
    public int Step => IsOrder ? 50 : 1;
    public int TickFrequency => IsOrder ? 50 : IsSeconds ? 5 : 10;

    /// <summary>
    /// Returns the short, user-facing effect sentence for the current and draft
    /// values. Equal values describe the upward direction; once the draft moves
    /// below the current value the opposite wording is selected.
    /// </summary>
    public string GetEffectSource(string currentValue, string draftValue)
    {
        if (Key == "DefaultOrder" && !string.Equals(currentValue, draftValue, StringComparison.Ordinal))
        {
            return draftValue switch
            {
                "stop" => "改为停止移动：非紧急时留在原地，不主动移动",
                "roam" => "改为自由游走：更常自主移动，不固守目标",
                _ => "改为争夺目标：默认优先向目标区域移动"
            };
        }
        if (string.Equals(currentValue, draftValue, StringComparison.Ordinal))
            return EffectUp;
        if (!IsValid(currentValue) || !IsValid(draftValue))
            return EffectUp;
        return ToPosition(draftValue) >= ToPosition(currentValue)
            ? EffectUp
            : EffectDown.Length > 0 ? EffectDown : EffectUp;
    }

    // Both halves have their own scale so existing defaults are always at the midpoint.
    public string FromPosition(int position)
    {
        var p = Math.Clamp(position, 0, 100);
        if (IsOrder)
            return p < 25 ? "stop" : p > 75 ? "roam" : "objective";
        var normal = double.Parse(DefaultValue, CultureInfo.InvariantCulture);
        var value = IsSeconds
            ? p <= 50 ? normal * p / 50 : normal + (Maximum - normal) * (p - 50) / 50
            : Key == "SquadSpawnChance" ? p / 100.0 : p;
        return value.ToString("0.##", CultureInfo.InvariantCulture);
    }

    public int ToPosition(string value)
    {
        if (!IsValid(value))
            throw new ArgumentException("Invalid bot behavior value.", nameof(value));
        if (IsOrder)
            return value == "stop" ? 0 : value == "roam" ? 100 : 50;
        var number = double.Parse(value, CultureInfo.InvariantCulture);
        var normal = double.Parse(DefaultValue, CultureInfo.InvariantCulture);
        var p = IsSeconds
            ? number <= normal ? number / normal * 50 : 50 + (number - normal) / (Maximum - normal) * 50
            : Key == "SquadSpawnChance" ? number * 100 : number;
        return (int)Math.Round(Math.Clamp(p, 0, 100));
    }

    public bool IsValid(string value)
    {
        if (IsOrder)
            return value is "objective" or "roam" or "stop";
        if (!double.TryParse(value, NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) ||
            !double.IsFinite(n) || n < 0)
            return false;
        return IsSeconds || (Key == "SquadSpawnChance" ? n <= 1 : n <= 100 && n == Math.Floor(n));
    }

    public bool ValuesEquivalent(string firstValue, string secondValue)
    {
        if (string.Equals(firstValue, secondValue, StringComparison.Ordinal))
            return true;
        if (IsOrder || !IsValid(firstValue) || !IsValid(secondValue))
            return false;
        return double.TryParse(firstValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var first) &&
               double.TryParse(secondValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var second) &&
               first == second;
    }

    public string Display(string value)
    {
        if (IsOrder)
            return LauncherLocalization.T(value switch { "stop" => "停止移动", "roam" => "自由游走", _ => "争夺目标" });
        if (IsSeconds)
            return LauncherLocalization.F("{0} 秒", value);
        if (Key == "SquadSpawnChance")
            return (double.Parse(value, CultureInfo.InvariantCulture) * 100).ToString("0.##", CultureInfo.InvariantCulture) + "%";
        return value;
    }

    /// <summary>Compact value text for the one-screen board; full option labels stay in tooltips/help.</summary>
    public string DisplayCompact(string value)
    {
        if (IsOrder)
            return LauncherLocalization.T(value switch { "stop" => "停止", "roam" => "游走", _ => "目标" });
        return Display(value);
    }

    public IReadOnlyList<BotBehaviorParameterDetail> GetParameterDetails(string value)
    {
        var position = ToPosition(value);
        var coefficient = (position - 50) / 50d;
        var coefficientText = FormatSigned(coefficient);

        if (IsSeconds)
        {
            var mapping = Key == "RespawnDelay"
                ? "0→0s · 25→0.5s · 50→1s · 75→15.5s · 100→30s"
                : "0→0s · 25→7.5s · 50→15s · 75→67.5s · 100→120s";
            return new[]
            {
                new BotBehaviorParameterDetail("底层值", value + " s", "滑块映射 " + mapping),
                Key == "RespawnDelay"
                    ? new BotBehaviorParameterDetail("重生许可条件", "bot.deadTime >= Behavior.For(team).respawn", "还受部署队列、出生点和载具流程限制")
                    : new BotBehaviorParameterDetail("放弃救援规则", "倒地后等待底层值", "救援者最多额外 25s · 空降守方 25s · 最终决战不主动放弃"),
                Key == "RespawnDelay"
                    ? new BotBehaviorParameterDetail("初始计时", "首次加入和换图沿用 respawn", "只满足最早尝试时间，不保证立即部署")
                    : new BotBehaviorParameterDetail("输入范围", "支持非负精确秒数", "滑块右端是界面范围，底层解析没有固定上限")
            };
        }

        if (IsOrder)
        {
            return new[]
            {
                new BotBehaviorParameterDetail("底层命令", value, "0→stop · 50→objective · 100→roam"),
                new BotBehaviorParameterDetail("导航切换", "profile.order 改变时重置 Navigator", "清空游走目标并重新导航"),
                new BotBehaviorParameterDetail("高优先级任务", "goto 命令保持不变", "战斗、救援、驾驶和紧急任务仍可移动")
            };
        }

        var p = coefficientText;
        var internalAlias = Key switch
        {
            "AttackPressure" => "attack",
            "BattleAttraction" => "battle",
            "EngagementDistance" => "range",
            "FlankingAbility" => "flank",
            "DefenseCommitment" => "defense",
            "ObjectiveDiscipline" => "focus",
            "SquadCohesion" => "squad",
            "Awareness" => "awareness",
            "ReactionSpeed" => "reaction",
            "Marksmanship" => "aim",
            "CoverDiscipline" => "cover",
            "ReviveWillingness" => "revive",
            "ResupplyWillingness" => "supply",
            "EngineeringWillingness" => "engineer",
            "AntiVehicleWillingness" => "antitank",
            "VehicleUtilization" => "vehicle",
            _ => Key
        };

        var details = new List<BotBehaviorParameterDetail>();
        if (Key != "SquadSpawnChance")
        {
            details.Add(new BotBehaviorParameterDetail("内部系数", "p." + internalAlias + " = " + p,
                "0→-1.00 · 50→0 · 100→+1.00"));
        }

        switch (Key)
        {
            case "AttackPressure":
                details.AddRange(new[]
                {
                    new BotBehaviorParameterDetail("pushScale 公式", "1 - .40·attack - .25·focus + .25·range", "clamp 0.35–1.75"),
                    new BotBehaviorParameterDetail("guardDelta 公式", ".19·(defense - attack)", "守旗兵力预算与防守角色共同使用"),
                    new BotBehaviorParameterDetail("推进距离门槛", "攻旗 30.8 / 22 / 13.2m", "0 / 50 / 100 · 突袭 56 / 40 / 24m")
                });
                break;
            case "BattleAttraction":
                details.AddRange(new[]
                {
                    new BotBehaviorParameterDetail("distraction 公式", "clamp(1 + .55·battle - .65·focus, .15, 2)", "争夺旗点评分和枪声追踪共用"),
                    new BotBehaviorParameterDetail("枪声响应距离", "普通 19.5 / 30 / 40.5m", "0 / 50 / 100 · 目标方向 32.5 / 50 / 67.5m"),
                    new BotBehaviorParameterDetail("追踪记忆倍率", "有任务 .45 / 1 / 1.55×", "0 / 50 / 100 · 无任务 .6 / 1 / 1.4×")
                });
                break;
            case "EngagementDistance":
                details.AddRange(new[]
                {
                    new BotBehaviorParameterDetail("rangeScale 公式", "1 + .55·range", "0.45 / 1.00 / 1.55×"),
                    new BotBehaviorParameterDetail("普通步兵选敌", "45 / 100 / 155m", "0 / 50 / 100"),
                    new BotBehaviorParameterDetail("攻击者选敌", "97.5 / 150 / 202.5m", "0 / 50 / 100"),
                    new BotBehaviorParameterDetail("节弹距离", "18 / 40 / 62m", "副武器超距 15.75 / 35 / 54.25m")
                });
                break;
            case "FlankingAbility":
                details.AddRange(new[]
                {
                    new BotBehaviorParameterDetail("flankScale 公式", "1 - .25·flank", "0.75 / 1.00 / 1.25×"),
                    new BotBehaviorParameterDetail("常规绕侧距离", "85 / 68 / 51m", "0 / 50 / 100"),
                    new BotBehaviorParameterDetail("绕侧尝试概率", "0% / 原始 / 100%", "仍需可用路径、距离和导航检查"),
                    new BotBehaviorParameterDetail("横向绕行偏移", "65% / 100% / 135%", "0 / 50 / 100")
                });
                break;
            case "DefenseCommitment":
                details.AddRange(new[]
                {
                    new BotBehaviorParameterDetail("guardDelta 公式", ".19·(defense - attack)", "守旗预算与攻击积极性相互影响"),
                    new BotBehaviorParameterDetail("防守角色概率", "1% / 20% / 39%", "0 / 50 / 100"),
                    new BotBehaviorParameterDetail("守旗分配距离", "90 / 150 / 210m", "单一前线 132 / 220 / 308m"),
                    new BotBehaviorParameterDetail("受威胁增援", "2 / 4 / 6 人", "搜索距离 90 / 150 / 210m")
                });
                break;
            case "ObjectiveDiscipline":
                details.AddRange(new[]
                {
                    new BotBehaviorParameterDetail("任务有效时间", "18 / 45 / 72s", "0 / 50 / 100"),
                    new BotBehaviorParameterDetail("有任务追敌倍率", "1.65 / 1 / .35×", "越高越坚持当前目标"),
                    new BotBehaviorParameterDetail("攻旗推进门槛", "27.5 / 22 / 16.5m", "突袭 50 / 40 / 30m"),
                    new BotBehaviorParameterDetail("反载具搜索倍率", "1.15 / 1 / .85×", "与反载具意愿共同作用")
                });
                break;
            case "SquadCohesion":
                details.AddRange(new[]
                {
                    new BotBehaviorParameterDetail("真人队长关联范围", "27.5 / 50 / 72.5m", "0 / 50 / 100"),
                    new BotBehaviorParameterDetail("跟随站位半径", "1.35 / 1 / .65×", "越高越靠近队长"),
                    new BotBehaviorParameterDetail("同小队 Bot 救援", "30 / 40 / 50m", "0 / 50 / 100"),
                    new BotBehaviorParameterDetail("同小队真人救援", "60 / 80 / 100m", "真人补给优先权 .4 / 1 / 1.6×")
                });
                break;
            case "Awareness":
                details.AddRange(new[]
                {
                    new BotBehaviorParameterDetail("viewCos 公式", "cos(rad(60 + 30·awareness))", "水平总视角 60° / 120° / 180°"),
                    new BotBehaviorParameterDetail("近距离全向感知", "4 / 8 / 12m", "0 / 50 / 100"),
                    new BotBehaviorParameterDetail("发现时间倍率", "1.5 / 1 / .5×", "need=(.1 + distance·.008)·(1-.5·awareness)"),
                    new BotBehaviorParameterDetail("枪声响应距离", "18 / 30 / 42m", "目标方向 30 / 50 / 70m")
                });
                break;
            case "ReactionSpeed":
                details.AddRange(new[]
                {
                    new BotBehaviorParameterDetail("reactionScale 公式", "1 - .55·reaction", "1.55 / 1.00 / .45×"),
                    new BotBehaviorParameterDetail("8m 反应等待", ".31–.543 / .2–.35 / .09–.158s", "0 / 50 / 100"),
                    new BotBehaviorParameterDetail("开镜准备", ".3875 / .25 / .1125s", "0 / 50 / 100"),
                    new BotBehaviorParameterDetail("稳定射击等待", ".155 / .1 / .045s", "近距离基础值")
                });
                break;
            case "Marksmanship":
                details.AddRange(new[]
                {
                    new BotBehaviorParameterDetail("errorScale 公式", "1 - .70·aim", "1.70 / 1.00 / .30×"),
                    new BotBehaviorParameterDetail("基础瞄准误差", ".0255 / .015 / .0045rad", "约 1.461° / .859° / .258°"),
                    new BotBehaviorParameterDetail("每发附加误差", "1.7 / 1 / .3×", "持续瞄准和每发误差共同缩放"),
                    new BotBehaviorParameterDetail("连发误差增长", ".21 / .14 / .07", "0 / 50 / 100 · 不改武器自身散布")
                });
                break;
            case "CoverDiscipline":
                details.AddRange(new[]
                {
                    new BotBehaviorParameterDetail("受伤找掩体阈值", "35% / 60% / 85%", "0 / 50 / 100"),
                    new BotBehaviorParameterDetail("受压制触发阈值", ".75 / .5 / .25", "越高越容易触发找掩体"),
                    new BotBehaviorParameterDetail("掩体搜索冷却", "5.5 / 4 / 2.5s", "未找到掩体 8 / 6.5 / 5s"),
                    new BotBehaviorParameterDetail("烟雾压制阈值", ".92 / .70 / .48", "仍保留敌人距离和导航条件")
                });
                break;
            case "ReviveWillingness":
                details.AddRange(new[]
                {
                    new BotBehaviorParameterDetail("医疗兵救援 Bot", "30 / 60 / 90m", "0 / 50 / 100"),
                    new BotBehaviorParameterDetail("医疗兵救援真人", "21 / 60 / 99m", "真人目标调节幅度更大"),
                    new BotBehaviorParameterDetail("同小队 Bot 救援", "20 / 40 / 60m", "0 / 50 / 100"),
                    new BotBehaviorParameterDetail("同小队真人救援", "28 / 80 / 132m", "交火中仍尝试 6 / 20 / 34m")
                });
                break;
            case "ResupplyWillingness":
                details.AddRange(new[]
                {
                    new BotBehaviorParameterDetail("supplyRange 公式", "80·(1 + .50·supply)", "40 / 80 / 120m"),
                    new BotBehaviorParameterDetail("supplyInterval 公式", "1 - .40·supply", "1.4 / 1 / .6×"),
                    new BotBehaviorParameterDetail("低弹药判定", "10% / 25% / 40%", "补给意愿越高越早进入节弹逻辑"),
                    new BotBehaviorParameterDetail("自用医疗包阈值", "30% / 50% / 70%", "冷却 35 / 25 / 15s")
                });
                break;
            case "EngineeringWillingness":
                details.AddRange(new[]
                {
                    new BotBehaviorParameterDetail("修理血量阈值", "60% / 90% / 97%", "非对称计算，正向增幅更小"),
                    new BotBehaviorParameterDetail("受损载具搜索", "12 / 30 / 48m", "0 / 50 / 100"),
                    new BotBehaviorParameterDetail("建造任务名额", "补给站 -2 / 0 / +2", "固定武器 -1 / 0 / +1 · 普通工事 -3 / 0 / +3"),
                    new BotBehaviorParameterDetail("建造分配距离", ".5 / 1 / 1.5×", "前哨任务名额 -2 / 0 / +2")
                });
                break;
            case "AntiVehicleWillingness":
                details.AddRange(new[]
                {
                    new BotBehaviorParameterDetail("huntScale 公式", "clamp(1 + .55·antitank - .15·focus, .3, 1.6)", "追击和反装甲搜索共同使用"),
                    new BotBehaviorParameterDetail("标记载具追击", "54 / 120 / 186m", "未标记搜索 33.75 / 75 / 116.25m"),
                    new BotBehaviorParameterDetail("火箭攻击冷却", "8.1 / 6 / 3.9s", "布雷成功 28 / 20 / 12s"),
                    new BotBehaviorParameterDetail("突击兵目标占比", "32% / 50% / 68%", "医疗 28 / 22 / 16% · 支援 27 / 20 / 13%")
                });
                break;
            case "VehicleUtilization":
                details.AddRange(new[]
                {
                    new BotBehaviorParameterDetail("vehicleChance 公式", ".35 + (.60 if vehicle>0 else .35)·vehicle", "0% / 35% / 95%"),
                    new BotBehaviorParameterDetail("vehicleReach 公式", "1 + .5·vehicle", ".5 / 1 / 1.5×"),
                    new BotBehaviorParameterDetail("载具搜索距离", "20 / 40 / 60m", "搭乘距离 12.5 / 25 / 37.5m"),
                    new BotBehaviorParameterDetail("总部坦克上限", "0 / 3 / 5 辆", "固定和防空武器搜索 .5 / 1 / 1.5×")
                });
                break;
            case "SquadSpawnChance":
                details.AddRange(new[]
                {
                    new BotBehaviorParameterDetail("底层概率", (double.Parse(value, CultureInfo.InvariantCulture) * 100d).ToString("0.##", CultureInfo.InvariantCulture) + "%", "0→0% · 50→50% · 100→100%"),
                    new BotBehaviorParameterDetail("effectiveSquadChance 公式", "base + (max(base, .85) - base)·pressure", "前线压力会把常规尝试概率推向至少 85%"),
                    new BotBehaviorParameterDetail("部署范围", "小队成员、信标和部分载具乘员位置", "紧急防守、登陆和失败保底逻辑仍可能单独执行")
                });
                break;
        }

        return details;
    }

    private static string FormatSigned(double value) => value switch
    {
        > 0 => "+" + value.ToString("0.00", CultureInfo.InvariantCulture),
        < 0 => value.ToString("0.00", CultureInfo.InvariantCulture),
        _ => "0.00"
    };
}

public static class BotBehaviorCatalog
{
    public static IReadOnlyList<BotBehaviorDefinition> All { get; } = Array.AsReadOnly(new[]
    {
        new BotBehaviorDefinition("AttackPressure", "进攻积极性", "提高后减少留守名额，并调整原有攻旗和突袭目标推进阈值。", "战略与协同", "50",
            EffectUp: "提高后：留守更少，更积极攻旗与突袭",
            EffectDown: "降低后：留守更多，攻旗与突袭更谨慎"),
        new BotBehaviorDefinition("BattleAttraction", "交火欲望", "提高后增强原有争夺旗点评分、枪声响应和失去视野后的追踪倾向。", "战略与协同", "50",
            EffectUp: "提高后：更愿意争夺旗点，更快响应枪声",
            EffectDown: "降低后：争夺旗点与追踪枪声的意愿更弱"),
        new BotBehaviorDefinition("EngagementDistance", "交火距离", "提高后扩大选敌范围，并调整自动武器和副武器的原有超距判断。", "战斗与生存", "50",
            EffectUp: "提高后：更远的敌人也会进入交火范围",
            EffectDown: "降低后：只在更近距离内选择敌人交火"),
        new BotBehaviorDefinition("FlankingAbility", "绕侧能力", "提高后调整原有侧翼路线的尝试概率、距离和落点评分。", "战略与协同", "50",
            EffectUp: "提高后：更常绕侧，尝试更多侧翼路线",
            EffectDown: "降低后：更少绕侧，更倾向正面接敌"),
        new BotBehaviorDefinition("DefenseCommitment", "防守意愿", "提高后分配更多兵力守旗，已到达目标的个体也会更坚持防守。", "战略与协同", "50",
            EffectUp: "提高后：更多兵力守旗，防守更坚定",
            EffectDown: "降低后：守旗兵力更少，防守角色更少"),
        new BotBehaviorDefinition("ObjectiveDiscipline", "目标专注度", "提高后优先完成当前任务，减少追逐远处敌人和偏离目标。", "战略与协同", "50",
            EffectUp: "提高后：更专注当前任务，减少追敌偏离",
            EffectDown: "降低后：更愿意追敌，任务专注度下降"),
        new BotBehaviorDefinition("SquadCohesion", "小队凝聚力", "提高后增强跟随真人队长、同小队救援与补给的原有倾向。", "战略与协同", "50",
            EffectUp: "提高后：更贴近队长，更愿意救援和补给",
            EffectDown: "降低后：与队长距离更松，救援补给意愿更低"),
        new BotBehaviorDefinition("Awareness", "战场警觉性", "提高后扩大观察范围，并增强对附近威胁的发现倾向。", "战斗与生存", "50",
            EffectUp: "提高后：观察范围更广，更早发现附近威胁",
            EffectDown: "降低后：观察范围更窄，威胁更难被察觉"),
        new BotBehaviorDefinition("ReactionSpeed", "反应速度", "提高后缩短发现敌人后的反应等待时间。", "战斗与生存", "50",
            EffectUp: "提高后：发现敌人后反应更快，开镜更迅速",
            EffectDown: "降低后：发现敌人后反应更慢，开镜更迟"),
        new BotBehaviorDefinition("Marksmanship", "射击精度", "提高后减小瞄准与每发射击的角度误差，减缓连发偏差增长。武器自身散布保持原样。", "战斗与生存", "50",
            EffectUp: "提高后：瞄准更准，连发时的误差增长更慢",
            EffectDown: "降低后：瞄准误差更大，连发更容易失准"),
        new BotBehaviorDefinition("CoverDiscipline", "掩体意识", "提高后更积极寻找和利用掩体，并减少暴露。", "战斗与生存", "50",
            EffectUp: "提高后：更主动找掩体，减少暴露与压制",
            EffectDown: "降低后：更少主动找掩体，更容易在火线暴露"),
        new BotBehaviorDefinition("ReviveWillingness", "救援意愿", "提高后更愿意前往倒地队友处实施救援。", "支援与载具", "50",
            EffectUp: "提高后：更愿意靠近并救援倒地队友",
            EffectDown: "降低后：更少主动救援，救援距离更短"),
        new BotBehaviorDefinition("ResupplyWillingness", "补给意愿", "提高后更积极寻找补给、为队友补给，并扩大补给搜索范围。", "支援与载具", "50",
            EffectUp: "提高后：更主动补给队友，搜索范围更大",
            EffectDown: "降低后：更少主动补给，搜索范围更小"),
        new BotBehaviorDefinition("EngineeringWillingness", "工程与修理意愿", "提高后更愿意修理友军载具、建造工事和维护设施。", "支援与载具", "50",
            EffectUp: "提高后：更愿意修载具、建工事和维护设施",
            EffectDown: "降低后：更少修理、建造和维护设施"),
        new BotBehaviorDefinition("AntiVehicleWillingness", "反载具意愿", "提高后优先寻找并追击敌方载具，增加使用反载具装备的倾向。", "支援与载具", "50",
            EffectUp: "提高后：更主动搜索、追击并攻击敌方载具",
            EffectDown: "降低后：更少主动寻找和追击敌方载具"),
        new BotBehaviorDefinition("VehicleUtilization", "载具使用意愿", "提高后更愿意寻找、驾驶和乘坐可用载具。", "支援与载具", "50",
            EffectUp: "提高后：更愿意寻找、驾驶和乘坐可用载具",
            EffectDown: "降低后：更少主动使用载具，更多徒步行动"),
        new BotBehaviorDefinition("RespawnDelay", "重生等待时间", "阵亡后最早尝试重生的秒数，仍需等待部署队列和游戏许可。中点为 1 秒，右端为 30 秒。", "出生与命令", "1", 30,
            EffectUp: "提高后：阵亡后等待更久再尝试重生",
            EffectDown: "降低后：阵亡后更快尝试重生"),
        new BotBehaviorDefinition("GiveUpSeconds", "放弃救援等待时间", "倒地后的基础等待秒数，中点为 15 秒，右端为 120 秒。空降守方固定等候 25 秒，最终决战不主动放弃。", "出生与命令", "15", 120,
            EffectUp: "提高后：倒地等待更久才放弃，留更多救援时间",
            EffectDown: "降低后：倒地后更快放弃，留给救援的时间更短"),
        new BotBehaviorDefinition("SquadSpawnChance", "小队部署概率", "原有小队部署基础概率，中点为 50%。前线压力可提高实际尝试概率，紧急与失败保底规则保留。", "出生与命令", "0.5", 1,
            EffectUp: "提高后：更常尝试部署在小队队友身边",
            EffectDown: "降低后：更少尝试小队部署，更多常规部署"),
        new BotBehaviorDefinition("DefaultOrder", "默认行动命令", "左端选择上游停止命令，中点争夺目标，右端游走。救援、战斗、载具和紧急任务仍按原有优先级执行。", "出生与命令", "objective",
            EffectUp: "更改后：调整空闲时的默认去向与移动方式",
            EffectDown: "更改后：调整空闲时的默认去向与移动方式")
    });

    public static BotBehaviorDefinition Get(string key) =>
        All.FirstOrDefault(x => x.Key == key) ?? throw new ArgumentException("Unknown bot behavior.", nameof(key));

    public static string ScopeTitle(string scope) => scope switch
    {
        "all" => "双方",
        "team1" => "队伍 1（同盟国）",
        "team2" => "队伍 2（轴心国）",
        _ => throw new ArgumentException("Invalid bot behavior scope.", nameof(scope))
    };
}
