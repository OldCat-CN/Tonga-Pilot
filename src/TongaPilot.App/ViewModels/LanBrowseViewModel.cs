using System.Collections.ObjectModel;
using Microsoft.UI.Xaml.Media;
using TongaPilot.Application.Launcher;
using TongaPilot.Application.Mvvm;
using TongaPilot.Application.Presentation;
using TongaPilot.Application.Services;
using TongaPilot.Core;
using TongaPilot.Platform;

namespace TongaPilot.ViewModels;

public sealed class LanRowViewModel : ObservableObject
{
    private ImageSource? _thumbnail;

    public LanRowViewModel(LanDiscoveredRoom discovered)
    {
        Discovered = discovered;
        var room = discovered.Room;
        var presence = room.Presence;
        Title = room.Label;
        Subtitle = F("{0}:{1} · 首次发现 {2:HH:mm:ss}", room.Host, room.GamePort, discovered.FirstSeenUtc.ToLocalTime());
        MapName = MapCatalog.DisplayName(presence.Level);
        var mode = MapCatalog.ModeDisplayName(presence.Mode);
        var hz = ServerRefreshRate.GetDisplayHertz(presence.TickRate);
        ModeLine = hz is int value && mode.Length > 0 ? $"{mode} · {value} Hz" : mode.Length > 0 ? mode : presence.Mode;
        var badges = new List<string>();
        if (!room.IsDirectJoinable)
            badges.Add(T("不可直连"));
        else if (presence.IsFull)
            badges.Add(T("已满"));
        else if (presence.PlayersKnown)
            badges.Add(T("可加入"));
        else
            badges.Add(T("可直连"));
        if (presence.PasswordRequired)
            badges.Add(T("密码"));
        if (presence.SpectatorAllowed)
            badges.Add(T("可旁观"));
        BadgesText = string.Join(" · ", badges);
        PlayersPrimary = presence.PlayersKnown
            ? (presence.MaxPlayers > 0 ? $"{presence.CurrentPlayers}/{presence.MaxPlayers}" : presence.CurrentPlayers.ToString())
            : (presence.MaxPlayers > 0 ? $"—/{presence.MaxPlayers}" : "—");
        PlayersSecondary = presence.PlayersKnown ? string.Empty : T("人数未知");
        LatencyText = ServerLatencyPresentation.Format(discovered.LatencyMs).Text;
        _ = LoadThumbnailAsync(presence.Level);
    }

    public LanDiscoveredRoom Discovered { get; }
    public LanRoom Room => Discovered.Room;
    public string Title { get; }
    public string Subtitle { get; }
    public string MapName { get; }
    public string ModeLine { get; }
    public string BadgesText { get; }
    public string PlayersPrimary { get; }
    public string PlayersSecondary { get; }
    public string LatencyText { get; }
    public bool HasPlayersSecondary => PlayersSecondary.Length > 0;
    public ImageSource? Thumbnail { get => _thumbnail; private set => SetProperty(ref _thumbnail, value); }

    private async Task LoadThumbnailAsync(string? level)
    {
        try
        {
            var image = await MapImageCache.GetAsync(level);
            if (image is not null)
                Thumbnail = image;
        }
        catch
        {
        }
    }

    private static string T(string source) => LauncherLocalization.T(source);
    private static string F(string source, params object?[] args) => LauncherLocalization.F(source, args);
}

