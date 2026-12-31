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
    private ModOrderPolicy _modPolicy = ModOrderPolicy.RequireSameOrder;
    private IReadOnlyList<LanModDiffRowViewModel> _modRows = Array.Empty<LanModDiffRowViewModel>();
    private bool _modCheckRunning;
    private bool _isModDiffOpen;
    private int _modCheckVersion;

    public LanRoomDetailViewModel(LauncherContext context)
        : base(context, PageIds.LanRoomDetail, "局域网房间详情")
    {
        JoinRoomCommand = new AsyncRelayCommand(JoinAsync, () => CanJoin, HandleError);
        ExitRoomCommand = new AsyncRelayCommand(ExitAsync, () => CanExit, HandleError);
        CopyShareCodeCommand = new AsyncRelayCommand(CopyShareCodeAsync, () => _room is not null, HandleError);
        CheckModCommand = new AsyncRelayCommand(RefreshModCheckAsync, () => _room is not null && !_modCheckRunning, HandleError);
        ModCheckActionCommand = new AsyncRelayCommand(ModCheckActionAsync, () => _room is not null && !_modCheckRunning, HandleError);
        CloseModDiffCommand = new RelayCommand(() => SetModDiffOpen(false));
        CopyHostModListCommand = new AsyncRelayCommand(CopyHostModListAsync, () => CanCopyHostModList, HandleError);
        GoToModsCommand = new AsyncRelayCommand(GoToModsAsync, () => CanGoToMods, HandleError);
        Context.LanJoinedRoom.Changed += OnJoinedChanged;
        Context.JoinedRoom.Changed += OnJoinedChanged;
    }

    public AsyncRelayCommand JoinRoomCommand { get; }
    public AsyncRelayCommand ExitRoomCommand { get; }
    public AsyncRelayCommand CopyShareCodeCommand { get; }
    public AsyncRelayCommand CheckModCommand { get; }
    public AsyncRelayCommand ModCheckActionCommand { get; }
    public RelayCommand CloseModDiffCommand { get; }
    public AsyncRelayCommand CopyHostModListCommand { get; }
    public AsyncRelayCommand GoToModsCommand { get; }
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
            ? (_modCheckStatus == LanModCheckStatus.Compatible ? T("查看清单") : T("查看差异"))
            : T("重新检查");
    public bool HasModRows => _modRows.Count > 0;
    public bool IsModDiffOpen => _isModDiffOpen;
    public IReadOnlyList<LanModDiffRowViewModel> ModDiffRows => _modRows;
    public string ModDiffTitle => _modCheckStatus == LanModCheckStatus.Compatible
        ? T("MOD 校验结果")
        : T("无法加入：MOD 与房主不一致");
    public string ModDiffSubtitle
    {
        get
        {
            if (_modComparison is null)
                return string.Empty;
            var hostCount = _modComparison.Rows.Count(row => row.Host is not null);
            var localCount = _modComparison.Rows.Count(row => row.Local is not null);
            return F("房主本次启动使用 {0} 个 MOD，本机使用 {1} 个。比较实际加载的内容和加载顺序。",
                hostCount, localCount);
        }
    }
    public string ModDiffSummaryText => ModMismatchSummary();
    public string ModDiffEmptyText => T("房主和本机本次启动均未加载 MOD，内容与顺序一致。");
    public string ModDiffNoteText => T("内容和加载顺序都必须与房主一致。版本号只用于解释差异；版本号相同但内容哈希不同也不能加入。短哈希只用于界面显示，比较时使用完整 SHA-256。");
    public string ModDiffActionNote => T("调整 MOD 需要重新安装并重新启动 Battlefield V。");
    public string ModDiffResultHeader => T("结果");
    public string ModDiffHostHeader => T("房主");
    public string ModDiffLocalHeader => T("本机");
    public string ModDiffCloseLabel => T("关闭");
    public string ModDiffRecheckLabel => T("重新检查");
    public string ModDiffCopyHostLabel => T("复制房主清单");
    public string ModDiffGoToModsLabel => T("关闭游戏并前往 MOD 管理");
    public string ModDiffCloseAccessibleName => T("关闭 MOD 校验结果");
    public bool CanCopyHostModList => _modComparison is not null &&
                                      _modCheckStatus is LanModCheckStatus.Compatible or LanModCheckStatus.Incompatible;
    public bool CanGoToMods => _modCheckStatus == LanModCheckStatus.Incompatible;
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
            SetModDiffOpen(true);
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
            _modRows = Array.Empty<LanModDiffRowViewModel>();
            SetModDiffOpen(false);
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
        _modPolicy = result.Policy;
        _modRows = BuildModRows(result.Comparison);
        if (result.Comparison is null)
            SetModDiffOpen(false);
        RaiseModCheckProperties();
        RaiseCommandStates();
    }

    private IReadOnlyList<LanModDiffRowViewModel> BuildModRows(ModManifestComparison? comparison)
    {
        if (comparison is null)
            return Array.Empty<LanModDiffRowViewModel>();

        return comparison.Rows
            .OrderBy(row => ModRowPriority(row.Kind))
            .ThenBy(row => row.Host?.Title ?? row.Local?.Title ?? string.Empty, StringComparer.CurrentCultureIgnoreCase)
            .Select(row =>
            {
                var host = row.Host;
                var local = row.Local;
                var title = host?.Title ?? local?.Title;
                var author = host?.Author ?? local?.Author;
                return new LanModDiffRowViewModel(
                    ModKindLabel(row.Kind),
                    ModKindSubtitle(row.Kind),
                    ModKindSeverity(row.Kind),
                    string.IsNullOrWhiteSpace(title) ? T("未命名 MOD") : title,
                    string.IsNullOrWhiteSpace(author) ? T("未知作者") : author,
                    EntryVersion(host),
                    EntryVersion(local),
                    EntryShortHash(host),
                    EntryShortHash(local),
                    EntryHashTip(host),
                    EntryHashTip(local));
            })
            .ToArray();
    }

    private static int ModRowPriority(ModMatchKind kind) => kind switch
    {
        ModMatchKind.VersionMismatch => 0,
        ModMatchKind.ContentMismatch => 1,
        ModMatchKind.Missing => 2,
        ModMatchKind.Extra => 3,
        ModMatchKind.OrderMismatch => 4,
        _ => 5
    };

    private string ModKindLabel(ModMatchKind kind) => kind switch
    {
        ModMatchKind.Matched => T("一致"),
        ModMatchKind.Missing => T("缺少"),
        ModMatchKind.Extra => T("多出"),
        ModMatchKind.VersionMismatch => T("版本不一致"),
        ModMatchKind.ContentMismatch => T("内容不一致"),
        ModMatchKind.OrderMismatch => T("顺序不一致"),
        _ => string.Empty
    };

    private string ModKindSubtitle(ModMatchKind kind) => kind switch
    {
        ModMatchKind.Matched => T("内容一致"),
        ModMatchKind.Missing => T("本机未加载"),
        ModMatchKind.Extra => T("房主未加载"),
        ModMatchKind.VersionMismatch => T("内容不同"),
        ModMatchKind.ContentMismatch => T("版本号相同"),
        ModMatchKind.OrderMismatch => T("加载顺序不同"),
        _ => string.Empty
    };

    private static RuntimeStatusSeverity ModKindSeverity(ModMatchKind kind) => kind switch
    {
        ModMatchKind.Matched => RuntimeStatusSeverity.Success,
        ModMatchKind.Extra => RuntimeStatusSeverity.Warning,
        ModMatchKind.OrderMismatch => RuntimeStatusSeverity.Warning,
        _ => RuntimeStatusSeverity.Error
    };

    private static string EntryVersion(ModManifestEntry? entry)
    {
        if (entry is null)
            return "—";
        return string.IsNullOrWhiteSpace(entry.Version) ? "已加载" : entry.Version;
    }

    private static string EntryShortHash(ModManifestEntry? entry)
    {
        if (entry is null)
            return string.Empty;
        return entry.Sha256.Length <= 8
            ? entry.Sha256
            : entry.Sha256[..4] + "…" + entry.Sha256[^4..];
    }

    private static string EntryHashTip(ModManifestEntry? entry) =>
        entry is null ? string.Empty : "SHA-256: " + entry.Sha256;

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
        OnPropertyChanged(nameof(HasModRows));
        OnPropertyChanged(nameof(ModDiffRows));
        OnPropertyChanged(nameof(ModDiffTitle));
        OnPropertyChanged(nameof(ModDiffSubtitle));
        OnPropertyChanged(nameof(ModDiffSummaryText));
        OnPropertyChanged(nameof(ModDiffEmptyText));
        OnPropertyChanged(nameof(CanCopyHostModList));
        OnPropertyChanged(nameof(CanGoToMods));
        OnPropertyChanged(nameof(IsModDiffOpen));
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
        _modPolicy = ModOrderPolicy.RequireSameOrder;
        _modRows = Array.Empty<LanModDiffRowViewModel>();
        _isModDiffOpen = false;
        RaiseModCheckProperties();
        RaiseCommandStates();
    }

    private void SetModDiffOpen(bool open)
    {
        if (_isModDiffOpen == open)
            return;
        _isModDiffOpen = open;
        OnPropertyChanged(nameof(IsModDiffOpen));
    }

    private async Task CopyHostModListAsync()
    {
        if (_modComparison is null)
            return;
        var lines = new List<string> { T("房主本次启动加载的 MOD（按加载顺序）") };
        var number = 0;
        foreach (var row in _modComparison.Rows.Where(row => row.Host is not null).Select(row => row.Host!))
        {
            number++;
            var title = string.IsNullOrWhiteSpace(row.Title) ? T("未命名 MOD") : row.Title;
            var version = string.IsNullOrWhiteSpace(row.Version) ? "—" : row.Version;
            var author = string.IsNullOrWhiteSpace(row.Author) ? T("未知作者") : row.Author;
            lines.Add(F("{0}. {1} · {2} · {3}", number, title, version, author));
            lines.Add("   SHA-256 " + row.Sha256);
        }

        if (number == 0)
            lines.Add(T("（无 MOD）"));
        try
        {
            await Context.Dialogs.CopyTextAsync(string.Join("\n", lines)).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            Context.Log.Warn("Could not copy the host MOD manifest: " + ex.Message);
        }
    }

    private async Task GoToModsAsync()
    {
        if (!await Context.Dialogs.ConfirmAsync(
                T("前往 MOD 管理"),
                T("需要关闭本次启动器跟踪的 Battlefield V 并返回启动页。未保存的游戏进度可能丢失。关闭后请在 MOD 管理页安装与房主一致的内容，并重新启动游戏。"),
                T("关闭游戏并继续"), T("取消"), dangerous: true, defaultCancel: true).ConfigureAwait(true))
            return;

        var result = await Context.Runtime.ShutdownTrackedGameAsync().ConfigureAwait(true);
        if (!result.Succeeded)
        {
            await Context.Dialogs.ShowMessageAsync(T("前往 MOD 管理"),
                T("无法关闭本次启动器跟踪的 Battlefield V。请手动退出游戏后重试。"),
                UserMessageKind.Warning).ConfigureAwait(true);
            return;
        }

        if (Context.Runtime.IsObservedGameRunning || Context.Runtime.IsTrackedGameRunning)
        {
            await Context.Dialogs.ShowMessageAsync(T("前往 MOD 管理"),
                T("游戏仍在运行。请完全退出 Battlefield V 后再重试。"),
                UserMessageKind.Warning).ConfigureAwait(true);
            return;
        }

        await Context.Runtime.ReturnToStartAsync().ConfigureAwait(true);
        SetModDiffOpen(false);
        if (NavigateRequested is not null)
            await NavigateRequested(PageIds.Mods).ConfigureAwait(true);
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
                    SetModDiffOpen(true);
                    SetStatus("房主清单已变化，MOD 不一致，未发送加入请求。", RuntimeStatusSeverity.Warning);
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
        CopyHostModListCommand.RaiseCanExecuteChanged();
        GoToModsCommand.RaiseCanExecuteChanged();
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
        if (_modComparison is not null)
        {
            _modRows = BuildModRows(_modComparison);
            RaiseModCheckProperties();
        }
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
