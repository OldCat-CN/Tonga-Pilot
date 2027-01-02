using System.Collections.ObjectModel;
using TongaPilot.Application.Launcher;
using TongaPilot.Application.Mvvm;
using TongaPilot.Core;

namespace TongaPilot.ViewModels;

public sealed record HelpTopicItem(string Key, string Title);
public sealed record HelpSection(string Title, string Body);

public sealed class HelpViewModel : LocalizedViewModelBase
{
    private int _selectedIndex;
    private IReadOnlyList<HelpSection> _sections = Array.Empty<HelpSection>();

    public HelpViewModel(LauncherContext context)
        : base(context, PageIds.Help, "帮助", isFeaturePage: false)
    {
        Topics = BuildTopics();
        RefreshSections();
    }

    public IReadOnlyList<HelpTopicItem> Topics { get; private set; }
    public IReadOnlyList<HelpSection> Sections
    {
        get => _sections;
        private set => SetProperty(ref _sections, value);
    }
    public string Subtitle => T("按模块查看按钮与功能说明。点击左侧模块切换页面。");

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            var clamped = Math.Clamp(value, 0, Topics.Count - 1);
            if (SetProperty(ref _selectedIndex, clamped) && Topics.Count > 0)
                RefreshSections();
        }
    }

    public void Select(string key)
    {
        var index = 0;
        for (var i = 0; i < Topics.Count; i++)
        {
            if (string.Equals(Topics[i].Key, key, StringComparison.OrdinalIgnoreCase))
            {
                index = i;
                break;
            }
        }
        SelectedIndex = index;
    }

    protected override void RefreshLocalization()
    {
        var selectedKey = Topics.Count == 0 ? "online" : Topics[Math.Clamp(_selectedIndex, 0, Topics.Count - 1)].Key;
        Topics = BuildTopics();
        OnPropertyChanged(nameof(Topics));
        OnPropertyChanged(nameof(Subtitle));
        var index = 0;
        for (var i = 0; i < Topics.Count; i++)
        {
            if (Topics[i].Key == selectedKey)
            {
                index = i;
                break;
            }
        }
        _selectedIndex = index;
        OnPropertyChanged(nameof(SelectedIndex));
        RefreshSections();
    }

    private static IReadOnlyList<HelpTopicItem> BuildTopics() => new[]
    {
        new HelpTopicItem("online", LauncherLocalization.T("在线联机")),
        new HelpTopicItem("lan", LauncherLocalization.T("局域网联机")),
        new HelpTopicItem("room", LauncherLocalization.T("游戏房间设置")),
        new HelpTopicItem("bot", LauncherLocalization.T("人机控制"))
    };

    private void RefreshSections()
    {
        if (Topics.Count == 0)
            return;
        var key = Topics[Math.Clamp(_selectedIndex, 0, Topics.Count - 1)].Key;
        var topicSections = key switch
        {
            "online" => BuildOnline(),
            "lan" => BuildLan(),
            "room" => BuildRoom(),
            _ => BuildBot()
        };
        var sections = new List<HelpSection>(topicSections.Count + 1)
        {
            new HelpSection(L("强制离线与使用限制"),
                L("禁止使用本启动器进入《战地 5》官方服务器和官方社区服务器；仅允许用于 TONGA 服务器与已授权的私有局域网服务器。启动游戏后强制自动离线，不提供关闭选项；所选 Tonga.dll 不支持强制离线握手时，启动器会拒绝启动或连接。强制离线只切换 BFV/EA 的在线状态，仍需 EA/Steam 登录。"))
        };
        sections.AddRange(topicSections);
        Sections = sections;
    }

    private static string JoinSections(params (string Title, string Body)[] sections) => string.Empty;

    private static IReadOnlyList<HelpSection> BuildOnline() => new[]
    {
        new HelpSection(L("开始之前"),
            L("先点击“启动游戏”并等待连接成功。功能解锁后，主菜单会显示在线与局域网入口。\n" +
              "• 顶栏“返回”回到上一页；上一页是主菜单时不再显示“主菜单”；\n" +
              "• 顶栏“主菜单”切换到主菜单；加入房间后，返回或主菜单会先确认退出房间；\n" +
              "• “控制台”不再放在顶栏；加入房间后，它会显示在各页面标题右侧的动作区，与“复制查房码”等页面操作并列；\n" +
              "• 主菜单顶栏的“启动页”只在主菜单显示；确认后会关闭由本次启动器启动的 BFV 并返回启动页（无响应时会被强制结束），不结束 Steam 或 EAAC 服务；\n" +
              "• 关闭启动器时，如本次启动器跟踪的 BFV 仍在运行，会先确认；确认后先关闭游戏，再退出启动器。")),
        new HelpSection(L("加入在线对战"),
            L("• 刷新目录 / 筛选 / 自动刷新（30 秒）：刷新公共房间列表，并按名称、房间号、地图、模式或地区筛选。\n" +
              "• 点击房间：打开房间详情；规则按启动器的 49 项 BFV 设置分组显示，Tonga 未公开的项显示为——，并显示公共目录玩家名单。\n" +
              "• 参战 / 观战：从详情页加入房间；密码房间会先要求输入密码。\n" +
              "• 发送加入请求后，详情页显示请求状态，连接结果请查看游戏；底部提供退出房间，页面标题右侧提供控制台。")),
        new HelpSection(L("创建在线对战"),
            L("• 创建在线对战：按当前房间设置创建房间；成功后会进入房间控制台。\n" +
              "• 保存为房间默认设置：把当前房间设置保存为下次创建时使用的默认值。")),
        new HelpSection(L("房间控制台"),
            L("• 开始下一回合会按当前地图、模式和已保存规则开始对局。\n" +
              "• 游戏模式和地图 / 服务器设置 / Bot 行为 / 控制台可打开对应工具，日志统一在控制台查看。\n" +
              "• 房间玩家面板：可换边、踢出玩家，或新增/移除 Bot。\n" +
              "• 关闭房间：确认后结束当前房主会话并让 BFV 返回大厅，不关闭 BFV。"))
    };

    private static IReadOnlyList<HelpSection> BuildLan() => new[]
    {
        new HelpSection(L("准备条件"),
            L("房主和加入者需使用相同版本的 Tonga-Pilot 和 Tonga.dll，并保持 EA/Steam 登录。普通小网段和可转发广播的虚拟局域网（如 Radmin VPN）可自动发现；跨子网时由成员输入房主 IP 或查房码定向查询，房主需在局域网设置中开启“允许跨子网联机”；Tailscale 等 /32 点对点网卡仅支持定向查询，房主端会自动按定向查询处理；首次联机请允许 Windows 防火墙在所选网卡所在网络上的访问。")),
        new HelpSection(L("创建局域网对战"),
            L("• 刷新网卡：重新读取当前电脑的局域网网卡。\n" +
              "• 局域网网卡：选择房主与加入者共同的局域网或虚拟局域网网卡（如 Radmin VPN）。\n" +
              "• 允许跨子网联机：默认关闭；启用后只接受私网来源的定向 LL1 查询，不主动广播，也不扫描地址段；选择 Tailscale 等 /32 点对点网卡时该选项会自动勾选并锁定；实际连通仍取决于双方网络路由、防火墙和版本。\n" +
              "• 创建局域网对战：按当前设置创建房间并启动 LL1 应答；成功后进入局域网房间控制页，并生成查房码。创建成功后会记住本次开局地图和模式，供下次开局使用。\n" +
              "• 房间创建后，成员可通过自动发现或输入房主 IP/查房码加入；房主看到的是成员路由器的 WAN 地址。\n" +
              "• 顶部导航用于返回，关闭房间会断开对局并停止广播，BFV 保持运行。")),
        new HelpSection(L("加入局域网对战"),
            L("• 局域网网卡 / 刷新网卡：选择承载目标网络的网卡并刷新列表。\n" +
              "• 发现方式：普通小网段和可转发广播的虚拟网卡默认自动发现；普通物理大网段默认仅手动查询，可手动切换；Tailscale 等 /32 点对点网卡仅支持手动定向查询。\n" +
              "• 手动查询 + 查询：输入房主 IP（可跨子网）或完整查房码，只向单个目标发送定向查询。\n" +
              "• 查看详情 / 双击房间：打开选中房间的详情；详情页显示局域网广播的地图、模式、人数、刷新率、房主规则快照等信息并定时刷新。\n" +
              "• 加入房间：在详情页确认后加入；密码房间会先要求输入密码，加入后停留在详情页，可退出房间或从页面标题右侧打开控制台。\n" +
              "• 复制查房码：复制选中房间的查房码。")),
        new HelpSection(L("局域网房间控制"),
            L("• 复制查房码：复制当前房主 IP 与房间 ID。\n" +
              "• 开始下一回合会按当前地图、模式和已保存规则开始对局。\n" +
              "• 保存为房间默认设置 / 游戏模式和地图 / 服务器设置 / Bot 行为：打开或保存对应工具。\n" +
              "• 房间玩家面板：换边、踢出玩家、新增或移除 Bot。\n" +
              "• 关闭房间：确认后停止广播、结束房主会话并让 BFV 返回大厅，不关闭 BFV。"))
    };

    private static IReadOnlyList<HelpSection> BuildRoom() => new[]
    {
        new HelpSection(L("房间参数"),
            L("• 服务器名称 / 加入密码：设置房间名称和加入所需密码；密码留空表示无需密码。\n" +
              "• 地图 / 模式：只能从下拉列表选择，不能手动输入。\n" +
              "• 最大玩家数 / 刷新率：限制房间人数并设置服务器刷新率。\n" +
              "• 兵力值 / 回合时间：使用滑块调整，按 10% 吸附；兵力值为 0 表示无限制。\n" +
              "• 禁用准备阶段 / 主持者观战 / 使用代理 (UseProxy)：按需勾选；“主持者观战”让主持者以旁观者身份加入。\n" +
              "• 创建前保存为房间默认设置：创建房间前勾选，可把当前参数保存为下次的默认值。")),
        new HelpSection(L("服务器规则"),
            L("• 分类按钮：兵种、配备、其他、规则、载具、武器；右侧显示当前分类的服务器规则。\n" +
              "• 保存规则：把当前规则写入启动器的规则配置。\n" +
              "• 保存规则后，在创建房间或开始下一回合时应用。\n" +
              "• 载入当前配置会读取启动器已保存的规则，丢弃未保存修改前会要求确认。\n" +
              "• 恢复默认会恢复启动器默认规则，创建页的兵力值和回合时限仍在左侧调整。之后保存规则，并在创建房间或开始下一回合时应用。")),
        new HelpSection(L("地图与回合控制"),
            L("• 开始下一回合会应用当前地图、模式、房间参数和已保存的服务器规则。\n" +
              "• 模式标志中的“禁用准备阶段”保留，在创建房间或开始下一回合时应用。\n" +
              "• 保存为房间默认设置：保存当前房间参数，供创建房间时使用。")),
        new HelpSection(L("权限"),
            L("• 独立“服务器设置”页仅房主可进入；没有主持房间时，可在在线或局域网房间设置页右侧编辑本地规则配置。\n" +
              "• 在线/局域网房间设置页的“保存规则”只写启动器规则配置，不要求主持房间。"))
    };

    private static IReadOnlyList<HelpSection> BuildBot()
    {
        var sections = new List<HelpSection>
        {
            new(L("安装与更新"),
                L("• “本地”显示游戏目录中已安装插件的提交，“最新”显示远端 main 提交；本地较旧时显示绿色“发现更新”和上箭头，点击“一键更新”即可联网下载并安装。检查完成后若未安装，按钮显示“一键安装”，可直接安装最新版。\n" +
                  "• 一键安装和更新只部署 plugin.json、README.md、Server、Shared 和 Client 内容，并在更新前自动备份旧插件。更新时保留本地 Shared/Config.lua 和 data 目录内容。安装或更换插件代码后，下次启动游戏时生效。只调整参数或增减 Bot 不需要重开。\n" +
                  "• 卸载后“本地”显示“未安装”、状态显示“已卸载”；旧插件及其中的数据可在备份目录中恢复，其他 modlist 条目会保留。")),
            new(L("页面与按钮"),
                L("• 顶部“服务器实例目录”为只读显示；顶部仅在目录与调整范围之间有一条竖线，字段标签与值左右排列。\n" +
                  "• 调整范围：双方、队伍 1、队伍 2；单队页只修改该队的覆盖，当前值不同于全局时标“本队独立”。\n" +
                  "• 双方页只显示两队相同的当前值；两队当前值不同时显示“— / 双方不一致”，不显示增减量，仍可在右侧设置统一目标，保存并应用确认后两队一起变为目标值。\n" +
                  "• 左卡带“实时”标记；滑块只修改草稿。出现“待保存”后点击“保存并应用”，成功才写入并同步当前值；“实时”标记不表示拖动时即时变化。\n" +
                  "• 四个分类页签切换：战略与协同 6 项、战斗与生存 5 项、支援与载具 5 项、出生与命令 4 项。\n" +
                  "• 恢复默认只把默认值不同于当前有效值的项（以及双方不一致项）标为待保存，数值已一致的项不算修改；恢复默认、放弃更改只改草稿。读取局内当前值只在主持房间时可用，并会先确认覆盖草稿。"))
        };
        var builder = new System.Text.StringBuilder();
        builder.AppendLine(L("共 20 项：战略与协同 6 项、战斗与生存 5 项、支援与载具 5 项、出生与命令 4 项。普通滑块范围为 0–100，中点为默认 50；重生等待时间和放弃救援等待时间可直接输入精确秒数，小队部署概率中点为 50%，默认行动命令分为停止移动、争夺目标、自由游走三档。"));
        foreach (var group in BotBehaviorCatalog.All.GroupBy(item => item.Group))
        {
            builder.AppendLine();
            builder.AppendLine("◆ " + LauncherLocalization.T(group.Key));
            foreach (var item in group)
            {
                builder.AppendLine($"• {LauncherLocalization.T(item.Title)} — {LauncherLocalization.T(item.Description)}");
            }
        }
        sections.Add(new HelpSection(L("20 项行为参数"), builder.ToString().Trim()));
        sections.Add(new HelpSection(L("Bot 数量管理"),
            L("• 新增 Bot：选择数量（1–32）和目标队伍（均衡分配、当前阵营名称；阵营未知时显示队伍 1、队伍 2）；每队总人数含真人不超过 32。\n" +
              "• 移除 Bot：选择移除数量和目标队伍；实际移除数量以插件回报为准。\n" +
              "• 这些操作只在房主对局中可用。")));
        sections.Add(new HelpSection(L("游戏内命令"),
            L("• 在聊天框输入 `!bots behavior help` 查看完整命令。\n" +
              "• 例如 `!bots behavior set team1 battle 80` 提高队伍 1 交火欲望；`!bots behavior reset team1 all` 清除该队所有单项覆盖。\n" +
              "• 开放公共房间前，请在插件配置中设置管理员。")));
        return sections;
    }

    private static string L(string source) => LauncherLocalization.T(source);
}
