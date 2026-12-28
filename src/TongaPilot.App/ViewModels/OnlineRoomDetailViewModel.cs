using Microsoft.UI.Xaml.Media;
using TongaPilot.Application.Launcher;
using TongaPilot.Application.Mvvm;
using TongaPilot.Application.Presentation;
using TongaPilot.Application.Services;
using TongaPilot.Core;
using TongaPilot.Platform;

namespace TongaPilot.ViewModels;

public sealed record PublicPlayerRow(string Name);

public sealed class OnlineRoomDetailViewModel : LocalizedViewModelBase
{
    private ServerInfo? _server;
    private int _shownRoomId;
    private bool _unavailable;
    private bool _joining;
    private bool _active;
    private bool _loading;
    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _refreshCts;
    private readonly OnlineRoomDetailRequestGate _detailRequests = new();
    private string _detailStatusSource = string.Empty;
    private object?[] _detailStatusArgs = Array.Empty<object?>();
    private RuntimeStatusSeverity _detailStatusSeverity = RuntimeStatusSeverity.Neutral;
    private RoomRuleColumns _ruleColumns = RoomRuleColumns.Empty;
    private ImageSource? _mapThumbnail;
    private string _thumbnailMap = string.Empty;
    private IReadOnlyList<PublicPlayerRow> _team1Players = Array.Empty<PublicPlayerRow>();
    private IReadOnlyList<PublicPlayerRow> _team2Players = Array.Empty<PublicPlayerRow>();
    private IReadOnlyList<PublicPlayerRow> _team1LeftPlayers = Array.Empty<PublicPlayerRow>();
    private IReadOnlyList<PublicPlayerRow> _team1RightPlayers = Array.Empty<PublicPlayerRow>();
    private IReadOnlyList<PublicPlayerRow> _team2LeftPlayers = Array.Empty<PublicPlayerRow>();
    private IReadOnlyList<PublicPlayerRow> _team2RightPlayers = Array.Empty<PublicPlayerRow>();
    private string _otherPlayersText = string.Empty;
    private int _otherPlayerCount;

    public OnlineRoomDetailViewModel(LauncherContext context)
        : base(context, PageIds.OnlineRoomDetail, "房间详情")
    {
        JoinPlayerCommand = new AsyncRelayCommand(() => JoinAsync(spectator: false), () => CanJoin, HandleError);
        JoinSpectatorCommand = new AsyncRelayCommand(() => JoinAsync(spectator: true), () => CanJoin, HandleError);
        ExitRoomCommand = new AsyncRelayCommand(ExitAsync, () => CanExit, HandleError);
        Context.JoinedRoom.Changed += OnJoinedChanged;
        Context.LanJoinedRoom.Changed += OnJoinedChanged;
    }

    public AsyncRelayCommand JoinPlayerCommand { get; }
    public AsyncRelayCommand JoinSpectatorCommand { get; }
    public AsyncRelayCommand ExitRoomCommand { get; }