public sealed class LanBrowseViewModel : LocalizedViewModelBase
{
    private IReadOnlyList<LanAdapterChoice> _adapters = Array.Empty<LanAdapterChoice>();
    private int _selectedAdapterIndex = -1;
    private bool _adapterLoading;
    private bool _adaptersLoaded;
    private bool _synchronizingAdapters;
    private LanDirectoryBrowser? _browser;
    private long _lastRevision = -1;
    private IReadOnlyList<LanDiscoveredRoom> _rooms = Array.Empty<LanDiscoveredRoom>();
    private readonly ObservableCollection<LanRowViewModel> _pageItems = new();
    private LanRowViewModel? _selectedRow;
    private string _manualQuery = string.Empty;
    private string _statusSource = "正在读取局域网网卡...";
    private object?[] _statusArgs = Array.Empty<object?>();
    private RuntimeStatusSeverity _statusSeverity = RuntimeStatusSeverity.Neutral;
    private bool _active;
    private bool _running;
    private bool _automaticDiscoveryEnabled;
    private int _pageIndex;
    private int _pageSize = LauncherSettings.DefaultRoomListPageSize;
    private int _pageCount = 1;
    private int _totalCount;
    private CancellationTokenSource? _pollCts;

    public LanBrowseViewModel(LauncherContext context)
        : base(context, PageIds.LanList, "局域网房间列表")
    {
        _pageSize = LauncherSettings.NormalizeRoomListPageSize(context.Settings.RoomListPageSize);
        RefreshAdaptersCommand = new AsyncRelayCommand(RefreshAdaptersAsync, () => !_adapterLoading, HandleError);
        ManualQueryCommand = new AsyncRelayCommand(ManualQueryAsync, () => !_adapterLoading && SelectedAdapter is not null, HandleError);
        OpenDetailCommand = new AsyncRelayCommand(OpenDetailAsync, () => SelectedRow is not null, HandleError);
        CopyShareCodeCommand = new AsyncRelayCommand(CopyShareCodeAsync, () => SelectedRow is not null, HandleError);
        FirstPageCommand = new RelayCommand(() => GoToPage(0), () => _pageIndex > 0);
        PreviousPageCommand = new RelayCommand(() => GoToPage(_pageIndex - 1), () => _pageIndex > 0);
        NextPageCommand = new RelayCommand(() => GoToPage(_pageIndex + 1), () => _pageIndex + 1 < _pageCount);
        LastPageCommand = new RelayCommand(() => GoToPage(_pageCount - 1), () => _pageIndex + 1 < _pageCount);
    }

