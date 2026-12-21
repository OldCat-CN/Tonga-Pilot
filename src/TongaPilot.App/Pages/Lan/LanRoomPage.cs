using System;
using System.Drawing;
using System.Windows.Forms;

namespace TongaPilot;

/// <summary>
/// Host-only LAN room control page. Room summary and member management are
/// shared with the online room console; only the transport/hosted room differs.
/// </summary>
internal sealed class LanRoomPage : AppPage
{
    private Label _serverValue = null!;
    private Label _mapValue = null!;
    private Label _modeValue = null!;
    private Label _maxPlayersValue = null!;
    private Label _shareCodeValue = null!;
    private Label _adapterValue = null!;
    private Label _statusLabel = null!;
    private Button _copyCodeButton = null!;
    private RoomPlayerControl _playerControl = null!;
    private string _statusSource = "已加载局域网房间。";
    private object?[] _statusArgs = Array.Empty<object?>();

    public LanRoomPage(ILauncherHost host)
        : base(PageIds.LanRoom, "局域网房间控制", host)
    {
        BuildUi();
    }

    public override bool CanEnter(out string? blockedReason)
    {
        if (Host.LanSession.Current is not null)
        {
            blockedReason = null;
            return true;
        }

        blockedReason = Loc.T("局域网房间控制仅在创建并广播局域网房间后可用。");
        return false;
    }

    public override void OnActivated()
    {
        ApplySnapshot();
        RefreshStatusText();
        _playerControl.OnActivated();
    }

    public override void OnDeactivated()
    {
        _playerControl.OnDeactivated();
    }

    public override void OnFeatureAccessChanged(bool granted)
    {
        if (!granted)
            _playerControl.OnDeactivated();
    }

    public override void RefreshLanguage()
    {
        ApplySnapshot();
        RefreshStatusText();
        _playerControl.RefreshLanguage();
    }

    public override void Dispose()
    {
        _playerControl.Dispose();
    }

    private void BuildUi()
    {
        View.AutoScroll = true;
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            BackColor = Color.Transparent,
            MinimumSize = new Size(760, 560)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 57));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 43));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var header = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 8)
        };
        header.Controls.Add(new Label
        {
            Text = "局域网房间控制",
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.TextPrimary,
            Font = UiTheme.PageTitleFont,
            Margin = new Padding(0, 2, 12, 0)
        });
        header.Controls.Add(new Label
        {
            Text = "// LAN ROOM CONTROL",
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.Accent,
            Font = UiTheme.TechBoldFont,
            Margin = new Padding(0, 8, 0, 0)
        });
        root.Controls.Add(header, 0, 0);
        root.SetColumnSpan(header, 2);

        _playerControl = new RoomPlayerControl(Host)
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(8, 0, 0, 0)
        };
        root.Controls.Add(BuildRoomCard(), 0, 1);
        root.Controls.Add(_playerControl, 1, 1);
        View.Controls.Add(root);
    }

    private Control BuildRoomCard()
    {
        var card = new LauncherCardPanel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            Padding = new Padding(14, 12, 14, 12),
            Margin = new Padding(0, 0, 8, 0),
            CardColor = UiTheme.CardFillSoft,
            BorderColor = UiTheme.CardBorder
        };

        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            BackColor = Color.Transparent
        };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var row = 0;
        AddSectionTitle(content, ref row, "房间状态");
        _serverValue = AddInfoRow(content, ref row, "服务器名称");
        _mapValue = AddInfoRow(content, ref row, "地图");
        _modeValue = AddInfoRow(content, ref row, "游戏模式");
        _maxPlayersValue = AddInfoRow(content, ref row, "最大玩家数");
        _shareCodeValue = AddInfoRow(content, ref row, "查房码");
        _adapterValue = AddInfoRow(content, ref row, "局域网网卡");

        var note = new Label
        {
            Text = "房间由本机启动器主持。关闭房间会停止局域网广播并清理本次会话；BFV 不会被关闭。",
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            MaximumSize = new Size(560, 0),
            Margin = new Padding(0, 10, 0, 8)
        };
        content.Controls.Add(note, 0, row);
        content.SetColumnSpan(note, 2);
        row++;

        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 2, 0, 0)
        };
        _copyCodeButton = UiFactory.MakeActionButton("复制查房码");
        _copyCodeButton.Click += (_, _) => CopyShareCode();
        actions.Controls.Add(_copyCodeButton);
        UiTheme.CenterFlowChildren(actions);
        content.Controls.Add(actions, 0, row);
        content.SetColumnSpan(actions, 2);
        row++;

        _statusLabel = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            MaximumSize = new Size(560, 0),
            Margin = new Padding(0, 10, 0, 0)
        };
        content.Controls.Add(_statusLabel, 0, row);
        content.SetColumnSpan(_statusLabel, 2);

        card.Controls.Add(content);
        return card;
    }

    private static void AddSectionTitle(TableLayoutPanel layout, ref int row, string text)
    {
        var title = new Label
        {
            Text = text,
            AutoSize = true,
            ForeColor = UiTheme.TextPrimary,
            BackColor = Color.Transparent,
            Font = UiTheme.SectionFont,
            Margin = new Padding(0, 0, 0, 8)
        };
        layout.Controls.Add(title, 0, row);
        layout.SetColumnSpan(title, 2);
        row++;
    }

    private static Label AddInfoRow(TableLayoutPanel layout, ref int row, string labelText)
    {
        layout.Controls.Add(new Label
        {
            Text = labelText,
            AutoSize = true,
            ForeColor = UiTheme.TextSecondary,
            BackColor = Color.Transparent,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 0, 12, 7)
        }, 0, row);
        var value = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextPrimary,
            BackColor = Color.Transparent,
            MaximumSize = new Size(380, 0),
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 0, 0, 7)
        };
        layout.Controls.Add(value, 1, row);
        row++;
        return value;
    }

    private void ApplySnapshot()
    {
        var room = Host.LanSession.Current;
        if (room is null)
            return;

        _serverValue.Tag = null;
        _serverValue.Text = room.ServerName;
        _mapValue.Tag = null;
        _mapValue.Text = MapCatalog.DisplayName(room.Level);
        _modeValue.Tag = null;
        _modeValue.Text = MapCatalog.ModeDisplayName(room.Mode);
        _maxPlayersValue.Tag = null;
        _maxPlayersValue.Text = room.MaxPlayers.ToString();
        _shareCodeValue.Tag = null;
        _shareCodeValue.Text = room.ShareCode;
        _adapterValue.Tag = null;
        _adapterValue.Text = $"{room.AdapterName}  ({room.HostAddress}:{room.GamePort})";
    }

    private void CopyShareCode()
    {
        var room = Host.LanSession.Current;
        if (room is null)
            return;

        try
        {
            Clipboard.SetText(room.ShareCode);
            SetStatus("已复制查房码: {0}", room.ShareCode);
        }
        catch (Exception ex)
        {
            Host.Log.Warn("Clipboard access failed: " + ex.Message);
            SetStatus("复制查房码失败，请稍后重试。");
        }
    }

    private void SetStatus(string source, params object?[] args)
    {
        _statusSource = source;
        _statusArgs = args;
        RefreshStatusText();
    }

    private void RefreshStatusText()
    {
        if (_statusLabel is null || _statusLabel.IsDisposed)
            return;

        _statusLabel.Tag = null;
        _statusLabel.Text = _statusArgs.Length == 0
            ? Loc.T(_statusSource)
            : Loc.F(_statusSource, _statusArgs);
    }
}
