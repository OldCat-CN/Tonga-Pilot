using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

/// <summary>
/// Read-only LAN room detail backed by the LL1 v2 offer of the selected room.
/// The page keeps a pinned LAN directory browser alive while visible so the
/// owner count, map and availability stay fresh; a joined room is tracked by
/// LanJoinedRoomSession so the shell can guard navigation and leave the room.
/// </summary>
internal sealed class LanRoomDetailPage : AppPage
{
    private static readonly TimeSpan RefreshGrace = TimeSpan.FromSeconds(5);

    private readonly LanRoomDetailContext _context;
    private readonly Dictionary<string, Label> _fieldValues = new(StringComparer.Ordinal);
    private readonly System.Windows.Forms.Timer _refreshTimer = new() { Interval = 500 };

    private LanDirectoryBrowser? _browser;
    private long _lastBrowserRevision = long.MinValue;
    private DateTime _refreshStartedUtc;
    private bool _refreshResolved;
    private bool _unavailable;
    private string _lastBrowserError = string.Empty;
    private string _detailStatusSource = string.Empty;
    private Color _detailStatusColor = UiTheme.TextMuted;
    private bool _joining;

    private Label _roomNameLabel = null!;
    private Label _heroSubLabel = null!;
    private Label _detailStatusLabel = null!;
    private Label _sourceNoteLabel = null!;
    private Label _actionTitleLabel = null!;
    private Label _actionHintLabel = null!;
    private PictureBox _mapImage = null!;
    private HudBadge _statusBadge = null!;
    private HudBadge _capacityBadge = null!;
    private HudBadge _passwordBadge = null!;
    private HudBadge _spectatorBadge = null!;
    private Button _joinButton = null!;
    private Button _exitButton = null!;
    private Button _copyCodeButton = null!;

