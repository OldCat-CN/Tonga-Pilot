using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

/// <summary>
/// Shared host-only player panel used by both online and LAN room control
/// pages. The runtime pushes playerstats/switchteam/removeplayer over the
/// local control connection; this control renders the cached roster and sends
/// the existing switchteam/kickplayer commands by player name.
/// </summary>
internal sealed class RoomPlayerControl : UserControl
{
    private static readonly string[] ColumnHeaderSources =
    {
        "玩家", "队伍", "击杀", "阵亡", "延迟"
    };

    private readonly ILauncherHost _host;
    private readonly System.Windows.Forms.Timer _refreshTimer = new() { Interval = 750 };
    private Label _playerCountLabel = null!;
    private Label _hintLabel = null!;
    private Label _emptyLabel = null!;
    private Label _statusLabel = null!;
    private HudListView _playerList = null!;
    private UiTextBox _reasonBox = null!;
    private Button _switchButton = null!;
    private Button _kickButton = null!;
    private bool _busy;
    private string _lastRosterSignature = string.Empty;
    private string _statusSource = string.Empty;
    private object?[] _statusArgs = Array.Empty<object?>();

    public RoomPlayerControl(ILauncherHost host)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        BackColor = Color.Transparent;
        MinimumSize = new Size(300, 220);
        BuildUi();
        _refreshTimer.Tick += (_, _) => UpdateRoster();
    }

    public void OnActivated()
    {
        _lastRosterSignature = string.Empty;
        UpdateRoster();
        _refreshTimer.Start();
    }

    public void OnDeactivated()
    {
        _refreshTimer.Stop();
    }

    public void RefreshLanguage()
    {
        UpdateColumnHeaders();
        _hintLabel.Text = Loc.T("玩家状态来自运行时推送；换边与踢出会立即影响当前房间。");
        RefreshStatusText();
        _lastRosterSignature = string.Empty;
        UpdateRoster();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _refreshTimer.Stop();
            _refreshTimer.Dispose();
        }

        base.Dispose(disposing);
    }

    private void BuildUi()
    {
        var card = new LauncherCardPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(14, 12, 14, 12),
            Margin = new Padding(0),
            CardColor = UiTheme.PanelSurface,
            BorderColor = UiTheme.CardBorder
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 6,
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

        _hintLabel = new Label
        {
            Text = "玩家状态来自运行时推送；换边与踢出会立即影响当前房间。",
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            MaximumSize = new Size(560, 0),
            Margin = new Padding(0, 0, 0, 6)
        };
        layout.Controls.Add(_hintLabel, 0, 1);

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
        for (var i = 0; i < ColumnHeaderSources.Length; i++)
        {
            _playerList.Columns.Add(
                Loc.T(ColumnHeaderSources[i]),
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
            Text = "尚未收到运行时推送的玩家状态。"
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

        _statusLabel = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            MaximumSize = new Size(560, 0),
            Margin = new Padding(0, 4, 0, 0),
            Visible = false
        };
        layout.Controls.Add(_statusLabel, 0, 5);

        card.Controls.Add(layout);
        Controls.Add(card);
    }

    private void UpdateRoster()
    {
        var players = _host.RoomRoster.Snapshot();
        var hasData = _host.RoomRoster.LastUpdateUtc is not null;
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

        return _host.RoomRoster.Snapshot()
            .FirstOrDefault(player => string.Equals(player.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    private void UpdateActionButtons()
    {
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
            UiMessageBox.Show(this, Loc.T("请先在玩家列表中选择一名玩家。"),
                Loc.T("房间控制"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var prompt = action == PlayerAction.SwitchTeam
            ? Loc.F("将玩家“{0}”切换到另一队伍？", player.Name)
            : Loc.F("踢出玩家“{0}”？", player.Name);
        if (UiMessageBox.Show(this, prompt, Loc.T("房间控制"),
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        if (!await _host.EnsureRuntimeAsync())
            return;

        _busy = true;
        UpdateActionButtons();
        var source = action == PlayerAction.SwitchTeam ? "换边" : "踢出";
        try
        {
            var command = action == PlayerAction.SwitchTeam
                ? RconCommands.SwitchTeam(player.Name)
                : RconCommands.KickPlayer(player.Name, _reasonBox.Text);
            await _host.SendRconAsync(command, _host.Lifetime);
            _host.Log.Info($"Room {action} command sent for player='{player.Name}'.");
            SetStatus("{0:HH:mm:ss} 已发送{1}命令：{2}", DateTime.Now, source, player.Name);
        }
        catch (Exception ex)
        {
            _host.Log.Error($"Room {action} command failed: {ex.Message}");
            SetStatus("{0:HH:mm:ss} {1}命令发送失败", DateTime.Now, source);
            UiMessageBox.Show(this, Loc.T("操作失败，请确认游戏仍在运行后重试。"),
                Loc.T("房间控制"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _busy = false;
            UpdateActionButtons();
        }
    }

    private void UpdateColumnHeaders()
    {
        for (var i = 0; i < ColumnHeaderSources.Length; i++)
            _playerList.Columns[i].Text = Loc.T(ColumnHeaderSources[i]);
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
        if (_statusArgs.Length == 0 && string.IsNullOrEmpty(_statusSource))
        {
            _statusLabel.Visible = false;
            return;
        }

        _statusLabel.Text = _statusArgs.Length == 0
            ? Loc.T(_statusSource)
            : Loc.F(_statusSource, _statusArgs);
        _statusLabel.Visible = true;
    }

    private enum PlayerAction
    {
        SwitchTeam,
        Kick
    }
}
