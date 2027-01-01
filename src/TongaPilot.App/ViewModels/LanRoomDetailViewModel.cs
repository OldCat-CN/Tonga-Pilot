using Microsoft.UI.Xaml.Media;
using TongaPilot.Application.Launcher;
using TongaPilot.Application.Mvvm;
using TongaPilot.Application.Presentation;
using TongaPilot.Application.Services;
using TongaPilot.Core;
using TongaPilot.Platform;

namespace TongaPilot.ViewModels;

public sealed class LanRoomDetailViewModel : LocalizedViewModelBase
{
    private LanRoomDetailSnapshot? _snapshot;
    private LanRoom? _room;
    private LanNetworkAdapter? _adapter;
    private LanDirectoryBrowser? _browser;
    private CancellationTokenSource? _pollCts;
    private long _lastRevision = -1;
    private bool _active;
    private bool _resolved;
    private bool _unavailable;
    private bool _joining;
    private DateTime _startedUtc;
    private string _statusSource = string.Empty;
    private object?[] _statusArgs = Array.Empty<object?>();
    private RuntimeStatusSeverity _statusSeverity = RuntimeStatusSeverity.Neutral;
    private string? _lastLoggedError;
    private RoomRuleColumns _ruleColumns = RoomRuleColumns.Empty;
    private ServerSettingsProfile? _broadcastRules;
    private ImageSource? _mapThumbnail;
    private string _thumbnailMap = string.Empty;
    private CancellationTokenSource? _modCheckCts;
    private LanModCheckStatus? _modCheckStatus;
    private ModManifestComparison? _modComparison;
    private bool _modCheckRunning;
    private int _modCheckVersion;

    public LanRoomDetailViewModel(LauncherContext context)
        : base(context, PageIds.LanRoomDetail, "局域网房间详情")
    {
        JoinRoomCommand = new AsyncRelayCommand(JoinAsync, () => CanJoin, HandleError);
        ExitRoomCommand = new AsyncRelayCommand(ExitAsync, () => CanExit, HandleError);
        CopyShareCodeCommand = new AsyncRelayCommand(CopyShareCodeAsync, () => _room is not null, HandleError);
        CheckModCommand = new AsyncRelayCommand(RefreshModCheckAsync, () => _room is not null && !_modCheckRunning, HandleError);
        ModCheckActionCommand = new AsyncRelayCommand(ModCheckActionAsync, () => _room is not null && !_modCheckRunning, HandleError);
        Context.LanJoinedRoom.Changed += OnJoinedChanged;
        Context.JoinedRoom.Changed += OnJoinedChanged;
    }