    public LanRoomDetailPage(ILauncherHost host, LanRoomDetailContext context)
        : base(PageIds.LanRoomDetail, "局域网房间详情", host)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        View.AutoScroll = false;
        BuildUi();
        _refreshTimer.Tick += (_, _) => RefreshFromBrowser();
        Host.LanJoinedRoom.Changed += LanJoinedRoom_Changed;
        UpdateFromSnapshot();
        UpdateJoinedState();
    }

    public override bool CanEnter(out string? blockedReason)
    {
        if (_context.Current is null)
        {
            blockedReason = Loc.T("请先从局域网房间列表选择一个房间。");
            return false;
        }

        blockedReason = null;
        return true;
    }

    public override void OnActivated()
    {
        if (!Host.IsFeatureUiShown)
            return;

        UpdateFromSnapshot();
        UpdateJoinedState();
        StartRefresh();
    }

    public override void OnDeactivated()
    {
        StopRefresh();
    }

    public override void OnFeatureAccessChanged(bool granted)
    {
        if (!granted)
        {
            StopRefresh();
            _joining = false;
        }

        UpdateJoinedState();
    }

    public override void RefreshLanguage()
    {
        UpdateFromSnapshot();
        UpdateJoinedState();
        RefreshDetailStatus();
    }

    public override void OnDpiChanged()
    {
        UpdateMapImage();
    }

    public override void Dispose()
    {
        _refreshTimer.Dispose();
        StopRefresh();
        Host.LanJoinedRoom.Changed -= LanJoinedRoom_Changed;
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
            Text = "局域网房间详情",
            AutoSize = true,
            Font = UiTheme.PageTitleFont,
            ForeColor = UiTheme.TextPrimary,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 2, 12, 0)
        });
        titleFlow.Controls.Add(new Label
        {
            Text = "// LAN ROOM DETAIL",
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
        _statusBadge = new HudBadge(Loc.T("正在加入"), UiTheme.Warning)
        {
            Visible = false,
            Margin = new Padding(0, 1, 10, 0)
        };
        _copyCodeButton = UiFactory.MakeSmallButton("复制查房码");
        _copyCodeButton.Click += CopyShareCode_Click;
        _copyCodeButton.Margin = new Padding(0, 0, 0, 0);
        rightFlow.Controls.Add(_statusBadge);
        rightFlow.Controls.Add(_copyCodeButton);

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
            RowCount = 14,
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
            Text = "来自局域网广播",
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
            WrapContents = true,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 5)
        };
        _capacityBadge = new HudBadge(Loc.T("可加入"), UiTheme.Success) { Margin = new Padding(0, 0, 6, 0) };
        _passwordBadge = new HudBadge(Loc.T("无密码"), UiTheme.TextSecondary) { Margin = new Padding(0, 0, 6, 0) };
        _spectatorBadge = new HudBadge(Loc.T("可旁观"), UiTheme.TextSecondary) { Margin = new Padding(0, 0, 6, 0) };
        badges.Controls.Add(_capacityBadge);
        badges.Controls.Add(_passwordBadge);
        badges.Controls.Add(_spectatorBadge);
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

        AddFieldRow(layout, ref row, "地图");
        AddFieldRow(layout, ref row, "游戏模式");
        AddFieldRow(layout, ref row, "玩家");
        AddFieldRow(layout, ref row, "最大玩家数");
        AddFieldRow(layout, ref row, "刷新率");
        AddFieldRow(layout, ref row, "房间密码");
        AddFieldRow(layout, ref row, "允许旁观");

        return layout;
    }

    private void AddFieldRow(TableLayoutPanel layout, ref int row, string key)
    {
        layout.Controls.Add(new Label
        {
            Text = key,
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
            ColumnCount = 2,
            RowCount = 14,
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
            Margin = new Padding(0, 0, 0, 5)
        };
        header.Controls.Add(new Label
        {
            Text = "广播信息",
            AutoSize = true,
            Font = UiTheme.SectionFont,
            ForeColor = UiTheme.TextPrimary,
            Margin = new Padding(0, 0, 8, 0)
        });
        header.Controls.Add(new Label
        {
            Text = "来自房主的 LL1 广播",
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            Margin = new Padding(0, 4, 0, 0)
        });
        layout.Controls.Add(header, 0, row);
        layout.SetColumnSpan(header, 2);
        row++;

        _detailStatusLabel = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 4),
            Tag = null,
            Visible = false
        };
        layout.Controls.Add(_detailStatusLabel, 0, row);
        layout.SetColumnSpan(_detailStatusLabel, 2);
        row++;

        AddFieldRow(layout, ref row, "房间 ID");
        AddFieldRow(layout, ref row, "主机地址");
        AddFieldRow(layout, ref row, "查房码");
        AddFieldRow(layout, ref row, "局域网网卡");
        AddFieldRow(layout, ref row, "首次发现");
        AddFieldRow(layout, ref row, "首次延迟");

        var divider = new HudDivider { Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 6) };
        layout.Controls.Add(divider, 0, row);
        layout.SetColumnSpan(divider, 2);
        row++;

        _sourceNoteLabel = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            MaximumSize = new Size(480, 0),
            Margin = new Padding(0, 0, 0, 4),
            Tag = null
        };
        layout.Controls.Add(_sourceNoteLabel, 0, row);
        layout.SetColumnSpan(_sourceNoteLabel, 2);
        layout.SizeChanged += (_, _) =>
            _sourceNoteLabel.MaximumSize = new Size(Math.Max(160, layout.ClientSize.Width), 0);
        row++;

        var sourceFooter = new Label
        {
            Text = "SOURCE // TONGA-PILOT LAN DIRECTORY (LL1 V2)",
            AutoSize = true,
            Font = UiTheme.TechFont,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0, 4, 0, 0)
        };
        layout.Controls.Add(sourceFooter, 0, row);
        layout.SetColumnSpan(sourceFooter, 2);
        return layout;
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
        _joinButton = UiFactory.MakeActionButton("加入房间");
        _joinButton.Click += async (_, _) => await JoinAsync();
        _exitButton = new UiButton { Text = "退出房间" };
        UiTheme.StyleStandardButton(_exitButton, danger: true);
        _exitButton.Click += async (_, _) => await ExitAsync();
        buttons.Controls.Add(_joinButton);
        buttons.Controls.Add(_exitButton);

        layout.Controls.Add(textFlow, 0, 0);
        layout.Controls.Add(buttons, 1, 0);
        card.Controls.Add(layout);
        return card;
    }

    private void LanJoinedRoom_Changed(object? sender, EventArgs e)
    {
        RunOnUi(UpdateJoinedState);
    }

    private void UpdateFromSnapshot()
    {
        if (View.IsDisposed)
            return;

        var snapshot = _context.Current;
        if (snapshot is null)
        {
            _roomNameLabel.Text = string.Empty;
            _heroSubLabel.Text = string.Empty;
            _mapImage.Image = null;
            return;
        }

        var discovered = snapshot.Discovered;
        var room = discovered.Room;
        var presence = room.Presence;
        _roomNameLabel.Text = room.Label;
        _heroSubLabel.Text = Loc.F(
            "{0} · {1} · {2}",
            MapText(presence),
            ModeText(presence),
            PlayersText(presence));
        UpdateBadges(room);
        UpdateFields(snapshot);
        UpdateMapImage();
        _sourceNoteLabel.Text = Loc.T(
            "局域网房间只通过 LL1 广播部分信息，未公开完整服务器规则、玩家名单和地区等数据。");
    }

    private void UpdateBadges(LanRoom room)
    {
        var presence = room.Presence;
        if (!room.IsDirectJoinable)
            _capacityBadge.SetContent(Loc.T("不可直连"), UiTheme.Error);
        else if (presence.IsFull)
            _capacityBadge.SetContent(Loc.T("已满"), UiTheme.Warning);
        else if (presence.PlayersKnown)
            _capacityBadge.SetContent(Loc.T("可加入"), UiTheme.Success);
        else
            _capacityBadge.SetContent(Loc.T("可直连"), UiTheme.Accent);

        _passwordBadge.SetContent(
            Loc.T(presence.PasswordRequired ? "有密码" : "无密码"),
            presence.PasswordRequired ? UiTheme.Warning : UiTheme.TextSecondary);
        _spectatorBadge.Visible = presence.SpectatorAllowed;
        if (presence.SpectatorAllowed)
            _spectatorBadge.SetContent(Loc.T("可旁观"), UiTheme.TextSecondary);
    }

    private void UpdateFields(LanRoomDetailSnapshot snapshot)
    {
        var discovered = snapshot.Discovered;
        var room = discovered.Room;
        var presence = room.Presence;
        var latency = ServerLatencyPresentation.Format(discovered.LatencyMs);
        SetField("地图", MapText(presence));
        SetField("游戏模式", ModeText(presence));
        SetField("玩家", PlayersText(presence));
        SetField("最大玩家数",
            presence.MaxPlayers > 0 ? presence.MaxPlayers.ToString() : Loc.T("房间未广播"));
        SetField("刷新率", RefreshRateText(presence));
        SetField("房间密码", presence == LanRoomPresence.Unknown
            ? Loc.T("房间未广播")
            : Loc.T(presence.PasswordRequired ? "有密码" : "无密码"));
        SetField("允许旁观", presence == LanRoomPresence.Unknown
            ? Loc.T("房间未广播")
            : Loc.T(presence.SpectatorAllowed ? "是" : "否"));
        SetField("房间 ID", room.Id);
        SetField("主机地址", $"{room.Host}:{room.GamePort}");
        SetField("查房码", room.ShareCode);
        SetField("局域网网卡", snapshot.Adapter.DisplayName);
        SetField("首次发现", Loc.F("首次发现 {0:HH:mm:ss}", discovered.FirstSeenUtc.LocalDateTime));
        SetField("首次延迟", latency.Text);
    }

    private void SetField(string key, string value)
    {
        if (!_fieldValues.TryGetValue(key, out var label))
            return;

        label.Tag = null;
        label.Text = value;
        label.ForeColor = UiTheme.TextPrimary;
    }

    private void UpdateMapImage()
    {
        if (_mapImage is null || _context.Current is null)
            return;

        var scale = Math.Max(1f, View.DeviceDpi / 96f);
        var width = (int)Math.Round(160f * scale);
        var height = (int)Math.Round(90f * scale);
        _mapImage.Size = new Size(width, height);
        var level = _context.Current.Discovered.Room.Presence.Level;
        _mapImage.Image = string.IsNullOrWhiteSpace(level)
            ? null
            : MapThumbnailCache.GetTile(level, width, height);
    }

    private static string MapText(LanRoomPresence presence) =>
        string.IsNullOrWhiteSpace(presence.Level)
            ? Loc.T("房间未广播")
            : MapCatalog.DisplayName(presence.Level);

    private static string ModeText(LanRoomPresence presence) =>
        string.IsNullOrWhiteSpace(presence.Mode)
            ? Loc.T("房间未广播")
            : Loc.F("{0} · {1}", MapCatalog.ModeDisplayName(presence.Mode), presence.Mode);

    private static string PlayersText(LanRoomPresence presence)
    {
        if (!presence.PlayersKnown)
            return Loc.T("人数未知");
        return presence.MaxPlayers > 0
            ? Loc.F("{0} / {1}", presence.CurrentPlayers, presence.MaxPlayers)
            : presence.CurrentPlayers.ToString();
    }

    private static string RefreshRateText(LanRoomPresence presence)
    {
        if (presence == LanRoomPresence.Unknown ||
            ServerRefreshRate.GetDisplayHertz(presence.TickRate) is not int hertz)
        {
            return Loc.T("房间未广播");
        }

        return Loc.F("{0} Hz", hertz);
    }

    private void StartRefresh()
    {
        StopRefresh();
        _refreshStartedUtc = DateTime.UtcNow;
        _refreshResolved = false;
        _unavailable = false;
        _lastBrowserRevision = long.MinValue;
        _lastBrowserError = string.Empty;
        SetDetailStatus("正在刷新房间信息...", UiTheme.TextMuted);
        UpdateJoinedState();

        var snapshot = _context.Current;
        if (snapshot is null)
            return;

        try
        {
            var browser = new LanDirectoryBrowser(
                snapshot.Adapter,
                snapshot.Discovered.Room.Host,
                snapshot.Discovered.Room.Id);
            browser.Start();
            _browser = browser;
            _refreshTimer.Start();
        }
        catch (Exception ex)
        {
            Host.Log.Warn("Could not refresh the LAN room detail: " + ex.Message);
            _refreshResolved = true;
            SetDetailStatus("无法刷新房间信息，显示列表选择时的数据。", UiTheme.Warning);
            UpdateJoinedState();
        }
    }

    private void StopRefresh()
    {
        _refreshTimer.Stop();
        var browser = _browser;
        _browser = null;
        if (browser is not null)
        {
            try { browser.Dispose(); } catch { }
        }
    }

    private void RefreshFromBrowser()
    {
        var browser = _browser;
        if (browser is null || View.IsDisposed)
        {
            _refreshTimer.Stop();
            return;
        }

        var revision = browser.Revision;
        if (revision != _lastBrowserRevision)
        {
            _lastBrowserRevision = revision;
            LanDiscoveredRoom? found = null;
            foreach (var item in browser.GetRooms())
            {
                var current = _context.Current;
                if (current is not null &&
                    string.Equals(item.Room.Id, current.Discovered.Room.Id, StringComparison.OrdinalIgnoreCase) &&
                    item.Room.Host.Equals(current.Discovered.Room.Host))
                {
                    found = item;
                    break;
                }
            }

            if (found is not null)
            {
                var previous = _context.Current;
                _context.Refresh(found);
                var updated = _context.Current;
                if (updated is not null &&
                    (previous is null ||
                     !ReferenceEquals(previous.Discovered.Room, updated.Discovered.Room) ||
                     previous.Discovered.FirstSeenUtc != updated.Discovered.FirstSeenUtc ||
                     previous.Discovered.LatencyMs != updated.Discovered.LatencyMs ||
                     _unavailable ||
                     !_refreshResolved))
                {
                    UpdateFromSnapshot();
                }
                Host.LanJoinedRoom.RefreshRoomInfo(found.Room);
                _refreshResolved = true;
                _unavailable = false;
                SetDetailStatus(string.Empty, UiTheme.TextMuted);
                UpdateJoinedState();
            }
            else if (_refreshResolved)
            {
                MarkUnavailable();
            }
        }

        if (!string.IsNullOrEmpty(browser.LastError) &&
            !string.Equals(_lastBrowserError, browser.LastError, StringComparison.Ordinal))
        {
            _lastBrowserError = browser.LastError;
            Host.Log.Warn("LAN room detail refresh failed: " + browser.LastError);
            SetDetailStatus("无法刷新房间信息，显示上次数据。", UiTheme.Warning);
        }

        if (!_refreshResolved && DateTime.UtcNow - _refreshStartedUtc >= RefreshGrace)
            MarkUnavailable();
    }

    private void MarkUnavailable()
    {
        if (_unavailable)
            return;
        _unavailable = true;
        _refreshResolved = true;
        SetDetailStatus("房间已下线或暂时无法发现。", UiTheme.Warning);
        UpdateJoinedState();
    }

    private void SetDetailStatus(string source, Color color)
    {
        _detailStatusSource = source;
        _detailStatusColor = color;
        RefreshDetailStatus();
    }

    private void RefreshDetailStatus()
    {
        if (_detailStatusLabel is null || _detailStatusLabel.IsDisposed)
            return;
        _detailStatusLabel.Tag = null;
        _detailStatusLabel.Text = Loc.T(_detailStatusSource);
        _detailStatusLabel.ForeColor = _detailStatusColor;
        _detailStatusLabel.Visible = !string.IsNullOrEmpty(_detailStatusSource);
    }

    private void UpdateJoinedState()
    {
        if (View.IsDisposed)
            return;

        var snapshot = _context.Current;
        var current = Host.LanJoinedRoom.Current;
        var sameRoom = current is not null && snapshot is not null &&
                       string.Equals(current.RoomId, snapshot.Discovered.Room.Id, StringComparison.OrdinalIgnoreCase) &&
                       string.Equals(current.EndpointIp, snapshot.Discovered.Room.Host.ToString(), StringComparison.Ordinal);
        var busy = _joining || current?.State is LanJoinedRoomState.Joining or LanJoinedRoomState.Leaving;

        if (sameRoom)
        {
            _statusBadge.Visible = true;
            var (text, color) = current!.State switch
            {
                LanJoinedRoomState.Joining => (Loc.T("正在加入"), UiTheme.Warning),
                LanJoinedRoomState.Leaving => (Loc.T("正在退出"), UiTheme.Warning),
                _ => (Loc.T("已发送加入请求"), UiTheme.Accent)
            };
            _statusBadge.SetContent(text, color);
            _capacityBadge.Visible = false;
            _joinButton.Visible = false;
            _exitButton.Visible = true;
            _exitButton.Enabled = current.State == LanJoinedRoomState.JoinRequested;
            _actionTitleLabel.Text = Loc.T("当前对局");
            _actionHintLabel.Text = Loc.F(
                "已向局域网房间 {0} 发送请求；连接结果请查看游戏或控制台。",
                current.RoomId);
        }
        else
        {
            _statusBadge.Visible = false;
            _capacityBadge.Visible = snapshot is not null;
            _joinButton.Visible = true;
            _exitButton.Visible = false;
            _exitButton.Enabled = false;
            var otherJoined = Host.JoinedRoom.Current is not null || current is not null;
            var canJoin = snapshot is not null && snapshot.Discovered.Room.IsDirectJoinable &&
                          !_unavailable && !busy && !otherJoined;
            _joinButton.Enabled = canJoin;
            _actionTitleLabel.Text = Loc.T("加入前确认");
            _actionHintLabel.Text = _unavailable
                ? Loc.T("房间已下线或暂时无法发现。")
                : otherJoined
                    ? Loc.T("已有其他房间的加入请求，请先退出。")
                    : Loc.T("使用当前局域网地址连接；房间设有密码时，会在加入前询问。");
        }
    }

    private async Task JoinAsync()
    {
        var snapshot = _context.Current;
        if (snapshot is null || _joining || _unavailable)
            return;
        var room = snapshot.Discovered.Room;
        if (!room.IsDirectJoinable)
        {
            UiMessageBox.Show(View, Loc.T("该房间当前不可直接加入。"), Loc.T("局域网房间"),
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (Host.JoinedRoom.Current is not null || Host.LanJoinedRoom.Current is not null)
        {
            UiMessageBox.Show(View, Loc.T("请先退出当前房间。"), "Tonga-Pilot",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var password = string.Empty;
        if (room.Presence.PasswordRequired)
        {
            var prompt = UiPrompt.Text(View, Loc.T("局域网房间密码"),
                Loc.T("输入加入密码（无密码可留空）："), password: true);
            if (prompt is null)
                return;
            password = prompt;
        }

        if (UiMessageBox.Show(View,
                Loc.F("加入局域网房间？\n\n{0}\n{1}:{2}", room.Label, room.Host, room.GamePort),
                Loc.T("加入局域网房间"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        _joining = true;
        UpdateJoinedState();
        try
        {
            await LanRoomJoinFlow.JoinAsync(Host, View, room, password);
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
        if (Host.LanJoinedRoom.Current is null)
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
    }

    private void CopyShareCode_Click(object? sender, EventArgs e)
    {
        var snapshot = _context.Current;
        if (snapshot is null)
            return;

        try
        {
            Clipboard.SetText(snapshot.Discovered.Room.ShareCode);
            Host.Log.Info($"Copied LAN share code for room {snapshot.Discovered.Room.Id}.");
        }
        catch (Exception ex)
        {
            Host.Log.Warn("Clipboard access failed: " + ex.Message);
        }
    }
}
