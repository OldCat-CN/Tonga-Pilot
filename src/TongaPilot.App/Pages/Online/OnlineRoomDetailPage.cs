using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

/// <summary>
/// Read-only online room detail. Public directory values and player names are
/// shown without touching the local room or server-settings profiles. A
/// joined remote room is tracked through JoinedRoomSession so the shell can
/// guard navigation and leave the room.
/// </summary>
internal sealed class OnlineRoomDetailPage : AppPage
{
    private const int PlayerListHeight = 164;

    private readonly OnlineRoomDetailContext _context;
    private readonly Dictionary<string, Label> _fieldValues = new(StringComparer.Ordinal);
    private readonly Dictionary<ServerSettingGroup, Control> _rulePanels = new();
    private readonly Dictionary<PublicRoomRuleDefinition, Label> _ruleValues = new();
    private readonly Dictionary<ServerSettingGroup, UiButton> _categoryButtons = new();

    private ServerInfo? _server;
    private readonly System.Windows.Forms.Timer _refreshTimer = new() { Interval = 30_000 };
    private string _detailStatusSource = string.Empty;
    private CancellationTokenSource? _loadCts;
    private int _loadVersion;
    private int _shownRoomId;
    private bool _joining;
    private bool _unavailable;
    private ServerSettingGroup _activeCategory = ServerSettingGroup.Other;

    private Label _roomNameLabel = null!;
    private Label _heroSubLabel = null!;
    private Label _detailStatusLabel = null!;
    private Label _rulesCountLabel = null!;
    private Label _playerCountLabel = null!;
    private Label _playerEmptyLabel = null!;
    private Label _otherPlayersLabel = null!;
    private Label _team1NameLabel = null!;
    private Label _team2NameLabel = null!;
    private Label _team1CountLabel = null!;
    private Label _team2CountLabel = null!;
    private Label _actionTitleLabel = null!;
    private Label _actionHintLabel = null!;
    private PictureBox _mapImage = null!;
    private HudBadge _statusBadge = null!;
    private HudBadge _capacityBadge = null!;
    private HudBadge _passwordBadge = null!;
    private HudBadge _modBadge = null!;
    private Panel _ruleHost = null!;
    private TableLayoutPanel _playerTable = null!;
    private TeamBadge _team1Badge = null!;
    private TeamBadge _team2Badge = null!;
    private HudListView _team1List = null!;
    private HudListView _team2List = null!;
    private Button _joinButton = null!;
    private Button _spectateButton = null!;
    private Button _exitButton = null!;
    private Button _copyLinkButton = null!;

