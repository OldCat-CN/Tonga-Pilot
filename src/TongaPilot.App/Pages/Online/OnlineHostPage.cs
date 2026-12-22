using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

/// <summary>
/// Online room setup. Owns only online-side controls/state and talks to the
/// runtime through ILauncherHost; it never references LAN pages.
/// </summary>
internal sealed class OnlineHostPage : AppPage
{
    private HostSettingsEditor _editor = null!;
    private UiCheckBox _saveToConfig = null!;
    private Button _startButton = null!;
    private Button _updateButton = null!;
    private Button _restartButton = null!;
    private Button _saveConfigButton = null!;

    public OnlineHostPage(ILauncherHost host)
        : base(PageIds.OnlineSetup, "在线房间设置", host)
    {
        View.AutoScroll = true;
        BuildUi();
        Host.MapOptions.MapSuggested += OnMapSuggested;
        Host.MapOptions.ModeSuggested += OnModeSuggested;
    }

    public override void OnActivated()
    {
        _editor.ClearSelection();
    }

    public override void BindFromSettings()
    {
        var host = Host.RoomProfile.ToHostSettings(Host.ServerSettingsProfile);
        _editor.Bind(host, host.UseProxy, host.Level, host.Mode);
    }

    public override void SaveToSettings()
    {
        var profile = Host.RoomProfile.Clone();
        profile.Level = _editor.MapText.Trim();
        profile.Mode = _editor.ModeText.Trim();
        profile.UseProxy = _editor.UseProxyChecked;
        Host.SaveRoomProfile(profile);
    }

    public override object? CaptureLanguageState() =>
        new MapModeSelection(_editor.MapText, _editor.ModeText);

    public override void RestoreLanguageState(object? state)
    {
        if (state is not MapModeSelection selection)
            return;
        _editor.SelectMapValue(selection.Map);
        _editor.SelectModeValue(selection.Mode);
    }

    public override void RefreshLanguage()
    {
        _editor.UpdateMapHint();
        _editor.UpdateModeHint();
    }

    public override void Dispose()
    {
        Host.MapOptions.MapSuggested -= OnMapSuggested;
        Host.MapOptions.ModeSuggested -= OnModeSuggested;
    }

    private void OnMapSuggested(string map) => RunOnUi(() => _editor?.AddMapChoice(map));

    private void OnModeSuggested(string mode) => RunOnUi(() => _editor?.AddModeChoice(mode));

    private void BuildUi()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            BackColor = Color.Transparent,
            Padding = new Padding(4)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var row = 0;
        var title = new Label
        {
            Text = "在线房间设置",
            AutoSize = true,
            Font = UiTheme.PageTitleFont,
            Margin = new Padding(0, 4, 0, 4)
        };
        layout.Controls.Add(title, 0, row);
        layout.SetColumnSpan(title, 2);
        row++;

        var explanation = new Label
        {
            Text = "设置房间参数后创建在线对战。",
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            Margin = new Padding(0, 0, 0, 10)
        };
        layout.Controls.Add(explanation, 0, row);
        layout.SetColumnSpan(explanation, 2);
        row++;

        _editor = new HostSettingsEditor(layout, row);
        row = _editor.NextRow;

