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
/// pages. Team 1 and team 2 are rendered side by side with the current map's
/// faction markers; the runtime supplies player/team events over the local
/// control connection and the existing switchteam/kickplayer commands are sent
/// by player name.
/// </summary>
internal sealed class RoomPlayerControl : UserControl
{
    private static readonly string[] TeamColumnSources =
    {
        "玩家", "击杀", "阵亡", "延迟"
    };

    private static readonly int[] TeamNumericColumnBaseWidths = { 46, 46, 52 };
    private const int TeamNameColumnMinBaseWidth = 72;

    private readonly ILauncherHost _host;
    private readonly Func<string?> _levelProvider;
    private readonly System.Windows.Forms.Timer _refreshTimer = new() { Interval = 750 };
    private Label _totalCountLabel = null!;
    private Label _hintLabel = null!;
    private TeamBadge _team1Badge = null!;
    private TeamBadge _team2Badge = null!;
    private Label _team1NameLabel = null!;
    private Label _team2NameLabel = null!;
    private HudListView _team1List = null!;
    private HudListView _team2List = null!;
    private Label _statusLabel = null!;
    private UiTextBox _reasonBox = null!;
    private Button _switchButton = null!;
    private Button _kickButton = null!;
    private Button _resyncButton = null!;
    private Button _removeBotButton = null!;
    private Button _addBotButton = null!;
    private bool _busy;
    private bool _syncingSelection;
    private string _lastRosterSignature = string.Empty;
    private string _statusSource = string.Empty;
    private object?[] _statusArgs = Array.Empty<object?>();