    public AsyncRelayCommand RefreshAdaptersCommand { get; }
    public AsyncRelayCommand ManualQueryCommand { get; }
    public AsyncRelayCommand OpenDetailCommand { get; }
    public AsyncRelayCommand CopyShareCodeCommand { get; }
    public RelayCommand FirstPageCommand { get; }
    public RelayCommand PreviousPageCommand { get; }
    public RelayCommand NextPageCommand { get; }
    public RelayCommand LastPageCommand { get; }
    public Func<string, Task>? NavigateRequested { get; set; }
    public IReadOnlyList<LanAdapterChoice> Adapters { get => _adapters; private set => SetProperty(ref _adapters, value); }
    public int SelectedAdapterIndex
    {
        get => _selectedAdapterIndex;
        set
        {
            if (SetProperty(ref _selectedAdapterIndex, value))
            {
                OnPropertyChanged(nameof(SelectedAdapter));
                OnPropertyChanged(nameof(DiscoveryModeHint));
                OnPropertyChanged(nameof(IsAutomaticDiscoveryAllowed));
                ManualQueryCommand.RaiseCanExecuteChanged();
                if (!_synchronizingAdapters)
                    ApplyDiscoveryModeForSelectedAdapter();
            }
        }
    }
    public LanAdapterChoice? SelectedAdapter =>
        _selectedAdapterIndex >= 0 && _selectedAdapterIndex < Adapters.Count ? Adapters[_selectedAdapterIndex] : null;
    public ObservableCollection<LanRowViewModel> PageItems => _pageItems;
    public LanRowViewModel? SelectedRow
    {
        get => _selectedRow;
        set
        {
            if (SetProperty(ref _selectedRow, value))
            {
                OpenDetailCommand.RaiseCanExecuteChanged();
                CopyShareCodeCommand.RaiseCanExecuteChanged();
            }
        }
    }
    public string ManualQuery { get => _manualQuery; set => SetProperty(ref _manualQuery, value ?? string.Empty); }
    public bool IsRunning => _running;
    public bool IsAdapterLoading => _adapterLoading;
    public bool IsLoading => _adapterLoading || (_running && _rooms.Count == 0);
    public bool IsAutomaticDiscoveryMode => _automaticDiscoveryEnabled;
    public bool IsManualDiscoveryMode => !_automaticDiscoveryEnabled;
    public bool IsAutomaticDiscoveryAllowed => SelectedAdapter?.Adapter.SupportsBroadcastDiscovery == true;
    public string Subtitle => T("支持同网段自动发现；跨子网时输入房主 IP 或查房码定向查询。普通物理大网段默认仅手动查询，可转发广播的虚拟网卡默认自动发现，可切换；/32 点对点网卡（如 Tailscale）仅支持定向查询。房主与加入者需使用相同版本的 Tonga-Pilot 和 Tonga.dll。");
    public string AdapterLabel => T("局域网网卡");
    public string RefreshAdaptersLabel => T("刷新网卡");
    public string DiscoveryModeLabel => T("发现方式");
    public string ManualDiscoveryLabel => T("仅手动查询");
    public string AutomaticDiscoveryLabel => T("自动发现");
    public string DiscoveryModeHint => SelectedAdapter?.Adapter is { SupportsBroadcastDiscovery: false }
        ? T("/32 点对点网卡（如 Tailscale）没有子网广播地址，仅支持输入房主 IP 或查房码定向查询。")
        : _automaticDiscoveryEnabled
            ? T("自动发现会向当前网卡的子网广播地址发送查询。")
            : T("仅手动查询只向输入的单个目标发送定向查询。");
    public string ManualQueryLabel => T("手动查询");
    public string QueryHint => T("房主 IP 或 LL1/IP/登记ID");
    public string QueryLabel => T("查询");
    public string OpenDetailLabel => T("查看详情");
    public string CopyShareCodeLabel => T("复制查房码");
    public string StatusText => _statusSource.Length == 0 ? string.Empty :
        _statusArgs.Length == 0 ? T(_statusSource) : F(_statusSource, _statusArgs);
    public RuntimeStatusSeverity StatusSeverity => _statusSeverity;
    public string RoomColumnLabel => T("房间");
    public string MapModeColumnLabel => T("地图 / 模式");
    public string StateColumnLabel => T("状态");
    public string PlayersColumnLabel => T("玩家");
    public string FirstLatencyColumnLabel => T("首次延迟");
    public string PageText => F("第 {0} / {1} 页 · 共 {2} 个房间", _pageIndex + 1, Math.Max(1, _pageCount), _totalCount);
    public IReadOnlyList<int> PageSizes => LauncherSettings.RoomListPageSizes.ToList();
    public int PageSizeIndex
    {
        get
        {
            var sizes = LauncherSettings.RoomListPageSizes;
            for (var i = 0; i < sizes.Count; i++)
                if (sizes[i] == _pageSize) return i;
            return 1;
        }
        set
        {
            if (value < 0 || value >= LauncherSettings.RoomListPageSizes.Count)
                return;
            var next = LauncherSettings.RoomListPageSizes[value];
            if (!SetProperty(ref _pageSize, next))
                return;
            Context.Settings.RoomListPageSize = next;
            try { Context.SaveSettings(); } catch { }
            _pageIndex = 0;
            ApplyPage();
            OnPropertyChanged(nameof(PageSizeIndex));
        }
    }
    public string PageSizeLabel => T("每页");
    public string FirstPageLabel => T("首页");
    public string PreviousPageLabel => T("上一页");
    public string NextPageLabel => T("下一页");
    public string LastPageLabel => T("末页");

