using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

/// <summary>
/// Host-only room control surface shown after an online room is created. It
/// owns host settings/log controls and shares the player roster/actions panel
/// with the LAN room control page through a neutral App control.
/// </summary>
internal sealed class OnlineRoomPage : AppPage
{
    private const int MaxOutputLength = 250_000;
    private const int KeepOutputLength = 120_000;
    private const int MaxPendingLogChars = 250_000;

    private HostSettingsEditor _editor = null!;
    private TableLayoutPanel _hostContent = null!;
    private Label _emptyLabel = null!;
    private Label _statusLabel = null!;
    private Button _startMapButton = null!;
    private Button _updateButton = null!;
    private Button _restartButton = null!;
    private Button _skipPreRoundButton = null!;
    private Button _saveConfigButton = null!;
    private Button _rotationButton = null!;
    private Button _serverSettingsButton = null!;
    private RoomPlayerControl _playerControl = null!;
    private UiTextBox _logOutput = null!;
    private int _loadedRevision = -1;
    private bool _busy;
    private bool _languageDirty;
    private string _statusSource = "当前没有正在主持的房间。";
    private object?[] _statusArgs = Array.Empty<object?>();
    private Color _statusColor = UiTheme.TextMuted;
    private readonly object _pendingLogGate = new();
    private readonly Queue<string> _pendingLogLines = new();
    private int _pendingLogChars;
    private int _logFlushScheduled;
    private int _logActive;

    public OnlineRoomPage(ILauncherHost host)
        : base(PageIds.RoomConsole, "房间控制台", host)
    {
        BuildUi();
        Host.Log.LineWritten += OnLogLine;
    }

    public override bool CanEnter(out string? blockedReason)
    {
        if (Host.RoomSession.Current is not null)
        {
            blockedReason = null;
            return true;
        }

        blockedReason = Loc.T("房间控制台只能在创建房间并开服后进入。");
        return false;
    }

    public override void OnActivated()
    {
        Volatile.Write(ref _logActive, 1);
        ApplySession();
        _playerControl.OnActivated();
        if (_languageDirty)
        {
            _languageDirty = false;
            _editor.ClearSelection();
            _editor.RefreshSelectedValues();
        }

        FlushLogLines();
    }

    public override void PrewarmVisuals()
    {
        if (Volatile.Read(ref _logActive) != 0)
            return;
        Volatile.Write(ref _logActive, 1);
        try
        {
            FlushLogLines();
        }
        finally
        {
            Volatile.Write(ref _logActive, 0);
        }
    }

    public override void OnDeactivated()
    {
        Volatile.Write(ref _logActive, 0);
        _playerControl.OnDeactivated();
    }

    public override void OnFeatureAccessChanged(bool granted)
    {
        if (granted)
            return;

        _loadedRevision = -1;
        _playerControl.OnDeactivated();
        ApplyEmptyState();
    }

    public override void BindFromSettings()
    {
        if (Host.RoomSession.Current is not null)
            return;

        var host = Host.RoomProfile.ToHostSettings(Host.ServerSettingsProfile);
        _editor.Bind(host, host.UseProxy, host.Level, host.Mode);
        _loadedRevision = -1;
    }

    public override void SaveToSettings()
    {
        // Persist the last successfully sent host snapshot, not an unsent
        // draft. This also prevents the setup page's older form values from
        // overwriting the room state when the launcher closes.
        var snapshot = Host.RoomSession.Current;
        if (snapshot is null)
            return;

        var room = Host.RoomProfile.Clone();
        room.Level = snapshot.HostSettings.Level;
        room.Mode = snapshot.HostSettings.Mode;
        room.UseProxy = snapshot.HostSettings.UseProxy;
        Host.SaveRoomProfile(room);
    }

    public override object? CaptureLanguageState() =>
        new MapModeSelection(_editor.MapText, _editor.ModeText);

    public override void RestoreLanguageState(object? state)
    {
        if (state is not MapModeSelection selection)
            return;

        _languageDirty = false;
        _editor.SelectMapValue(selection.Map);
        _editor.SelectModeValue(selection.Mode);
    }

    public override void RefreshLanguage()
    {
        if (!View.Visible)
            _languageDirty = true;
        _editor.UpdateMapHint();
        _editor.UpdateModeHint();
        _playerControl.RefreshLanguage();
        RefreshStatusText();
    }

