using System;
using System.Drawing;
using System.Windows.Forms;

namespace TongaPilot;

internal sealed class MainMenuPage : AppPage
{
    private Button? _roomConsoleButton;
    private Button? _serverSettingsButton;
    private FlowLayoutPanel? _toolPanel;

    public MainMenuPage(ILauncherHost host)
        : base(PageIds.MainMenu, "主菜单", host)
    {
        BuildUi();
        UpdateHostOnlyButtons();
    }

    public override void OnActivated()
    {
        UpdateHostOnlyButtons();
    }

    public override void OnDpiChanged()
    {
        if (_toolPanel is not null)
            ResizeToolButtons(_toolPanel);
    }

    private void BuildUi()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 3,
            BackColor = Color.Transparent,
            Padding = new Padding(18, 14, 18, 18)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 70));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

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
            Text = "主菜单",
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.TextPrimary,
            Font = UiTheme.PageTitleFont,
            Margin = new Padding(0, 0, 14, 0)
        });
        heading.Controls.Add(new Label
        {
            Text = "// COMMAND DECK",
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.Accent,
            Font = UiTheme.TechBoldFont,
            Margin = new Padding(0, 7, 0, 0)
        });
        root.Controls.Add(heading, 0, 0);
        root.SetColumnSpan(heading, 2);

        var explanation = new Label
        {
            Text = "选择对战方式。在线模式使用 TONGA 服务，局域网模式通过本地网络发现房间。",
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.TextMuted,
            MaximumSize = new Size(1100, 0),
            Margin = new Padding(0, 3, 0, 10)
        };
        root.Controls.Add(explanation, 0, 1);
        root.SetColumnSpan(explanation, 2);

        var left = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 10, 0)
        };

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = false,
            Height = 306,
            ColumnCount = 2,
            RowCount = 2,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50));

        grid.Controls.Add(BuildMainMenuAction(
            "创建在线对战",
            "使用 TONGA 服务创建一间在线房间。",
            () => Host.Navigate(PageIds.OnlineSetup)), 0, 0);
        grid.Controls.Add(BuildMainMenuAction(
            "创建局域网对战",
            "通过局域网广播发布可发现的房间。",
            () => Host.Navigate(PageIds.LanSetup)), 1, 0);
        grid.Controls.Add(BuildMainMenuAction(
            "加入在线对战",
            "从 TONGA 公共目录选择并加入在线房间。",
            () => Host.Navigate(PageIds.OnlineList)), 0, 1);
        grid.Controls.Add(BuildMainMenuAction(
            "浏览局域网对战",
            "发现并加入同一局域网中的房间。",
            () => Host.Navigate(PageIds.LanList)), 1, 1);

        left.Controls.Add(grid);
        root.Controls.Add(left, 0, 2);
        root.Controls.Add(BuildCommandRail(), 1, 2);

        View.Controls.Add(root);
    }

    private LauncherCardPanel BuildCommandRail()
    {
        var card = new LauncherCardPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(14, 16, 14, 14),
            Margin = new Padding(0),
            CardColor = Color.FromArgb(170, 2, 10, 17),
            BorderColor = UiTheme.CardBorder
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        layout.Controls.Add(new Label
        {
            Text = "COMMAND // TOOLS",
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.Accent,
            Font = UiTheme.TechBoldFont,
            Margin = new Padding(0, 0, 0, 2)
        }, 0, 0);
        layout.Controls.Add(new HudDivider { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 6) }, 0, 1);

        layout.Controls.Add(new Label
        {
            Text = "更多工具",
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.TextMuted,
            Font = UiTheme.TechBoldFont,
            Margin = new Padding(0, 0, 0, 2)
        }, 0, 2);
        layout.Controls.Add(new HudDivider { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 8) }, 0, 3);

        var tools = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        _roomConsoleButton = AddToolButton(tools, "房间控制台", () => Host.Navigate(PageIds.RoomConsole));
        AddToolButton(tools, "地图轮换", () => Host.Navigate(PageIds.Rotation));
        _serverSettingsButton = AddToolButton(tools, "服务器设置", () => Host.Navigate(PageIds.ServerSettings));
        AddToolButton(tools, "控制台", () => Host.Navigate(PageIds.Console));
        AddToolButton(tools, "管理", () => Host.Navigate(PageIds.Admin));
        AddToolButton(tools, "设置与诊断", () => Host.Navigate(PageIds.Settings));
        _toolPanel = tools;
        tools.Resize += (_, _) => ResizeToolButtons(tools);
        ResizeToolButtons(tools);
        layout.Controls.Add(tools, 0, 4);

        card.Controls.Add(layout);
        return card;
    }

    private static Button AddToolButton(FlowLayoutPanel tools, string text, Action click)
    {
        var button = UiFactory.MakeSmallButton(text);
        button.AutoSize = false;
        button.Width = UiTheme.CommandRailButtonMinWidth;
        button.Height = UiTheme.CommandRailButtonHeight;
        button.MinimumSize = new Size(0, UiTheme.CommandRailButtonHeight);
        button.Font = UiTheme.SubtitleFont;
        button.TextAlign = ContentAlignment.MiddleLeft;
        button.Padding = new Padding(16, 0, 16, 0);
        button.Margin = new Padding(0, 0, 0, 8);
        button.Click += (_, _) => click();
        tools.Controls.Add(button);
        return button;
    }

    private static void ResizeToolButtons(FlowLayoutPanel tools)
    {
        var scale = Math.Max(1f, tools.DeviceDpi / 96f);
        var minWidth = (int)Math.Round(UiTheme.CommandRailButtonMinWidth * scale);
        var maxWidth = (int)Math.Round(UiTheme.CommandRailButtonMaxWidth * scale);
        var height = (int)Math.Round(UiTheme.CommandRailButtonHeight * scale);
        var width = Math.Clamp(tools.ClientSize.Width, minWidth, maxWidth);
        foreach (Control control in tools.Controls)
        {
            if (control is not Button button)
                continue;
            if (button.Width != width)
                button.Width = width;
            if (button.Height != height)
                button.Height = height;
        }
    }

    private void UpdateHostOnlyButtons()
    {
        if (_roomConsoleButton is not null && !_roomConsoleButton.IsDisposed)
            _roomConsoleButton.Visible = Host.RoomSession.Current is not null;

        if (_serverSettingsButton is not null && !_serverSettingsButton.IsDisposed)
            _serverSettingsButton.Visible = Host.RoomSession.Current is not null || Host.LanSession.Current is not null;
    }

    private static LauncherCardPanel BuildMainMenuAction(string title, string description, Action click)
    {
        var frame = new LauncherCardPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(12, 11, 12, 9),
            Margin = new Padding(5),
            CardColor = UiTheme.CardFillSoft,
            BorderColor = UiTheme.CardBorder
        };

        var cell = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        cell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        cell.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
        cell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var button = new UiButton
        {
            Text = title,
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Font = UiTheme.LargeButtonFont,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(18, 0, 18, 0),
            TabIndex = 0
        };
        UiTheme.StylePrimaryButton(button);
        button.Click += (_, _) => click();

        var detail = new Label
        {
            Text = description,
            Dock = DockStyle.Fill,
            AutoSize = false,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.TextMuted,
            Margin = new Padding(8, 7, 8, 0)
        };

        cell.Controls.Add(button, 0, 0);
        cell.Controls.Add(detail, 0, 1);
        frame.Controls.Add(cell);
        return frame;
    }
}