    public OnlineRoomDetailPage(ILauncherHost host, OnlineRoomDetailContext context)
        : base(PageIds.OnlineRoomDetail, "房间详情", host)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        View.AutoScroll = false;
        BuildUi();
        _refreshTimer.Tick += async (_, _) =>
        {
            if (!_loading)
                await RefreshDetailAsync();
        };
        Host.JoinedRoom.Changed += JoinedRoom_Changed;
        Host.LanJoinedRoom.Changed += LanJoinedRoom_Changed;
        UpdateJoinedState();
    }

    public override bool CanEnter(out string? blockedReason)
    {
        if (_context.Current is null)
        {
            blockedReason = Loc.T("请先从在线房间列表选择一个房间。");
            return false;
        }

        blockedReason = null;
        return true;
    }

    public override void OnActivated()
    {
        UpdateJoinedState();
        _ = RefreshDetailAsync();
        _refreshTimer.Start();
    }

    public override void OnDeactivated()
    {
        _refreshTimer.Stop();
        _loadCts?.Cancel();
    }

    public override void OnFeatureAccessChanged(bool granted)
    {
        if (!granted)
        {
            _refreshTimer.Stop();
            _loadCts?.Cancel();
            _joining = false;
        }

        UpdateJoinedState();
    }

    public override void RefreshLanguage()
    {
        UpdateDynamicTexts();
    }

    public override void OnDpiChanged()
    {
        UpdateMapImage();
        FitListColumn(_team1List);
        FitListColumn(_team2List);
    }

    public override void Dispose()
    {
        _refreshTimer.Dispose();
        Host.JoinedRoom.Changed -= JoinedRoom_Changed;
        Host.LanJoinedRoom.Changed -= LanJoinedRoom_Changed;
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = null;
    }

    private void BuildUi()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        root.Controls.Add(BuildHeader(), 0, 0);
        root.Controls.Add(BuildContent(), 0, 1);
        root.Controls.Add(BuildActionBar(), 0, 2);
        View.Controls.Add(root);
    }

    private Control BuildHeader()
    {
        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 6),
            Padding = new Padding(0)
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var titleFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        titleFlow.Controls.Add(new Label
        {
            Text = "房间详情",
            AutoSize = true,
            Font = UiTheme.PageTitleFont,
            ForeColor = UiTheme.TextPrimary,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 2, 12, 0)
        });
        titleFlow.Controls.Add(new Label
        {
            Text = "// ONLINE ROOM DETAIL",
            AutoSize = true,
            Font = UiTheme.TechBoldFont,
            ForeColor = UiTheme.Accent,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 8, 0, 0)
        });

        var rightFlow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight,
            Anchor = AnchorStyles.Right,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        _statusBadge = new HudBadge(Loc.T("游戏中"), UiTheme.Success)
        {
            Visible = false,
            Margin = new Padding(0, 1, 10, 0)
        };
        _copyLinkButton = UiFactory.MakeSmallButton("复制链接");
        _copyLinkButton.Click += CopyLink_Click;
        _copyLinkButton.Margin = new Padding(0, 0, 0, 0);
        rightFlow.Controls.Add(_statusBadge);
        rightFlow.Controls.Add(_copyLinkButton);

        header.Controls.Add(titleFlow, 0, 0);
        header.Controls.Add(rightFlow, 1, 0);
        return header;
    }

    private Control BuildContent()
    {
        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54));
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46));
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var leftCard = new LauncherCardPanel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            Padding = new Padding(14, 12, 14, 12),
            Margin = new Padding(0, 0, 8, 0),
            CardColor = UiTheme.CardFillSoft,
            BorderColor = UiTheme.CardBorder
        };
        leftCard.Controls.Add(BuildLeftContent());

        var rightCard = new LauncherCardPanel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            Padding = new Padding(12, 10, 12, 10),
            Margin = new Padding(0),
            CardColor = UiTheme.CardFillSoft,
            BorderColor = UiTheme.CardBorder
        };
        rightCard.Controls.Add(BuildRightContent());

        content.Controls.Add(leftCard, 0, 0);
        content.Controls.Add(rightCard, 1, 0);
        return content;
    }

    private Control BuildLeftContent()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 16,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var row = 0;
        var header = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 8)
        };
        header.Controls.Add(new Label
        {
            Text = "房间参数",
            AutoSize = true,
            Font = UiTheme.SectionFont,
            ForeColor = UiTheme.TextPrimary,
            Margin = new Padding(0, 0, 8, 0)
        });
        header.Controls.Add(new Label
        {
            Text = "来自 TONGA 公共目录",
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            Margin = new Padding(0, 4, 0, 0)
        });
        layout.Controls.Add(header, 0, row);
        layout.SetColumnSpan(header, 2);
        row++;

        _mapImage = new PictureBox
        {
            Size = new Size(160, 90),
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = UiTheme.InputSurface,
            Margin = new Padding(0, 0, 14, 10),
            Anchor = AnchorStyles.Left | AnchorStyles.Top
        };
        layout.Controls.Add(_mapImage, 0, row);

        var hero = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        _roomNameLabel = new Label
        {
            AutoSize = true,
            Font = UiTheme.PageTitleFont,
            ForeColor = UiTheme.TextPrimary,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 5),
            Tag = null
        };
        var badges = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 5)
        };
        _capacityBadge = new HudBadge(Loc.T("可加入"), UiTheme.Success) { Margin = new Padding(0, 0, 6, 0) };
        _passwordBadge = new HudBadge(Loc.T("无密码"), UiTheme.TextSecondary) { Margin = new Padding(0, 0, 6, 0) };
        _modBadge = new HudBadge(Loc.T("未安装 Mod"), UiTheme.TextSecondary);
        badges.Controls.Add(_capacityBadge);
        badges.Controls.Add(_passwordBadge);
        badges.Controls.Add(_modBadge);
        _heroSubLabel = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextSecondary,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Tag = null
        };
        hero.Controls.Add(_roomNameLabel);
        hero.Controls.Add(badges);
        hero.Controls.Add(_heroSubLabel);
        layout.Controls.Add(hero, 1, row);
        row++;

        var divider = new HudDivider { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 6) };
        layout.Controls.Add(divider, 0, row);
        layout.SetColumnSpan(divider, 2);
        row++;

        AddFieldRow(layout, ref row, "地图", "地图");
        AddFieldRow(layout, ref row, "游戏模式", "游戏模式");
        AddFieldRow(layout, ref row, "最大玩家数", "最大玩家数");
        AddFieldRow(layout, ref row, "兵力值", "兵力值");
        AddFieldRow(layout, ref row, "回合时间", "回合时间");
        AddFieldRow(layout, ref row, "刷新率", "刷新率");
        AddFieldRow(layout, ref row, "禁用准备阶段", "禁用准备阶段");
        AddFieldRow(layout, ref row, "主持者观战", "主持者观战");
        AddFieldRow(layout, ref row, "使用代理", "使用代理");
        AddFieldRow(layout, ref row, "地区", "地区");

        return layout;
    }

    private void AddFieldRow(TableLayoutPanel layout, ref int row, string labelSource, string key)
    {
        layout.Controls.Add(new Label
        {
            Text = labelSource,
            AutoSize = true,
            ForeColor = UiTheme.TextSecondary,
            BackColor = Color.Transparent,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 4, 12, 4)
        }, 0, row);

        var value = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextPrimary,
            BackColor = Color.Transparent,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 4, 0, 4),
            Tag = null
        };
        layout.Controls.Add(value, 1, row);
        _fieldValues[key] = value;
        row++;
    }

    private Control BuildRightContent()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 10,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var row = 0;
        var header = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 5)
        };
        header.Controls.Add(new Label
        {
            Text = "服务器规则",
            AutoSize = true,
            Font = UiTheme.SectionFont,
            ForeColor = UiTheme.TextPrimary,
            Margin = new Padding(0, 0, 8, 0)
        });
        header.Controls.Add(new Label
        {
            Text = "规则与玩家来自公共目录",
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            Margin = new Padding(0, 4, 0, 0)
        });
        layout.Controls.Add(header, 0, row++);

        _detailStatusLabel = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 4),
            Tag = null
        };
        layout.Controls.Add(_detailStatusLabel, 0, row++);

        var categories = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 2, 0, 4)
        };
        foreach (var group in ServerSettingsCatalog.Groups)
        {
            var button = new UiButton
            {
                Text = group.Label,
                Tag = group.Label,
                Margin = new Padding(0, 0, 6, 4),
                Padding = new Padding(8, 3, 8, 3),
                MinimumSize = new Size(72, 30)
            };
            UiTheme.StyleStandardButton(button);
            button.Padding = new Padding(8, 3, 8, 3);
            button.Click += (_, _) => ShowCategory(group.Group);
            categories.Controls.Add(button);
            _categoryButtons[group.Group] = button;
        }
        layout.Controls.Add(categories, 0, row++);

        _ruleHost = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 2)
        };
        foreach (var group in ServerSettingsCatalog.Groups)
        {
            var panel = BuildRulePanel(group.Group);
            panel.Visible = group.Group == _activeCategory;
            _rulePanels[group.Group] = panel;
            _ruleHost.Controls.Add(panel);
        }
        layout.Controls.Add(_ruleHost, 0, row++);

        var rulesCaption = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 0),
            Tag = null
        };
        _rulesCountLabel = rulesCaption;
        layout.Controls.Add(_rulesCountLabel, 0, row++);

        var divider = new HudDivider { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 6) };
        layout.Controls.Add(divider, 0, row++);

        var playerHeader = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 4)
        };
        playerHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        playerHeader.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        playerHeader.Controls.Add(new Label
        {
            Text = "玩家名单",
            AutoSize = true,
            Font = UiTheme.SectionFont,
            ForeColor = UiTheme.TextPrimary,
            Margin = new Padding(0, 0, 0, 0)
        }, 0, 0);
        _playerCountLabel = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0, 3, 0, 0),
            Tag = null
        };
        playerHeader.Controls.Add(_playerCountLabel, 1, 0);
        layout.Controls.Add(playerHeader, 0, row++);

        _playerTable = BuildPlayerTable();
        layout.Controls.Add(_playerTable, 0, row++);
        _playerEmptyLabel = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 2, 0, 4),
            Visible = false,
            Tag = null
        };
        layout.Controls.Add(_playerEmptyLabel, 0, row++);

        _otherPlayersLabel = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextSecondary,
            BackColor = Color.Transparent,
            MaximumSize = new Size(480, 0),
            Margin = new Padding(0, 2, 0, 4),
            Visible = false,
            Tag = null
        };
        layout.Controls.Add(_otherPlayersLabel, 0, row++);
        layout.SizeChanged += (_, _) => _otherPlayersLabel.MaximumSize = new Size(Math.Max(160, layout.ClientSize.Width), 0);

        layout.Controls.Add(new Label
        {
            Text = "SOURCE // TONGA DIRECTORY V2",
            AutoSize = true,
            Font = UiTheme.TechFont,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0, 4, 0, 0)
        }, 0, row);
        return layout;
    }

    private Control BuildRulePanel(ServerSettingGroup group)
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 0),
            Padding = new Padding(0)
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

        var definitions = PublicRoomSettingsCatalog.InGroup(group).ToList();
        panel.RowCount = Math.Max(1, (definitions.Count + 1) / 2);
        for (var i = 0; i < definitions.Count; i++)
        {
            var definition = definitions[i];
            var item = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = Color.Transparent,
                Margin = new Padding(0, 1, 8, 1)
            };
            item.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            item.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            item.Controls.Add(new Label
            {
                Text = definition.Label,
                Tag = definition.Label,
                AutoSize = true,
                ForeColor = UiTheme.TextSecondary,
                BackColor = Color.Transparent,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 2, 4, 2)
            }, 0, 0);
            var value = new Label
            {
                Text = "—",
                AutoSize = true,
                ForeColor = UiTheme.TextMuted,
                BackColor = Color.Transparent,
                Anchor = AnchorStyles.Right,
                Margin = new Padding(0, 2, 0, 2),
                Tag = null
            };
            item.Controls.Add(value, 1, 0);
            _ruleValues[definition] = value;
            panel.Controls.Add(item, i % 2, i / 2);
        }

        return panel;
    }

    private TableLayoutPanel BuildPlayerTable()
    {
        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 2,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 2),
            Padding = new Padding(0)
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, PlayerListHeight));

        _team1Badge = new TeamBadge { Margin = new Padding(0, 0, 6, 0) };
        _team2Badge = new TeamBadge { Margin = new Padding(0, 0, 6, 0) };
        _team1NameLabel = new Label { AutoSize = true, Font = UiTheme.SectionFont, ForeColor = UiTheme.TextPrimary, Margin = new Padding(0, 0, 6, 0), Tag = null };
        _team2NameLabel = new Label { AutoSize = true, Font = UiTheme.SectionFont, ForeColor = UiTheme.TextPrimary, Margin = new Padding(0, 0, 6, 0), Tag = null };
        _team1CountLabel = new Label { AutoSize = true, ForeColor = UiTheme.TextMuted, Margin = new Padding(0, 4, 0, 0), Tag = null };
        _team2CountLabel = new Label { AutoSize = true, ForeColor = UiTheme.TextMuted, Margin = new Padding(0, 4, 0, 0), Tag = null };
        table.Controls.Add(BuildTeamHeader(_team1Badge, _team1NameLabel, _team1CountLabel), 0, 0);
        table.Controls.Add(BuildTeamHeader(_team2Badge, _team2NameLabel, _team2CountLabel), 1, 0);

        _team1List = BuildPlayerList();
        _team2List = BuildPlayerList();
        table.Controls.Add(_team1List, 0, 1);
        table.Controls.Add(_team2List, 1, 1);
        return table;
    }

    private static FlowLayoutPanel BuildTeamHeader(TeamBadge badge, Label name, Label count)
    {
        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 3)
        };
        flow.Controls.Add(badge);
        flow.Controls.Add(name);
        flow.Controls.Add(count);
        return flow;
    }

    private HudListView BuildPlayerList()
    {
        var list = new HudListView
        {
            Dock = DockStyle.Fill,
            View = System.Windows.Forms.View.Details,
            HeaderStyle = ColumnHeaderStyle.None,
            FullRowSelect = false,
            MultiSelect = false,
            HideSelection = true,
            GridLines = false,
            BorderStyle = BorderStyle.FixedSingle,
            UseCompatibleStateImageBehavior = false,
            Margin = new Padding(0, 0, 8, 0)
        };
        list.Columns.Add("玩家", 180, HorizontalAlignment.Left);
        list.HandleCreated += (_, _) => FitListColumn(list);
        list.ClientSizeChanged += (_, _) => FitListColumn(list);
        return list;
    }

    private static void FitListColumn(HudListView list)
    {
        if (list is null || list.Columns.Count == 0)
            return;

        list.Columns[0].Width = Math.Max(40, list.ClientSize.Width - 4);
    }

    private Control BuildActionBar()
    {
        var card = new LauncherCardPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            Height = 64,
            Padding = new Padding(14, 8, 14, 8),
            Margin = new Padding(0, 8, 0, 0),
            CardColor = UiTheme.CardFill,
            BorderColor = UiTheme.CardBorder
        };
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var textFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        _actionTitleLabel = new Label
        {
            AutoSize = true,
            Font = UiTheme.SectionFont,
            ForeColor = UiTheme.TextPrimary,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 2),
            Tag = null
        };
        _actionHintLabel = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Tag = null
        };
        textFlow.Controls.Add(_actionTitleLabel);
        textFlow.Controls.Add(_actionHintLabel);

        var buttons = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            FlowDirection = FlowDirection.RightToLeft,
            Anchor = AnchorStyles.Right,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        _joinButton = UiFactory.MakeActionButton("参战");
        _joinButton.Click += async (_, _) => await JoinAsync(spectator: false);
        _spectateButton = UiFactory.MakeSmallButton("观战");
        _spectateButton.Click += async (_, _) => await JoinAsync(spectator: true);
        _exitButton = new UiButton { Text = "退出房间" };
        UiTheme.StyleStandardButton(_exitButton, danger: true);
        _exitButton.Click += async (_, _) => await ExitAsync();
        buttons.Controls.Add(_spectateButton);
        buttons.Controls.Add(_joinButton);
        buttons.Controls.Add(_exitButton);

        layout.Controls.Add(textFlow, 0, 0);
        layout.Controls.Add(buttons, 1, 0);
        card.Controls.Add(layout);
        return card;
    }

    private void ShowCategory(ServerSettingGroup group)
    {
        _activeCategory = group;
        foreach (var pair in _rulePanels)
            pair.Value.Visible = pair.Key == group;
        _ruleHost.PerformLayout();
        UpdateCategoryStyles();
        UpdateRuleCount();
        _ruleHost.Parent?.PerformLayout();
    }

    private void UpdateCategoryStyles()
    {
        foreach (var pair in _categoryButtons)
        {
            pair.Value.Variant = pair.Key == _activeCategory
                ? UiButtonVariant.Primary
                : UiButtonVariant.Secondary;
            pair.Value.NotifyThemeChanged();
        }
    }

    private void UpdateRuleCount()
    {
        if (_rulesCountLabel is null)
            return;

        var count = PublicRoomSettingsCatalog.InGroup(_activeCategory).Count();
        _rulesCountLabel.Text = Loc.F("{0} 项公开设置", count);
    }

    private void JoinedRoom_Changed(object? sender, EventArgs e)
    {
        RunOnUi(UpdateJoinedState);
    }

    private void LanJoinedRoom_Changed(object? sender, EventArgs e)
    {
        RunOnUi(UpdateJoinedState);
    }

    private void UpdateJoinedState()
    {
        if (View.IsDisposed)
            return;

        var current = Host.JoinedRoom.Current;
        var sameRoom = current is not null && current.RoomId == _shownRoomId;
        var busy = _joining ||
                   current?.State is JoinedRoomState.Joining or JoinedRoomState.Leaving;

        if (sameRoom)
        {
            _statusBadge.Visible = true;
            var (text, color) = current!.State switch
            {
                JoinedRoomState.Joining => (Loc.T("正在加入"), UiTheme.Warning),
                JoinedRoomState.Leaving => (Loc.T("正在退出"), UiTheme.Warning),
                _ when current.Spectator => (Loc.T("已发送观战请求"), UiTheme.Accent),
                _ => (Loc.T("已发送加入请求"), UiTheme.Accent)
            };
            _statusBadge.SetContent(text, color);
            _capacityBadge.Visible = false;
            _joinButton.Visible = false;
            _spectateButton.Visible = false;
            _exitButton.Visible = true;
            _exitButton.Enabled = current.State == JoinedRoomState.JoinRequested;
            _actionTitleLabel.Text = Loc.T("当前对局");
            _actionHintLabel.Text = Loc.F(
                "已向房间 #{0} 发送请求；连接结果请查看游戏或控制台。",
                current.RoomId);
        }
        else
        {
            _statusBadge.Visible = false;
            _capacityBadge.Visible = _server is not null;
            _joinButton.Visible = true;
            _spectateButton.Visible = true;
            _exitButton.Visible = false;
            var otherJoined = current is not null || Host.LanJoinedRoom.Current is not null;
            var canJoin = _server is not null && !_unavailable && !busy && !otherJoined;
            _joinButton.Enabled = canJoin;
            _spectateButton.Enabled = canJoin;
            _actionTitleLabel.Text = Loc.T("加入前确认");
            _actionHintLabel.Text = otherJoined
                ? Loc.T("已有其他房间的加入请求，请先退出。")
                : Loc.T("使用当前公共目录地址连接；房间设有密码时，会在参战前询问。");
        }

        UpdateMapImage();
        FitListColumn(_team1List);
        FitListColumn(_team2List);
    }

    private bool _loading;

    private async Task RefreshDetailAsync()
    {
        var snapshot = _context.Current;
        if (snapshot is null)
            return;

        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = CancellationTokenSource.CreateLinkedTokenSource(Host.Lifetime);
        var version = ++_loadVersion;
        var token = _loadCts.Token;
        _loading = true;

        if (_server?.Id != snapshot.Id)
        {
            _unavailable = false;
            ApplyServer(snapshot);
        }
        SetDetailStatus("正在读取房间详情...", UiTheme.TextMuted);
        try
        {
            var detail = await Host.Api.GetServerAsync(snapshot.Id, token);
            if (View.IsDisposed || version != _loadVersion)
                return;

            if (detail is null)
            {
                _unavailable = true;
                SetDetailStatus("房间已下线。", UiTheme.Warning);
                UpdateJoinedState();
                return;
            }

            _unavailable = false;
            ApplyServer(detail);
            Host.JoinedRoom.RefreshDirectoryInfo(detail);
            SetDetailStatus(string.Empty, UiTheme.TextMuted);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (View.IsDisposed || version != _loadVersion)
                return;

            Host.Log.Warn($"Could not refresh room #{snapshot.Id} details: {ex.Message}");
            SetDetailStatus("无法刷新房间详情，显示上次数据。", UiTheme.Warning);
            UpdateJoinedState();
        }
        finally
        {
            if (version == _loadVersion)
                _loading = false;
        }
    }

    private void ApplyServer(ServerInfo server)
    {
        _server = server;
        _shownRoomId = server.Id;
        _roomNameLabel.Text = server.Name;
        _copyLinkButton.Enabled = server.Id > 0;

        UpdateMapImage();
        UpdateBadges();
        UpdateFields();
        UpdatePlayerLists();
        UpdateRuleValues();
        UpdateRuleCount();
        UpdateCategoryStyles();
        UpdateJoinedState();
    }

    private void UpdateMapImage()
    {
        if (_mapImage is null || _server is null)
            return;

        var scale = Math.Max(1f, View.DeviceDpi / 96f);
        var width = (int)Math.Round(160f * scale);
        var height = (int)Math.Round(90f * scale);
        _mapImage.Size = new Size(width, height);
        _mapImage.Image = MapThumbnailCache.GetTile(_server.MapName, width, height);
    }

    private void UpdateBadges()
    {
        if (_server is null || _passwordBadge is null)
            return;

        var full = _server.MaxPlayers > 0 && _server.CurrentPlayers >= _server.MaxPlayers;
        _capacityBadge.SetContent(
            Loc.T(full ? "已满" : "可加入"),
            full ? UiTheme.Warning : UiTheme.Success);
        _passwordBadge.SetContent(
            Loc.T(_server.Password ? "有密码" : "无密码"),
            _server.Password ? UiTheme.Warning : UiTheme.TextSecondary);
        _modBadge.SetContent(
            Loc.T(_server.IsModded ? "已安装 Mod" : "未安装 Mod"),
            _server.IsModded ? UiTheme.Warning : UiTheme.TextSecondary);
    }

    private void UpdateFields()
    {
        if (_server is null)
            return;

        var server = _server;
        var settings = server.EffectiveSettings;
        SetField("地图", $"{MapCatalog.DisplayName(server.MapName)} · {MapCatalog.LastSegment(server.MapName)}");
        SetField("游戏模式", $"{MapCatalog.ModeDisplayName(server.GameMode)} · {server.GameMode}");
        SetField("最大玩家数", server.MaxPlayers.ToString());
        SetField("兵力值", FormatScale(settings, "ticket count"));
        SetField("回合时间", FormatScale(settings, "round time limit"));
        SetField("刷新率", ServerRefreshRate.GetDisplayHertz(server.TickRate) is int hertz
            ? Loc.F("{0} Hz", hertz)
            : "—");
        SetField("禁用准备阶段", settings is not null &&
                                settings.TryGetBoolean("misc", "disable pre-round", out var disablePreRound)
            ? Loc.T(disablePreRound ? "是" : "否")
            : Loc.T("目录未公开"), settings is null || !settings.TryGetBoolean("misc", "disable pre-round", out _));
        SetField("主持者观战", Loc.T("目录未公开"), unavailable: true);
        SetField("使用代理", Loc.T(server.IsProxied ? "是" : "否"));
        SetField("地区", ServerRegionCatalog.DisplayName(ServerRegionCatalog.ServerLocation(server)));

        _heroSubLabel.Text = Loc.F(
            "房间 #{0}  ·  {1} / {2}  ·  {3}/{4} 玩家  ·  旁观 {5}",
            server.Id,
            MapCatalog.DisplayName(server.MapName),
            MapCatalog.ModeDisplayName(server.GameMode),
            server.CurrentPlayers,
            server.MaxPlayers,
            server.CurrentSpectators);
    }

    private static string FormatScale(PublicServerSettings? settings, string key)
    {
        var definition = PublicRoomSettingsCatalog.All.First(rule => rule.FieldKey == key);
        return PublicRoomSettingsCatalog.TryGetPercent(settings, definition, out var percent)
            ? Loc.F("{0}%", percent)
            : Loc.T("目录未公开");
    }

    private void SetField(string key, string value, bool unavailable = false)
    {
        if (!_fieldValues.TryGetValue(key, out var label))
            return;

        label.Tag = null;
        label.Text = value;
        label.ForeColor = unavailable ? UiTheme.TextMuted : UiTheme.TextPrimary;
    }

    private void UpdateRuleValues()
    {
        var settings = _server?.EffectiveSettings;
        foreach (var definition in PublicRoomSettingsCatalog.All)
        {
            if (!_ruleValues.TryGetValue(definition, out var label))
                continue;

            label.Tag = null;
            if (definition.Kind == PublicRoomRuleKind.Boolean)
            {
                if (PublicRoomSettingsCatalog.TryGetBoolean(settings, definition, out var value))
                {
                    label.Text = Loc.T(value ? "启用" : "关闭");
                    label.ForeColor = value ? UiTheme.Success : UiTheme.TextMuted;
                }
                else
                {
                    label.Text = Loc.T("目录未公开");
                    label.ForeColor = UiTheme.TextMuted;
                }
            }
            else if (PublicRoomSettingsCatalog.TryGetPercent(settings, definition, out var percent))
            {
                label.Text = Loc.F("{0}%", percent);
                label.ForeColor = UiTheme.TextPrimary;
            }
            else
            {
                label.Text = Loc.T("目录未公开");
                label.ForeColor = UiTheme.TextMuted;
            }
        }
    }

    private void UpdatePlayerLists()
    {
        if (_server is null || _team1List is null)
            return;

        var players = _server.EffectivePlayerList.Where(player => !string.IsNullOrWhiteSpace(player.Name)).ToList();
        var team1 = players.Where(player => player.Team == 1).ToList();
        var team2 = players.Where(player => player.Team == 2).ToList();
        var hasPlayers = players.Count > 0;
        _playerTable.Visible = team1.Count + team2.Count > 0;
        _playerEmptyLabel.Visible = !hasPlayers;
        _playerEmptyLabel.Text = hasPlayers ? string.Empty : Loc.T("公共目录未提供玩家名单。");
        _playerCountLabel.Text = Loc.F("在线 {0} 人 · 名单 {1} 人", _server.CurrentPlayers, players.Count);
        var other = players.Where(player => player.Team is not (1 or 2)).Select(player => player.Name.Trim()).ToArray();
        _otherPlayersLabel.Visible = other.Length > 0;
        _otherPlayersLabel.Text = other.Length > 0
            ? Loc.F("未分队或旁观 {0} 人，{1}", other.Length, string.Join(Loc.T("、"), other))
            : string.Empty;

        var factions = MapFactions.ForMap(_server.MapName);
        _team1Badge.SetFaction(factions.Team1);
        _team2Badge.SetFaction(factions.Team2);
        _team1NameLabel.Text = Loc.T(factions.Team1.NameSource);
        _team2NameLabel.Text = Loc.T(factions.Team2.NameSource);
        _team1CountLabel.Text = team1.Count.ToString();
        _team2CountLabel.Text = team2.Count.ToString();

        FillPlayerList(_team1List, team1);
        FillPlayerList(_team2List, team2);
    }

    private static void FillPlayerList(HudListView list, IEnumerable<PublicServerPlayer> players)
    {
        var names = players
            .Where(player => !string.IsNullOrWhiteSpace(player.Name))
            .Select(player => player.Name.Trim())
            .ToList();
        var samePlayers = list.Items.Count == names.Count;
        if (samePlayers)
        {
            for (var i = 0; i < names.Count; i++)
            {
                if (!string.Equals(list.Items[i].Text, names[i], StringComparison.Ordinal))
                {
                    samePlayers = false;
                    break;
                }
            }
        }

        if (samePlayers)
        {
            FitListColumn(list);
            return;
        }

        list.BeginUpdate();
        try
        {
            list.Items.Clear();
            foreach (var name in names)
                list.Items.Add(name);
        }
        finally
        {
            list.EndUpdate();
        }

        FitListColumn(list);
    }

    private void UpdateDynamicTexts()
    {
        if (_server is null)
            return;

        UpdateBadges();
        UpdateFields();
        UpdateRuleValues();
        UpdateRuleCount();
        UpdatePlayerLists();
        UpdateCategoryStyles();
        UpdateJoinedState();

        if (_detailStatusLabel is not null && _detailStatusLabel.Visible)
        {
            _detailStatusLabel.Tag = null;
            _detailStatusLabel.Text = Loc.T(_detailStatusSource);
        }
    }

    private void SetDetailStatus(string text, Color color)
    {
        _detailStatusSource = text;
        if (_detailStatusLabel is null)
            return;

        _detailStatusLabel.Tag = null;
        _detailStatusLabel.Text = Loc.T(text);
        _detailStatusLabel.ForeColor = color;
        _detailStatusLabel.Visible = !string.IsNullOrEmpty(text);
    }

    private async Task JoinAsync(bool spectator)
    {
        var server = _server;
        if (server is null || _joining || _unavailable ||
            Host.JoinedRoom.Current is not null || Host.LanJoinedRoom.Current is not null)
            return;

        var password = string.Empty;
        if (server.Password)
        {
            var prompt = UiPrompt.Text(View, Loc.T("服务器密码"),
                Loc.F("房间 #{0} 需要密码。请输入服务器密码：", server.Id), password: true);
            if (prompt is null)
                return;
            password = prompt;
        }

        if (UiMessageBox.Show(View,
                (spectator ? Loc.T("以旁观者加入房间？") : Loc.T("加入房间？")) +
                $"\n\n#{server.Id} {server.Name}",
                Loc.T("确认加入"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        _joining = true;
        UpdateJoinedState();
        try
        {
            await OnlineRoomJoinFlow.JoinAsync(Host, View, server, spectator, password);
        }
        finally
        {
            _joining = false;
            if (!View.IsDisposed)
                UpdateJoinedState();
        }
    }

    private async Task ExitAsync()
    {
        if (Host.JoinedRoom.Current is null)
            return;

        if (UiMessageBox.Show(View,
                Loc.T("确定要退出当前房间吗？\n\nBFV 不会被关闭。"),
                Loc.T("退出房间"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        await Host.LeaveJoinedRoomAsync();
        if (View.IsDisposed)
            return;

        UpdateJoinedState();
        _ = RefreshDetailAsync();
    }

    private void CopyLink_Click(object? sender, EventArgs e)
    {
        if (_server is null)
            return;

        try
        {
            Clipboard.SetText(TongaUri.Format(_server.Id));
            Host.Log.Info($"Copied tonga:// link for room #{_server.Id}.");
        }
        catch (Exception ex)
        {
            Host.Log.Warn("Clipboard access failed: " + ex.Message);
        }
    }
}
