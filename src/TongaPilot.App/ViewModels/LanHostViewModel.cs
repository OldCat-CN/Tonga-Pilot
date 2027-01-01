using System.ComponentModel;
using System.Net.Sockets;
using TongaPilot.Application.Launcher;
using TongaPilot.Application.Mvvm;
using TongaPilot.Application.Presentation;
using TongaPilot.Application.Services;
using TongaPilot.Core;

namespace TongaPilot.ViewModels;

public sealed record LanAdapterChoice(LanNetworkAdapter Adapter, string Display)
{
    public override string ToString() => Display;
}

public sealed class LanHostViewModel : LocalizedViewModelBase
{
    private IReadOnlyList<LanAdapterChoice> _adapters = Array.Empty<LanAdapterChoice>();
    private int _selectedAdapterIndex = -1;
    private bool _adapterLoading;
    private bool _adaptersLoaded;
    private bool _busy;
    private string _statusSource = "尚未创建局域网房间。";
    private object?[] _statusArgs = Array.Empty<object?>();
    private RuntimeStatusSeverity _statusSeverity = RuntimeStatusSeverity.Neutral;
    private LanDirectoryHost? _directoryHost;
    private string? _activeRoomId;
    private LanNetworkAdapter? _activeAdapter;
    private HostSettings? _fallbackHost;
    private bool _allowCrossSubnetQueries;
    private CancellationTokenSource? _lifecycleCts;
    private string? _statusBeforeAdapterLoad;
    private object?[] _statusArgsBeforeAdapterLoad = Array.Empty<object?>();
    private RuntimeStatusSeverity _severityBeforeAdapterLoad;

    public LanHostViewModel(LauncherContext context)
        : base(context, PageIds.LanSetup, "局域网房间设置")
    {
        Host = new HostSettingsViewModel(context);
        Host.SetUseProxyVisible(false);
        _allowCrossSubnetQueries = context.Settings.AllowCrossSubnetLanQueries;
        Rules = new ServerRulesViewModel(context, compact: true);
        Rules.UseProxyVisible = false;
        CreateCommand = new AsyncRelayCommand(CreateAsync,
            () => !_busy && !_adapterLoading && SelectedAdapter is not null, HandleError);
        SaveDefaultsCommand = new AsyncRelayCommand(SaveDefaultsAsync, () => !_busy, HandleError);
        RefreshAdaptersCommand = new AsyncRelayCommand(() => EnsureAdaptersLoadedAsync(force: true), () => !_busy && !_adapterLoading, HandleError);
        OpenRotationCommand = new AsyncRelayCommand(() => NavigateAsync(PageIds.Rotation));
        Context.MapRotation.Changed += OnRotationChanged;
        BindFromSettings();
    }