        _saveToConfig = new UiCheckBox
        {
            Text = "创建前保存为房间默认设置",
            AutoSize = true,
            Checked = true,
            Margin = new Padding(0, 6, 0, 6)
        };
        layout.Controls.Add(_saveToConfig, 0, row);
        layout.SetColumnSpan(_saveToConfig, 2);
        row++;

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 10, 0, 0)
        };
        _startButton = UiFactory.MakeActionButton("创建在线对战");
        _startButton.Click += async (_, _) => await StartHostAsync();
        _updateButton = UiFactory.MakeSmallButton("更新运行中设置");
        _updateButton.Click += async (_, _) => await UpdateHostAsync();
        _restartButton = UiFactory.MakeSmallButton("重启当前回合");
        _restartButton.Click += async (_, _) => await RestartRoundAsync();
        _saveConfigButton = UiFactory.MakeSmallButton("保存为房间默认设置");
        _saveConfigButton.Click += (_, _) => SaveHostSettingsToRoomProfile(showSuccess: true);
        buttons.Controls.Add(_startButton);
        buttons.Controls.Add(_updateButton);
        buttons.Controls.Add(_restartButton);
        buttons.Controls.Add(_saveConfigButton);
        layout.Controls.Add(buttons, 0, row);
        layout.SetColumnSpan(buttons, 2);
        row++;

        var warning = new Label
        {
            Text = "创建或更新会切换当前 BFV 会话。地图路径和模式须与当前 TONGA 运行时兼容。",
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            Margin = new Padding(0, 12, 0, 8),
            MaximumSize = new Size(900, 0)
        };
        layout.Controls.Add(warning, 0, row);
        layout.SetColumnSpan(warning, 2);

        View.Controls.Add(layout);
    }

    private HostSettings? ReadSettings(out string? validationError)
    {
        return _editor.Read(out validationError);
    }

    private void SaveHostSettingsToRoomProfile(bool showSuccess)
    {
        var host = ReadSettings(out var error);
        if (host is null || error is not null)
        {
            if (showSuccess)
                UiMessageBox.Show(View, error ?? Loc.T("主机设置无效。"), Loc.T("主机设置"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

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

    private async Task UpdateHostAsync()
    {
        var host = ReadSettings(out var error);
        if (host is null || error is not null)
        {
            UiMessageBox.Show(View, error ?? Loc.T("主机设置无效。"), Loc.T("更新主机设置"),
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (UiMessageBox.Show(View,
                Loc.T("将把当前设置发送到正在运行的主机。"),
                Loc.T("更新设置"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        if (!await Host.EnsureRuntimeAsync())
            return;

        try
        {
            if (_saveToConfig.Checked)
                SaveHostSettingsToRoomProfile(showSuccess: false);
            await Host.SendRconAsync(RconCommands.UpdateServer(host), Host.Lifetime);
            SaveAppliedRules(host);
            Host.Log.Info($"Server update command sent: name='{host.ServerName}', maxPlayers={host.MaxPlayers}, " +
                          $"ticketCount={host.TicketCountScale}, roundTime={host.RoundTimeLimit}, " +
                          $"disablePreRound={host.DisablePreRound}.");
            Host.RoomSession.SetHosting(host);
            Host.Navigate(PageIds.RoomConsole);
        }
        catch (Exception ex)
        {
            Host.Log.Error("Could not send the server update command: " + ex.Message);
            UiMessageBox.Show(View, Loc.T("操作失败，请确认游戏仍在运行后重试。"),
                Loc.T("更新设置"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task RestartRoundAsync()
    {
        if (UiMessageBox.Show(View, Loc.T("重启当前回合？"), Loc.T("重启回合"),
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        if (!await Host.EnsureRuntimeAsync())
            return;

        try
        {
            await Host.SendRconAsync(RconCommands.RestartRound(), Host.Lifetime);
            Host.Log.Info("Restart-round command sent.");
            Host.Navigate(Host.RoomSession.Current is not null
                ? PageIds.RoomConsole
                : PageIds.Console);
        }
        catch (Exception ex)
        {
            Host.Log.Error("Could not send the restart-round command: " + ex.Message);
            UiMessageBox.Show(View, Loc.T("操作失败，请确认游戏仍在运行后重试。"),
                Loc.T("重启回合"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task StartHostAsync()
    {
        var host = ReadSettings(out var error);
        if (host is null || error is not null)
        {
            UiMessageBox.Show(View, error ?? Loc.T("主机设置无效。"), Loc.T("主机启动"),
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (UiMessageBox.Show(View,
                Loc.T("将使用当前设置创建房间，并切换当前游戏会话。"),
                Loc.T("启动在线对战"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        if (!await Host.EnsureRuntimeAsync())
            return;

        try
        {
            if (_saveToConfig.Checked)
                SaveHostSettingsToRoomProfile(showSuccess: false);

            Host.RoomRoster.Clear();
            await Host.SendRconAsync(RconCommands.Server(host), Host.Lifetime);
            SaveAppliedRules(host);
            Host.Log.Info($"Server command sent: name='{host.ServerName}', level='{host.Level}', " +
                          $"mode='{host.Mode}', maxPlayers={host.MaxPlayers}, ticketCount={host.TicketCountScale}, " +
                          $"roundTime={host.RoundTimeLimit}, tickrate={host.TickRate}, " +
                          $"disablePreRound={host.DisablePreRound}.");
            Host.RoomSession.SetHosting(host);
            Host.Navigate(PageIds.RoomConsole);
        }
        catch (Exception ex)
        {
            Host.Log.Error("Could not send the server command: " + ex.Message);
            UiMessageBox.Show(View, Loc.T("操作失败，请确认游戏仍在运行后重试。"),
                Loc.T("启动在线对战"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
