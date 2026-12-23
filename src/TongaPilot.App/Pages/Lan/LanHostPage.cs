using System;
using System.Collections.Generic;
using System.Drawing;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

/// <summary>
/// LAN room setup and directory broadcast. It is independent from the online
/// pages: online map/mode suggestions arrive only through the neutral hub.
/// </summary>
internal sealed class LanHostPage : AppPage
{
    private HostSettingsEditor _editor = null!;
    private ServerSettingsPanel _serverSettings = null!;
    private ComboBox _adapterCombo = null!;
    private Button _refreshAdaptersButton = null!;
    private Button _createButton = null!;
    private Button _stopButton = null!;
    private Button _copyCodeButton = null!;
    private Button _backButton = null!;
    private Label _statusLabel = null!;
    private readonly System.Windows.Forms.Timer _lifecycleTimer = new() { Interval = 2000 };
    private LanDirectoryHost? _directoryHost;
    private bool _hostBusy;
    private bool _adaptersLoaded;
    private bool _adapterLoading;
    private int _adapterLoadVersion;
    private string _statusSource = "尚未创建局域网房间。";
    private object?[] _statusArgs = Array.Empty<object?>();
    private bool _languageDirty;

    public LanHostPage(ILauncherHost host)
        : base(PageIds.LanSetup, "局域网房间设置", host)
    {
        View.AutoScroll = false;
        BuildUi();
        _lifecycleTimer.Tick += (_, _) => OnLanLifecycleTick();
        Host.MapOptions.MapSuggested += OnMapSuggested;
        Host.MapOptions.ModeSuggested += OnModeSuggested;
    }

    public override void OnActivated()
    {
        if (Host.LanSession.Current is not null)
        {
            Host.Navigate(PageIds.LanRoom);
            return;
        }

        if (_languageDirty)
        {
            _languageDirty = false;
            _editor.ClearSelection();
            _editor.RefreshSelectedValues();
        }

        _serverSettings.OnActivated();
        EnsureAdaptersLoaded();
    }

    private void EnsureAdaptersLoaded()
    {
        if (_adaptersLoaded || _adapterLoading)
            return;
        _ = ReloadAdaptersAsync();
    }

    public override void OnDeactivated()
    {
        _serverSettings.OnDeactivated();
    }

    public override void BindFromSettings()
    {
        var host = Host.RoomProfile.ToHostSettings(Host.ServerSettingsProfile);
        _editor.Bind(host, false, host.Level, host.Mode);
        _serverSettings.BindFromSettings();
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
        RefreshStatusText();
        _editor.UpdateMapHint();
        _editor.UpdateModeHint();
        _serverSettings.RefreshLanguage();
        _adapterCombo?.Invalidate();
    }

    public override void OnFeatureAccessChanged(bool granted)
    {
        _serverSettings.OnFeatureAccessChanged(granted);
        if (!granted)
        {
            StopLanHostBroadcast(null);
            Host.RoomRoster.Clear();
        }
    }

    public override bool ConfirmClose() => _serverSettings.ConfirmClose();