    public HostSettingsViewModel Host { get; }
    public ServerRulesViewModel Rules { get; }
    public AsyncRelayCommand CreateCommand { get; }
    public AsyncRelayCommand SaveDefaultsCommand { get; }
    public AsyncRelayCommand RefreshAdaptersCommand { get; }
    public AsyncRelayCommand OpenRotationCommand { get; }
    public Func<string, Task>? NavigateRequested { get; set; }
    public string Subtitle => T("设置房间参数和局域网网卡后创建局域网对战。");
    public string AdapterLabel => T("局域网网卡");
    public string RefreshAdaptersLabel => T("刷新网卡");
    public string CreateLabel => T("创建对战");
    public string RotationLabel => T("游戏模式和地图");
    public string SaveDefaultsLabel => T("保存为房间默认设置");
    public bool AllowCrossSubnetQueries
    {
        get => _allowCrossSubnetQueries || SelectedAdapter?.Adapter.RequiresTargetedLookup == true;
        set
        {
            if (!CanToggleCrossSubnetQueries)
                return;
            if (!SetProperty(ref _allowCrossSubnetQueries, value))
                return;
            Context.Settings.AllowCrossSubnetLanQueries = value;
            try
            {
                Context.SaveSettings();
            }
            catch (Exception ex)
            {
                Context.Log.Warn("Could not save the cross-subnet LAN query setting: " + ex.Message);
            }
        }
    }
    public bool CanToggleCrossSubnetQueries => SelectedAdapter?.Adapter.RequiresTargetedLookup != true;
    public string AllowCrossSubnetQueriesLabel => T("允许跨子网联机");
    public string AllowCrossSubnetQueriesTooltip => SelectedAdapter?.Adapter.RequiresTargetedLookup == true
        ? T("当前为 /32 点对点网卡（如 Tailscale），定向查询必须开启本选项，已自动按开启处理。")
        : T("允许房主接受来自私网或虚拟局域网地址的定向查询。");
    public string RotationReadyText
    {
        get
        {
            var current = Context.MapRotation.Snapshot.Current;
            return F("开局地图: {0} · {1} · {2} 回合 · 后续轮换 {3} 项",
                MapCatalog.DisplayName(current.Level), MapCatalog.ModeDisplayName(current.Mode),
                current.NormalizedRounds, Context.MapRotation.Queue.Count);
        }
    }
    public bool IsAdapterLoading => _adapterLoading;
    public bool IsBusy => _busy;
    public IReadOnlyList<LanAdapterChoice> Adapters { get => _adapters; private set => SetProperty(ref _adapters, value); }
    public int SelectedAdapterIndex
    {
        get => _selectedAdapterIndex;
        set
        {
            if (SetProperty(ref _selectedAdapterIndex, value))
            {
                OnPropertyChanged(nameof(SelectedAdapter));
                OnPropertyChanged(nameof(AllowCrossSubnetQueries));
                OnPropertyChanged(nameof(CanToggleCrossSubnetQueries));
                OnPropertyChanged(nameof(AllowCrossSubnetQueriesTooltip));
                OnPropertyChanged(nameof(CanCreate));
                CreateCommand.RaiseCanExecuteChanged();
            }
        }
    }
    public LanAdapterChoice? SelectedAdapter =>
        _selectedAdapterIndex >= 0 && _selectedAdapterIndex < Adapters.Count ? Adapters[_selectedAdapterIndex] : null;
    public bool CanCreate => !_busy && !_adapterLoading && SelectedAdapter is not null;
    public string StatusText => _statusSource.Length == 0 ? string.Empty :
        _statusArgs.Length == 0 ? T(_statusSource) : F(_statusSource, _statusArgs);
    public RuntimeStatusSeverity StatusSeverity => _statusSeverity;

    public void BindFromSettings()
    {
        var profile = Context.RoomProfile;
        var host = profile.ToHostSettings(Context.ServerSettingsProfile);
        host.UseProxy = false;
        Host.Bind(host, false, profile.Level, profile.Mode);
        Rules.BindLauncherValues(host);
    }

    public override async void OnActivated()
    {
        base.OnActivated();
        if (Context.LanSession.Current is not null)
        {
            if (NavigateRequested is not null)
                await NavigateRequested(PageIds.LanRoom).ConfigureAwait(true);
            return;
        }
        Rules.OnActivated();
        if (!_adaptersLoaded)
            await EnsureAdaptersLoadedAsync(force: false).ConfigureAwait(true);
    }

    public override void OnDeactivated()
    {
        Rules.OnDeactivated();
        base.OnDeactivated();
    }

    public override void OnFeatureAccessChanged(bool granted)
    {
        if (granted)
            return;
        Rules.OnDeactivated();
        StopLifecyclePolling();
        if (_directoryHost is not null)
            StopLanHostBroadcast(null);
    }

    public override async Task<bool> ConfirmCloseAsync() =>
        await Rules.ConfirmCloseAsync().ConfigureAwait(true);

