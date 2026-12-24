using System.Globalization;

namespace TongaPilot.Core;

public sealed record BotBehaviorDefinition(string Key, string Title, string Description, string Group,
    string DefaultValue, double Maximum = 100)
{
    public bool IsSeconds => Key is "RespawnDelay" or "GiveUpSeconds";
    public bool IsOrder => Key == "DefaultOrder";
    public int Step => IsOrder ? 50 : 1;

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
}

public static class BotBehaviorCatalog
{
    public static IReadOnlyList<BotBehaviorDefinition> All { get; } = Array.AsReadOnly(new[]
    {
        new BotBehaviorDefinition("AttackPressure", "进攻积极性", "提高后增加进攻兵力，并在交战中沿可达路径接近敌人。占点、防守与生存任务仍有优先级。", "战略与协同", "50"),
        new BotBehaviorDefinition("BattleAttraction", "交火欲望", "提高后更偏向已知交战区域，允许途中支援附近战斗，并在可见敌人前主动接近。", "战略与协同", "50"),
        new BotBehaviorDefinition("EngagementDistance", "交火距离", "提高后扩大选敌范围并在更远处停步交战。各类步兵枪械均使用接近距离，伤害与弹速不变。", "战斗与生存", "50"),
        new BotBehaviorDefinition("FlankingAbility", "绕侧能力", "提高后更偏向敌人较少的旗帜，并增加侧翼和敌后路径的选择倾向。", "战略与协同", "50"),
        new BotBehaviorDefinition("DefenseCommitment", "防守意愿", "提高后分配更多兵力守旗，已到达目标的个体也会更坚持防守。", "战略与协同", "50"),
        new BotBehaviorDefinition("ObjectiveDiscipline", "目标专注度", "提高后优先完成当前任务，减少追逐远处敌人和偏离目标。", "战略与协同", "50"),
        new BotBehaviorDefinition("SquadCohesion", "小队凝聚力", "提高后更愿意跟随队长和队友，减少独自分散。", "战略与协同", "50"),
        new BotBehaviorDefinition("Awareness", "战场警觉性", "提高后扩大观察范围，并增强对附近威胁的发现倾向。", "战斗与生存", "50"),
        new BotBehaviorDefinition("ReactionSpeed", "反应速度", "提高后缩短发现敌人后的反应等待时间。", "战斗与生存", "50"),
        new BotBehaviorDefinition("Marksmanship", "射击精度", "提高后减小瞄准与每发射击的角度误差，减缓连发偏差增长。武器自身散布保持原样。", "战斗与生存", "50"),
        new BotBehaviorDefinition("CoverDiscipline", "掩体意识", "提高后更积极寻找和利用掩体，并减少暴露。", "战斗与生存", "50"),
        new BotBehaviorDefinition("ReviveWillingness", "救援意愿", "提高后更愿意前往倒地队友处实施救援。", "支援与载具", "50"),
        new BotBehaviorDefinition("ResupplyWillingness", "补给意愿", "提高后更积极寻找补给、为队友补给，并扩大补给搜索范围。", "支援与载具", "50"),
        new BotBehaviorDefinition("EngineeringWillingness", "工程与修理意愿", "提高后更愿意修理友军载具、建造工事和维护设施。", "支援与载具", "50"),
        new BotBehaviorDefinition("AntiVehicleWillingness", "反载具意愿", "提高后优先寻找并追击敌方载具，增加使用反载具装备的倾向。", "支援与载具", "50"),
        new BotBehaviorDefinition("VehicleUtilization", "载具使用意愿", "提高后更愿意寻找、驾驶和乘坐可用载具。", "支援与载具", "50"),
        new BotBehaviorDefinition("RespawnDelay", "重生等待时间", "阵亡后最早尝试重生的秒数，仍需等待部署队列和游戏许可。中点为 1 秒，右端为 30 秒。", "出生与命令", "1", 30),
        new BotBehaviorDefinition("GiveUpSeconds", "放弃救援等待时间", "倒地后的基础等待秒数，中点为 15 秒，右端为 120 秒。救援途中可延长，最终决战不主动放弃。", "出生与命令", "15", 120),
        new BotBehaviorDefinition("SquadSpawnChance", "小队部署概率", "常规小队部署尝试概率，中点为 50%。需要安全队友或信标，紧急部署另有保底规则。", "出生与命令", "0.5", 1),
        new BotBehaviorDefinition("DefaultOrder", "默认行动命令", "左端步兵停步还击，中点争夺目标，右端游走。脱离水面、返回战区和已进入载具另有规则。", "出生与命令", "objective")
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
