using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

/// <summary>
/// Host-only LAN room control page. The player panel is shared with the online
/// room console; LAN-specific state keeps the room id and runtime session in
/// memory so start-map can refresh lan-mode.bin before restarting the host.
/// </summary>
internal sealed class LanRoomPage : AppPage
{
    private HostSettingsEditor _editor = null!;
    private Label _shareCodeValue = null!;
    private Label _adapterValue = null!;
    private Label _statusLabel = null!;
    private Button _copyCodeButton = null!;
    private Button _startMapButton = null!;
    private Button _updateButton = null!;
    private Button _restartButton = null!;
    private Button _skipPreRoundButton = null!;
    private Button _saveConfigButton = null!;
    private Button _rotationButton = null!;
    private Button _serverSettingsButton = null!;
    private readonly List<Button> _actionButtons = new();
    private RoomPlayerControl _playerControl = null!;
    private string _statusSource = "已加载局域网房间。";
    private object?[] _statusArgs = Array.Empty<object?>();
    private int _loadedRevision = -1;
    private bool _busy;
    private bool _languageDirty;

    public LanRoomPage(ILauncherHost host)
        : base(PageIds.LanRoom, "局域网房间控制", host)
    {
        BuildUi();
        Host.MapOptions.MapSuggested += OnMapSuggested;
        Host.MapOptions.ModeSuggested += OnModeSuggested;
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
        ApplySession(rebindWhenRevisionMatches: false);
        if (_languageDirty)
        {
            _languageDirty = false;
            _editor.ClearSelection();
            _editor.RefreshSelectedValues();
        }

        RefreshStatusText();
        _playerControl.OnActivated();
    }

    public override void OnDeactivated()
    {
        _playerControl.OnDeactivated();
    }

    public override void BindFromSettings()
    {
        if (Host.LanSession.Current is not null)
            return;

        var host = Host.RoomProfile.ToHostSettings(Host.ServerSettingsProfile);
        _editor.Bind(host, false, host.Level, host.Mode);
        _editor.SetUseProxyVisible(false);
        _loadedRevision = -1;
    }