    public override void Dispose()
    {
        _adapterLoadVersion++;
        Host.MapOptions.MapSuggested -= OnMapSuggested;
        Host.MapOptions.ModeSuggested -= OnModeSuggested;
        _lifecycleTimer.Stop();
        _lifecycleTimer.Dispose();
        StopLanHostBroadcast(null);
        _serverSettings.Dispose();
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

    private void OnMapSuggested(string map) => RunOnUi(() => _editor?.AddMapChoice(map));

    private void OnModeSuggested(string mode) => RunOnUi(() => _editor?.AddModeChoice(mode));

    private void BuildUi()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0),
            MinimumSize = new Size(820, 560)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46));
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
            Text = "局域网房间设置",
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.TextPrimary,
            Font = UiTheme.PageTitleFont,
            Margin = new Padding(0, 2, 12, 0)
        });
        header.Controls.Add(new Label
        {
            Text = "// LAN ROOM SETUP",
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.Accent,
            Font = UiTheme.TechBoldFont,
            Margin = new Padding(0, 8, 0, 0)
        });
        root.Controls.Add(header, 0, 0);
        root.SetColumnSpan(header, 2);

        root.Controls.Add(BuildRoomCard(), 0, 1);
        root.Controls.Add(BuildServerSettingsCard(), 1, 1);
        View.Controls.Add(root);
        SetStatus("尚未创建局域网房间。");
        UpdateButtons();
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

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var row = 0;
        var explanation = new Label
        {
            Text = "设置房间参数和局域网网卡后创建局域网对战。",
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            Margin = new Padding(0, 0, 0, 8)
        };
        layout.Controls.Add(explanation, 0, row);
        layout.SetColumnSpan(explanation, 2);
        row++;

        _editor = new HostSettingsEditor(layout, row);
        _editor.SetUseProxyVisible(false);
        row = _editor.NextRow;

        _adapterCombo = new HudComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 300,
            Margin = new Padding(0, 2, 6, 2)
        };
        _adapterCombo.SelectedIndexChanged += (_, _) => UpdateButtons();
        _refreshAdaptersButton = UiFactory.MakeSmallButton("刷新网卡");
        _refreshAdaptersButton.Click += async (_, _) => await ReloadAdaptersAsync();
        var adapterRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        adapterRow.Controls.Add(_adapterCombo);
        adapterRow.Controls.Add(_refreshAdaptersButton);
        UiTheme.CenterFlowChildren(adapterRow);
        UiFactory.AddHostRow(layout, row++, "局域网网卡", adapterRow);

        var note = new Label
        {
            Text = "仅支持同一私有 IPv4 子网。创建会切换当前 BFV 会话；LAN 运行时模式需要双方使用相同版本的 Tonga-Pilot 和支持该模式的 Tonga.dll，游戏仍需登录 EA/Steam。",
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            Margin = new Padding(0, 8, 0, 8)
        };
        layout.Controls.Add(note, 0, row);
        layout.SetColumnSpan(note, 2);
        row++;

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 6, 0, 0)
        };
        _createButton = UiFactory.MakeActionButton("创建局域网对战");
        _createButton.Click += async (_, _) => await CreateLanHostAsync();
        _stopButton = UiFactory.MakeSmallButton("停止局域网广播");
        _stopButton.Click += (_, _) => StopLanHostBroadcast("局域网广播已停止。");
        _copyCodeButton = UiFactory.MakeSmallButton("复制查房码");
        _copyCodeButton.Click += (_, _) => CopyLanHostCode();
        _backButton = UiFactory.MakeSmallButton("返回主菜单");
        _backButton.Click += (_, _) => Host.Navigate(PageIds.MainMenu);
        buttons.Controls.Add(_createButton);
        buttons.Controls.Add(_stopButton);
        buttons.Controls.Add(_copyCodeButton);
        buttons.Controls.Add(_backButton);
        layout.Controls.Add(buttons, 0, row);
        layout.SetColumnSpan(buttons, 2);
        row++;

        _statusLabel = new Label
        {
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            Margin = new Padding(0, 8, 0, 0),
            Text = "尚未创建局域网房间。"
        };
        layout.Controls.Add(_statusLabel, 0, row);
        layout.SetColumnSpan(_statusLabel, 2);

        card.Controls.Add(layout);
        return card;
    }

    private Control BuildServerSettingsCard()
    {
        var card = new LauncherCardPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(10, 8, 10, 8),
            Margin = new Padding(0),
            CardColor = UiTheme.CardFillSoft,
            BorderColor = UiTheme.CardBorder
        };
        _serverSettings = new ServerSettingsPanel(Host, compact: true)
        {
            Dock = DockStyle.Fill
        };
        card.Controls.Add(_serverSettings);
        return card;
    }

    private async Task ReloadAdaptersAsync()
    {
        if (_adapterCombo is null || _adapterLoading)
            return;

        _adapterLoading = true;
        var version = ++_adapterLoadVersion;
        var previous = (_adapterCombo.SelectedItem as LanAdapterItem)?.Adapter;
        var previousStatusSource = _statusSource;
        var previousStatusArgs = _statusArgs;
        SetStatus("正在读取局域网网卡...");
        UpdateButtons();

        IReadOnlyList<LanNetworkAdapter> discovered;
        try
        {
            // Enumerate off the UI thread; the page stays responsive while
            // NetworkInterface reads adapter state.
            discovered = await Task.Run(LanNetworkAdapter.Discover);
        }
        catch (Exception ex)
        {
            Host.Log.Warn("Could not enumerate LAN adapters: " + ex.Message);
            discovered = Array.Empty<LanNetworkAdapter>();
        }

        if (version != _adapterLoadVersion)
            return;
        _adapterLoading = false;
        if (View.IsDisposed)
            return;

        _adapterCombo.BeginUpdate();
        try
        {
            _adapterCombo.Items.Clear();
            foreach (var adapter in discovered)
                _adapterCombo.Items.Add(new LanAdapterItem(adapter));

            if (previous is not null)
            {
                for (var i = 0; i < _adapterCombo.Items.Count; i++)
                {
                    if (_adapterCombo.Items[i] is LanAdapterItem item &&
                        item.Adapter.Address.Equals(previous.Address) &&
                        item.Adapter.InterfaceIndex == previous.InterfaceIndex)
                    {
                        _adapterCombo.SelectedIndex = i;
                        break;
                    }
                }
            }

            if (_adapterCombo.SelectedIndex < 0 && _adapterCombo.Items.Count > 0)
                _adapterCombo.SelectedIndex = 0;
        }
        finally
        {
            _adapterCombo.EndUpdate();
        }

        _adaptersLoaded = true;
        if (_adapterCombo.Items.Count == 0)
            SetStatus("未找到可用的私有 IPv4 网卡。");
        else if (_statusSource == "正在读取局域网网卡。")
            SetStatus(previousStatusSource, previousStatusArgs);
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        if (_createButton is null || _adapterCombo is null)
            return;

        var running = _directoryHost is not null;
        var hasAdapter = _adapterCombo.SelectedItem is LanAdapterItem;
        _createButton.Enabled = !_hostBusy && hasAdapter && !_adapterLoading;
        _stopButton.Enabled = !_hostBusy && running;
        _copyCodeButton.Enabled = !_hostBusy && running;
        _adapterCombo.Enabled = !_hostBusy && !running && !_adapterLoading;
        _refreshAdaptersButton.Enabled = !_hostBusy && !running && !_adapterLoading;
    }

    private async Task CreateLanHostAsync()
    {
        if (_hostBusy)
            return;

        var host = _editor.Read(out var error);
        if (error is not null)
        {
            UiMessageBox.Show(View, error, Loc.T("创建局域网对战"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (_adapterCombo.SelectedItem is not LanAdapterItem adapterItem)
        {
            UiMessageBox.Show(View, Loc.T("请选择局域网网卡。"), Loc.T("创建局域网对战"),
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        // The room name shown in the LAN directory is the same server name
        // sent to TONGA; there is no separate LAN-only display name.
        if (!LanWire.IsValidLabel(host.ServerName))
        {
            UiMessageBox.Show(View, Loc.T("局域网服务器名称需为 1–32 个字符，且不能包含控制字符或首尾空格。"),
                Loc.T("创建局域网对战"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (host.UseProxy)
        {
            UiMessageBox.Show(View, Loc.T("创建局域网对战前必须关闭使用代理。"), Loc.T("创建局域网对战"),
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (!Host.RuntimeSupportsLanMode)
        {
            UiMessageBox.Show(View,
                Loc.T("当前 Tonga.dll 不支持 LAN 运行时模式。请使用随启动器分发的 Tonga.dll，或重启游戏后重试。"),
                Loc.T("创建局域网对战"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (UiMessageBox.Show(View,
                Loc.T("将使用当前设置创建房间并开始局域网广播。"),
                Loc.T("创建局域网对战"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        _hostBusy = true;
        UpdateButtons();
        try
        {
            if (!await Host.EnsureRuntimeAsync())
                return;
            Host.Navigate(PageIds.LanSetup);

            StopLanHostBroadcast(null);
            Host.RoomRoster.Clear();
            var directory = new LanDirectoryHost(
                adapterItem.Adapter,
                host.ServerName,
                presenceProvider: () => BuildLanPresence(host));
            _directoryHost = directory;
            LanRuntimeMode.ArmHost(Host.Paths, directory.Room.Id, directory.Room.GamePort, host.ServerName);
            directory.Start();
            _lifecycleTimer.Start();

            await Host.SendRconAsync(RconCommands.Server(host), Host.Lifetime);
            SaveAppliedRules(host);
            Host.LanSession.SetHosting(new LanRoomSnapshot(
                host,
                directory.Room.Id,
                directory.Room.ShareCode,
                adapterItem.Adapter.DisplayName,
                adapterItem.Adapter.Address.ToString(),
                directory.Room.GamePort), () => StopLanHostBroadcast(null));
            SetStatus("局域网房间正在广播。查房码: {0}", directory.Room.ShareCode);
            Host.Log.Info("LAN room broadcast started.");
            Host.Log.Info("LAN runtime mode armed for the host room.");
            Host.Navigate(PageIds.LanRoom);
        }
        catch (SocketException ex)
        {
            StopLanHostBroadcast(null);
            Host.Log.Error("Could not start the LAN directory: " + ex.Message);
            SetStatus("创建局域网房间失败。");
            if (!View.IsDisposed)
            {
                UiMessageBox.Show(View,
                    Loc.T("无法开始局域网广播，请检查网络设置后重试。"),
                    Loc.T("局域网对战"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        catch (Exception ex)
        {
            StopLanHostBroadcast(null);
            Host.Log.Error("Could not create the LAN room: " + ex.Message);
            SetStatus("创建局域网房间失败。");
            if (!View.IsDisposed)
            {
                UiMessageBox.Show(View, Loc.T("创建局域网对战失败，请重试。"),
                    Loc.T("局域网对战"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        finally
        {
            _hostBusy = false;
            if (!View.IsDisposed)
                UpdateButtons();
        }
    }

    private void CopyLanHostCode()
    {
        var host = _directoryHost;
        if (host is null)
            return;

        try
        {
            Clipboard.SetText(host.Room.ShareCode);
            SetStatus("已复制查房码: {0}", host.Room.ShareCode);
        }
        catch (Exception ex)
        {
            Host.Log.Warn("Clipboard access failed: " + ex.Message);
            SetStatus("复制查房码失败，请稍后重试。");
        }
    }

    private void OnLanLifecycleTick()
    {
        if (_directoryHost is null)
        {
            _lifecycleTimer.Stop();
            return;
        }

        try
        {
            if (BfvLocator.FindRunning() is null)
            {
                _lifecycleTimer.Stop();
                StopLanHostBroadcast("BFV 已退出，局域网广播已停止。");
                Host.Log.Info("LAN broadcast stopped because BFV exited.");
            }
        }
        catch (Exception ex)
        {
            Host.Log.Warn("Could not check BFV while broadcasting a LAN room: " + ex.Message);
        }
    }

    private LanRoomPresence BuildLanPresence(HostSettings initialSettings)
    {
        var settings = Host.LanSession.Current?.Settings ?? initialSettings;
        var level = Host.RoomRoster.CurrentLevel ?? settings.Level;
        var mode = Host.RoomRoster.CurrentMode ?? settings.Mode;
        var maxPlayers = Math.Clamp(settings.MaxPlayers, 0, 256);
        var playersKnown = Host.RoomRoster.LastUpdateUtc is not null;
        var currentPlayers = 0;
        if (playersKnown)
        {
            currentPlayers = Host.RoomRoster.Count;
            currentPlayers = Math.Clamp(currentPlayers, 0, maxPlayers > 0 ? maxPlayers : 256);
        }

        return new LanRoomPresence(
            level,
            mode,
            currentPlayers,
            maxPlayers,
            Math.Clamp(settings.TickRate, ServerRefreshRate.MinHostRefreshRate, ServerRefreshRate.MaxHostRefreshRate),
            !string.IsNullOrEmpty(settings.ServerPassword),
            playersKnown,
            settings.IsSpectator);
    }

    private bool StopLanHostBroadcast(string? statusSource)
    {
        _lifecycleTimer.Stop();
        var host = _directoryHost;
        _directoryHost = null;
        if (host is not null)
        {
            try { host.Dispose(); } catch { }
            Host.RoomRoster.Clear();
        }

        Host.LanSession.Clear();

        try
        {
            LanRuntimeMode.Clear(Host.Paths);
        }
        catch (Exception ex)
        {
            Host.Log.Warn("Could not clear the LAN runtime session file: " + ex.Message);
        }

        if (statusSource is not null)
            SetStatus(statusSource);
        UpdateButtons();
        return host is not null;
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
