using System.Collections.ObjectModel;
using System.Net;
using Microsoft.UI.Xaml.Media;
using TongaPilot.Application.Launcher;
using TongaPilot.Application.Mvvm;
using TongaPilot.Application.Presentation;
using TongaPilot.Application.Services;
using TongaPilot.Core;
using TongaPilot.Platform;

namespace TongaPilot.ViewModels;

public sealed record FilterChoice(string Value, string Display)
{
    public override string ToString() => Display;
}

public sealed class ServerRowViewModel : ObservableObject
{
    private ImageSource? _thumbnail;
    private string _latencyText = ServerLatencyPresentation.Missing;

    public ServerRowViewModel(ServerInfo server)
    {
        Server = server;
        Title = ServerRowPresentation.Title(server);
        Subtitle = ServerRowPresentation.Subtitle(server);
        MapName = MapCatalog.DisplayName(server.MapName);
        ModeLine = ServerRowPresentation.ModeLine(server);
        BadgesText = string.Join(" · ", ServerRowPresentation.Badges(server).Select(badge => badge.Text));
        PlayersPrimary = ServerRowPresentation.PlayersPrimary(server);
        PlayersSecondary = ServerRowPresentation.PlayersSecondary(server);
        NatType = server.NatType;
        NatAccessibleText = ServerNatPresentation.For(server.NatType) is null
            ? ServerNatPresentation.Missing
            : server.NatType.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _ = LoadThumbnailAsync();
    }

    public ServerInfo Server { get; }
    public string Title { get; }
    public string Subtitle { get; }
    public string MapName { get; }
    public string ModeLine { get; }
    public string BadgesText { get; }
    public string PlayersPrimary { get; }
    public string PlayersSecondary { get; }
    public int NatType { get; }
    public string NatAccessibleText { get; }
    public ImageSource? Thumbnail { get => _thumbnail; private set => SetProperty(ref _thumbnail, value); }
    public string LatencyText { get => _latencyText; set => SetProperty(ref _latencyText, value); }

    private async Task LoadThumbnailAsync()
    {
        try
        {
            var image = await MapImageCache.GetAsync(Server.MapName);
            if (image is not null)
                Thumbnail = image;
        }
        catch
        {
        }
    }
}

public sealed class OnlineServersViewModel : LocalizedViewModelBase
{
    private readonly record struct FilterState(string Name, string RoomId, string Region, string Map, string Mode, string Status);
    private readonly HostLatencyProbe _probe = new();
    private readonly Dictionary<string, (int? Value, DateTimeOffset At)> _latencyCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _latencyInFlight = new(StringComparer.OrdinalIgnoreCase);
    private readonly ObservableCollection<ServerRowViewModel> _pageItems = new();
    private IReadOnlyList<ServerInfo> _servers = Array.Empty<ServerInfo>();
    private IReadOnlyList<ServerInfo> _filtered = Array.Empty<ServerInfo>();
    private FilterState _applied = new(string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, "all");
    private string _filterName = string.Empty;
    private string _filterRoomId = string.Empty;
    private IReadOnlyList<FilterChoice> _regions = new[] { new FilterChoice(string.Empty, "全部") };
    private IReadOnlyList<FilterChoice> _maps = new[] { new FilterChoice(string.Empty, "全部") };
    private IReadOnlyList<FilterChoice> _modes = new[] { new FilterChoice(string.Empty, "全部") };
    private int _selectedRegionIndex;
    private int _selectedMapIndex;
    private int _selectedModeIndex;
    private int _selectedStatusIndex;
    private int _pageIndex;
    private int _pageSize = LauncherSettings.DefaultRoomListPageSize;
    private int _totalCount;
    private int _pageCount = 1;
    private int _loadedPages;
    private int _totalPages = 1;
    private int _totalAvailable;
    private bool _loaded;
    private bool _loading;
    private bool _active;
    private bool _needsRefresh = true;
    private int _refreshInFlight;
    private bool _autoRefresh;
    private string _lastDirectoryLogSignature = string.Empty;
    private CancellationTokenSource? _autoRefreshCts;
    private CancellationTokenSource? _latencyCts;
    private string _searchText = string.Empty;