    public AsyncRelayCommand JoinRoomCommand { get; }
    public AsyncRelayCommand ExitRoomCommand { get; }
    public AsyncRelayCommand CopyShareCodeCommand { get; }
    public AsyncRelayCommand CheckModCommand { get; }
    public AsyncRelayCommand ModCheckActionCommand { get; }
    public Func<string, Task>? NavigateRequested { get; set; }
    public bool HasSnapshot => _room is not null;
    public bool Unavailable => _unavailable;
    public string EmptyText => T("请先从局域网房间列表选择一个房间。");
    public string StatusText => _statusSource.Length == 0 ? string.Empty :
        _statusArgs.Length == 0 ? T(_statusSource) : F(_statusSource, _statusArgs);
    public bool HasStatus => _statusSource.Length > 0;
    public RuntimeStatusSeverity StatusSeverity => _statusSeverity;
    public string RoomName => _room?.Label ?? "—";
    public string SubtitleText => _room is null ? EmptyText :
        $"{MapCatalog.DisplayName(_room.Presence.Level)} · {MapCatalog.ModeDisplayName(_room.Presence.Mode)} · {PlayersText}";
    public string ParametersTitle => T("房间参数");
    public string ParametersSource => T("来自局域网广播");
    public string BroadcastTitle => T("广播信息");
    public string BroadcastSource => T("来自房主的 LL1 广播");
    public string RulesHeader => T("服务器规则");
    public string RulesSource => T("来自房主的局域网规则广播；—— 表示未广播");
    public IReadOnlyList<RoomRuleGroup> LeftRuleGroups => _ruleColumns.Left;
    public IReadOnlyList<RoomRuleGroup> RightRuleGroups => _ruleColumns.Right;
    public string SourceFooter => "LL1 V3";
    public string MapLabel => T("地图");
    public string ModeLabel => T("游戏模式");
    public string PlayersLabel => T("玩家");
    public string MaxPlayersLabel => T("最大玩家数");
    public string TickRateLabel => T("刷新率");
    public string PasswordLabel => T("房间密码");
    public string SpectatorLabel => T("允许旁观");
    public string RoomIdLabel => T("房间 ID");
    public string HostAddressLabel => T("主机地址");
    public string ShareCodeLabel => T("查房码");
    public string AdapterLabel => T("局域网网卡");
    public string FirstSeenLabel => T("首次发现");
    public string FirstLatencyLabel => T("首次延迟");
    public string CopyShareCodeLabel => T("复制查房码");
    public string JoinLabel => T("加入房间");
    public string ExitLabel => T("退出房间");
    public string ModCheckTitle => T("MOD 校验");
    public string ModCheckStatusText
    {
        get
        {
            if (_room is null)
                return T("等待读取房间信息");
            if (_modCheckRunning)
                return T("正在核对房主的 MOD…");
            return _modCheckStatus switch
            {
                LanModCheckStatus.Compatible => T("与房主一致"),
                LanModCheckStatus.Incompatible => T("与房主不一致"),
                LanModCheckStatus.LocalUnknown => T("无法核验本次启动的 MOD"),
                LanModCheckStatus.HostUnavailable => T("房主未提供 MOD 校验"),
                LanModCheckStatus.HostUnsupported => T("无法连接房主的 MOD 校验"),
                LanModCheckStatus.Failed => T("读取房主 MOD 清单失败"),
                _ => T("尚未核对 MOD")
            };
        }
    }
    public string ModCheckDetailText
    {
        get
        {
            if (_room is null)
                return string.Empty;
            if (_modCheckRunning)
                return T("比较本次启动实际加载的内容和加载顺序。");
            return _modCheckStatus switch
            {
                LanModCheckStatus.Compatible => F("已加载 {0} 个 MOD · 内容与顺序一致", LocalModCount()),
                LanModCheckStatus.Incompatible => ModMismatchSummary(),
                LanModCheckStatus.LocalUnknown => T("请通过本启动器重新启动游戏并加载 MOD 后再试。"),
                LanModCheckStatus.HostUnavailable => T("房主当前无法提供本次启动的 MOD 清单。"),
                LanModCheckStatus.HostUnsupported => T("房主需要使用支持 MOD 校验的同一版本 Tonga-Pilot。"),
                LanModCheckStatus.Failed => T("请稍后重新检查。"),
                _ => T("正在准备…")
            };
        }
    }
    public RuntimeStatusSeverity ModCheckSeverity
    {
        get
        {
            if (_modCheckRunning || _modCheckStatus is null)
                return RuntimeStatusSeverity.Info;
            return _modCheckStatus.Value switch
            {
                LanModCheckStatus.Compatible => RuntimeStatusSeverity.Success,
                LanModCheckStatus.Incompatible => RuntimeStatusSeverity.Error,
                _ => RuntimeStatusSeverity.Warning
            };
        }
    }
    public string ModCheckActionText => _modCheckRunning
        ? T("核对中…")
        : _modComparison is not null
            ? T("MOD 清单")
            : T("重新检查");
    public string CapacityBadgeText => _room is null ? string.Empty :
        !_room.Presence.PlayersKnown ? T("人数未知") :
        _room.Presence.IsFull ? T("已满") : T("可加入");
    public string FlagsBadgeText => _room is null ? string.Empty :
        _room.Presence.PasswordRequired ? T("有密码") : T("无密码");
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
    public string MapPreviewName => _room is null || string.IsNullOrWhiteSpace(_room.Presence.Level)
        ? "—"
        : MapCatalog.DisplayName(_room.Presence.Level);
    public string MapPreviewCode => _room is null ? string.Empty : MapCatalog.LastSegment(_room.Presence.Level);
    public string MapText
    {
        get
        {
            if (_room is null) return "—";
            var level = _room.Presence.Level;
            return string.IsNullOrWhiteSpace(level) ? T("房间未广播") :
                $"{MapCatalog.DisplayName(level)} · {MapCatalog.LastSegment(level)}";
        }
    }
    public string ModeText
    {
        get
        {
            if (_room is null) return "—";
            var mode = _room.Presence.Mode;
            return string.IsNullOrWhiteSpace(mode) ? T("房间未广播") :
                $"{MapCatalog.ModeDisplayName(mode)} · {mode}";
        }
    }
    public string PlayersText => _room is null ? "—" :
        !_room.Presence.PlayersKnown ? T("人数未知") :
        _room.Presence.MaxPlayers > 0 ? $"{_room.Presence.CurrentPlayers}/{_room.Presence.MaxPlayers}" :
        _room.Presence.CurrentPlayers.ToString();
    public string MaxPlayersText => _room is null ? "—" :
        _room.Presence.MaxPlayers > 0 ? _room.Presence.MaxPlayers.ToString() : T("房间未广播");
    public string TickRateText => _room is null ? "—" :
        ServerRefreshRate.GetDisplayHertz(_room.Presence.TickRate) is int hz ? $"{hz} Hz" : T("房间未广播");
    public string PasswordText => _room is null ? "—" : _room.Presence.PasswordRequired ? T("有密码") : T("无密码");
    public string SpectatorText => _room is null ? "—" : _room.Presence.SpectatorAllowed ? T("允许旁观") : T("不允许旁观");
    public string RoomIdText => _room?.Id ?? "—";
    public string HostAddressText => _room is null ? "—" : $"{_room.Host}:{_room.GamePort}";
    public string ShareCodeText => _room?.ShareCode ?? "—";
    public string AdapterText => _snapshot?.Adapter.DisplayName ?? "—";
    public string FirstSeenText => _snapshot is null ? "—" :
        F("首次发现 {0:HH:mm:ss}", _snapshot.Discovered.FirstSeenUtc.ToLocalTime());
    public string FirstLatencyText => _snapshot is null ? "—" :
        ServerLatencyPresentation.Format(_snapshot.Discovered.LatencyMs).Text;
    public string BroadcastNote => T("局域网广播提供房间参数与启动器规则快照；玩家名单和地区不通过 LL1 提供。");
    public string ActionTitle => IsJoinedCurrent ? T("当前对局") : T("加入前确认");
    public string ActionHint
    {
        get
        {
            if (IsJoinedCurrent)
                return F("已向局域网房间 {0} 发送请求；连接结果请查看游戏或控制台。", _room?.Label ?? string.Empty);
            if (_unavailable)
                return T("房间已下线或暂时无法发现。");
            if (IsOtherJoined)
                return T("已有其他房间的加入请求，请先退出。");
            if (_modCheckRunning)
                return T("正在核对房主的 MOD，完成后才能加入。");
            if (_modCheckStatus == LanModCheckStatus.Incompatible)
                return T("MOD 与房主不一致，请调整并重新启动游戏。");
            if (_modCheckStatus != LanModCheckStatus.Compatible)
                return T("无法完成 MOD 校验，不能加入房间。");
            return T("MOD 校验通过；房间设有密码时，会在加入前询问。");
        }
    }
    public string JoinStateBadgeText
    {
        get
        {
            var joined = Context.LanJoinedRoom.Current;
            if (joined is null || !IsJoinedCurrent)
                return string.Empty;
            return joined.State switch
            {
                LanJoinedRoomState.Joining => T("正在加入"),
                LanJoinedRoomState.Leaving => T("正在退出"),
                _ => T("已发送加入请求")
            };
        }
    }
    public bool ShowJoinStateBadge => IsJoinedCurrent;
    public bool IsJoinedCurrent
    {
        get
        {
            var joined = Context.LanJoinedRoom.Current;
            return joined is not null && _room is not null &&
                   string.Equals(joined.RoomId, _room.Id, StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(joined.EndpointIp, _room.Host.ToString(), StringComparison.Ordinal);
        }
    }
    public bool IsOtherJoined
    {
        get
        {
            var joined = Context.LanJoinedRoom.Current;
            var same = joined is not null && _room is not null &&
                       string.Equals(joined.RoomId, _room.Id, StringComparison.OrdinalIgnoreCase) &&
                       string.Equals(joined.EndpointIp, _room.Host.ToString(), StringComparison.Ordinal);
            return (joined is not null && !same) || Context.JoinedRoom.Current is not null;
        }
    }
    public bool ShowJoinButton => !IsJoinedCurrent;
    public bool CanJoin => _room is not null && _adapter is not null && _room.IsDirectJoinable &&
                           !_unavailable && !_joining && !_modCheckRunning &&
                           _modCheckStatus == LanModCheckStatus.Compatible &&
                           !IsJoinedCurrent && !IsOtherJoined && Context.IsRconAuthenticated;
    public bool CanExit => IsJoinedCurrent && Context.LanJoinedRoom.Current?.State == LanJoinedRoomState.JoinRequested;

    public override async void OnActivated()
    {
        base.OnActivated();
        _active = true;
        var snapshot = Context.LanDetail.Current;
        if (snapshot is null)
        {
            _snapshot = null;
            _room = null;
            _adapter = null;
            ResetModCheck();
            RefreshBroadcastRules();
            _ = UpdateMapThumbnailAsync(null);
            RaiseAllPropertiesChanged();
            RaiseCommandStates();
            return;
        }
        _snapshot = snapshot;
        _room = snapshot.Discovered.Room;
        _adapter = snapshot.Adapter;
        _unavailable = false;
        RefreshBroadcastRules();
        _ = UpdateMapThumbnailAsync(_room.Presence.Level);
        StartRefresh();
        RaiseAllPropertiesChanged();
        RaiseCommandStates();
        await RefreshModCheckAsync().ConfigureAwait(true);
    }

    public override void OnDeactivated()
    {
        _active = false;
        StopRefresh();
        CancelModCheck();
        base.OnDeactivated();
    }

    public override void OnFeatureAccessChanged(bool granted)
    {
        if (!granted)
        {
            _active = false;
            _joining = false;
            StopRefresh();
            ResetModCheck();
            OnJoinedChanged(this, EventArgs.Empty);
        }
    }

    private void StartRefresh()
    {
        StopRefresh();
        if (_room is null || _adapter is null)
            return;
        _resolved = false;
        _startedUtc = DateTime.UtcNow;
        _lastRevision = -1;
        _lastLoggedError = null;
        SetStatus("正在刷新房间信息...", RuntimeStatusSeverity.Neutral);
        _browser = new LanDirectoryBrowser(_adapter, _room.Host, _room.Id);
        try
        {
            _browser.Start();
        }
        catch (Exception ex)
        {
            Context.Log.Warn("Could not start LAN detail discovery: " + ex.Message);
            SetStatus("无法刷新房间信息，显示列表选择时的数据。", RuntimeStatusSeverity.Warning);
            _browser.Dispose();
            _browser = null;
            return;
        }
        _pollCts = CancellationTokenSource.CreateLinkedTokenSource(Context.Lifetime);
        var token = _pollCts.Token;
        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
            try
            {
                while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
                    Context.Dispatcher.Post(() => { if (_active) PollBrowser(); });
            }
            catch (OperationCanceledException)
            {
            }
        }, token);
    }

    private void PollBrowser()
    {
        var browser = _browser;
        if (browser is null || _room is null)
            return;
        var revision = browser.Revision;
        if (revision != _lastRevision)
        {
            _lastRevision = revision;
            var found = browser.GetRooms().FirstOrDefault(discovered =>
                string.Equals(discovered.Room.Id, _room.Id, StringComparison.OrdinalIgnoreCase) &&
                discovered.Room.Host.Equals(_room.Host));
            if (found is not null)
            {
                Context.LanDetail.Refresh(found);
                _snapshot = Context.LanDetail.Current;
                _room = found.Room;
                _unavailable = false;
                _resolved = true;
                RefreshBroadcastRules();
                _ = UpdateMapThumbnailAsync(_room.Presence.Level);
                Context.LanJoinedRoom.RefreshRoomInfo(found.Room);
                SetStatus(string.Empty);
                RaiseAllPropertiesChanged();
                RaiseCommandStates();
            }
            else if (_resolved)
            {
                MarkUnavailable();
                return;
            }
        }
        var error = browser.LastError;
        if (!string.IsNullOrEmpty(error) && !string.Equals(error, _lastLoggedError, StringComparison.Ordinal))
        {
            _lastLoggedError = error;
            Context.Log.Warn("LAN detail refresh failed: " + error);
            SetStatus("无法刷新房间信息，显示上次数据。", RuntimeStatusSeverity.Warning);
        }
        if (!_resolved && (DateTime.UtcNow - _startedUtc).TotalSeconds >= 5)
            MarkUnavailable();
    }

    private void RefreshBroadcastRules()
    {
        _broadcastRules = LanRoomRuleCodec.TryDecode(_room?.Presence.RulesToken, out var rules)
            ? rules
            : null;
        _ruleColumns = RoomRulePresentation.ForProfile(_broadcastRules);
        OnPropertyChanged(nameof(LeftRuleGroups));
        OnPropertyChanged(nameof(RightRuleGroups));
    }

    private async Task ModCheckActionAsync()
    {
        if (_modComparison is not null)
        {
            await OpenLanModListAsync().ConfigureAwait(true);
            return;
        }

        await RefreshModCheckAsync().ConfigureAwait(true);
    }

    private async Task RefreshModCheckAsync()
    {
        var room = _room;
        var adapter = _adapter;
        if (room is null || adapter is null || !_active)
            return;

        CancelModCheck();
        var version = _modCheckVersion;
        var cts = CancellationTokenSource.CreateLinkedTokenSource(Context.Lifetime);
        _modCheckCts = cts;
        _modCheckRunning = true;
        RaiseModCheckProperties();
        RaiseCommandStates();
        try
        {
            var result = await Context.LanModVerification
                .CheckAsync(adapter, room, cts.Token)
                .ConfigureAwait(true);
            if (version != _modCheckVersion || !_active)
                return;
            ApplyModCheckResult(result);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (version != _modCheckVersion)
                return;
            Context.Log.Warn("Could not verify the LAN host MOD manifest: " + ex.Message);
            _modCheckStatus = LanModCheckStatus.Failed;
            _modComparison = null;
            RaiseModCheckProperties();
        }
        finally
        {
            if (version == _modCheckVersion)
            {
                _modCheckRunning = false;
                RaiseModCheckProperties();
                RaiseCommandStates();
            }
        }
    }

    private void ApplyModCheckResult(LanModCheckResult result)
    {
        _modCheckStatus = result.Status;
        _modComparison = result.Comparison;
        if (_room is not null)
        {
            Context.ModViewNavigation.SetLanModList(new LanModListRequest(
                _room.Id,
                _room.Label,
                result.Status,
                result.Comparison,
                result.Policy,
                DateTimeOffset.UtcNow,
                result.Error));
        }
        RaiseModCheckProperties();
        RaiseCommandStates();
    }

    private async Task OpenLanModListAsync()
    {
        if (_modComparison is null || _room is null)
            return;
        Context.ModViewNavigation.SetLanModList(new LanModListRequest(
            _room.Id,
            _room.Label,
            _modCheckStatus ?? LanModCheckStatus.Incompatible,
            _modComparison,
            _modComparison.Policy,
            DateTimeOffset.UtcNow));
        if (NavigateRequested is null)
        {
            Context.Log.Warn("Could not open the LAN MOD list: navigation from the room detail page is not wired.");
            return;
        }
        await NavigateRequested(PageIds.LanModList).ConfigureAwait(true);
    }

    private int LocalModCount() =>
        _modComparison?.Rows.Count(row => row.Local is not null)
        ?? Context.ModLaunch.Current?.Count
        ?? 0;

    private string ModMismatchSummary()
    {
        if (_modComparison is null || _modComparison.IsMatch)
            return string.Empty;

        var parts = new List<string>();
        AddCount(ModMatchKind.VersionMismatch, T("版本不一致"));
        AddCount(ModMatchKind.ContentMismatch, T("内容不一致"));
        AddCount(ModMatchKind.Missing, T("缺少"));
        AddCount(ModMatchKind.Extra, T("多出"));
        if (_modComparison.Policy == ModOrderPolicy.RequireSameOrder)
            AddCount(ModMatchKind.OrderMismatch, T("顺序不一致"));
        return string.Join(" · ", parts);

        void AddCount(ModMatchKind kind, string label)
        {
            var count = _modComparison.CountOf(kind);
            if (count > 0)
                parts.Add(F("{0} {1}", label, count));
        }
    }

    private void RaiseModCheckProperties()
    {
        OnPropertyChanged(nameof(ModCheckStatusText));
        OnPropertyChanged(nameof(ModCheckDetailText));
        OnPropertyChanged(nameof(ModCheckSeverity));
        OnPropertyChanged(nameof(ModCheckActionText));
        OnPropertyChanged(nameof(ActionHint));
    }

    private void CancelModCheck()
    {
        _modCheckVersion++;
        try { _modCheckCts?.Cancel(); } catch { }
        _modCheckCts?.Dispose();
        _modCheckCts = null;
        _modCheckRunning = false;
    }

    private void ResetModCheck()
    {
        CancelModCheck();
        _modCheckStatus = null;
        _modComparison = null;
        Context.ModViewNavigation.ClearLanModList(_room?.Id);
        RaiseModCheckProperties();
        RaiseCommandStates();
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

    private void MarkUnavailable()
    {
        if (_unavailable)
            return;
        _unavailable = true;
        SetStatus("房间已下线或暂时无法发现。", RuntimeStatusSeverity.Warning);
        RaiseAllPropertiesChanged();
        RaiseCommandStates();
    }

    private void StopRefresh()
    {
        try { _pollCts?.Cancel(); } catch { }
        _pollCts?.Dispose();
        _pollCts = null;
        try { _browser?.Dispose(); } catch { }
        _browser = null;
    }

    private async Task JoinAsync()
    {
        var room = _room;
        if (room is null || !CanJoin)
            return;
        if (!room.IsDirectJoinable)
        {
            await Context.Dialogs.ShowMessageAsync(T("加入局域网房间"),
                T("该房间当前不可直接加入。"), UserMessageKind.Information).ConfigureAwait(true);
            return;
        }
        if (IsOtherJoined)
        {
            await Context.Dialogs.ShowMessageAsync(T("加入局域网房间"), T("请先退出当前房间。"),
                UserMessageKind.Information).ConfigureAwait(true);
            return;
        }
        var password = string.Empty;
        if (room.Presence.PasswordRequired)
        {
            var entered = await Context.Dialogs.PromptAsync(T("局域网房间密码"),
                T("输入加入密码（无密码可留空）："), password: true).ConfigureAwait(true);
            if (entered is null)
                return;
            password = entered;
        }
        if (!await Context.Dialogs.ConfirmAsync(T("加入局域网房间"),
                F("加入局域网房间？\n\n{0}\n{1}:{2}", room.Label, room.Host, room.GamePort),
                T("加入房间"), T("取消")).ConfigureAwait(true))
            return;
        _joining = true;
        RaiseCommandStates();
        try
        {
            if (_adapter is null)
                return;
            SetStatus("正在核对 MOD 并请求房主确认...", RuntimeStatusSeverity.Info);
            var joinCheck = await Context.LanModVerification
                .VerifyJoinAsync(_adapter, room, Context.Lifetime)
                .ConfigureAwait(true);
            ApplyModCheckResult(joinCheck.Check);
            if (joinCheck.Status != LanModJoinCheckStatus.Accepted)
            {
                if (joinCheck.Status == LanModJoinCheckStatus.Incompatible)
                {
                    SetStatus("房主清单已变化，MOD 不一致，未发送加入请求。", RuntimeStatusSeverity.Warning);
                    await OpenLanModListAsync().ConfigureAwait(true);
                }
                else if (joinCheck.Status == LanModJoinCheckStatus.Rejected)
                {
                    await RefreshModCheckAsync().ConfigureAwait(true);
                    SetStatus("房主拒绝了本次加入核对，请重新检查 MOD 清单。", RuntimeStatusSeverity.Warning);
                }
                else if (joinCheck.Status != LanModJoinCheckStatus.Canceled)
                {
                    SetStatus("未能完成 MOD 校验，未发送加入请求。", RuntimeStatusSeverity.Warning);
                    await Context.Dialogs.ShowMessageAsync(T("MOD 校验"),
                        $"{ModCheckStatusText}。{ModCheckDetailText}", UserMessageKind.Warning).ConfigureAwait(true);
                }

                return;
            }

            SetStatus("MOD 校验通过，正在发送加入请求...", RuntimeStatusSeverity.Success);
            await JoinFlows.JoinLanAsync(Context, room, password).ConfigureAwait(true);
        }
        finally
        {
            _joining = false;
            OnJoinedChanged(this, EventArgs.Empty);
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
    }

    private async Task CopyShareCodeAsync()
    {
        if (_room is null)
            return;
        try
        {
            await Context.Dialogs.CopyTextAsync(_room.ShareCode).ConfigureAwait(true);
            Context.Log.Info($"Copied LAN share code for room {_room.Id}.");
        }
        catch (Exception ex)
        {
            Context.Log.Warn("Could not copy LAN share code: " + ex.Message);
        }
    }

    private void OnJoinedChanged(object? sender, EventArgs e) => RaiseJoinedState();

    private void RaiseJoinedState()
    {
        OnPropertyChanged(nameof(IsJoinedCurrent));
        OnPropertyChanged(nameof(IsOtherJoined));
        OnPropertyChanged(nameof(ShowJoinButton));
        OnPropertyChanged(nameof(ShowJoinStateBadge));
        OnPropertyChanged(nameof(JoinStateBadgeText));
        OnPropertyChanged(nameof(ActionTitle));
        OnPropertyChanged(nameof(ActionHint));
        RaiseCommandStates();
    }

    private void RaiseCommandStates()
    {
        JoinRoomCommand.RaiseCanExecuteChanged();
        ExitRoomCommand.RaiseCanExecuteChanged();
        CopyShareCodeCommand.RaiseCanExecuteChanged();
        CheckModCommand.RaiseCanExecuteChanged();
        ModCheckActionCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(CanJoin));
        OnPropertyChanged(nameof(CanExit));
        OnPropertyChanged(nameof(Unavailable));
        OnPropertyChanged(nameof(HasSnapshot));
    }

    private void SetStatus(string source, RuntimeStatusSeverity severity = RuntimeStatusSeverity.Neutral,
        params object?[] args)
    {
        _statusSource = source;
        _statusArgs = args;
        _statusSeverity = severity;
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(HasStatus));
        OnPropertyChanged(nameof(StatusSeverity));
    }

    private void HandleError(Exception ex)
    {
        Context.Log.Error("LAN detail command failed: " + ex.Message);
        _ = Context.Dialogs.ShowMessageAsync("Tonga-Pilot", T("操作失败，请稍后重试。"), UserMessageKind.Error);
    }

    protected override void RefreshLocalization()
    {
        RefreshBroadcastRules();
        RaiseModCheckProperties();
    }

    public override void Dispose()
    {
        Context.LanJoinedRoom.Changed -= OnJoinedChanged;
        Context.JoinedRoom.Changed -= OnJoinedChanged;
        StopRefresh();
        CancelModCheck();
        base.Dispose();
    }
}