    public override void SaveToSettings()
    {
        // Persist the last successfully sent host snapshot, not an unsent draft.
        var snapshot = Host.LanSession.Current;
        if (snapshot is null)
            return;

        var room = Host.RoomProfile.Clone();
        room.Level = snapshot.Settings.Level;
        room.Mode = snapshot.Settings.Mode;
        room.UseProxy = false;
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

    public override void OnFeatureAccessChanged(bool granted)
    {
        if (!granted)
            _playerControl.OnDeactivated();
    }

    public override void RefreshLanguage()
    {
        if (!View.Visible)
            _languageDirty = true;
        ApplySummary();
        _editor.UpdateMapHint();
        _editor.UpdateModeHint();
        RefreshStatusText();
        _playerControl.RefreshLanguage();
    }

    public override void Dispose()
    {
        Host.MapOptions.MapSuggested -= OnMapSuggested;
        Host.MapOptions.ModeSuggested -= OnModeSuggested;
        _playerControl.Dispose();
    }

    private void OnMapSuggested(string map) => RunOnUi(() => _editor?.AddMapChoice(map));

    private void OnModeSuggested(string mode) => RunOnUi(() => _editor?.AddModeChoice(mode));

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

        _playerControl = new RoomPlayerControl(
            Host,
            () => Host.RoomRoster.CurrentLevel ?? Host.LanSession.Current?.Settings.Level)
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
        _shareCodeValue = AddInfoRow(content, ref row, "查房码");
        _adapterValue = AddInfoRow(content, ref row, "局域网网卡");

        var intro = new Label
        {
            Text = "房间由本机启动器主持。关闭房间会停止局域网广播、断开当前对局并让 BFV 返回大厅，但不会关闭 BFV。",
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            MaximumSize = new Size(520, 0),
            Margin = new Padding(0, 4, 0, 8)
        };
        content.Controls.Add(intro, 0, row);
        content.SetColumnSpan(intro, 2);
        row++;

        var copyActions = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 10)
        };
        _copyCodeButton = UiFactory.MakeActionButton("复制查房码");
        _copyCodeButton.Click += (_, _) => CopyShareCode();
        copyActions.Controls.Add(_copyCodeButton);
        UiTheme.CenterFlowChildren(copyActions);
        content.Controls.Add(copyActions, 0, row);
        content.SetColumnSpan(copyActions, 2);
        row++;

        AddSectionTitle(content, ref row, "运行中设置");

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
        _editor.SetUseProxyVisible(false);
        var settingsRow = _editor.NextRow;

        var note = new Label
        {
            Text = "更新运行中设置只发送名称、人数、兵力值、回合时间和准备阶段；地图/模式需用“开始地图”生效。",
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            MaximumSize = new Size(520, 0),
            Margin = new Padding(0, 4, 0, 8)
        };
        settings.Controls.Add(note, 0, settingsRow);
        settings.SetColumnSpan(note, 2);
        settingsRow++;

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
        settings.Controls.Add(primaryActions, 0, settingsRow);
        settings.SetColumnSpan(primaryActions, 2);
        settingsRow++;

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
        settings.Controls.Add(secondaryActions, 0, settingsRow);
        settings.SetColumnSpan(secondaryActions, 2);

        _actionButtons.AddRange(new[]
        {
            _startMapButton, _updateButton, _restartButton, _skipPreRoundButton,
            _saveConfigButton, _rotationButton, _serverSettingsButton
        });

        content.Controls.Add(settings, 0, row);
        content.SetColumnSpan(settings, 2);
        row++;

        _statusLabel = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            BackColor = Color.Transparent,
            MaximumSize = new Size(520, 0),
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
            MaximumSize = new Size(320, 0),
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 0, 0, 7)
        };
        layout.Controls.Add(value, 1, row);
        row++;
        return value;
    }

    private void ApplySession(bool rebindWhenRevisionMatches)
    {
        var room = Host.LanSession.Current;
        if (room is null)
            return;

        ApplySummary();
        if (_loadedRevision == Host.LanSession.Revision && !rebindWhenRevisionMatches)
            return;

        _editor.Bind(room.Settings, false, room.Settings.Level, room.Settings.Mode);
        _editor.SetUseProxyVisible(false);
        _loadedRevision = Host.LanSession.Revision;
    }

    private void ApplySummary()
    {
        var room = Host.LanSession.Current;
        if (room is null)
            return;

        _shareCodeValue.Tag = null;
        _shareCodeValue.Text = room.ShareCode;
        _adapterValue.Tag = null;
        _adapterValue.Text = $"{room.AdapterName}  ({room.HostAddress}:{room.GamePort})";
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

        var room = Host.LanSession.Current;
        if (room is null)
            return;

        if (!await Host.EnsureRuntimeAsync())
            return;

        SetBusy(true);
        try
        {
            // A running host worker only reads lan-mode.bin when it starts. A
            // room can outlive the file's 15-minute window, so refresh the
            // session before asking the runtime to restart the map.
            LanRuntimeMode.ArmHost(Host.Paths, room.RoomId, room.GamePort, host.ServerName);
            await Host.SendRconAsync(RconCommands.Server(host), Host.Lifetime);
            SaveAppliedRules(host);
            await SendAppliedRulesForMapStartAsync();
            Host.LanSession.UpdateHosting(host);
            _loadedRevision = Host.LanSession.Revision;
            Host.RoomRoster.Clear();
            Host.Log.Info($"LAN start-map server command sent: name='{host.ServerName}', level='{host.Level}', " +
                          $"mode='{host.Mode}', maxPlayers={host.MaxPlayers}, ticketCount={host.TicketCountScale}, " +
                          $"roundTime={host.RoundTimeLimit}, tickrate={host.TickRate}, " +
                          $"disablePreRound={host.DisablePreRound}.");
            SetStatus("已发送开始地图命令。", UiTheme.Success);
        }
        catch (Exception ex)
        {
            Host.Log.Error("Could not send the LAN start-map command: " + ex.Message);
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
            Host.Log.Info($"LAN server update command sent: name='{host.ServerName}', maxPlayers={host.MaxPlayers}, " +
                          $"ticketCount={host.TicketCountScale}, roundTime={host.RoundTimeLimit}, " +
                          $"disablePreRound={host.DisablePreRound}.");
            Host.LanSession.UpdateHosting(host);
            _loadedRevision = Host.LanSession.Revision;
            SetStatus("已发送更新设置命令；地图/模式需用“开始地图”生效。", UiTheme.Success);
        }
        catch (Exception ex)
        {
            Host.Log.Error("Could not send the LAN server update command: " + ex.Message);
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

        if (UiMessageBox.Show(View,
                Loc.T("重启当前回合？"),
                Loc.T("重启回合"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        if (!await Host.EnsureRuntimeAsync())
            return;

        SetBusy(true);
        try
        {
            await Host.SendRconAsync(RconCommands.RestartRound(), Host.Lifetime);
            Host.Log.Info("LAN restart-round command sent.");
            SetStatus("已发送重启回合命令。", UiTheme.Success);
        }
        catch (Exception ex)
        {
            Host.Log.Error("Could not send the LAN restart-round command: " + ex.Message);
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
            Host.Log.Info("LAN disable pre-round console command sent.");
            _editor.SetDisablePreRound(true);
            var host = _editor.Read(out _);
            if (host is not null)
            {
                SaveAppliedRules(host);
                Host.LanSession.UpdateHosting(host);
                _loadedRevision = Host.LanSession.Revision;
            }
            SetStatus("已发送禁用准备阶段命令。", UiTheme.Success);
        }
        catch (Exception ex)
        {
            Host.Log.Error("Could not send the LAN disable pre-round command: " + ex.Message);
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
            Host.Log.Info("LAN room defaults saved to launcher profiles (password not logged).");
            if (showSuccess)
            {
                UiMessageBox.Show(View, Loc.T("设置已保存。"),
                    Loc.T("已保存"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
        catch (Exception ex)
        {
            Host.Log.Error("Could not save LAN room defaults: " + ex.Message);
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
            Host.Log.Warn("Could not save the applied LAN rule values: " + ex.Message);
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

    private void SetBusy(bool busy)
    {
        _busy = busy;
        foreach (var button in _actionButtons)
            button.Enabled = !busy;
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
        _statusLabel.ForeColor = _statusSource.Contains("失败", StringComparison.Ordinal)
            ? UiTheme.Error
            : UiTheme.TextMuted;
    }
}