    public OnlineServersViewModel(LauncherContext context)
        : base(context, PageIds.OnlineList, "在线房间列表")
    {
        _pageSize = LauncherSettings.NormalizeRoomListPageSize(context.Settings.RoomListPageSize);
        _autoRefresh = context.Settings.AutoRefresh;
        RefreshCommand = new AsyncRelayCommand(() => RefreshAsync(userInitiated: true), () => !_loading, HandleError);
        SearchCommand = new RelayCommand(ApplyDraftFilter);
        FirstPageCommand = new RelayCommand(() => GoToPage(0), () => _pageIndex > 0);
        PreviousPageCommand = new RelayCommand(() => GoToPage(_pageIndex - 1), () => _pageIndex > 0);
        NextPageCommand = new RelayCommand(() => GoToPage(_pageIndex + 1), () => _pageIndex + 1 < _pageCount);
        LastPageCommand = new RelayCommand(() => GoToPage(_pageCount - 1), () => _pageIndex + 1 < _pageCount);
        Statuses = new[]
        {
            new FilterChoice("all", T("全部")), new FilterChoice("joinable", T("可加入")),
            new FilterChoice("full", T("已满")), new FilterChoice("password", T("有密码")),
            new FilterChoice("mod", T("Mod")), new FilterChoice("same-mods", T("需相同Mod")),
            new FilterChoice("proxy", T("代理"))
        };
        Regions = BuildRegions();
        Maps = BuildMaps();
        Modes = BuildModes();
    }