    public bool HasServer => _server is not null;
    public bool Unavailable => _unavailable;
    public string RoomName => _server is null ? "—" : ServerRowPresentation.Title(_server);
    public string SubtitleText => _server is null ? T("请先从在线房间列表选择一个房间。") :
        F("房间 #{0}  ·  {1} / {2}  ·  {3}/{4} 玩家  ·  旁观 {5}",
            _server.Id, MapCatalog.DisplayName(_server.MapName), MapCatalog.ModeDisplayName(_server.GameMode),
            _server.CurrentPlayers, _server.MaxPlayers, _server.CurrentSpectators);
    public string MapText => _server is null ? "—" : $"{MapCatalog.DisplayName(_server.MapName)} · {MapCatalog.LastSegment(_server.MapName)}";
    public string ModeText => _server is null ? "—" : $"{MapCatalog.ModeDisplayName(_server.GameMode)} · {_server.GameMode}";
    public string MaxPlayersText => _server is null ? "—" : _server.MaxPlayers.ToString();
    public string TicketCountText
    {
        get
        {
            var definition = ServerSettingsCatalog.ByKey[ServerSettingsCatalog.TicketCountScaleKey];
            return PublicRoomSettingsCatalog.TryGetPercent(_server?.EffectiveSettings, definition, out var percent)
                ? $"{percent}%"
                : RoomRulePresentation.MissingValue;
        }
    }
    public string RoundTimeText
    {
        get
        {
            var definition = ServerSettingsCatalog.ByKey[ServerSettingsCatalog.RoundTimeLimitKey];
            return PublicRoomSettingsCatalog.TryGetPercent(_server?.EffectiveSettings, definition, out var percent)
                ? $"{percent}%"
                : RoomRulePresentation.MissingValue;
        }
    }
    public string TickRateText => _server is null ? "—" :
        ServerRefreshRate.GetDisplayHertz(_server.TickRate) is int hz ? $"{hz} Hz" : "—";
    public string DisablePreRoundText =>
        _server?.EffectiveSettings is { } settings &&
        settings.TryGetBoolean("misc", "disable pre-round", out var disabled)
            ? T(disabled ? "是" : "否")
            : RoomRulePresentation.MissingValue;
    public string ProxyText => _server is null ? "—" : _server.IsProxied ? T("是") : T("否");
    public string RegionText => _server is null ? "—" :
        ServerRegionCatalog.DisplayName(ServerRegionCatalog.ServerLocation(_server)) is { Length: > 0 } name ? name : "—";
    public string PublicRulesHeader => T("服务器规则");
    public string PublicRulesHint => T("规则与玩家来自公共目录；—— 表示目录未提供");
    public string PlayersHeader => T("玩家名单");
    public string PlayersSummary => _server is null ? string.Empty :
        F("在线 {0} 人 · 名单 {1} 人", _server.CurrentPlayers,
            _team1Players.Count + _team2Players.Count + _otherPlayerCount);
    public string Team1Title => MapFactions.TeamName(1);
    public string Team2Title => MapFactions.TeamName(2);
    public IReadOnlyList<RoomRuleGroup> LeftRuleGroups => _ruleColumns.Left;
    public IReadOnlyList<RoomRuleGroup> RightRuleGroups => _ruleColumns.Right;
    public IReadOnlyList<PublicPlayerRow> Team1Players => _team1Players;
    public IReadOnlyList<PublicPlayerRow> Team2Players => _team2Players;
    public IReadOnlyList<PublicPlayerRow> Team1LeftPlayers => _team1LeftPlayers;
    public IReadOnlyList<PublicPlayerRow> Team1RightPlayers => _team1RightPlayers;
    public IReadOnlyList<PublicPlayerRow> Team2LeftPlayers => _team2LeftPlayers;
    public IReadOnlyList<PublicPlayerRow> Team2RightPlayers => _team2RightPlayers;
    public string OtherPlayersText => _otherPlayersText;
    public bool HasOtherPlayers => !string.IsNullOrEmpty(_otherPlayersText);
    public bool HasPlayerList => _team1Players.Count > 0 || _team2Players.Count > 0 || !string.IsNullOrEmpty(_otherPlayersText);
    public string EmptyPlayersText => T("公共目录未提供玩家名单。");
    public string ParametersTitle => T("房间参数");
    public string ParametersSource => T("来自 TONGA 公共目录");
    public string MapLabel => T("地图");
    public string ModeLabel => T("游戏模式");
    public string MaxPlayersLabel => T("最大玩家数");
    public string TicketCountLabel => T("兵力值");
    public string RoundTimeLabel => T("回合时间");
    public string TickRateLabel => T("刷新率");
    public string DisablePreRoundLabel => T("禁用准备阶段");
    public string ProxyLabel => T("使用代理");
    public string RegionLabel => T("地区");
    public string MapPreviewName => _server is null || string.IsNullOrWhiteSpace(_server.MapName)
        ? "—"
        : MapCatalog.DisplayName(_server.MapName);
    public string MapPreviewCode => _server is null ? string.Empty : MapCatalog.LastSegment(_server.MapName);
    public ImageSource? MapThumbnail
    {
        get => _mapThumbnail;
        private set
        {
            if (ReferenceEquals(_mapThumbnail, value))
                return;
            _mapThumbnail = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasMapThumbnail));
        }
    }
    public bool HasMapThumbnail => _mapThumbnail is not null;
    public string JoinLabel => T("参战");
    public string SpectateLabel => T("观战");
    public string ExitLabel => T("退出房间");
    public string ActionTitle => IsJoinedCurrent ? T("当前对局") : T("加入前确认");
    public string ActionHint
    {
        get
        {
            if (IsJoinedCurrent)
                return F("已向房间 #{0} 发送请求；连接结果请查看游戏或控制台。", _server?.Id ?? 0);
            if (IsOtherJoined)
                return T("已有其他房间的加入请求，请先退出。");
            return T("使用当前公共目录地址连接；房间设有密码时，会在参战前询问。");
        }
    }
    public string JoinStateBadgeText
    {
        get
        {
            var joined = Context.JoinedRoom.Current;
            if (joined is null || _server is null || joined.RoomId != _server.Id)
                return string.Empty;
            return joined.State switch
            {
                JoinedRoomState.Joining => T("正在加入"),
                JoinedRoomState.Leaving => T("正在退出"),
                _ => joined.Spectator ? T("已发送观战请求") : T("已发送加入请求")
            };
        }
    }
    public bool ShowJoinStateBadge => IsJoinedCurrent;
    public bool IsJoinedCurrent
    {
        get
        {
            var joined = Context.JoinedRoom.Current;
            return joined is not null && _server is not null && joined.RoomId == _server.Id;
        }
    }
    public bool IsOtherJoined
    {
        get
        {
            var joined = Context.JoinedRoom.Current;
            var same = joined is not null && _server is not null && joined.RoomId == _server.Id;
            return (joined is not null && !same) || Context.LanJoinedRoom.Current is not null;
        }
    }
    public bool ShowJoinButtons => !IsJoinedCurrent;
    public bool CanJoin => _server is not null && !_unavailable && !_joining && !IsJoinedCurrent && !IsOtherJoined &&
                            Context.IsRconAuthenticated;
    public bool CanExit => IsJoinedCurrent && Context.JoinedRoom.Current?.State == JoinedRoomState.JoinRequested;
    public string DetailStatusText => _detailStatusSource.Length == 0 ? string.Empty :
        _detailStatusArgs.Length == 0 ? T(_detailStatusSource) : F(_detailStatusSource, _detailStatusArgs);
    public bool HasDetailStatus => _detailStatusSource.Length > 0;
    public RuntimeStatusSeverity DetailStatusSeverity => _detailStatusSeverity;
    public bool IsLoading => _loading;
    public string CapacityBadgeText
    {
        get
        {
            if (_server is null) return string.Empty;
            return _server.MaxPlayers > 0 && _server.CurrentPlayers >= _server.MaxPlayers ? T("已满") : T("可加入");
        }
    }
    public string FlagsBadgeText
    {
        get
        {
            if (_server is null) return string.Empty;
            var parts = new List<string> { _server.Password ? T("有密码") : T("无密码") };
            parts.Add(_server.IsModded ? T("已安装 Mod") : T("未安装 Mod"));
            return string.Join(" · ", parts);
        }
    }

    public override async void OnActivated()
    {
        base.OnActivated();
        _active = true;
        LoadFromContext();
        _ = UpdateMapThumbnailAsync(_server?.MapName);
        StartRefreshLoop();
        await RefreshDetailAsync().ConfigureAwait(true);
    }

    public override void OnDeactivated()
    {
        _active = false;
        StopRefreshLoop();
        base.OnDeactivated();
    }

    public override void OnFeatureAccessChanged(bool granted)
    {
        if (!granted)
        {
            StopRefreshLoop();
            CancelLoad();
            SetLoading(false);
        }
    }

    private void LoadFromContext()
    {
        var current = Context.OnlineDetail.Current;
        if (current is null)
        {
            CancelLoad();
            SetLoading(false);
            _server = null;
            _shownRoomId = 0;
            _unavailable = false;
            RebuildDisplays();
            _ = UpdateMapThumbnailAsync(null);
            RaiseAllPropertiesChanged();
            RaiseCommandStates();
            return;
        }
        if (_server is null || current.Id != _server.Id)
        {
            CancelLoad();
            SetLoading(false);
            _shownRoomId = current.Id;
            _unavailable = false;
            _server = current;
            _detailStatusSource = string.Empty;
            RebuildDisplays();
            _ = UpdateMapThumbnailAsync(current.MapName);
            RaiseAllPropertiesChanged();
            RaiseCommandStates();
        }
    }

    public async Task RefreshDetailAsync()
    {
        var snapshot = _server;
        if (snapshot is null || _loading)
            return;
        SetLoading(true);
        CancelLoad();
        _loadCts = CancellationTokenSource.CreateLinkedTokenSource(Context.Lifetime);
        var roomId = snapshot.Id;
        var version = _detailRequests.Begin(roomId);
        SetDetailStatus("正在读取房间详情...");
        try
        {
            var result = await JoinFlows.RefreshOnlineServerAsync(Context.Api, roomId, _loadCts.Token)
                .ConfigureAwait(true);
            if (!_detailRequests.IsCurrent(version, roomId) || !_active || _server?.Id != roomId)
                return;
            if (result.Status == OnlineServerRefreshStatus.Unavailable)
            {
                _unavailable = true;
                SetDetailStatus("房间已下线。", RuntimeStatusSeverity.Warning);
            }
            else if (result.Status == OnlineServerRefreshStatus.Available && result.Server is not null)
            {
                _unavailable = false;
                ApplyServerDetail(result.Server);
                SetDetailStatus(string.Empty);
            }
            else
            {
                Context.Log.Warn($"Could not refresh online room #{roomId}: {result.Error}");
                SetDetailStatus("无法刷新房间详情，显示上次数据。", RuntimeStatusSeverity.Warning);
                return;
            }
            RaiseAllPropertiesChanged();
            RaiseCommandStates();
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (_detailRequests.IsCurrent(version, roomId))
                SetLoading(false);
        }
    }

    private void ApplyServerDetail(ServerInfo detail)
    {
        _server = detail;
        Context.OnlineDetail.Select(detail);
        Context.JoinedRoom.RefreshDirectoryInfo(detail);
        RebuildDisplays();
        _ = UpdateMapThumbnailAsync(detail.MapName);
    }

    private void RebuildDisplays()
    {
        var server = _server;
        var settings = server?.EffectiveSettings;
        _ruleColumns = RoomRulePresentation.ForPublicSettings(settings);
        var players = server?.EffectivePlayerList;
        if (players is null)
        {
            _team1Players = Array.Empty<PublicPlayerRow>();
            _team2Players = Array.Empty<PublicPlayerRow>();
            _team1LeftPlayers = Array.Empty<PublicPlayerRow>();
            _team1RightPlayers = Array.Empty<PublicPlayerRow>();
            _team2LeftPlayers = Array.Empty<PublicPlayerRow>();
            _team2RightPlayers = Array.Empty<PublicPlayerRow>();
            _otherPlayersText = string.Empty;
            _otherPlayerCount = 0;
        }
        else
        {
            _team1Players = players.Where(player => player.Team == 1)
                .Select(player => new PublicPlayerRow(player.Name)).ToList();
            _team2Players = players.Where(player => player.Team == 2)
                .Select(player => new PublicPlayerRow(player.Name)).ToList();
            (_team1LeftPlayers, _team1RightPlayers) = SplitTeamColumns(_team1Players);
            (_team2LeftPlayers, _team2RightPlayers) = SplitTeamColumns(_team2Players);
            var others = players.Where(player => player.Team != 1 && player.Team != 2)
                .Select(player => player.Name).ToList();
            _otherPlayerCount = others.Count;
            _otherPlayersText = others.Count == 0 ? string.Empty : F("未分队或旁观 {0} 人，{1}", others.Count, string.Join("、", others));
        }
        OnPropertyChanged(nameof(LeftRuleGroups));
        OnPropertyChanged(nameof(RightRuleGroups));
        OnPropertyChanged(nameof(Team1Players));
        OnPropertyChanged(nameof(Team2Players));
        OnPropertyChanged(nameof(Team1LeftPlayers));
        OnPropertyChanged(nameof(Team1RightPlayers));
        OnPropertyChanged(nameof(Team2LeftPlayers));
        OnPropertyChanged(nameof(Team2RightPlayers));
        OnPropertyChanged(nameof(OtherPlayersText));
        OnPropertyChanged(nameof(HasOtherPlayers));
        OnPropertyChanged(nameof(HasPlayerList));
        OnPropertyChanged(nameof(MapPreviewName));
        OnPropertyChanged(nameof(MapPreviewCode));
    }

    private static (IReadOnlyList<PublicPlayerRow> Left, IReadOnlyList<PublicPlayerRow> Right)
        SplitTeamColumns(IReadOnlyList<PublicPlayerRow> players)
    {
        var split = (players.Count + 1) / 2;
        return (players.Take(split).ToArray(), players.Skip(split).ToArray());
    }

    private async Task UpdateMapThumbnailAsync(string? mapName)
    {
        var path = mapName ?? string.Empty;
        if (string.Equals(_thumbnailMap, path, StringComparison.OrdinalIgnoreCase))
            return;
        _thumbnailMap = path;
        MapThumbnail = null;
        if (string.IsNullOrWhiteSpace(path))
            return;

        ImageSource? image = null;
        try
        {
            image = await MapImageCache.GetAsync(path, 320).ConfigureAwait(true);
        }
        catch
        {
        }

        if (!string.Equals(_thumbnailMap, path, StringComparison.OrdinalIgnoreCase))
            return;
        if (image is null)
            _thumbnailMap = string.Empty;
        MapThumbnail = image;
    }

    private async Task JoinAsync(bool spectator)
    {
        var server = _server;
        if (server is null || !CanJoin || _joining)
            return;
        _joining = true;
        RaiseCommandStates();
        try
        {
            var roomId = server.Id;
            CancelLoad();
            _loadCts = CancellationTokenSource.CreateLinkedTokenSource(Context.Lifetime);
            var version = _detailRequests.Begin(roomId);
            SetLoading(true);
            SetDetailStatus("正在确认房间状态...");
            OnlineServerRefreshResult result;
            try
            {
                result = await JoinFlows.RefreshOnlineServerAsync(Context.Api, roomId, _loadCts.Token)
                    .ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            finally
            {
                if (_detailRequests.IsCurrent(version, roomId))
                    SetLoading(false);
            }
            if (!_detailRequests.IsCurrent(version, roomId) || _server is null || _server.Id != roomId)
                return;
            if (result.Status == OnlineServerRefreshStatus.Unavailable)
            {
                _unavailable = true;
                SetDetailStatus("房间已下线。", RuntimeStatusSeverity.Warning);
                RaiseAllPropertiesChanged();
                RaiseCommandStates();
                await Context.Dialogs.ShowMessageAsync("Tonga-Pilot",
                    F("房间 #{0} 当前不可用。", roomId), UserMessageKind.Warning).ConfigureAwait(true);
                return;
            }
            if (result.Status != OnlineServerRefreshStatus.Available || result.Server is null)
            {
                Context.Log.Warn($"Could not verify online room #{roomId} before joining: {result.Error}");
                SetDetailStatus("无法确认房间当前状态，显示上次数据。", RuntimeStatusSeverity.Warning);
                await Context.Dialogs.ShowMessageAsync(T("确认加入"),
                    T("无法确认房间当前状态，请稍后重试。"), UserMessageKind.Warning).ConfigureAwait(true);
                return;
            }

            var fresh = result.Server;
            _unavailable = false;
            ApplyServerDetail(fresh);
            SetDetailStatus(string.Empty);
            RaiseAllPropertiesChanged();
            RaiseCommandStates();

            var password = string.Empty;
            if (fresh.Password)
            {
                var entered = await Context.Dialogs.PromptAsync(T("服务器密码"),
                    F("房间 #{0} 需要密码。请输入服务器密码：", fresh.Id), password: true).ConfigureAwait(true);
                if (entered is null)
                    return;
                password = entered;
            }
            var message = spectator
                ? F("以旁观者加入房间？\n\n#{0} {1}", fresh.Id, fresh.Name)
                : F("加入房间？\n\n#{0} {1}", fresh.Id, fresh.Name);
            if (!await Context.Dialogs.ConfirmAsync(T("确认加入"), message,
                    spectator ? T("观战") : T("参战"), T("取消")).ConfigureAwait(true))
                return;
            await JoinFlows.JoinOnlineAsync(Context, fresh, spectator, password).ConfigureAwait(true);
        }
        finally
        {
            _joining = false;
            OnJoinedChanged(this, EventArgs.Empty);
            RaiseAllPropertiesChanged();
            RaiseCommandStates();
        }
    }

    private async Task ExitAsync()
    {
        if (!CanExit)
            return;
        if (!await Context.Dialogs.ConfirmAsync(T("退出房间"),
                T("确定要退出当前房间吗？\n\nBFV 不会被关闭。"), T("退出房间"), T("取消")).ConfigureAwait(true))
            return;
        await Context.LeaveJoinedRoomAsync().ConfigureAwait(true);
        OnJoinedChanged(this, EventArgs.Empty);
        await RefreshDetailAsync().ConfigureAwait(true);
    }

    private void OnJoinedChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(IsJoinedCurrent));
        OnPropertyChanged(nameof(IsOtherJoined));
        OnPropertyChanged(nameof(ShowJoinButtons));
        OnPropertyChanged(nameof(ShowJoinStateBadge));
        OnPropertyChanged(nameof(JoinStateBadgeText));
        OnPropertyChanged(nameof(ActionTitle));
        OnPropertyChanged(nameof(ActionHint));
        OnPropertyChanged(nameof(CanJoin));
        OnPropertyChanged(nameof(CanExit));
        RaiseCommandStates();
    }

    private void RaiseCommandStates()
    {
        JoinPlayerCommand.RaiseCanExecuteChanged();
        JoinSpectatorCommand.RaiseCanExecuteChanged();
        ExitRoomCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(CanJoin));
        OnPropertyChanged(nameof(CanExit));
    }

    private void SetDetailStatus(string source, RuntimeStatusSeverity severity = RuntimeStatusSeverity.Neutral,
        params object?[] args)
    {
        _detailStatusSource = source;
        _detailStatusArgs = args;
        _detailStatusSeverity = severity;
        OnPropertyChanged(nameof(DetailStatusText));
        OnPropertyChanged(nameof(HasDetailStatus));
        OnPropertyChanged(nameof(DetailStatusSeverity));
    }

    private void StartRefreshLoop()
    {
        StopRefreshLoop();
        _refreshCts = CancellationTokenSource.CreateLinkedTokenSource(Context.Lifetime);
        var token = _refreshCts.Token;
        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
            try
            {
                while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
                    Context.Dispatcher.Post(() => { if (_active) _ = RefreshDetailAsync(); });
            }
            catch (OperationCanceledException)
            {
            }
        }, token);
    }

    private void StopRefreshLoop()
    {
        try { _refreshCts?.Cancel(); } catch { }
        _refreshCts?.Dispose();
        _refreshCts = null;
    }

    private void CancelLoad()
    {
        _detailRequests.Cancel();
        try { _loadCts?.Cancel(); } catch { }
        _loadCts?.Dispose();
        _loadCts = null;
    }

    private void SetLoading(bool loading)
    {
        if (_loading == loading)
            return;
        _loading = loading;
        OnPropertyChanged(nameof(IsLoading));
    }

    protected override void RefreshLocalization()
    {
        RebuildDisplays();
        UpdateDisplayProperties();
    }

    private void UpdateDisplayProperties()
    {
        OnPropertyChanged(nameof(RoomName));
        OnPropertyChanged(nameof(SubtitleText));
        OnPropertyChanged(nameof(MapText));
        OnPropertyChanged(nameof(ModeText));
        OnPropertyChanged(nameof(MaxPlayersText));
        OnPropertyChanged(nameof(TicketCountText));
        OnPropertyChanged(nameof(RoundTimeText));
        OnPropertyChanged(nameof(TickRateText));
        OnPropertyChanged(nameof(DisablePreRoundText));
        OnPropertyChanged(nameof(ProxyText));
        OnPropertyChanged(nameof(RegionText));
        OnPropertyChanged(nameof(MapPreviewName));
        OnPropertyChanged(nameof(MapPreviewCode));
        OnPropertyChanged(nameof(PlayersSummary));
        OnPropertyChanged(nameof(Team1Title));
        OnPropertyChanged(nameof(Team2Title));
        OnPropertyChanged(nameof(ActionTitle));
        OnPropertyChanged(nameof(ActionHint));
        OnPropertyChanged(nameof(JoinStateBadgeText));
        OnPropertyChanged(nameof(CapacityBadgeText));
        OnPropertyChanged(nameof(FlagsBadgeText));
        OnPropertyChanged(nameof(DetailStatusText));
    }

    private void HandleError(Exception ex)
    {
        Context.Log.Error("Online detail command failed: " + ex.Message);
        _ = Context.Dialogs.ShowMessageAsync("Tonga-Pilot", T("操作失败，请稍后重试。"), UserMessageKind.Error);
    }

    public override void Dispose()
    {
        Context.JoinedRoom.Changed -= OnJoinedChanged;
        Context.LanJoinedRoom.Changed -= OnJoinedChanged;
        StopRefreshLoop();
        CancelLoad();
        base.Dispose();
    }
}
