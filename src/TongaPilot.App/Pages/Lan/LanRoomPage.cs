using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

/// <summary>
/// Host-only LAN room control surface. The runtime sends player-state pushes
/// over the local control connection; this page only renders the cached
/// roster and sends the existing switchteam/kickplayer commands by name.
/// </summary>
internal sealed class LanRoomPage : AppPage
{
    private static readonly string[] RosterColumnHeaderSources =
    {
        "玩家", "队伍", "击杀", "阵亡", "延迟"
    };

    private Label _serverValue = null!;
    private Label _mapValue = null!;
    private Label _modeValue = null!;
    private Label _maxPlayersValue = null!;
    private Label _shareCodeValue = null!;
    private Label _adapterValue = null!;
    private Label _statusLabel = null!;
    private Label _playerCountLabel = null!;
    private Label _emptyLabel = null!;
    private Label _rosterHintLabel = null!;
    private HudListView _playerList = null!;
    private UiTextBox _reasonBox = null!;
    private Button _copyCodeButton = null!;
    private Button _switchButton = null!;
    private Button _kickButton = null!;
    private readonly System.Windows.Forms.Timer _refreshTimer = new() { Interval = 750 };
    private bool _busy;
    private string _lastRosterSignature = string.Empty;
    private string _statusSource = "已加载局域网房间。";
    private object?[] _statusArgs = Array.Empty<object?>();

    public LanRoomPage(ILauncherHost host)
        : base(PageIds.LanRoom, "局域网房间控制", host)
    {
        BuildUi();
        _refreshTimer.Tick += (_, _) => UpdateRoomState();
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
        _lastRosterSignature = string.Empty;
        UpdateRoomState();
        RefreshStatusText();
        _refreshTimer.Start();
    }

    public override void OnDeactivated()
    {
        _refreshTimer.Stop();
    }

    public override void OnFeatureAccessChanged(bool granted)
    {
        if (!granted)
            _refreshTimer.Stop();
    }

    public override void RefreshLanguage()
    {
        ApplySnapshot();
        UpdateColumnHeaders();
        _lastRosterSignature = string.Empty;
        UpdateRosterLabels();
        RefreshStatusText();
        _rosterHintLabel.Text = Loc.T("玩家状态来自运行时推送；换边与踢出会立即影响当前房间。");
        UpdateActionButtons();
    }