    public AsyncRelayCommand RefreshCommand { get; }
    public RelayCommand SearchCommand { get; }
    public RelayCommand FirstPageCommand { get; }
    public RelayCommand PreviousPageCommand { get; }
    public RelayCommand NextPageCommand { get; }
    public RelayCommand LastPageCommand { get; }
    public Func<string, Task>? NavigateRequested { get; set; }
    public ObservableCollection<ServerRowViewModel> PageItems => _pageItems;
    public IReadOnlyList<FilterChoice> Regions { get => _regions; private set => SetProperty(ref _regions, value); }
    public IReadOnlyList<FilterChoice> Maps { get => _maps; private set => SetProperty(ref _maps, value); }
    public IReadOnlyList<FilterChoice> Modes { get => _modes; private set => SetProperty(ref _modes, value); }
    public IReadOnlyList<FilterChoice> Statuses { get; private set; }
    public IReadOnlyList<int> PageSizes => LauncherSettings.RoomListPageSizes.ToList();
    public string FilterName { get => _filterName; set => SetProperty(ref _filterName, value ?? string.Empty); }
    public string FilterRoomId { get => _filterRoomId; set => SetProperty(ref _filterRoomId, value ?? string.Empty); }
    public int SelectedRegionIndex { get => _selectedRegionIndex; set => SetProperty(ref _selectedRegionIndex, Math.Clamp(value, 0, Math.Max(0, Regions.Count - 1))); }
    public int SelectedMapIndex { get => _selectedMapIndex; set => SetProperty(ref _selectedMapIndex, Math.Clamp(value, 0, Math.Max(0, Maps.Count - 1))); }
    public int SelectedModeIndex { get => _selectedModeIndex; set => SetProperty(ref _selectedModeIndex, Math.Clamp(value, 0, Math.Max(0, Modes.Count - 1))); }
    public int SelectedStatusIndex { get => _selectedStatusIndex; set => SetProperty(ref _selectedStatusIndex, Math.Clamp(value, 0, Statuses.Count - 1)); }
    public bool AutoRefresh
    {
        get => _autoRefresh;
        set
        {
            if (SetProperty(ref _autoRefresh, value))
            {
                Context.Settings.AutoRefresh = value;
                try { Context.SaveSettings(); } catch (Exception ex) { Context.Log.Warn("Could not save the auto-refresh setting: " + ex.Message); }
                RestartAutoRefreshLoop();
            }
        }
    }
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
            var sizes = LauncherSettings.RoomListPageSizes;
            if (value < 0 || value >= sizes.Count)
                return;
            var next = sizes[value];
            if (!SetProperty(ref _pageSize, next))
                return;
            Context.Settings.RoomListPageSize = next;
            try { Context.SaveSettings(); } catch { }
            _pageIndex = 0;
            ApplyFilter();
            OnPropertyChanged(nameof(PageSizeIndex));
        }
    }
    public int PageIndex => _pageIndex;
    public int PageCount => _pageCount;
    public int TotalCount => _totalCount;
    public string PageText => F("第 {0} / {1} 页 · 共 {2} 个房间", _pageIndex + 1, Math.Max(1, _pageCount), _totalCount);
    public string CountText
    {
        get
        {
            if (_loading)
                return _loaded
                    ? F("正在加载 {0} / {1} 个房间", _servers.Count, Math.Max(_totalAvailable, _servers.Count))
                    : T("加载中...");
            return _loaded ? F("显示 {0} / {1} 个房间", _totalCount, _servers.Count) : T("未加载");
        }
    }
    public string DirectoryStatusText => Context.DirectoryStatus.Text;
    public bool IsLoading => _loading;
    public string LoadingText => T("正在加载房间目录...");
    public string RefreshLabel => T("刷新目录");
    public string AutoRefreshLabel => T("自动刷新（30 秒）");
    public string SearchLabel => T("搜索");
    public string FilterNameLabel => T("名称");
    public string FilterRoomIdLabel => T("房间号");
    public string RegionLabel => T("地区");
    public string MapFilterLabel => T("地图");
    public string ModeFilterLabel => T("模式");
    public string StatusFilterLabel => T("状态");
    public string RoomColumnLabel => T("房间");
    public string MapModeColumnLabel => T("地图 / 模式");
    public string StateColumnLabel => T("状态");
    public string PlayersColumnLabel => T("玩家");
    public string LatencyColumnLabel => T("延迟");
    public string NatColumnLabel => T("NAT");
    public string FirstPageLabel => T("首页");
    public string PreviousPageLabel => T("上一页");
    public string NextPageLabel => T("下一页");
    public string LastPageLabel => T("末页");
    public string PageSizeLabel => T("每页");

    public override async void OnActivated()
    {
        base.OnActivated();
        _active = true;
        _pageSize = LauncherSettings.NormalizeRoomListPageSize(Context.Settings.RoomListPageSize);
        OnPropertyChanged(nameof(PageSizeIndex));
        _autoRefresh = Context.Settings.AutoRefresh;
        OnPropertyChanged(nameof(AutoRefresh));
        if (!_loaded || _needsRefresh)
            await EnsureLoadedAsync().ConfigureAwait(true);
        RestartAutoRefreshLoop();
    }

    public override void OnDeactivated()
    {
        _active = false;
        _needsRefresh = true;
        StopAutoRefreshLoop();
        CancelLatency();
        base.OnDeactivated();
    }

    public override void OnFeatureAccessChanged(bool granted)
    {
        if (granted)
            _needsRefresh = true;
        else
        {
            _needsRefresh = true;
            StopAutoRefreshLoop();
            CancelLatency();
        }
    }

    private async Task EnsureLoadedAsync()
    {
        if (!_loaded)
            await RefreshAsync(userInitiated: false).ConfigureAwait(true);
        else if (_needsRefresh)
            await RefreshAsync(userInitiated: false).ConfigureAwait(true);
    }

    public async Task RefreshAsync(bool userInitiated)
    {
        if (Interlocked.Exchange(ref _refreshInFlight, 1) != 0)
            return;
        _loading = true;
        Context.DirectoryStatus.Set("目录: 正在加载...");
        OnPropertyChanged(nameof(IsLoading));
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(DirectoryStatusText));
        RefreshCommand.RaiseCanExecuteChanged();
        try
        {
            var first = await Context.Api.GetServerPageAsync(1, TongaApiClient.DefaultPageSize, Context.Lifetime)
                .ConfigureAwait(true);
            var loaded = new List<ServerInfo>();
            var seen = new HashSet<int>();
            foreach (var server in first.Servers)
            {
                if (server.Id > 0 && seen.Add(server.Id))
                    loaded.Add(server);
            }
            _servers = loaded;
            _loaded = true;
            _loadedPages = 1;
            _totalAvailable = Math.Max(first.Total, loaded.Count);
            _totalPages = first.HasNext ? Math.Max(1, first.TotalPages) : 1;
            Context.DirectoryStatus.RoomCount = _totalAvailable;
            Context.DirectoryStatus.Set("正在加载 {0} / {1} 个房间", loaded.Count, _totalAvailable);
            OnPropertyChanged(nameof(DirectoryStatusText));
            RebuildFilterChoices();
            // Show the first directory page immediately; later pages keep
            // arriving in the background and only extend the loaded set.
            ApplyFilter(rebuildRows: true);
            OnPropertyChanged(nameof(CountText));

            string? backgroundError = null;
            for (var page = 2; page <= _totalPages; page++)
            {
                ServerPageResult next;
                try
                {
                    next = await Context.Api.GetServerPageAsync(page, TongaApiClient.DefaultPageSize, Context.Lifetime)
                        .ConfigureAwait(true);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    backgroundError = ex.Message;
                    break;
                }

                foreach (var server in next.Servers)
                {
                    if (server.Id > 0 && seen.Add(server.Id))
                        loaded.Add(server);
                }
                _loadedPages = page;
                _totalAvailable = Math.Max(next.Total, Math.Max(_totalAvailable, loaded.Count));
                _totalPages = next.HasNext ? Math.Max(page + 1, next.TotalPages) : page;
                Context.DirectoryStatus.RoomCount = _totalAvailable;
                Context.DirectoryStatus.Set("正在加载 {0} / {1} 个房间", loaded.Count, _totalAvailable);
                OnPropertyChanged(nameof(DirectoryStatusText));
                RebuildFilterChoices();
                ApplyFilter();
                OnPropertyChanged(nameof(CountText));
            }

            var partial = backgroundError is not null || _loadedPages < _totalPages;
            Context.DirectoryStatus.RoomCount = _totalAvailable;
            Context.DirectoryStatus.Set(partial ? "目录: {0} 个房间 / {1} 页（部分）" : "目录: {0} 个房间 / {1} 页",
                _totalAvailable, Math.Max(1, _loadedPages));
            var directoryLogSignature = $"{_servers.Count}|{_totalAvailable}|{_loadedPages}|{_totalPages}";
            if (userInitiated || partial ||
                !string.Equals(_lastDirectoryLogSignature, directoryLogSignature, StringComparison.Ordinal))
            {
                _lastDirectoryLogSignature = directoryLogSignature;
                Context.Log.Info($"Online directory loaded: rooms={_servers.Count}, total={_totalAvailable}, " +
                                 $"pages={_loadedPages}/{_totalPages}, partial={partial}.");
            }
            _needsRefresh = !_active;
            if (backgroundError is not null)
                Context.Log.Warn($"Online directory background page failed after {_loadedPages} page(s): {backgroundError}");
            OnPropertyChanged(nameof(DirectoryStatusText));
            if (partial && userInitiated)
                await Context.Dialogs.ShowMessageAsync(T("在线房间列表"),
                    T("房间目录只加载了一部分。"), UserMessageKind.Warning).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !Context.Lifetime.IsCancellationRequested)
        {
            Context.DirectoryStatus.Set("目录: 加载失败");
            Context.Log.Warn("Online directory refresh failed: " + ex.Message);
            if (userInitiated)
                await Context.Dialogs.ShowMessageAsync(T("在线房间列表"),
                    T("加载房间目录失败，请稍后重试。"), UserMessageKind.Warning).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _loading = false;
            OnPropertyChanged(nameof(IsLoading));
            OnPropertyChanged(nameof(DirectoryStatusText));
            OnPropertyChanged(nameof(CountText));
            RefreshCommand.RaiseCanExecuteChanged();
            Interlocked.Exchange(ref _refreshInFlight, 0);
        }
    }

    private void ApplyDraftFilter()
    {
        _applied = new FilterState(
            FilterName.Trim(),
            FilterRoomId.Trim(),
            SelectedValue(Regions, SelectedRegionIndex),
            SelectedValue(Maps, SelectedMapIndex),
            SelectedValue(Modes, SelectedModeIndex),
            SelectedValue(Statuses, SelectedStatusIndex));
        _pageIndex = 0;
        ApplyFilter();
    }

    private void ApplyFilter(bool rebuildRows = false)
    {
        IEnumerable<ServerInfo> query = _servers;
        if (_applied.Name.Length > 0)
            query = query.Where(server => server.Name.Contains(_applied.Name, StringComparison.OrdinalIgnoreCase));
        int? idFilter = null;
        if (_applied.RoomId.Length > 0 && int.TryParse(_applied.RoomId.TrimStart('#'), out var parsedId))
            idFilter = parsedId;
        if (_applied.RoomId.Length > 0)
            query = query.Where(server => idFilter == server.Id ||
                server.Id.ToString().Contains(_applied.RoomId.TrimStart('#'), StringComparison.OrdinalIgnoreCase));
        if (_applied.Region.Length > 0)
            query = query.Where(server => string.Equals(
                ServerRegionCatalog.DisplaySource(ServerRegionCatalog.ServerLocation(server)),
                _applied.Region, StringComparison.OrdinalIgnoreCase));
        if (_applied.Map.Length > 0)
            query = query.Where(server => string.Equals(server.MapName, _applied.Map, StringComparison.OrdinalIgnoreCase));
        if (_applied.Mode.Length > 0)
            query = query.Where(server => string.Equals(server.GameMode, _applied.Mode, StringComparison.OrdinalIgnoreCase));
        query = _applied.Status switch
        {
            "joinable" => query.Where(server => !(server.MaxPlayers > 0 && server.CurrentPlayers >= server.MaxPlayers)),
            "full" => query.Where(server => server.MaxPlayers > 0 && server.CurrentPlayers >= server.MaxPlayers),
            "password" => query.Where(server => server.Password),
            "mod" => query.Where(server => server.IsModded),
            "same-mods" => query.Where(server => server.NeedSameMods),
            "proxy" => query.Where(server => server.IsProxied),
            _ => query
        };
        _filtered = query.ToList();
        _totalCount = _filtered.Count;
        _pageCount = Math.Max(1, (_totalCount + _pageSize - 1) / _pageSize);
        _pageIndex = Math.Clamp(_pageIndex, 0, _pageCount - 1);
        var visible = _filtered.Skip(_pageIndex * _pageSize).Take(_pageSize).ToList();
        var sameRows = !rebuildRows && _pageItems.Count == visible.Count;
        if (sameRows)
        {
            for (var index = 0; index < visible.Count; index++)
            {
                if (_pageItems[index].Server.Id == visible[index].Id)
                    continue;
                sameRows = false;
                break;
            }
        }
        if (!sameRows)
        {
            _pageItems.Clear();
            foreach (var server in visible)
                _pageItems.Add(new ServerRowViewModel(server));
        }
        OnPropertyChanged(nameof(PageIndex));
        OnPropertyChanged(nameof(PageCount));
        OnPropertyChanged(nameof(TotalCount));
        OnPropertyChanged(nameof(PageText));
        OnPropertyChanged(nameof(CountText));
        FirstPageCommand.RaiseCanExecuteChanged();
        PreviousPageCommand.RaiseCanExecuteChanged();
        NextPageCommand.RaiseCanExecuteChanged();
        LastPageCommand.RaiseCanExecuteChanged();
        if (!sameRows)
            _ = ProbeVisibleRowsAsync();
    }

    private void GoToPage(int pageIndex)
    {
        var next = Math.Clamp(pageIndex, 0, _pageCount - 1);
        if (next == _pageIndex)
            return;
        _pageIndex = next;
        ApplyFilter();
    }

    public async Task OpenServerAsync(ServerRowViewModel? row)
    {
        if (row is null)
            return;
        Context.OnlineDetail.Select(row.Server);
        if (NavigateRequested is not null)
            await NavigateRequested(PageIds.OnlineRoomDetail).ConfigureAwait(true);
    }

    private async Task ProbeVisibleRowsAsync()
    {
        CancelLatency();
        _latencyCts = CancellationTokenSource.CreateLinkedTokenSource(Context.Lifetime);
        var token = _latencyCts.Token;
        var rows = _pageItems.ToList();
        var tasks = new List<Task>();
        foreach (var row in rows)
        {
            if (!HostLatencyProbe.TryParseHost(row.Server.EndpointIp, out var key, out var address) || address is null)
                continue;
            if (_latencyCache.TryGetValue(key, out var cached) &&
                DateTimeOffset.UtcNow - cached.At < TimeSpan.FromSeconds(30))
            {
                row.LatencyText = ServerLatencyPresentation.Format(cached.Value).Text;
                continue;
            }
            if (!_latencyInFlight.Add(key))
                continue;
            tasks.Add(Task.Run(async () =>
            {
                try
                {
                    var latency = await _probe.MeasureAsync(address, HostLatencyProbe.DefaultTimeoutMs, token).ConfigureAwait(false);
                    _latencyCache[key] = (latency, DateTimeOffset.UtcNow);
                    Context.Dispatcher.Post(() =>
                    {
                        if (token.IsCancellationRequested)
                            return;
                        var text = ServerLatencyPresentation.Format(latency).Text;
                        foreach (var target in _pageItems.Where(item =>
                                     string.Equals(item.Server.EndpointIp, key, StringComparison.OrdinalIgnoreCase)))
                            target.LatencyText = text;
                    });
                }
                catch (OperationCanceledException)
                {
                }
                catch
                {
                }
                finally
                {
                    _latencyInFlight.Remove(key);
                }
            }, token));
        }
        try { await Task.WhenAll(tasks).ConfigureAwait(true); } catch { }
    }

    private void CancelLatency()
    {
        try { _latencyCts?.Cancel(); } catch { }
        _latencyCts?.Dispose();
        _latencyCts = null;
    }

    private void RestartAutoRefreshLoop()
    {
        StopAutoRefreshLoop();
        if (!_active || !AutoRefresh)
            return;
        _autoRefreshCts = CancellationTokenSource.CreateLinkedTokenSource(Context.Lifetime);
        var token = _autoRefreshCts.Token;
        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
            try
            {
                while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
                {
                    Context.Dispatcher.Post(() =>
                    {
                        if (_active && AutoRefresh && !_loading)
                            _ = RefreshAsync(userInitiated: false);
                    });
                }
            }
            catch (OperationCanceledException)
            {
            }
        }, token);
    }

    private void StopAutoRefreshLoop()
    {
        try { _autoRefreshCts?.Cancel(); } catch { }
        _autoRefreshCts?.Dispose();
        _autoRefreshCts = null;
    }

    private void RebuildFilterChoices()
    {
        var regionValue = SelectedValue(Regions, _selectedRegionIndex);
        var mapValue = SelectedValue(Maps, _selectedMapIndex);
        var modeValue = SelectedValue(Modes, _selectedModeIndex);
        Regions = BuildRegions();
        Maps = BuildMaps();
        Modes = BuildModes();
        _selectedRegionIndex = IndexOfValue(Regions, regionValue);
        _selectedMapIndex = IndexOfValue(Maps, mapValue);
        _selectedModeIndex = IndexOfValue(Modes, modeValue);
        OnPropertyChanged(nameof(SelectedRegionIndex));
        OnPropertyChanged(nameof(SelectedMapIndex));
        OnPropertyChanged(nameof(SelectedModeIndex));
    }

    private IReadOnlyList<FilterChoice> BuildRegions()
    {
        var values = _servers.Select(server => ServerRegionCatalog.DisplaySource(ServerRegionCatalog.ServerLocation(server)))
            .Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(v => v).ToList();
        var result = new List<FilterChoice> { new(string.Empty, T("全部")) };
        result.AddRange(values.Select(value => new FilterChoice(value, ServerRegionCatalog.DisplayName(value))));
        return result;
    }

    private IReadOnlyList<FilterChoice> BuildMaps()
    {
        var values = _servers.Select(server => server.MapName).Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var result = new List<FilterChoice> { new(string.Empty, T("全部")) };
        result.AddRange(values.Select(value => new FilterChoice(value, MapCatalog.DisplayName(value))));
        return result;
    }

    private IReadOnlyList<FilterChoice> BuildModes()
    {
        var values = _servers.Select(server => server.GameMode)
            .Where(value => !string.IsNullOrWhiteSpace(value) && value != "0")
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var result = new List<FilterChoice> { new(string.Empty, T("全部")) };
        result.AddRange(values.Select(value => new FilterChoice(value, MapCatalog.ModeDisplayName(value))));
        return result;
    }

    private static string SelectedValue(IReadOnlyList<FilterChoice> choices, int index) =>
        index >= 0 && index < choices.Count ? choices[index].Value : string.Empty;

    private static int IndexOfValue(IReadOnlyList<FilterChoice> choices, string value)
    {
        for (var i = 0; i < choices.Count; i++)
            if (string.Equals(choices[i].Value, value, StringComparison.OrdinalIgnoreCase))
                return i;
        return 0;
    }

    protected override void RefreshLocalization()
    {
        Statuses = new[]
        {
            new FilterChoice("all", T("全部")), new FilterChoice("joinable", T("可加入")),
            new FilterChoice("full", T("已满")), new FilterChoice("password", T("有密码")),
            new FilterChoice("mod", T("Mod")), new FilterChoice("same-mods", T("需相同Mod")),
            new FilterChoice("proxy", T("代理"))
        };
        OnPropertyChanged(nameof(Statuses));
        OnPropertyChanged(nameof(SelectedStatusIndex));
        RebuildFilterChoices();
        OnPropertyChanged(nameof(DirectoryStatusText));
        if (_loaded)
            ApplyFilter(rebuildRows: true);
    }

    private void HandleError(Exception ex)
    {
        Context.Log.Error("Online list command failed: " + ex.Message);
    }

    public override void Dispose()
    {
        StopAutoRefreshLoop();
        CancelLatency();
        base.Dispose();
    }
}
