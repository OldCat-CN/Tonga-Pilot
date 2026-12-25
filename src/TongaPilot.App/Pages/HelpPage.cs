using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

/// <summary>
/// Player-facing quick guide with four switchable modules. Like settings, help
/// is a shell utility rather than an RCON-gated feature page.
/// </summary>
internal sealed class HelpPage : AppPage
{
    private enum HelpTopic
    {
        Online,
        Lan,
        RoomSettings,
        Bot
    }

    private readonly Dictionary<HelpTopic, Button> _topicButtons = new();
    private readonly Dictionary<HelpTopic, Control> _topicPanels = new();
    private Panel _contentHost = null!;
    private HelpTopic? _activeTopic;

    public HelpPage(ILauncherHost host)
        : base(PageIds.Help, "帮助", host)
    {
        View.AutoScroll = false;
        BuildUi();
    }

    public override bool IsFeaturePage => false;

    private void BuildUi()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 178));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var header = BuildHeader();
        root.Controls.Add(header, 0, 0);
        root.SetColumnSpan(header, 2);
        root.Controls.Add(BuildTopicRail(), 0, 1);

        _contentHost = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        root.Controls.Add(_contentHost, 1, 1);

        _topicPanels[HelpTopic.Online] = BuildTopicPanel(
            ("开始之前",
                "先点击“启动游戏”并等待连接成功。功能解锁后，主菜单会显示在线与局域网入口。\n" +
                "• 顶部“返回”回到上一页；上一页是主菜单时不再显示“返回主菜单”；\n" +
                "• 顶部“返回主菜单”切换到主菜单；加入房间后，返回或返回主菜单会先确认退出房间；\n" +
                "• 顶部“控制台”只在加入房间后显示，位于“返回主菜单”右侧；\n" +
                "• 顶部“返回启动页”只在主菜单显示，会断开连接并结束房主控制，但不会关闭 BFV。"),
            ("加入在线对战",
                "• 刷新目录 / 筛选 / 自动刷新（30 秒）：刷新公共房间列表，并按名称、房间号、地图、模式或地区筛选。\n" +
                "• 点击房间：打开房间详情，查看公开规则和公共目录玩家名单。\n" +
                "• 参战 / 观战：从详情页加入房间；密码房间会先要求输入密码。\n" +
                "• 发送加入请求后，详情页显示请求状态，连接结果请查看游戏；底部提供退出房间，顶部提供控制台。\n" +
                "• 复制链接位于详情页右上；打开 TONGA 链接... 仍可从列表工具栏输入房间链接。"),
            ("创建在线对战",
                "• 创建在线对战：按当前房间设置创建房间；成功后会进入房间控制台。\n" +
                "• 保存为房间默认设置：把当前房间设置保存为下次创建时使用的默认值。"),
            ("房间控制台",
                "• 开始地图：按当前地图和模式开始或切换对局。\n" +
                "• 更新运行中设置 / 重启当前回合 / 立即禁用准备阶段：分别更新运行时设置、重启回合和关闭准备阶段。\n" +
                "• 地图轮换 / 服务器设置 / Bot 行为 / 控制台可打开对应工具，日志统一在控制台查看。\n" +
                "• 房间玩家面板：可换边、踢出玩家，或新增/移除 Bot。\n" +
                "• 关闭房间：确认后结束当前房主会话并让 BFV 返回大厅，不关闭 BFV。"));

        _topicPanels[HelpTopic.Lan] = BuildTopicPanel(
            ("准备条件",
                "房主和加入者必须在同一私有 IPv4 子网内，使用相同版本的 Tonga-Pilot 和 Tonga.dll，并保持 EA/Steam 登录；首次联机请允许 Windows 防火墙的专用网络访问。"),
            ("创建局域网对战",
                "• 刷新网卡：重新读取当前电脑的局域网网卡。\n" +
                "• 局域网网卡：选择房主与加入者共同的子网网卡。\n" +
                "• 创建局域网对战：按当前设置创建并广播房间；成功后进入局域网房间控制页，并生成查房码。\n" +
                "• 开服后，在局域网房间控制页复制查房码，加入者可用它手动查询。\n" +
                "• 顶部导航用于返回，关闭房间会断开对局并停止广播，BFV 保持运行。"),
            ("加入局域网对战",
                "• 局域网网卡 / 刷新网卡：选择与房主同一子网的网卡并刷新列表。\n" +
                "• 开始发现 / 停止发现：开始或停止自动发现局域网房间。\n" +
                "• 手动查询 + 查询：输入对方 IP 或查房码后查询；没有自动发现结果时使用。\n" +
                "• 加入房间 / 双击房间：加入选中的房间；密码房间会先要求输入密码。\n" +
                "• 复制查房码：复制选中房间的查房码。"),
            ("局域网房间控制",
                "• 复制查房码：复制当前房间的查房码。\n" +
                "• 开始地图：按当前地图和模式开始或切换对局。\n" +
                "• 更新运行中设置：更新名称、人数、兵力值、回合时间和准备阶段。\n" +
                "• 重启当前回合 / 立即禁用准备阶段：重新开始当前回合或关闭准备阶段。\n" +
                "• 保存为房间默认设置 / 地图轮换 / 服务器设置 / Bot 行为：打开或保存对应工具。\n" +
                "• 房间玩家面板：换边、踢出玩家、新增或移除 Bot。\n" +
                "• 关闭房间：确认后停止广播、结束房主会话并让 BFV 返回大厅，不关闭 BFV。"));

        _topicPanels[HelpTopic.RoomSettings] = BuildTopicPanel(
            ("房间参数",
                "• 服务器名称 / 加入密码：设置房间名称和加入所需密码；密码留空表示无需密码。\n" +
                "• 地图 / 模式：只能从下拉列表选择，不能手动输入。\n" +
                "• 最大玩家数 / 刷新率：限制房间人数并设置服务器刷新率。\n" +
                "• 兵力值 / 回合时间：使用滑块调整，按 10% 吸附；兵力值为 0 表示无限制。\n" +
                "• 禁用准备阶段 / 主持者观战 / 使用代理 (UseProxy)：按需勾选；“主持者观战”让主持者以旁观者身份加入。\n" +
                "• 创建前保存为房间默认设置：创建房间前勾选，可把当前参数保存为下次的默认值。"),
            ("服务器规则",
                "• 分类按钮：兵种、配备、其他、规则、载具、武器；右侧显示当前分类的服务器规则。\n" +
                "• 保存规则：把当前规则写入启动器的规则配置。\n" +
                "• 应用到主机位于独立服务器设置页，需要主持房间且连接正常；发送前会提示运行中应用的影响。\n" +
                "• 重新载入：重新读取已保存的规则，丢弃未保存修改。\n" +
                "• 恢复默认会恢复启动器默认规则，创建页的兵力值和回合时限仍在左侧调整。之后保存规则或应用到主机。"),
            ("地图与回合控制",
                "• 开始地图：按当前地图和模式开始或切换对局；运行中修改地图或模式后需要用它生效。\n" +
                "• 更新运行中设置：只更新名称、人数、兵力值、回合时间和准备阶段。\n" +
                "• 重启当前回合：重新开始当前回合。\n" +
                "• 立即禁用准备阶段：在当前回合关闭准备阶段。\n" +
                "• 保存为房间默认设置：保存当前房间参数，供创建房间时使用。"),
            ("权限",
                "• 独立“服务器设置”页仅房主可进入；没有主持房间时，可在在线或局域网房间设置页右侧编辑本地规则配置。\n" +
                "• 在线/局域网房间设置页的“保存规则”只写启动器规则配置，不要求主持房间。"));

        _topicPanels[HelpTopic.Bot] = BuildBotTopicPanel();

        foreach (var panel in _topicPanels.Values)
        {
            panel.Visible = false;
            _contentHost.Controls.Add(panel);
        }

        ShowTopic(HelpTopic.Online, force: true);
        View.Controls.Add(root);
    }

    private static Control BuildHeader()
    {
        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 10),
            Padding = new Padding(0)
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        header.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var heading = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        heading.Controls.Add(new Label
        {
            Text = "帮助",
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.TextPrimary,
            Font = UiTheme.PageTitleFont,
            Margin = new Padding(0, 0, 14, 0)
        });
        heading.Controls.Add(new Label
        {
            Text = "// PLAYER GUIDE",
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.Accent,
            Font = UiTheme.TechBoldFont,
            Margin = new Padding(0, 7, 0, 0)
        });
        header.Controls.Add(heading, 0, 0);
        header.Controls.Add(new Label
        {
            Text = "按模块查看按钮与功能说明。点击左侧模块切换页面。",
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.TextMuted,
            MaximumSize = new Size(1050, 0),
            Margin = new Padding(0, 4, 0, 0)
        }, 0, 1);
        return header;
    }

    private Control BuildTopicRail()
    {
        var rail = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 1,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 10, 0),
            Padding = new Padding(0)
        };
        rail.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        AddTopicButton(buttons, HelpTopic.Online, "在线联机");
        AddTopicButton(buttons, HelpTopic.Lan, "局域网联机");
        AddTopicButton(buttons, HelpTopic.RoomSettings, "游戏房间设置");
        AddTopicButton(buttons, HelpTopic.Bot, "人机控制");
        rail.Controls.Add(buttons, 0, 0);
        return rail;
    }

    private void AddTopicButton(FlowLayoutPanel buttons, HelpTopic topic, string label)
    {
        var button = UiFactory.MakeSmallButton(label);
        button.AutoSize = false;
        button.Width = 160;
        button.Height = 36;
        button.MinimumSize = new Size(160, 36);
        button.TextAlign = ContentAlignment.MiddleLeft;
        button.Padding = new Padding(16, 0, 16, 0);
        button.Margin = new Padding(0, 0, 0, 6);
        button.Click += (_, _) => ShowTopic(topic);
        _topicButtons[topic] = button;
        buttons.Controls.Add(button);
    }

    private void ShowTopic(HelpTopic topic, bool force = false)
    {
        if (!force && _activeTopic == topic)
            return;

        _activeTopic = topic;
        foreach (var pair in _topicPanels)
            pair.Value.Visible = pair.Key == topic;

        // Topic panels are prepared while hidden, often after an English
        // translation changed their wrapped label heights. Lay the selected
        // panel out explicitly before measuring the scroll range so a card's
        // last line never overlaps its bottom border.
        UiLocalization.PerformLayoutTree(_topicPanels[topic]);
        _contentHost.PerformLayout();
        _contentHost.AutoScrollPosition = Point.Empty;

        foreach (var pair in _topicButtons)
        {
            if (pair.Value is UiButton button)
            {
                button.Variant = pair.Key == topic ? UiButtonVariant.Primary : UiButtonVariant.Secondary;
                button.Invalidate();
            }
        }
    }

    private static Control BuildTopicPanel(params (string Title, string Body)[] cards)
    {
        return CreateTopicPanel(cards.Select(card => BuildInfoCard(card.Title, card.Body)).ToArray());
    }

    private static Control BuildBotTopicPanel()
    {
        return CreateTopicPanel(
            BuildInfoCard("安装与更新",
                "• “本地”显示游戏目录中已安装插件的提交，“最新”显示远端 main 提交；本地较旧时显示绿色“发现更新”和上箭头，点击“一键更新”即可联网更新并安装。检查完成后若未安装，按钮显示“一键安装”，可直接安装最新版；也可继续使用“安装人机插件”/“更新人机插件”选择联网或随附版。\n" +
                "• 安装或更换插件代码后，下次启动游戏时生效；只调整参数或增减 Bot 不需要重开。\n" +
                "• 卸载后“本地”显示“未安装”、状态显示“已卸载”；现有配置、data 数据和其他 modlist 条目会保留。"),
            BuildInfoCard("页面与按钮",
                "• 调整范围：双方、同盟国、轴心国；双方视图显示全局值并标记两队差异，分队视图只改该队。\n" +
                "• 行为分类：战略与协同、战斗与生存、支援与载具、出生与命令。\n" +
                "• 读取局内当前值：把当前对局的实际值读入草稿；有未应用修改时先询问是否替换。\n" +
                "• 确认并应用：只提交当前范围中修改过的项，等待游戏插件确认；对局暂停时不会完成。\n" +
                "• 恢复默认：把当前范围的 20 项恢复为默认草稿，仍需点击“确认并应用”。"),
            BuildBotParametersCard(),
            BuildInfoCard("Bot 数量管理",
                "• 新增 Bot：选择数量（1–32）和目标队伍（均衡分配、同盟国、轴心国）；每队总人数含真人不超过 32。\n" +
                "• 移除 Bot：选择移除数量和目标队伍；实际移除数量以插件回报为准。\n" +
                "• 这些操作只在房主对局中可用。"),
            BuildInfoCard("游戏内命令",
                "• 在聊天框输入 `!bots behavior help` 查看完整命令。\n" +
                "• 例如 `!bots behavior set team1 battle 80` 提高同盟国交火欲望；`!bots behavior reset team1 all` 清除该队所有单项覆盖。\n" +
                "• 开放公共房间前，请在插件配置中设置管理员。"));
    }

    private static Control CreateTopicPanel(params Control[] cards)
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = cards.Length,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var row = 0; row < cards.Length; row++)
        {
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            panel.Controls.Add(cards[row], 0, row);
        }
        return panel;
    }

    private static Control BuildInfoCard(string title, string body)
    {
        var card = CreateCard(title, out var layout);
        layout.Controls.Add(new Label
        {
            Text = body,
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.TextSecondary,
            Font = UiTheme.BodyFont,
            MaximumSize = new Size(1000, 0),
            Margin = new Padding(0, 0, 0, 0)
        }, 0, 1);
        return card;
    }

    private static Control BuildBotParametersCard()
    {
        var card = CreateCard("20 项行为参数", out var layout);
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var intro = new Label
        {
            Text = "共 20 项：战略与协同 6 项、战斗与生存 5 项、支援与载具 5 项、出生与命令 4 项。普通滑块范围为 0–100，中点为默认 50；重生等待时间和放弃救援等待时间可直接输入精确秒数，小队部署概率中点为 50%，默认行动命令分为停止移动、争夺目标、自由游走三档。",
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.TextMuted,
            MaximumSize = new Size(1000, 0),
            Margin = new Padding(0, 0, 0, 8)
        };
        grid.Controls.Add(intro, 0, 0);
        grid.SetColumnSpan(intro, 2);

        var row = 1;
        foreach (var group in BotBehaviorCatalog.All.GroupBy(item => item.Group))
        {
            var heading = new Label
            {
                Text = group.Key,
                AutoSize = true,
                BackColor = Color.Transparent,
                ForeColor = UiTheme.TextPrimary,
                Font = UiTheme.SectionFont,
                Margin = new Padding(0, 4, 0, 2)
            };
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            grid.Controls.Add(heading, 0, row++);
            grid.SetColumnSpan(heading, 2);

            foreach (var item in group)
            {
                grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                grid.Controls.Add(new Label
                {
                    Text = item.Title,
                    AutoSize = true,
                    BackColor = Color.Transparent,
                    ForeColor = UiTheme.TextPrimary,
                    Font = UiTheme.BodyFont,
                    Margin = new Padding(0, 3, 12, 3)
                }, 0, row);
                grid.Controls.Add(new Label
                {
                    Text = item.Description,
                    AutoSize = true,
                    BackColor = Color.Transparent,
                    ForeColor = UiTheme.TextSecondary,
                    Font = UiTheme.BodyFont,
                    MaximumSize = new Size(800, 0),
                    Margin = new Padding(0, 3, 0, 3)
                }, 1, row);
                row++;
            }
        }
        grid.RowCount = row;
        layout.Controls.Add(grid, 0, 1);
        return card;
    }

    private static LauncherCardPanel CreateCard(string title, out TableLayoutPanel layout)
    {
        var card = new LauncherCardPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(16, 13, 16, 13),
            Margin = new Padding(0, 0, 0, 10),
            CardColor = UiTheme.CardFillSoft,
            BorderColor = UiTheme.CardBorder
        };
        layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 18));
        layout.Controls.Add(new Label
        {
            Text = title,
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.TextPrimary,
            Font = UiTheme.SectionFont,
            Margin = new Padding(0, 0, 0, 6)
        }, 0, 0);
        layout.Controls.Add(new Panel
        {
            Dock = DockStyle.Fill,
            Height = 18,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        }, 0, 2);
        card.Controls.Add(layout);
        return card;
    }
}