    public override void Dispose()
    {
        _refreshTimer.Stop();
        _refreshTimer.Dispose();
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

        root.Controls.Add(BuildRoomCard(), 0, 1);
        root.Controls.Add(BuildRosterCard(), 1, 1);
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

    private Control BuildRosterCard()
    {
        var card = new LauncherCardPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(14, 12, 14, 12),
            Margin = new Padding(8, 0, 0, 0),
            CardColor = UiTheme.PanelSurface,
            BorderColor = UiTheme.CardBorder
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            BackColor = Color.Transparent
        };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var heading = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 4)
        };
        heading.Controls.Add(new Label
        {
            Text = "当前玩家",
            AutoSize = true,
            ForeColor = UiTheme.TextPrimary,
            BackColor = Color.Transparent,
            Font = UiTheme.SectionFont,
            Margin = new Padding(0, 0, 10, 0)
        });
        _playerCountLabel = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.Accent,
            BackColor = Color.Transparent,
            Font = UiTheme.TechBoldFont,
            Margin = new Padding(0, 4, 0, 0)
        };
        heading.Controls.Add(_playerCountLabel);
        layout.Controls.Add(heading, 0, 0);

        _rosterHintLabel = new Label
        {
            Text = "玩家状态来自运行时推送；换边与踢出会立即影响当前房间。",
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            MaximumSize = new Size(560, 0),
            Margin = new Padding(0, 0, 0, 6)
        };
        layout.Controls.Add(_rosterHintLabel, 0, 1);

        var listHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        _playerList = new HudListView
        {
            Dock = DockStyle.Fill,
            View = System.Windows.Forms.View.Details,
            FullRowSelect = true,
            MultiSelect = false,
            HideSelection = false,
            GridLines = true,
            HeaderStyle = ColumnHeaderStyle.Nonclickable,
            UseCompatibleStateImageBehavior = false,
            BorderStyle = BorderStyle.FixedSingle
        };
        var widths = new[] { 180, 70, 55, 55, 65 };
        for (var i = 0; i < RosterColumnHeaderSources.Length; i++)
        {
            _playerList.Columns.Add(
                Loc.T(RosterColumnHeaderSources[i]),
                widths[Math.Min(i, widths.Length - 1)],
                i == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right);
        }
        _playerList.SelectedIndexChanged += (_, _) => UpdateActionButtons();
        listHost.Controls.Add(_playerList);

        _emptyLabel = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            Text = "尚未收到运行时推送的玩家状态。",
            Visible = true
        };
        listHost.Controls.Add(_emptyLabel);
        _emptyLabel.BringToFront();
        layout.Controls.Add(listHost, 0, 2);

        _reasonBox = new UiTextBox
        {
            Dock = DockStyle.Fill,
            HintText = "踢出原因（可选）",
            Margin = new Padding(0, 8, 0, 4)
        };
        layout.Controls.Add(_reasonBox, 0, 3);

        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 2, 0, 0)
        };
        _switchButton = UiFactory.MakeSmallButton("换边");
        _switchButton.Click += async (_, _) => await SendPlayerActionAsync(PlayerAction.SwitchTeam);
        _kickButton = UiFactory.MakeSmallButton("踢出玩家");
        _kickButton.Click += async (_, _) => await SendPlayerActionAsync(PlayerAction.Kick);
        actions.Controls.Add(_switchButton);
        actions.Controls.Add(_kickButton);
        UiTheme.CenterFlowChildren(actions);
        layout.Controls.Add(actions, 0, 4);

        card.Controls.Add(layout);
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

    private void UpdateRoomState()
    {
        if (Host.LanSession.Current is null)
        {
            _refreshTimer.Stop();
            return;
        }

        UpdateRosterLabels();
    }

    private void UpdateRosterLabels()
    {
        var players = Host.RoomRoster.Snapshot();
        var hasData = Host.RoomRoster.LastUpdateUtc is not null;
        var signature = BuildRosterSignature(players, hasData);
        if (string.Equals(signature, _lastRosterSignature, StringComparison.Ordinal))
        {
            UpdateActionButtons();
            return;
        }

        _lastRosterSignature = signature;
        var selectedName = SelectedPlayer()?.Name;
        _playerList.BeginUpdate();
        try
        {
            _playerList.Items.Clear();
            foreach (var player in players)
            {
                var item = new ListViewItem(player.Name)
                {
                    Tag = player.Name
                };
                item.SubItems.Add(TeamDisplay(player.TeamId));
                item.SubItems.Add(player.Kills ?? "—");
                item.SubItems.Add(player.Deaths ?? "—");
                item.SubItems.Add(player.Latency ?? "—");
                _playerList.Items.Add(item);
            }

            if (!string.IsNullOrEmpty(selectedName))
            {
                foreach (ListViewItem item in _playerList.Items)
                {
                    if (string.Equals(item.Tag as string, selectedName, StringComparison.OrdinalIgnoreCase))
                    {
                        item.Selected = true;
                        item.EnsureVisible();
                        break;
                    }
                }
            }
        }
        finally
        {
            _playerList.EndUpdate();
        }

        _playerCountLabel.Tag = null;
        _playerCountLabel.Text = !hasData
            ? Loc.T("等待运行时推送")
            : Loc.F("{0} 名玩家", players.Count);
        _emptyLabel.Visible = players.Count == 0;
        _emptyLabel.Tag = null;
        _emptyLabel.Text = hasData
            ? Loc.T("当前没有玩家。")
            : Loc.T("尚未收到运行时推送的玩家状态。");
        UpdateActionButtons();
    }

    private static string BuildRosterSignature(IReadOnlyList<RconRoomPlayer> players, bool hasData)
    {
        return (hasData ? "1" : "0") + "|" +
               string.Join("\n", players.Select(player =>
                   $"{player.Name}|{player.TeamId}|{player.Rank}|{player.Kills}|{player.Deaths}|{player.Score}|{player.Latency}"));
    }

    private RconRoomPlayer? SelectedPlayer()
    {
        if (_playerList.SelectedItems.Count == 0)
            return null;

        var name = _playerList.SelectedItems[0].Tag as string;
        if (string.IsNullOrEmpty(name))
            return null;

        return Host.RoomRoster.Snapshot()
            .FirstOrDefault(player => string.Equals(player.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    private void UpdateActionButtons()
    {
        if (_switchButton is null || _kickButton is null)
            return;

        var hasPlayer = !_busy && _playerList.SelectedItems.Count > 0;
        _switchButton.Enabled = hasPlayer;
        _kickButton.Enabled = hasPlayer;
        _reasonBox.Enabled = hasPlayer;
    }

    private async Task SendPlayerActionAsync(PlayerAction action)
    {
        if (_busy)
            return;

        var player = SelectedPlayer();
        if (player is null)
        {
            UiMessageBox.Show(View, Loc.T("请先在玩家列表中选择一名玩家。"),
                Loc.T("局域网房间控制"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var prompt = action == PlayerAction.SwitchTeam
            ? Loc.F("将玩家“{0}”切换到另一队伍？", player.Name)
            : Loc.F("踢出玩家“{0}”？", player.Name);
        if (UiMessageBox.Show(View, prompt, Loc.T("局域网房间控制"),
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        if (!await Host.EnsureRuntimeAsync())
            return;

        _busy = true;
        UpdateActionButtons();
        var source = action == PlayerAction.SwitchTeam ? "换边" : "踢出";
        try
        {
            var command = action == PlayerAction.SwitchTeam
                ? RconCommands.SwitchTeam(player.Name)
                : RconCommands.KickPlayer(player.Name, _reasonBox.Text);
            await Host.SendRconAsync(command, Host.Lifetime);
            Host.Log.Info($"LAN room {action} command sent for player='{player.Name}'.");
            SetStatus("{0:HH:mm:ss} 已发送{1}命令：{2}", DateTime.Now, source, player.Name);
        }
        catch (Exception ex)
        {
            Host.Log.Error($"LAN room {action} command failed: {ex.Message}");
            SetStatus("{0:HH:mm:ss} {1}命令发送失败", DateTime.Now, source);
            UiMessageBox.Show(View, Loc.T("操作失败，请确认游戏仍在运行后重试。"),
                Loc.T("局域网房间控制"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _busy = false;
            UpdateActionButtons();
        }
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

    private void UpdateColumnHeaders()
    {
        for (var i = 0; i < RosterColumnHeaderSources.Length; i++)
            _playerList.Columns[i].Text = Loc.T(RosterColumnHeaderSources[i]);
    }

    private static string TeamDisplay(int? teamId)
    {
        if (teamId is null)
            return Loc.T("未知");
        return teamId.Value switch
        {
            1 => Loc.T("队伍 1"),
            2 => Loc.T("队伍 2"),
            _ => Loc.F("队伍 {0}", teamId.Value)
        };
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

    private enum PlayerAction
    {
        SwitchTeam,
        Kick
    }
}