    public override async void OnActivated()
    {
        base.OnActivated();
        _active = true;
        _pageSize = LauncherSettings.NormalizeRoomListPageSize(Context.Settings.RoomListPageSize);
        OnPropertyChanged(nameof(PageSizeIndex));
        if (!_adaptersLoaded)
        {
            await RefreshAdaptersAsync().ConfigureAwait(true);
        }
        else if (SelectedAdapter is not null)
        {
            StopDiscovery(null);
            LoadDiscoveryModeForSelectedAdapter();
            if (_automaticDiscoveryEnabled)
                StartDiscovery();
            else
                SetStatus("输入房主 IP 或查房码开始定向查询。", RuntimeStatusSeverity.Neutral);
        }
    }

    public override void OnDeactivated()
    {
        _active = false;
        StopDiscovery("局域网发现已停止。");
        base.OnDeactivated();
    }

    public override void OnFeatureAccessChanged(bool granted)
    {
        if (!granted)
        {
            _active = false;
            StopDiscovery(null);
        }
    }

    private async Task RefreshAdaptersAsync()
    {
        if (_adapterLoading)
            return;
        StopDiscovery(null);
        _adapterLoading = true;
        OnPropertyChanged(nameof(IsAdapterLoading));
        OnPropertyChanged(nameof(IsLoading));
        SetStatus("正在读取局域网网卡...", RuntimeStatusSeverity.Neutral);
        RefreshAdaptersCommand.RaiseCanExecuteChanged();
        try
        {
            var previous = SelectedAdapter?.Adapter;
            var discovered = await Task.Run(() => LanNetworkAdapter.Discover()).ConfigureAwait(true);
            var rebuilt = discovered.Select(adapter => new LanAdapterChoice(adapter, FormatAdapter(adapter))).ToList();
            var index = -1;
            if (previous is not null)
            {
                index = rebuilt.FindIndex(choice => choice.Adapter.InterfaceIndex == previous.InterfaceIndex &&
                                                     choice.Adapter.Address.Equals(previous.Address));
            }

            _synchronizingAdapters = true;
            try
            {
                Adapters = rebuilt;
                SelectedAdapterIndex = index >= 0 ? index : rebuilt.Count > 0 ? 0 : -1;
            }
            finally
            {
                _synchronizingAdapters = false;
            }

            _adaptersLoaded = true;
            if (rebuilt.Count == 0)
            {
                SetDiscoveryModeState(false);
                SetStatus("未找到可用的局域网或虚拟局域网网卡。", RuntimeStatusSeverity.Warning);
            }
            else if (_active)
            {
                LoadDiscoveryModeForSelectedAdapter();
                if (_automaticDiscoveryEnabled)
                    StartDiscovery();
                else
                    SetStatus("输入房主 IP 或查房码开始定向查询。", RuntimeStatusSeverity.Neutral);
            }
        }
        catch (Exception ex)
        {
            Context.Log.Warn("LAN adapter discovery failed: " + ex.Message);
            _synchronizingAdapters = true;
            try
            {
                Adapters = Array.Empty<LanAdapterChoice>();
                SelectedAdapterIndex = -1;
            }
            finally
            {
                _synchronizingAdapters = false;
            }
            SetDiscoveryModeState(false);
            SetStatus("未找到可用的局域网或虚拟局域网网卡。", RuntimeStatusSeverity.Warning);
        }
        finally
        {
            _adapterLoading = false;
            OnPropertyChanged(nameof(IsAdapterLoading));
            OnPropertyChanged(nameof(IsLoading));
            OnPropertyChanged(nameof(SelectedAdapter));
            OnPropertyChanged(nameof(DiscoveryModeHint));
            OnPropertyChanged(nameof(IsAutomaticDiscoveryAllowed));
            ManualQueryCommand.RaiseCanExecuteChanged();
            RefreshAdaptersCommand.RaiseCanExecuteChanged();
        }
    }

    public void SelectManualDiscovery() => SelectDiscoveryMode(automatic: false);

    public void SelectAutomaticDiscovery() => SelectDiscoveryMode(automatic: true);