    public RoomPlayerControl(ILauncherHost host, Func<string?>? levelProvider = null)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _levelProvider = levelProvider ?? (() => null);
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
        _totalCountLabel = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.Accent,
            BackColor = Color.Transparent,
            Font = UiTheme.TechBoldFont,
            Margin = new Padding(0, 4, 0, 0)
        };
        heading.Controls.Add(_totalCountLabel);
        layout.Controls.Add(heading, 0, 0);

        _hintLabel = new Label
        {
            Text = "玩家队伍随运行时状态自动同步；换边与踢出会立即影响当前房间。",
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            MaximumSize = new Size(760, 0),
            Margin = new Padding(0, 0, 0, 6)
        };
        layout.Controls.Add(_hintLabel, 0, 1);

        var teams = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        teams.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        teams.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

        var team1 = CreateTeamPanel(left: true);
        _team1Badge = team1.Badge;
        _team1NameLabel = team1.NameLabel;
        _team1List = team1.List;
        _team1List.SelectedIndexChanged += (_, _) => OnTeamSelectionChanged(_team1List, _team2List);

        var team2 = CreateTeamPanel(left: false);
        _team2Badge = team2.Badge;
        _team2NameLabel = team2.NameLabel;
        _team2List = team2.List;
        _team2List.SelectedIndexChanged += (_, _) => OnTeamSelectionChanged(_team2List, _team1List);

        teams.Controls.Add(team1.Panel, 0, 0);
        teams.Controls.Add(team2.Panel, 1, 0);
        layout.Controls.Add(teams, 0, 2);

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
        _resyncButton = UiFactory.MakeSmallButton("重新同步队伍");
        _resyncButton.Click += (_, _) => ResyncTeams();
        _removeBotButton = UiFactory.MakeSmallButton("移除 Bot");
        _removeBotButton.Click += async (_, _) => await RemoveBotAsync();
        _addBotButton = UiFactory.MakeSmallButton("新增 Bot");
        _addBotButton.Click += async (_, _) => await AddBotsAsync();
        actions.Controls.Add(_switchButton);
        actions.Controls.Add(_kickButton);
        actions.Controls.Add(_resyncButton);
        actions.Controls.Add(_removeBotButton);
        actions.Controls.Add(_addBotButton);
        UiTheme.CenterFlowChildren(actions);
        layout.Controls.Add(actions, 0, 4);

        _statusLabel = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            MaximumSize = new Size(760, 0),
            Margin = new Padding(0, 4, 0, 0),
            Visible = false
        };
        layout.Controls.Add(_statusLabel, 0, 5);

        card.Controls.Add(layout);
        Controls.Add(card);
    }

    private (TableLayoutPanel Panel, TeamBadge Badge, Label NameLabel, HudListView List) CreateTeamPanel(bool left)
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Color.Transparent,
            Margin = left ? new Padding(0, 0, 6, 0) : new Padding(6, 0, 0, 0)
        };
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var header = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 4)
        };
        var badge = new TeamBadge();
        var nameLabel = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextPrimary,
            BackColor = Color.Transparent,
            Font = UiTheme.SectionFont,
            Margin = new Padding(0, 1, 0, 0)
        };
        header.Controls.Add(badge);
        header.Controls.Add(nameLabel);
        panel.Controls.Add(header, 0, 0);

        var listHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        var list = new HudListView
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
        var widths = new[]
        {
            TeamNameColumnMinBaseWidth,
            TeamNumericColumnBaseWidths[0],
            TeamNumericColumnBaseWidths[1],
            TeamNumericColumnBaseWidths[2]
        };
        for (var i = 0; i < TeamColumnSources.Length; i++)
        {
            list.Columns.Add(
                Loc.T(TeamColumnSources[i]),
                widths[i],
                i == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right);
        }
        list.HandleCreated += (_, _) => FitTeamColumns(list);
        list.Resize += (_, _) => FitTeamColumns(list);
        list.ClientSizeChanged += (_, _) => FitTeamColumns(list);
        list.DpiChangedAfterParent += (_, _) => FitTeamColumns(list);
        FitTeamColumns(list);
        listHost.Controls.Add(list);
        panel.Controls.Add(listHost, 0, 1);

        return (panel, badge, nameLabel, list);
    }

    /// <summary>
    /// Keeps the two team lists inside their cards. The old fixed widths summed
    /// to 285 logical pixels per team, which forced a horizontal scrollbar at
    /// the minimum window size and clipped columns at high DPI. Give the player
    /// name the remaining width and keep the three numeric columns compact and
    /// DPI-scaled.
    /// </summary>
    private static void FitTeamColumns(HudListView list)
    {
        if (list.IsDisposed || list.Columns.Count < TeamColumnSources.Length)
            return;

        var available = list.ClientSize.Width;
        if (available <= 0)
            return;

        var scale = Math.Max(1f, list.DeviceDpi / 96f);
        var numericTotal = 0;
        for (var i = 0; i < TeamNumericColumnBaseWidths.Length; i++)
        {
            var width = Math.Max(1, (int)Math.Round(TeamNumericColumnBaseWidths[i] * scale));
            numericTotal += width;
            if (list.Columns[i + 1].Width != width)
                list.Columns[i + 1].Width = width;
        }

        var nameWidth = Math.Max(
            (int)Math.Round(TeamNameColumnMinBaseWidth * scale),
            available - numericTotal);
        if (list.Columns[0].Width != nameWidth)
            list.Columns[0].Width = nameWidth;
    }

    private void UpdateRoster()
    {
        var players = _host.RoomRoster.Snapshot();
        var hasData = _host.RoomRoster.LastUpdateUtc is not null;
        var level = CurrentLevel() ?? string.Empty;
        var mode = CurrentMode() ?? string.Empty;
        var factions = MapFactions.ForMap(level);
        var team1 = players.Where(player => player.TeamId == 1).ToArray();
        var team2 = players.Where(player => player.TeamId == 2).ToArray();
        var unknown = players.Count - team1.Length - team2.Length;
        var signature = BuildRosterSignature(players, hasData, level, mode, unknown);
        if (string.Equals(signature, _lastRosterSignature, StringComparison.Ordinal))
        {
            UpdateActionButtons();
            return;
        }

        _lastRosterSignature = signature;
        var selectedName = SelectedPlayer()?.Name;

        _team1Badge.SetFaction(factions.Team1);
        _team1NameLabel.Tag = null;
        _team1NameLabel.Text = $"{Loc.T(factions.Team1.NameSource)}  ·  {team1.Length}";
        _team2Badge.SetFaction(factions.Team2);
        _team2NameLabel.Tag = null;
        _team2NameLabel.Text = $"{Loc.T(factions.Team2.NameSource)}  ·  {team2.Length}";

        _syncingSelection = true;
        try
        {
            PopulateTeam(_team1List, team1, selectedName);
            PopulateTeam(_team2List, team2, selectedName);
        }
        finally
        {
            _syncingSelection = false;
        }

        _totalCountLabel.Tag = null;
        _totalCountLabel.Text = !hasData
            ? Loc.T("等待运行时推送")
            : Loc.F("{0} 名玩家", players.Count);
        _hintLabel.Tag = null;
        _hintLabel.Text = !hasData
            ? Loc.T("尚未收到运行时推送的玩家状态。")
            : unknown > 0
                ? Loc.F("玩家状态来自运行时推送；仍有 {0} 名玩家未收到队伍信息。", unknown)
                : Loc.T("玩家队伍随运行时状态自动同步；换边与踢出会立即影响当前房间。");
        UpdateActionButtons();
    }

    private string? CurrentLevel()
    {
        var current = _host.RoomRoster.CurrentLevel;
        if (!string.IsNullOrWhiteSpace(current))
            return current;

        var provided = _levelProvider();
        if (!string.IsNullOrWhiteSpace(provided))
            return provided;

        return _host.LanSession.Current?.Settings.Level
               ?? _host.RoomSession.Current?.HostSettings.Level;
    }

    private string? CurrentMode()
    {
        var current = _host.RoomRoster.CurrentMode;
        if (!string.IsNullOrWhiteSpace(current))
            return current;

        return _host.LanSession.Current?.Settings.Mode
               ?? _host.RoomSession.Current?.HostSettings.Mode;
    }

    private static void PopulateTeam(HudListView list, IReadOnlyList<RconRoomPlayer> players, string? selectedName)
    {
        if (TryUpdateTeamInPlace(list, players))
            return;

        list.BeginUpdate();
        try
        {
            list.Items.Clear();
            foreach (var player in players)
            {
                var item = new ListViewItem(player.Name)
                {
                    Tag = player
                };
                item.SubItems.Add(player.Kills ?? "—");
                item.SubItems.Add(player.Deaths ?? "—");
                item.SubItems.Add(player.Latency ?? "—");
                list.Items.Add(item);
                if (!string.IsNullOrEmpty(selectedName) &&
                    string.Equals(player.Name, selectedName, StringComparison.OrdinalIgnoreCase))
                {
                    item.Selected = true;
                }
            }
        }
        finally
        {
            list.EndUpdate();
        }
    }

    /// <summary>
    /// A playerstats push often changes only a kill/death/latency value. Reuse
    /// the existing rows when the team membership and order are unchanged so
    /// selection is not dropped and the whole team list is not rebuilt.
    /// </summary>
    private static bool TryUpdateTeamInPlace(
        HudListView list,
        IReadOnlyList<RconRoomPlayer> players)
    {
        if (list.Items.Count != players.Count)
            return false;

        for (var i = 0; i < players.Count; i++)
        {
            if (list.Items[i].Tag is not RconRoomPlayer existing ||
                !string.Equals(existing.Name, players[i].Name, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        for (var i = 0; i < players.Count; i++)
        {
            var item = list.Items[i];
            var player = players[i];
            if (!string.Equals(item.Text, player.Name, StringComparison.Ordinal))
                item.Text = player.Name;
            SetPlayerCell(item, 1, player.Kills ?? "—");
            SetPlayerCell(item, 2, player.Deaths ?? "—");
            SetPlayerCell(item, 3, player.Latency ?? "—");
            item.Tag = player;
        }

        return true;
    }

    private static void SetPlayerCell(ListViewItem item, int index, string text)
    {
        if (index >= item.SubItems.Count ||
            string.Equals(item.SubItems[index].Text, text, StringComparison.Ordinal))
        {
            return;
        }

        item.SubItems[index].Text = text;
    }

    private static string BuildRosterSignature(
        IReadOnlyList<RconRoomPlayer> players,
        bool hasData,
        string level,
        string mode,
        int unknown)
    {
        return (hasData ? "1" : "0") + "|" + level + "|" + mode + "|" + unknown + "|" +
               string.Join("\n", players.Select(player =>
                   $"{player.Name}|{player.TeamId}|{player.Kills}|{player.Deaths}|{player.Latency}"));
    }

    private void OnTeamSelectionChanged(HudListView source, HudListView other)
    {
        if (_syncingSelection)
            return;

        _syncingSelection = true;
        try
        {
            if (source.SelectedItems.Count > 0)
                other.SelectedItems.Clear();
        }
        finally
        {
            _syncingSelection = false;
        }

        UpdateActionButtons();
    }

    private RconRoomPlayer? SelectedPlayer()
    {
        var item = _team1List.SelectedItems.Count > 0
            ? _team1List.SelectedItems[0]
            : _team2List.SelectedItems.Count > 0
                ? _team2List.SelectedItems[0]
                : null;
        return item?.Tag as RconRoomPlayer;
    }

    private void UpdateActionButtons()
    {
        var hasPlayer = !_busy && SelectedPlayer() is not null;
        _switchButton.Enabled = hasPlayer;
        _kickButton.Enabled = hasPlayer;
        _reasonBox.Enabled = hasPlayer;
        var hasRoom = _host.RoomSession.Current is not null || _host.LanSession.Current is not null;
        _resyncButton.Enabled = !_busy && _host.IsFeatureUiShown && _host.IsRconAuthenticated && hasRoom;
        var canManageBots = !_busy && _host.IsFeatureUiShown && _host.IsRconAuthenticated &&
            hasRoom &&
            !string.IsNullOrWhiteSpace(BotInstanceDirectory());
        _removeBotButton.Enabled = canManageBots;
        _addBotButton.Enabled = canManageBots;
    }

    private void ResyncTeams()
    {
        if (_busy)
            return;

        var hadTeamAssignments = _host.RoomRoster.ClearTeamAssignments();
        _host.Log.Info(hadTeamAssignments
            ? "Room player teams invalidated for runtime resynchronization."
            : "Room player team resynchronization requested without cached assignments.");
        SetStatus(hadTeamAssignments
            ? "已清除旧队伍信息，正在等待运行时同步当前队伍。"
            : "当前没有缓存的队伍信息，正在等待运行时推送。");
        _lastRosterSignature = string.Empty;
        UpdateRoster();
    }

    private string BotInstanceDirectory()
    {
        var configured = _host.Settings.BotServerInstancePath?.Trim();
        if (!string.IsNullOrWhiteSpace(configured))
            return configured;
        return File.Exists(_host.Settings.BfvPath)
            ? Path.GetDirectoryName(_host.Settings.BfvPath) ?? string.Empty
            : string.Empty;
    }

    private async Task AddBotsAsync()
    {
        if (_busy)
            return;
        var choice = BotManagementDialogs.ShowAdd(this);
        if (choice is null)
            return;
        await RunBotControlAsync("新增 Bot", async bridge =>
        {
            var added = await bridge.AddBotsAsync(choice.Count, choice.TeamId, _host.Lifetime);
            SetStatus("{0:HH:mm:ss} 已请求新增 {1}/{2} 个 Bot", DateTime.Now, added, choice.Count);
            if (added < choice.Count)
                UiMessageBox.Show(this, added == 0
                        ? Loc.T("已达到插件 Bot 总数上限，未排入新增请求。")
                        : Loc.F("受插件 Bot 总数上限影响，本次仅请求新增 {0}/{1} 个 Bot。", added, choice.Count),
                    Loc.T("房间控制"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        });
    }

    private async Task RemoveBotAsync()
    {
        if (_busy)
            return;
        var choice = BotManagementDialogs.ShowRemove(this);
        if (choice is null)
            return;
        await RunBotControlAsync("移除 Bot", async bridge =>
        {
            var result = await bridge.RemoveBotsAsync(choice.Count, choice.TeamId, _host.Lifetime);
            SetStatus("{0:HH:mm:ss} 已移除 {1}/{2} 个 Bot（同盟国 {3}，轴心国 {4}）",
                DateTime.Now, result.Removed, choice.Count, result.Team1Removed, result.Team2Removed);
            if (result.Removed < choice.Count)
                UiMessageBox.Show(this, result.Removed == 0
                        ? Loc.T("所选队伍没有可移除的 Bot，或游戏未能移除 Bot。")
                        : Loc.F("请求移除 {0} 个 Bot，实际移除 {1} 个（同盟国 {2}，轴心国 {3}）。",
                            choice.Count, result.Removed, result.Team1Removed, result.Team2Removed),
                    Loc.T("房间控制"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        });
    }

    private async Task RunBotControlAsync(string action, Func<BotBehaviorBridge, Task> operation)
    {
        if (_busy || !_host.IsFeatureUiShown || !_host.IsRconAuthenticated ||
            (_host.RoomSession.Current is null && _host.LanSession.Current is null))
            return;
        var instance = BotInstanceDirectory();
        if (string.IsNullOrWhiteSpace(instance))
            return;
        _busy = true;
        UpdateActionButtons();
        try
        {
            if (!await _host.EnsureRuntimeAsync())
                return;
            if (!_host.IsFeatureUiShown || !_host.IsRconAuthenticated ||
                (_host.RoomSession.Current is null && _host.LanSession.Current is null))
                return;
            await operation(new BotBehaviorBridge(instance));
        }
        catch (BotCountRemovalUnsupportedException ex)
        {
            _host.Log.Warn(ex.Message);
            SetStatus("{0:HH:mm:ss} 人机插件需要更新，未发送移除请求", DateTime.Now);
            UiMessageBox.Show(this, Loc.T("当前插件可以新增 Bot，但不支持按数量和阵营移除。未发送移除请求。\n\n请在本局结束后完全退出 BFV，回到启动页点击“更新人机插件”，选择“使用随附版”或“联网更新”，再重新开局。"),
                Loc.T("移除 Bot"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (OperationCanceledException)
        {
            SetStatus("{0:HH:mm:ss} {1}操作已取消，结果尚未确认", DateTime.Now, action);
        }
        catch (TimeoutException)
        {
            SetStatus("{0:HH:mm:ss} 未收到 Bot 插件确认，请确认插件已在当前局内加载", DateTime.Now);
            UiMessageBox.Show(this, Loc.T("没有收到 Bot 插件确认。请确认运行实例目录正确，并在当前房间中加载了带启动器桥接的 Tonga-Bots 插件。"),
                Loc.T("房间控制"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (Exception ex)
        {
            _host.Log.Error($"Room Bot {action} failed: {ex.Message}");
            SetStatus("{0:HH:mm:ss} {1}失败，请检查插件和目录设置", DateTime.Now, action);
            UiMessageBox.Show(this, Loc.T("Bot 操作失败，请查看启动器日志并确认插件版本。"),
                Loc.T("房间控制"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _busy = false;
            UpdateActionButtons();
        }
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
        for (var i = 0; i < TeamColumnSources.Length; i++)
        {
            if (i < _team1List.Columns.Count)
                _team1List.Columns[i].Text = Loc.T(TeamColumnSources[i]);
            if (i < _team2List.Columns.Count)
                _team2List.Columns[i].Text = Loc.T(TeamColumnSources[i]);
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
