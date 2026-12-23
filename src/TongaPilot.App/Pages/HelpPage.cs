using System.Drawing;
using System.Windows.Forms;

namespace TongaPilot;

/// <summary>
/// Player-facing quick guide. Like settings, help is a shell utility rather
/// than an RCON-gated feature page, so it stays available before a match.
/// </summary>
internal sealed class HelpPage : AppPage
{
    public HelpPage(ILauncherHost host)
        : base(PageIds.Help, "帮助", host)
    {
        View.AutoScroll = true;
        BuildUi();
    }

    public override bool IsFeaturePage => false;

    private void BuildUi()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            BackColor = Color.Transparent,
            Padding = new Padding(4)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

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
        root.Controls.Add(heading, 0, 0);

        var intro = new Label
        {
            Text = "先点击“启动游戏”，连接成功后再进入在线或局域网房间。下面按功能分区介绍常用操作。",
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.TextMuted,
            MaximumSize = new Size(1050, 0),
            Margin = new Padding(0, 4, 0, 12)
        };
        root.Controls.Add(intro, 0, 1);

        var row = 2;
        AddSection(root, row++, "在线联机",
            "• 加入房间：主菜单选择“加入在线对战”，在列表中选中房间查看详情，双击或点击“加入选定房间”；需要观战时点击“以旁观者加入”。\n" +
            "• 创建房间：主菜单选择“创建在线对战”，设置地图、模式、人数等参数后点击“创建在线对战”。创建成功后会进入房间控制台。\n" +
            "• 房间控制台：可以开始地图、更新运行中设置、重启当前回合、调整地图轮换和服务器设置，也可以查看玩家与房间日志。");
        AddSection(root, row++, "局域网联机",
            "• 准备：房主与加入者需在同一私有 IPv4 子网内，并使用相同版本的 Tonga-Pilot 和 Tonga.dll；游戏仍需登录 EA/Steam。\n" +
            "• 创建房间：主菜单选择“创建局域网对战”，选择局域网网卡并设置房间参数，然后点击“创建局域网对战”。创建成功后把“查房码”发给加入者。\n" +
            "• 加入房间：主菜单选择“浏览局域网对战”，选择同一子网的网卡并点击“开始发现”，选中房间后点击“加入房间”；也可以点击“手动查询”，输入对方 IP 或查房码后查询。\n" +
            "• 如果列表一直为空，请确认子网和网卡选择正确，并允许 Windows 防火墙的专用网络访问。");
        AddSection(root, row++, "游戏房间设置",
            "• 房间默认值：在在线或局域网房间设置页左侧调整地图、模式、人数、刷新率、兵力值、回合时间和准备阶段等；点击“保存为房间默认设置”保存，下次创建时沿用。\n" +
            "• 服务器规则：在右侧按兵种、配备、其他、规则、载具、武器分类修改，点击“保存规则”保存。只有在主持房间时，“应用到主机”才会把规则发送到当前对局。\n" +
            "• 地图和模式从下拉列表选择。运行中修改地图或模式后，需要使用“开始地图”才会切换。\n" +
            "• 正式开房前建议先核对房间名称、地图、模式和人数。");
        AddSection(root, row, "人机控制",
            "• 安装或更新插件：完全退出 BFV，在启动页点击“安装或更新人机插件”，确认游戏目录并等待完成，然后重新启动游戏并创建房主对局。\n" +
            "• 行为设置：从主菜单“更多工具”或房间控制页进入“Bot 行为”，选择“双方”“同盟国”或“轴心国”，按分类调整 20 项参数；中点为默认值。修改后点击“确认并应用”，等待插件确认；也可以“读取局内当前值”或“恢复默认”。\n" +
            "• 人数管理：在房间玩家面板点击“新增 Bot”或“移除 Bot”，选择数量与目标队伍；每队总人数（含真人）不超过 32。\n" +
            "• 游戏内也可以在聊天框输入 !bots behavior help 查看可用命令。开放公共房间前，请在插件配置中设置管理员。");

        View.Controls.Add(root);
    }

    private static void AddSection(TableLayoutPanel root, int row, string title, string body)
    {
        var card = new LauncherCardPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(16, 13, 16, 13),
            Margin = new Padding(0, 0, 0, 10),
            CardColor = UiTheme.CardFillSoft,
            BorderColor = UiTheme.CardBorder
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(new Label
        {
            Text = title,
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.TextPrimary,
            Font = UiTheme.SectionFont,
            Margin = new Padding(0, 0, 0, 6)
        }, 0, 0);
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

        card.Controls.Add(layout);
        root.Controls.Add(card, 0, row);
    }
}