    private void SelectDiscoveryMode(bool automatic)
    {
        var adapter = SelectedAdapter?.Adapter;
        if (adapter is null)
            return;
        if (automatic && !adapter.SupportsBroadcastDiscovery)
            return;
        var changed = _automaticDiscoveryEnabled != automatic;
        if (!changed)
        {
            if (automatic && _active && _browser is null)
                StartDiscovery();
            return;
        }

        StopDiscovery(null);
        SetDiscoveryModeState(automatic);
        SaveDiscoveryModePreference(adapter, automatic);
        if (!_active)
            return;
        if (automatic)
            StartDiscovery();
        else
            SetStatus("输入房主 IP 或查房码开始定向查询。", RuntimeStatusSeverity.Neutral);
    }

    private void ApplyDiscoveryModeForSelectedAdapter()
    {
        StopDiscovery(null);
        LoadDiscoveryModeForSelectedAdapter();
        if (!_active || SelectedAdapter is null)
            return;
        if (_automaticDiscoveryEnabled)
            StartDiscovery();
        else
            SetStatus("输入房主 IP 或查房码开始定向查询。", RuntimeStatusSeverity.Neutral);
    }

    private void LoadDiscoveryModeForSelectedAdapter()
    {
        var adapter = SelectedAdapter?.Adapter;
        if (adapter is null)
        {
            SetDiscoveryModeState(false);
            return;
        }
        var automatic = adapter.PrefersAutomaticDiscovery;
        if (Context.Settings.LanDiscoveryModes.TryGetValue(adapter.DiscoveryPreferenceKey, out var saved))
        {
            var normalized = LauncherSettings.NormalizeLanDiscoveryMode(saved);
            if (normalized == LauncherSettings.LanDiscoveryAutomatic)
                automatic = true;
            else if (normalized == LauncherSettings.LanDiscoveryManual)
                automatic = false;
        }
        if (!adapter.SupportsBroadcastDiscovery)
            automatic = false;
        SetDiscoveryModeState(automatic);
    }

    private void SetDiscoveryModeState(bool automatic)
    {
        if (_automaticDiscoveryEnabled == automatic)
        {
            NotifyDiscoveryModeProperties();
            return;
        }
        _automaticDiscoveryEnabled = automatic;
        NotifyDiscoveryModeProperties();
    }

    private void NotifyDiscoveryModeProperties()
    {
        OnPropertyChanged(nameof(IsAutomaticDiscoveryMode));
        OnPropertyChanged(nameof(IsManualDiscoveryMode));
        OnPropertyChanged(nameof(DiscoveryModeHint));
        OnPropertyChanged(nameof(IsAutomaticDiscoveryAllowed));
    }

    private void SaveDiscoveryModePreference(LanNetworkAdapter adapter, bool automatic)
    {
        var mode = automatic ? LauncherSettings.LanDiscoveryAutomatic : LauncherSettings.LanDiscoveryManual;
        var key = adapter.DiscoveryPreferenceKey;
        if (Context.Settings.LanDiscoveryModes.TryGetValue(key, out var current) &&
            string.Equals(LauncherSettings.NormalizeLanDiscoveryMode(current), mode, StringComparison.Ordinal))
        {
            return;
        }
        Context.Settings.LanDiscoveryModes[key] = mode;
        try
        {
            Context.SaveSettings();
        }
        catch (Exception ex)
        {
            Context.Log.Warn("Could not save the LAN discovery mode: " + ex.Message);
        }
    }

    private async Task ManualQueryAsync()
    {
        var adapter = SelectedAdapter?.Adapter;
        if (adapter is null)
            return;
        if (!LanWire.TryParseLookup(adapter, ManualQuery, out var lookup) || lookup is null)
        {
            await Context.Dialogs.ShowMessageAsync(T("局域网房间列表"),
                T("请输入有效的房主 IP（可跨子网）或完整查房码。"), UserMessageKind.Warning).ConfigureAwait(true);
            return;
        }
        StopDiscovery(null);
        if (_automaticDiscoveryEnabled)
        {
            SetDiscoveryModeState(false);
            SaveDiscoveryModePreference(adapter, automatic: false);
        }
        _browser = new LanDirectoryBrowser(adapter, lookup.Host, lookup.RoomId);
        _lastRevision = -1;
        _running = true;
        NotifyRunningState();
        SetStatus(lookup.Pinned ? "正在定向查询 {0}..." : "正在定向查询 {0}...", RuntimeStatusSeverity.Neutral,
            lookup.Pinned ? LanWire.FormatShareCode(lookup.Host, lookup.RoomId ?? string.Empty) : lookup.Host.ToString());
        StartBrowser(_browser);
    }