    public async Task EnsureAdaptersLoadedAsync(bool force)
    {
        if (_adapterLoading || (_adaptersLoaded && !force))
            return;
        _adapterLoading = true;
        _statusBeforeAdapterLoad = _statusSource;
        _statusArgsBeforeAdapterLoad = _statusArgs;
        _severityBeforeAdapterLoad = _statusSeverity;
        SetStatus("正在读取局域网网卡...", RuntimeStatusSeverity.Neutral);
        RaiseInteractiveState();
        try
        {
            var previous = SelectedAdapter?.Adapter;
            var discovered = await Task.Run(() => LanNetworkAdapter.Discover()).ConfigureAwait(true);
            var choices = discovered
                .Select(adapter => new LanAdapterChoice(adapter, FormatAdapter(adapter)))
                .ToList();
            Adapters = choices;
            var index = -1;
            if (previous is not null)
            {
                index = choices.FindIndex(choice =>
                    choice.Adapter.InterfaceIndex == previous.InterfaceIndex &&
                    choice.Adapter.Address.Equals(previous.Address));
            }
            SelectedAdapterIndex = index >= 0 ? index : choices.Count > 0 ? 0 : -1;
            _adaptersLoaded = true;
            if (choices.Count == 0)
                SetStatus("未找到可用的局域网或虚拟局域网网卡。", RuntimeStatusSeverity.Warning);
            else
                RestoreStatusBeforeAdapterLoad();
        }
        catch (Exception ex)
        {
            Context.Log.Warn("LAN adapter discovery failed: " + ex.Message);
            Adapters = Array.Empty<LanAdapterChoice>();
            SelectedAdapterIndex = -1;
            SetStatus("未找到可用的局域网或虚拟局域网网卡。", RuntimeStatusSeverity.Warning);
        }
        finally
        {
            _adapterLoading = false;
            RaiseInteractiveState();
        }
    }