    public override void Dispose()
    {
        Volatile.Write(ref _logActive, 0);
        _playerControl.Dispose();
        Host.Log.LineWritten -= OnLogLine;
    }

    private void OnLogLine(string line)
    {
        lock (_pendingLogGate)
        {
            _pendingLogLines.Enqueue(line);
            _pendingLogChars += line.Length + Environment.NewLine.Length;
            while (_pendingLogChars > MaxPendingLogChars && _pendingLogLines.Count > 1)
            {
                var dropped = _pendingLogLines.Dequeue();
                _pendingLogChars -= dropped.Length + Environment.NewLine.Length;
            }
        }

        // Hidden pages keep only a bounded backlog; the visible room console
        // appends once per coalesced UI flush instead of one BeginInvoke per line.
        if (Volatile.Read(ref _logActive) == 0)
            return;
        if (Interlocked.Exchange(ref _logFlushScheduled, 1) == 0)
            RunOnUi(FlushLogLines);
    }

    private void FlushLogLines()
    {
        Interlocked.Exchange(ref _logFlushScheduled, 0);
        if (_logOutput is null || _logOutput.IsDisposed || Volatile.Read(ref _logActive) == 0)
            return;

        var batch = new StringBuilder();
        lock (_pendingLogGate)
        {
            while (_pendingLogLines.Count > 0)
                batch.AppendLine(_pendingLogLines.Dequeue());
            _pendingLogChars = 0;
        }

        if (batch.Length == 0)
            return;

        _logOutput.AppendText(batch.ToString());
        if (_logOutput.TextLength > MaxOutputLength)
            _logOutput.Text = _logOutput.Text[^KeepOutputLength..];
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
            MinimumSize = new Size(760, 640)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 44));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 56));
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
            Text = "房间控制台",
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.TextPrimary,
            Font = UiTheme.PageTitleFont,
            Margin = new Padding(0, 2, 12, 0)
        });
        header.Controls.Add(new Label
        {
            Text = "// ROOM CONSOLE",
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.Accent,
            Font = UiTheme.TechBoldFont,
            Margin = new Padding(0, 8, 0, 0)
        });
        root.Controls.Add(header, 0, 0);
        root.SetColumnSpan(header, 2);

        root.Controls.Add(BuildSettingsCard(), 0, 1);
        root.Controls.Add(BuildRightColumn(), 1, 1);
        View.Controls.Add(root);

        ApplyEmptyState();
    }

    private Control BuildSettingsCard()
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
            ColumnCount = 1,
            BackColor = Color.Transparent
        };

        _statusLabel = new Label
        {
            AutoSize = true,
            ForeColor = _statusColor,
            BackColor = Color.Transparent,
            MaximumSize = new Size(540, 0),
            Margin = new Padding(0, 0, 0, 8)
        };
        content.Controls.Add(_statusLabel, 0, 0);

        _emptyLabel = new Label
        {
            Text = "房间控制台仅在创建房间并开服后可用。请先在“在线房间设置”创建在线对战。",
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            MaximumSize = new Size(540, 0),
            Margin = new Padding(0, 4, 0, 4)
        };
        content.Controls.Add(_emptyLabel, 0, 1);

        _hostContent = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };

        var settings = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        settings.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        settings.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _editor = new HostSettingsEditor(settings, 0);
        _hostContent.Controls.Add(settings, 0, 0);

        _hostContent.Controls.Add(new Label
        {
            Text = "更新运行中设置只发送名称、人数、兵力值、回合时间和准备阶段；地图/模式需用“开始地图”生效。",
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            MaximumSize = new Size(540, 0),
            Margin = new Padding(0, 4, 0, 8)
        }, 0, 1);

        var primaryActions = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 2, 0, 0)
        };
        _startMapButton = UiFactory.MakeActionButton("开始地图");
        _startMapButton.Click += async (_, _) => await StartMapAsync();
        _updateButton = UiFactory.MakeSmallButton("更新运行中设置");
        _updateButton.Click += async (_, _) => await UpdateHostAsync();
        _restartButton = UiFactory.MakeSmallButton("重启当前回合");
        _restartButton.Click += async (_, _) => await RestartRoundAsync();
        _skipPreRoundButton = UiFactory.MakeSmallButton("立即禁用准备阶段");
        _skipPreRoundButton.Click += async (_, _) => await DisablePreRoundAsync();
        primaryActions.Controls.Add(_startMapButton);
        primaryActions.Controls.Add(_updateButton);
        primaryActions.Controls.Add(_restartButton);
        primaryActions.Controls.Add(_skipPreRoundButton);
        UiTheme.CenterFlowChildren(primaryActions);
        _hostContent.Controls.Add(primaryActions, 0, 2);

        var secondaryActions = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 2, 0, 0)
        };
        _saveConfigButton = UiFactory.MakeSmallButton("保存为房间默认设置");
        _saveConfigButton.Click += (_, _) => SaveHostSettingsToRoomProfile(showSuccess: true);
        _rotationButton = UiFactory.MakeSmallButton("地图轮换");
        _rotationButton.Click += (_, _) => Host.Navigate(PageIds.Rotation);
        _serverSettingsButton = UiFactory.MakeSmallButton("服务器设置");
        _serverSettingsButton.Click += (_, _) => Host.Navigate(PageIds.ServerSettings);
        secondaryActions.Controls.Add(_saveConfigButton);
        secondaryActions.Controls.Add(_rotationButton);
        secondaryActions.Controls.Add(_serverSettingsButton);
        var botBehaviorButton = UiFactory.MakeSmallButton("Bot 行为");
        botBehaviorButton.Click += (_, _) => Host.Navigate(PageIds.BotBehavior);
        secondaryActions.Controls.Add(botBehaviorButton);
        UiTheme.CenterFlowChildren(secondaryActions);
        _hostContent.Controls.Add(secondaryActions, 0, 3);

        content.Controls.Add(_hostContent, 0, 2);

        card.Controls.Add(content);
        return card;
    }

    private Control BuildRightColumn()
    {
        var column = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        column.RowStyles.Add(new RowStyle(SizeType.Percent, 56));
        column.RowStyles.Add(new RowStyle(SizeType.Percent, 44));

        _playerControl = new RoomPlayerControl(Host, () => Host.RoomSession.Current?.HostSettings.Level)
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(8, 0, 0, 8)
        };
        column.Controls.Add(_playerControl, 0, 0);
        column.Controls.Add(BuildLogCard(), 0, 1);
        return column;
    }

    private Control BuildLogCard()
    {
        var card = new LauncherCardPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(12, 10, 12, 10),
            Margin = new Padding(8, 0, 0, 0),
            CardColor = UiTheme.PanelSurface,
            BorderColor = UiTheme.CardBorder
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Color.Transparent
        };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var header = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 6)
        };
        header.Controls.Add(new Label
        {
            Text = "房间日志",
            AutoSize = true,
            ForeColor = UiTheme.TextPrimary,
            BackColor = Color.Transparent,
            Font = UiTheme.SectionFont,
            Margin = new Padding(0, 4, 8, 0)
        });
        header.Controls.Add(new Label
        {
            Text = "启动器日志 / RCON 摘要",
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 7, 8, 0)
        });
        var clearButton = UiFactory.MakeSmallButton("清空显示");
        clearButton.Click += (_, _) => _logOutput.Clear();
        var consoleButton = UiFactory.MakeSmallButton("打开完整控制台");
        consoleButton.Click += (_, _) => Host.Navigate(PageIds.Console);
        header.Controls.Add(clearButton);
        header.Controls.Add(consoleButton);
        UiTheme.CenterFlowChildren(header);
        layout.Controls.Add(header, 0, 0);

        _logOutput = new UiTextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            WordWrap = false,
            Font = UiTheme.MonoFont
        };
        layout.Controls.Add(_logOutput, 0, 1);
        card.Controls.Add(layout);
        return card;
    }

    private void ApplySession()
    {
        var session = Host.RoomSession;
        var snapshot = session.Current;
        if (snapshot is null)
        {
            _loadedRevision = session.Revision;
            ApplyEmptyState();
            return;
        }

        if (_loadedRevision == snapshot.Revision)
            return;

        _emptyLabel.Visible = false;
        _hostContent.Visible = true;
        _editor.Bind(snapshot.HostSettings, snapshot.HostSettings.UseProxy,
            snapshot.HostSettings.Level, snapshot.HostSettings.Mode);
        SetStatus("主机模式：修改后请发送到运行中的房间。", UiTheme.TextSecondary);
        _loadedRevision = snapshot.Revision;
    }

    private void ApplyEmptyState()
    {
        if (_emptyLabel is null || _emptyLabel.IsDisposed)
            return;

        _hostContent.Visible = false;
        _emptyLabel.Visible = true;
        SetStatus("当前没有正在主持的房间。", UiTheme.TextMuted);
    }

    private async Task StartMapAsync()
    {
        if (_busy)
            return;

        var host = ReadSettings();
        if (host is null)
            return;

        if (UiMessageBox.Show(View,
                Loc.T("将按当前设置重新载入地图并切换当前游戏会话。"),
                Loc.T("开始地图"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        if (!await Host.EnsureRuntimeAsync())
            return;

        SetBusy(true);
        try
        {
            await Host.SendRconAsync(RconCommands.Server(host), Host.Lifetime);
            SaveAppliedRules(host);
            await SendAppliedRulesForMapStartAsync();
            Host.Log.Info($"Start-map server command sent: name='{host.ServerName}', level='{host.Level}', " +
                          $"mode='{host.Mode}', maxPlayers={host.MaxPlayers}, ticketCount={host.TicketCountScale}, " +
                          $"roundTime={host.RoundTimeLimit}, tickrate={host.TickRate}, " +
                          $"disablePreRound={host.DisablePreRound}.");
            Host.RoomSession.UpdateHosting(host);
            Host.RoomRoster.Clear();
            _loadedRevision = Host.RoomSession.Revision;
            SetStatus("已发送开始地图命令。", UiTheme.Success);
        }
        catch (Exception ex)
        {
            Host.Log.Error("Could not send the start-map command: " + ex.Message);
            SetStatus("发送开始地图命令失败。", UiTheme.Error);
            UiMessageBox.Show(View, Loc.T("操作失败，请确认游戏仍在运行后重试。"),
                Loc.T("开始地图"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task UpdateHostAsync()
    {
        if (_busy)
            return;

        var host = ReadSettings();
        if (host is null)
            return;

        if (UiMessageBox.Show(View,
                Loc.T("将把当前设置发送到正在运行的主机。"),
                Loc.T("更新设置"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        if (!await Host.EnsureRuntimeAsync())
            return;

        SetBusy(true);
        try
        {
            await Host.SendRconAsync(RconCommands.UpdateServer(host), Host.Lifetime);
            SaveAppliedRules(host);
            Host.Log.Info($"Server update command sent: name='{host.ServerName}', maxPlayers={host.MaxPlayers}, " +
                          $"ticketCount={host.TicketCountScale}, roundTime={host.RoundTimeLimit}, " +
                          $"disablePreRound={host.DisablePreRound}.");
            Host.RoomSession.UpdateHosting(host);
            _loadedRevision = Host.RoomSession.Revision;
            SetStatus("已发送更新设置命令；地图/模式需用“开始地图”生效。", UiTheme.Success);
        }
        catch (Exception ex)
        {
            Host.Log.Error("Could not send the server update command: " + ex.Message);
            SetStatus("发送更新设置命令失败。", UiTheme.Error);
            UiMessageBox.Show(View, Loc.T("操作失败，请确认游戏仍在运行后重试。"),
                Loc.T("更新设置"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task RestartRoundAsync()
    {
        if (_busy)
            return;

        if (UiMessageBox.Show(View, Loc.T("重启当前回合？"), Loc.T("重启回合"),
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        if (!await Host.EnsureRuntimeAsync())
            return;

        SetBusy(true);
        try
        {
            await Host.SendRconAsync(RconCommands.RestartRound(), Host.Lifetime);
            Host.Log.Info("Restart-round command sent.");
            SetStatus("已发送重启回合命令。", UiTheme.Success);
        }
        catch (Exception ex)
        {
            Host.Log.Error("Could not send the restart-round command: " + ex.Message);
            SetStatus("发送重启回合命令失败。", UiTheme.Error);
            UiMessageBox.Show(View, Loc.T("操作失败，请确认游戏仍在运行后重试。"),
                Loc.T("重启回合"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task DisablePreRoundAsync()
    {
        if (_busy)
            return;

        if (UiMessageBox.Show(View,
                Loc.T("将向当前房间发送禁用准备阶段命令。继续？"),
                Loc.T("禁用准备阶段"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        if (!await Host.EnsureRuntimeAsync())
            return;

        SetBusy(true);
        try
        {
            await Host.SendRconAsync(RconCommands.ConsoleCommand("Game.DisablePreRound 1"), Host.Lifetime);
            Host.Log.Info("Disable pre-round console command sent.");
            var host = _editor.Read(out _);
            if (host is not null)
            {
                host.DisablePreRound = true;
                _editor.SetDisablePreRound(true);
                SaveAppliedRules(host);
                Host.RoomSession.UpdateHosting(host);
                _loadedRevision = Host.RoomSession.Revision;
            }
            SetStatus("已发送禁用准备阶段命令。", UiTheme.Success);
        }
        catch (Exception ex)
        {
            Host.Log.Error("Could not send the disable pre-round command: " + ex.Message);
            SetStatus("发送禁用准备阶段命令失败。", UiTheme.Error);
            UiMessageBox.Show(View, Loc.T("操作失败，请确认游戏仍在运行后重试。"),
                Loc.T("禁用准备阶段"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private HostSettings? ReadSettings()
    {
        var host = _editor.Read(out var error);
        if (host is null || error is not null)
        {
            UiMessageBox.Show(View, error ?? Loc.T("主机设置无效。"), Loc.T("房间控制台"),
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return null;
        }

        return host;
    }

    private void SaveHostSettingsToRoomProfile(bool showSuccess)
    {
        var host = ReadSettings();
        if (host is null)
            return;

        try
        {
            var room = LauncherRoomProfile.FromHostSettings(host);
            var rules = Host.ServerSettingsProfile.Clone();
            HostSettingsRuleSync.ApplyHostToRules(host, rules);
            Host.SaveRoomProfile(room);
            Host.SaveServerSettingsProfile(rules);
            Host.Log.Info("Room defaults saved to launcher profiles (password not logged).");
            if (showSuccess)
            {
                UiMessageBox.Show(View, Loc.T("设置已保存。"),
                    Loc.T("已保存"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
        catch (Exception ex)
        {
            Host.Log.Error("Could not save room defaults: " + ex.Message);
            if (showSuccess)
            {
                UiMessageBox.Show(View, Loc.T("无法保存配置，请检查文件权限后重试。"),
                    Loc.T("保存失败"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    private void SaveAppliedRules(HostSettings host)
    {
        try
        {
            var rules = Host.ServerSettingsProfile.Clone();
            HostSettingsRuleSync.ApplyHostToRules(host, rules);
            Host.SaveServerSettingsProfile(rules);
        }
        catch (Exception ex)
        {
            Host.Log.Warn("Could not save the applied rule values: " + ex.Message);
        }
    }

    private async Task SendAppliedRulesForMapStartAsync()
    {
        try
        {
            var rules = Host.ServerSettingsProfile;
            await Host.SendRconAsync(RconCommands.ServerSettings(rules.FormatRuntimeText()), Host.Lifetime);
            Host.Log.Info($"Server rules sent for map start ({ServerSettingsCatalog.Supported.Count} known settings, " +
                          $"{rules.ExtraLines.Count} extra lines).");
        }
        catch (Exception ex)
        {
            Host.Log.Warn("Could not send server rules for map start: " + ex.Message);
        }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        _startMapButton.Enabled = !busy;
        _updateButton.Enabled = !busy;
        _restartButton.Enabled = !busy;
        _skipPreRoundButton.Enabled = !busy;
        _saveConfigButton.Enabled = !busy;
    }

    private void SetStatus(string source, Color color, params object?[] args)
    {
        _statusSource = source;
        _statusArgs = args;
        _statusColor = color;
        RefreshStatusText();
    }

    private void RefreshStatusText()
    {
        if (_statusLabel is null || _statusLabel.IsDisposed)
            return;

        _statusLabel.Tag = null;
        _statusLabel.ForeColor = _statusColor;
        _statusLabel.Text = _statusArgs.Length == 0
            ? Loc.T(_statusSource)
            : Loc.F(_statusSource, _statusArgs);
    }
}