    private void StartDiscovery()
    {
        var adapter = SelectedAdapter?.Adapter;
        if (adapter is null || !adapter.SupportsBroadcastDiscovery)
            return;
        StopDiscovery(null);
        _browser = new LanDirectoryBrowser(adapter);
        _lastRevision = -1;
        _running = true;
        NotifyRunningState();
        SetStatus("正在发现局域网房间...", RuntimeStatusSeverity.Neutral);
        StartBrowser(_browser);
    }

    private void StartBrowser(LanDirectoryBrowser browser)
    {
        try
        {
            browser.Start();
        }
        catch (Exception ex)
        {
            Context.Log.Warn("Could not start LAN discovery: " + ex.Message);
            StopDiscovery(null);
            SetStatus("局域网发现失败：{0}", RuntimeStatusSeverity.Error, ex.Message);
            return;
        }
        StopPolling();
        _pollCts = CancellationTokenSource.CreateLinkedTokenSource(Context.Lifetime);
        var token = _pollCts.Token;
        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
            try
            {
                while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
                {
                    if (!ReferenceEquals(_browser, browser))
                        break;
                    var revision = browser.Revision;
                    if (revision == _lastRevision)
                        continue;
                    _lastRevision = revision;
                    var rooms = browser.GetRooms();
                    var error = browser.LastError;
                    Context.Dispatcher.Post(() =>
                    {
                        if (ReferenceEquals(_browser, browser))
                            ApplyRooms(rooms, error);
                    });
                }
            }
            catch (OperationCanceledException)
            {
            }
        }, token);
    }

    private void StopDiscovery(string? statusSource)
    {
        StopPolling();
        var browser = _browser;
        _browser = null;
        try { browser?.Dispose(); } catch { }
        var wasRunning = _running;
        _running = false;
        _rooms = Array.Empty<LanDiscoveredRoom>();
        _lastRevision = -1;
        _pageIndex = 0;
        _pageItems.Clear();
        _totalCount = 0;
        _pageCount = 1;
        SelectedRow = null;
        if (statusSource is not null)
            SetStatus(statusSource, RuntimeStatusSeverity.Neutral);
        else if (wasRunning)
            OnPropertyChanged(nameof(StatusText));
        NotifyRunningState();
        ApplyPage();
    }

    private void ApplyRooms(IReadOnlyList<LanDiscoveredRoom> rooms, string? error)
    {
        var selectedId = SelectedRow?.Room.Id;
        var selectedHost = SelectedRow?.Room.Host;
        _rooms = rooms;
        _totalCount = rooms.Count;
        _pageCount = Math.Max(1, (_totalCount + _pageSize - 1) / _pageSize);
        _pageIndex = Math.Clamp(_pageIndex, 0, _pageCount - 1);
        ApplyPage();
        if (!string.IsNullOrWhiteSpace(error))
            SetStatus("局域网发现失败：{0}", RuntimeStatusSeverity.Error, error);
        if (selectedId is not null && selectedHost is not null)
        {
            SelectedRow = _pageItems.FirstOrDefault(row =>
                string.Equals(row.Room.Id, selectedId, StringComparison.OrdinalIgnoreCase) &&
                row.Room.Host.Equals(selectedHost));
        }
    }

    private void ApplyPage()
    {
        _pageCount = Math.Max(1, (_totalCount + _pageSize - 1) / _pageSize);
        _pageIndex = Math.Clamp(_pageIndex, 0, _pageCount - 1);
        _pageItems.Clear();
        foreach (var room in _rooms.Skip(_pageIndex * _pageSize).Take(_pageSize))
            _pageItems.Add(new LanRowViewModel(room));
        if (SelectedRow is not null && !_pageItems.Contains(SelectedRow))
            SelectedRow = null;
        OnPropertyChanged(nameof(PageText));
        FirstPageCommand.RaiseCanExecuteChanged();
        PreviousPageCommand.RaiseCanExecuteChanged();
        NextPageCommand.RaiseCanExecuteChanged();
        LastPageCommand.RaiseCanExecuteChanged();
    }

    private void GoToPage(int pageIndex)
    {
        var next = Math.Clamp(pageIndex, 0, _pageCount - 1);
        if (next == _pageIndex)
            return;
        _pageIndex = next;
        SelectedRow = null;
        ApplyPage();
    }

    private async Task OpenDetailAsync()
    {
        var row = SelectedRow;
        var adapter = SelectedAdapter?.Adapter;
        if (row is null || adapter is null)
            return;
        Context.LanDetail.Select(adapter, row.Discovered);
        if (NavigateRequested is not null)
            await NavigateRequested(PageIds.LanRoomDetail).ConfigureAwait(true);
    }

    private async Task CopyShareCodeAsync()
    {
        var code = SelectedRow?.Room.ShareCode;
        if (string.IsNullOrEmpty(code))
            return;
        try
        {
            await Context.Dialogs.CopyTextAsync(code).ConfigureAwait(true);
            SetStatus("已复制查房码: {0}", RuntimeStatusSeverity.Success, code);
        }
        catch (Exception ex)
        {
            Context.Log.Warn("Could not copy LAN share code: " + ex.Message);
            SetStatus("复制查房码失败，请稍后重试。", RuntimeStatusSeverity.Error);
        }
    }

    private void StopPolling()
    {
        try { _pollCts?.Cancel(); } catch { }
        _pollCts?.Dispose();
        _pollCts = null;
    }

    private void NotifyRunningState()
    {
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(IsLoading));
        RefreshAdaptersCommand.RaiseCanExecuteChanged();
    }

    private void SetStatus(string source, RuntimeStatusSeverity severity, params object?[] args)
    {
        _statusSource = source;
        _statusArgs = args;
        _statusSeverity = severity;
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusSeverity));
    }

    private string FormatAdapter(LanNetworkAdapter adapter) =>
        adapter.IsVirtual ? adapter.DisplayName + " · " + T("虚拟") : adapter.DisplayName;

    protected override void RefreshLocalization()
    {
        var selected = SelectedAdapter?.Adapter;
        var rebuilt = Adapters.Select(choice => new LanAdapterChoice(choice.Adapter, FormatAdapter(choice.Adapter))).ToList();
        _synchronizingAdapters = true;
        try
        {
            Adapters = rebuilt;
            if (selected is not null)
            {
                SelectedAdapterIndex = rebuilt.FindIndex(choice =>
                    choice.Adapter.InterfaceIndex == selected.InterfaceIndex &&
                    choice.Adapter.Address.Equals(selected.Address));
            }
        }
        finally
        {
            _synchronizingAdapters = false;
        }
        OnPropertyChanged(nameof(SelectedAdapterIndex));
        OnPropertyChanged(nameof(DiscoveryModeHint));
        OnPropertyChanged(nameof(IsAutomaticDiscoveryAllowed));
        if (_rooms.Count > 0)
        {
            var currentRooms = _rooms;
            _rooms = currentRooms;
            ApplyPage();
        }
    }

    private void HandleError(Exception ex)
    {
        Context.Log.Error("LAN browse command failed: " + ex.Message);
        _ = Context.Dialogs.ShowMessageAsync("Tonga-Pilot", T("操作失败，请稍后重试。"), UserMessageKind.Error);
    }

    public override void Dispose()
    {
        StopPolling();
        try { _browser?.Dispose(); } catch { }
        _browser = null;
        base.Dispose();
    }
}