    private void RestoreStatusBeforeAdapterLoad()
    {
        if (_statusBeforeAdapterLoad is not null)
        {
            _statusSource = _statusBeforeAdapterLoad;
            _statusArgs = _statusArgsBeforeAdapterLoad;
            _statusSeverity = _severityBeforeAdapterLoad;
            _statusBeforeAdapterLoad = null;
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(StatusSeverity));
        }
    }

    private async Task CreateAsync()
    {
        if (_busy)
            return;
        var host = Host.Read(out var error);
        if (error is not null)
        {
            await Context.Dialogs.ShowMessageAsync(T("局域网对战"), error, UserMessageKind.Warning).ConfigureAwait(true);
            return;
        }
        host = Context.MapRotation.BuildInitialHost(host);
        var adapter = SelectedAdapter?.Adapter;
        if (adapter is null)
        {
            await Context.Dialogs.ShowMessageAsync(T("局域网对战"), T("请选择局域网网卡。"), UserMessageKind.Warning).ConfigureAwait(true);
            return;
        }
        if (!LanWire.IsValidLabel(host.ServerName))
        {
            await Context.Dialogs.ShowMessageAsync(T("局域网对战"),
                T("服务器名称必须为 1–32 个字符，且不能包含控制字符或首尾空白。"), UserMessageKind.Warning).ConfigureAwait(true);
            return;
        }
        host.UseProxy = false;
        Rules.ApplyHostRuntimeOptions(host);
        if (!Context.RuntimeSupportsLanMode)
        {
            await Context.Dialogs.ShowMessageAsync(T("局域网对战"),
                T("当前 Tonga.dll 不支持 LAN 运行时模式。请使用随启动器分发的 Tonga.dll，或重启游戏后重试。"),
                UserMessageKind.Warning).ConfigureAwait(true);
            return;
        }
        if (!await Context.Dialogs.ConfirmAsync(T("局域网对战"),
                T("将使用当前设置创建房间并开始局域网广播。"), T("创建局域网对战"), T("取消")).ConfigureAwait(true))
            return;
        var firewall = await LanFirewallFlow.EnsureAccessAsync(Context, adapter).ConfigureAwait(true);
        if (firewall != LanFirewallFlowResult.Continue)
        {
            if (firewall == LanFirewallFlowResult.OpenedSettings)
            {
                SetStatus("已打开 Windows 防火墙设置；放行 bfv.exe 后请重新创建房间。",
                    RuntimeStatusSeverity.Warning);
            }
            else
            {
                SetStatus("未创建局域网房间：请先放行 bfv.exe 的 UDP 25200 入站端口后重试。",
                    RuntimeStatusSeverity.Warning);
            }
            return;
        }
        _busy = true;
        RaiseInteractiveState();
        try
        {
            if (!await Context.Runtime.EnsureRuntimeAsync().ConfigureAwait(true))
                return;
            if (NavigateRequested is not null)
                await NavigateRequested(PageIds.LanSetup).ConfigureAwait(true);
            if (!Context.IsRconAuthenticated)
                return;
            _fallbackHost = host;
            var directoryHost = default(LanDirectoryHost);
            var created = false;
            var broadcastRules = Context.ServerSettingsProfile.Clone();
            HostStartResult result;
            try
            {
                result = await Rules.StartHostAsync(host, () =>
                {
                    StopLanHostBroadcast(null);
                    broadcastRules = Context.ServerSettingsProfile.Clone();
                    directoryHost = LanHostFlow.CreateDirectoryHost(Context.Paths, adapter, host.ServerName,
                        () => BuildPresence(host, broadcastRules),
                        allowCrossSubnetQueries: AllowCrossSubnetQueries,
                        modManifestProvider: () => Context.ModLaunch.IsKnown ? Context.ModLaunch.Current : null);
                    _directoryHost = directoryHost;
                    _activeRoomId = directoryHost.Room.Id;
                    _activeAdapter = adapter;
                    directoryHost.Start();
                    created = true;
                    Context.RoomRoster.Clear();
                }).ConfigureAwait(true);
            }
            catch (SocketException ex)
            {
                Context.Log.Error("Could not start the LAN broadcast: " + ex.Message);
                StopLanHostBroadcast(null);
                SetStatus("无法开始局域网广播，请检查网络设置后重试。", RuntimeStatusSeverity.Error);
                await Context.Dialogs.ShowMessageAsync(T("局域网对战"),
                    T("无法开始局域网广播，请检查网络设置后重试。"), UserMessageKind.Error).ConfigureAwait(true);
                return;
            }
            catch (Exception ex)
            {
                Context.Log.Error("LAN room creation failed: " + ex.Message);
                StopLanHostBroadcast(null);
                SetStatus("创建局域网房间失败。", RuntimeStatusSeverity.Error);
                await Context.Dialogs.ShowMessageAsync(T("局域网对战"),
                    T("创建局域网对战失败，请重试。"), UserMessageKind.Error).ConfigureAwait(true);
                return;
            }
            if (!created || _directoryHost is null || _activeRoomId is null || !Context.IsRconAuthenticated)
            {
                StopLanHostBroadcast(null);
                return;
            }
            var shareCode = _directoryHost.Room?.ShareCode ?? LanWire.FormatShareCode(adapter.Address, _activeRoomId);
            Context.LanSession.SetHosting(new LanRoomSnapshot(host, _activeRoomId, shareCode,
                adapter.DisplayName, adapter.Address.ToString(), LanWire.GamePort)
                { Rules = broadcastRules },
                closeRequest: () => StopLanHostBroadcast(null));
            RememberCreatedLevelMode(host);
            StartLifecyclePolling();
            Context.Log.Info($"LAN room is broadcasting: id={_activeRoomId}, adapter={adapter.DisplayName}, port={LanWire.GamePort}, crossSubnetQueries={AllowCrossSubnetQueries}.");
            SetStatus("局域网房间正在广播。查房码: {0}", RuntimeStatusSeverity.Success, shareCode);
            if (!result.RulesConfirmed)
            {
                await Context.Dialogs.ShowMessageAsync(T("服务器设置"),
                    T("开图命令已发送，但服务器规则未获完整回读确认。房间可能正在加载，请查看运行时设置。本次操作不能确认规则已生效。"),
                    UserMessageKind.Warning).ConfigureAwait(true);
            }
            if (NavigateRequested is not null)
                await NavigateRequested(PageIds.LanRoom).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            Context.Log.Error("LAN host flow failed: " + ex.Message);
            StopLanHostBroadcast(null);
            SetStatus("创建局域网房间失败。", RuntimeStatusSeverity.Error);
            await Context.Dialogs.ShowMessageAsync(T("局域网对战"), T("创建局域网对战失败，请重试。"),
                UserMessageKind.Error).ConfigureAwait(true);
        }
        finally
        {
            _busy = false;
            RaiseInteractiveState();
        }
    }

    private async Task SaveDefaultsAsync()
    {
        if (_busy)
            return;
        var host = Host.Read(out var error);
        if (error is not null)
        {
            await Context.Dialogs.ShowMessageAsync(T("保存为房间默认设置"), error, UserMessageKind.Warning).ConfigureAwait(true);
            return;
        }
        host = Context.MapRotation.BuildInitialHost(host);
        Rules.ApplyHostRuntimeOptions(host);
        Rules.ApplyLauncherValues(host);
        try
        {
            var room = LauncherRoomProfile.FromHostSettings(host);
            room.UseProxy = false;
            var rules = Rules.BuildProfile();
            Context.SaveRoomProfile(room);
            Context.SaveServerSettingsProfile(rules);
            Rules.AcceptSavedProfile(rules);
            SetStatus("设置已保存。", RuntimeStatusSeverity.Success);
        }
        catch (Exception ex)
        {
            Context.Log.Error("Could not save the LAN room defaults: " + ex.Message);
            SetStatus("无法保存配置，请检查文件权限后重试。", RuntimeStatusSeverity.Error);
        }
    }

    private void RememberCreatedLevelMode(HostSettings host)
    {
        try
        {
            Context.RememberRoomMap(host.Level, host.Mode);
        }
        catch (Exception ex)
        {
            Context.Log.Warn("Could not persist the created LAN room level/mode: " + ex.Message);
        }
    }

    private LanRoomPresence BuildPresence(HostSettings initial, ServerSettingsProfile initialRules)
    {
        var settings = Context.LanSession.Current?.Settings ?? initial;
        var rules = Context.LanSession.Current?.Rules ?? initialRules;
        var preview = RoomMapPreview.ResolveLanBroadcast(settings, Context.RoomRoster.CurrentLevel);
        var level = preview.Level ?? settings.Level;
        var mode = preview.Mode ?? settings.Mode;
        var max = Math.Clamp(settings.MaxPlayers, 0, 256);
        var count = Math.Clamp(Context.RoomRoster.Count, 0, Math.Max(0, max));
        return new LanRoomPresence(level, mode, count, max,
            ServerRefreshRate.NormalizeHostRefreshRate(settings.TickRate),
            !string.IsNullOrEmpty(settings.ServerPassword),
            Context.RoomRoster.LastUpdateUtc is not null,
            settings.IsSpectator,
            LanRoomRuleCodec.Encode(rules));
    }

    private bool StopLanHostBroadcast(string? statusSource, params object?[] args)
    {
        StopLifecyclePolling();
        var hadHost = _directoryHost is not null || Context.LanSession.Current is not null;
        try { _directoryHost?.Dispose(); } catch (Exception ex) { Context.Log.Warn("Could not stop LAN broadcaster: " + ex.Message); }
        _directoryHost = null;
        _activeRoomId = null;
        _activeAdapter = null;
        _fallbackHost = null;
        Context.RoomRoster.Clear();
        Context.LanSession.Clear();
        try { LanRuntimeMode.Clear(Context.Paths); }
        catch (Exception ex) { Context.Log.Warn("Could not clear lan-mode.bin: " + ex.Message); }
        if (statusSource is not null)
            SetStatus(statusSource, RuntimeStatusSeverity.Warning, args);
        RaiseInteractiveState();
        return hadHost;
    }

    private void StartLifecyclePolling()
    {
        StopLifecyclePolling();
        _lifecycleCts = CancellationTokenSource.CreateLinkedTokenSource(Context.Lifetime);
        var token = _lifecycleCts.Token;
        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
            try
            {
                while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
                {
                    if (_directoryHost is null)
                        break;
                    var running = BfvLocator.FindRunning();
                    if (running is not null)
                        continue;
                    Context.Dispatcher.Post(() =>
                    {
                        if (_directoryHost is not null)
                        {
                            StopLanHostBroadcast("BFV 已退出，局域网广播已停止。");
                            Context.Log.Info("BFV exited; the LAN broadcast was stopped.");
                        }
                    });
                    break;
                }
            }
            catch (OperationCanceledException)
            {
            }
        }, token);
    }

    private void StopLifecyclePolling()
    {
        try { _lifecycleCts?.Cancel(); } catch { }
        _lifecycleCts?.Dispose();
        _lifecycleCts = null;
    }

    private void RaiseInteractiveState()
    {
        OnPropertyChanged(nameof(IsAdapterLoading));
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(CanCreate));
        OnPropertyChanged(nameof(SelectedAdapter));
        OnPropertyChanged(nameof(AllowCrossSubnetQueries));
        OnPropertyChanged(nameof(CanToggleCrossSubnetQueries));
        OnPropertyChanged(nameof(AllowCrossSubnetQueriesTooltip));
        CreateCommand.RaiseCanExecuteChanged();
        SaveDefaultsCommand.RaiseCanExecuteChanged();
        RefreshAdaptersCommand.RaiseCanExecuteChanged();
    }

    private string FormatAdapter(LanNetworkAdapter adapter) =>
        adapter.IsVirtual ? adapter.DisplayName + " · " + T("虚拟") : adapter.DisplayName;

    private void OnRotationChanged(object? sender, EventArgs args)
    {
        Context.Dispatcher.Post(() =>
        {
            OnPropertyChanged(nameof(RotationReadyText));
            CreateCommand.RaiseCanExecuteChanged();
        });
    }

    private void SetStatus(string source, RuntimeStatusSeverity severity, params object?[] args)
    {
        _statusSource = source;
        _statusArgs = args;
        _statusSeverity = severity;
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusSeverity));
    }

    private async Task NavigateAsync(string pageId)
    {
        if (NavigateRequested is not null)
            await NavigateRequested(pageId).ConfigureAwait(true);
    }

    protected override void RefreshLocalization()
    {
        Host.RefreshLocalization();
        Rules.RefreshLanguage();
        var selected = SelectedAdapter?.Adapter;
        var rebuilt = Adapters.Select(choice => new LanAdapterChoice(choice.Adapter, FormatAdapter(choice.Adapter))).ToList();
        Adapters = rebuilt;
        if (selected is not null)
        {
            SelectedAdapterIndex = rebuilt.FindIndex(choice =>
                choice.Adapter.InterfaceIndex == selected.InterfaceIndex &&
                choice.Adapter.Address.Equals(selected.Address));
        }
        OnPropertyChanged(nameof(SelectedAdapterIndex));
        OnPropertyChanged(nameof(AllowCrossSubnetQueriesLabel));
        RaiseInteractiveState();
    }

    private void HandleError(Exception ex)
    {
        Context.Log.Error("LAN host command failed: " + ex.Message);
        _ = Context.Dialogs.ShowMessageAsync("Tonga-Pilot", T("操作失败，请稍后重试。"), UserMessageKind.Error);
    }

    public override void Dispose()
    {
        Context.MapRotation.Changed -= OnRotationChanged;
        StopLifecyclePolling();
        if (_directoryHost is not null)
            StopLanHostBroadcast(null);
        Rules.Dispose();
        base.Dispose();
    }
}
