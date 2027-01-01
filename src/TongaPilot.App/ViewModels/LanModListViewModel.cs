using System.Collections.ObjectModel;
using TongaPilot.Application.Launcher;
using TongaPilot.Application.Mvvm;
using TongaPilot.Application.Services;
using TongaPilot.Core;

namespace TongaPilot.ViewModels;

public sealed class LanModListRowViewModel : ObservableObject
{
    private readonly Func<LanModListRowViewModel, Task> _showHostDetails;
    private readonly Func<LanModListRowViewModel, Task> _showLocalDetails;

    public LanModListRowViewModel(
        ModMatchRow row,
        string title,
        int sequence,
        Func<LanModListRowViewModel, Task> showHostDetails,
        Func<LanModListRowViewModel, Task> showLocalDetails,
        Action<Exception> handleError)
    {
        Host = row.Host;
        Local = row.Local;
        Sequence = sequence;
        _showHostDetails = showHostDetails;
        _showLocalDetails = showLocalDetails;
        (StatusText, Subtitle, Severity) = KindPresentation(row.Kind);
        Title = string.IsNullOrWhiteSpace(title) ? LauncherLocalization.T("未命名 MOD") : title;
        var author = row.Host?.Author ?? row.Local?.Author;
        AuthorText = string.IsNullOrWhiteSpace(author)
            ? LauncherLocalization.T("未知作者")
            : LauncherLocalization.F("作者：{0}", author);
        HostVersionText = HostVersion(row.Host);
        LocalVersionText = HostVersion(row.Local);
        HostHashText = ShortHash(row.Host);
        LocalHashText = ShortHash(row.Local);
        HostHashTip = HashTip(row.Host);
        LocalHashTip = HashTip(row.Local);
        ShowHostDetailsCommand = new AsyncRelayCommand(
            () => _showHostDetails(this),
            () => Host is not null,
            handleError);
        ShowLocalDetailsCommand = new AsyncRelayCommand(
            () => _showLocalDetails(this),
            () => Local is not null,
            handleError);
    }

    public ModManifestEntry? Host { get; }
    public ModManifestEntry? Local { get; }
    public int Sequence { get; }
    public string StatusText { get; }
    public string Subtitle { get; }
    public RuntimeStatusSeverity Severity { get; }
    public string Title { get; }
    public string AuthorText { get; }
    public string HostVersionText { get; }
    public string LocalVersionText { get; }
    public string HostHashText { get; }
    public string LocalHashText { get; }
    public string HostHashTip { get; }
    public string LocalHashTip { get; }
    public bool HasHost => Host is not null;
    public bool HasLocal => Local is not null;
    public string HostDetailsLabel => HasLocal ? LauncherLocalization.T("房主") : LauncherLocalization.T("详情");
    public string LocalDetailsLabel => HasHost ? LauncherLocalization.T("本机") : LauncherLocalization.T("详情");
    public string HostDetailsAutomationLabel =>
        LauncherLocalization.F("查看房主清单中 {0} 的只读详情", Title);
    public string LocalDetailsAutomationLabel =>
        LauncherLocalization.F("查看本机清单中 {0} 的只读详情", Title);
    public AsyncRelayCommand ShowHostDetailsCommand { get; }
    public AsyncRelayCommand ShowLocalDetailsCommand { get; }

    private static (string Status, string Subtitle, RuntimeStatusSeverity Severity) KindPresentation(ModMatchKind kind) =>
        kind switch
        {
            ModMatchKind.Matched => (
                LauncherLocalization.T("一致"),
                LauncherLocalization.T("内容与顺序一致"),
                RuntimeStatusSeverity.Success),
            ModMatchKind.Missing => (
                LauncherLocalization.T("缺少"),
                LauncherLocalization.T("本机未加载"),
                RuntimeStatusSeverity.Error),
            ModMatchKind.Extra => (
                LauncherLocalization.T("多出"),
                LauncherLocalization.T("房主未加载"),
                RuntimeStatusSeverity.Warning),
            ModMatchKind.VersionMismatch => (
                LauncherLocalization.T("版本不一致"),
                LauncherLocalization.T("内容不同"),
                RuntimeStatusSeverity.Error),
            ModMatchKind.ContentMismatch => (
                LauncherLocalization.T("内容不一致"),
                LauncherLocalization.T("版本号相同"),
                RuntimeStatusSeverity.Error),
            ModMatchKind.OrderMismatch => (
                LauncherLocalization.T("顺序不一致"),
                LauncherLocalization.T("内容相同，顺序不同"),
                RuntimeStatusSeverity.Warning),
            _ => (string.Empty, string.Empty, RuntimeStatusSeverity.Warning)
        };

    private static string HostVersion(ModManifestEntry? entry)
    {
        if (entry is null)
            return "—";
        return string.IsNullOrWhiteSpace(entry.Version)
            ? LauncherLocalization.T("已加载")
            : entry.Version;
    }

    private static string ShortHash(ModManifestEntry? entry)
    {
        if (entry is null)
            return string.Empty;
        return entry.Sha256.Length <= 8
            ? entry.Sha256
            : entry.Sha256[..4] + "…" + entry.Sha256[^4..];
    }

    private static string HashTip(ModManifestEntry? entry) =>
        entry is null ? string.Empty : "SHA-256: " + entry.Sha256;
}

public sealed class LanModListViewModel : LocalizedViewModelBase
{
    private readonly ObservableCollection<LanModListRowViewModel> _rows = new();
    private LanModListRequest? _request;
    private bool _active;
    private bool _busy;
    private bool _disposed;
    private CancellationTokenSource? _checkCts;
    private int _checkVersion;

    public LanModListViewModel(LauncherContext context)
        : base(context, PageIds.LanModList, "MOD 清单")
    {
        Details = new ReadOnlyModDetailsState();
        RecheckCommand = new AsyncRelayCommand(RecheckAsync, () => CanRecheck, HandleError);
        CopyHostModListCommand = new AsyncRelayCommand(CopyHostModListAsync, () => CanCopyHostModList, HandleError);
        GoToModsCommand = new AsyncRelayCommand(GoToModsAsync, () => CanGoToMods, HandleError);
    }

    public ReadOnlyModDetailsState Details { get; }
    public AsyncRelayCommand RecheckCommand { get; }
    public AsyncRelayCommand CopyHostModListCommand { get; }
    public AsyncRelayCommand GoToModsCommand { get; }
    public Func<string, Task>? NavigateRequested { get; set; }
    public ObservableCollection<LanModListRowViewModel> Rows => _rows;
    public bool HasRows => _rows.Count > 0;
    public bool ShowEmptyState => !HasRows;
    public bool IsBusy => _busy;
    public bool CanRecheck => !_busy && Context.LanDetail.Current is not null;
    public bool CanCopyHostModList => !_busy && _rows.Any(row => row.Host is not null);
    public bool CanGoToMods => !_busy && _request?.Status == LanModCheckStatus.Incompatible;
    public string PageSubtitle => T("比较房主与本机本次启动实际加载的 MOD。结果用于说明是否可加入，不修改任何 MOD、游戏文件或房间设置。");
    public string RoomText => _request is null ? "—" : F("房间：{0}", _request.RoomLabel);
    public string StatusTitle
    {
        get
        {
            if (_busy)
                return T("正在核对房主的 MOD…");
            return _request?.Status switch
            {
                LanModCheckStatus.Compatible => T("与房主一致，可以加入"),
                LanModCheckStatus.Incompatible => T("无法加入：MOD 与房主不一致"),
                LanModCheckStatus.LocalUnknown => T("无法核验本次启动的 MOD"),
                LanModCheckStatus.HostUnavailable => T("房主未提供 MOD 清单"),
                LanModCheckStatus.HostUnsupported => T("房主不支持 MOD 清单"),
                LanModCheckStatus.Failed => T("读取房主 MOD 清单失败"),
                _ => T("尚未读取房主的 MOD 清单")
            };
        }
    }
    public string StatusDetail
    {
        get
        {
            if (_busy)
                return T("比较本次启动实际加载的内容和加载顺序。");
            return _request?.Status switch
            {
                LanModCheckStatus.Compatible => F("已加载 {0} 个 MOD · 内容与顺序一致", LocalCount),
                LanModCheckStatus.Incompatible =>
                    F("房主本次启动使用 {0} 个 MOD，本机使用 {1} 个。{2}", HostCount, LocalCount, MismatchSummary()),
                LanModCheckStatus.LocalUnknown => T("请通过本启动器重新启动游戏并加载 MOD 后再试。"),
                LanModCheckStatus.HostUnavailable => T("房主当前无法提供本次启动的 MOD 清单。"),
                LanModCheckStatus.HostUnsupported => T("房主需要使用支持 MOD 校验的同一版本 Tonga-Pilot。"),
                LanModCheckStatus.Failed => _request?.Error is { Length: > 0 }
                    ? F("读取失败：{0}", _request.Error)
                    : T("请稍后重新检查。"),
                _ => T("请从局域网房间详情执行检查。")
            };
        }
    }
    public RuntimeStatusSeverity StatusSeverity => _busy
        ? RuntimeStatusSeverity.Info
        : _request?.Status switch
        {
            LanModCheckStatus.Compatible => RuntimeStatusSeverity.Success,
            LanModCheckStatus.Incompatible => RuntimeStatusSeverity.Error,
            _ => RuntimeStatusSeverity.Warning
        };
    public string HostCountText => HostCount.ToString();
    public string LocalCountText => LocalCount.ToString();
    public string HostListCaption => "HOST // " + T("房主清单");
    public string LocalListCaption => "LOCAL // " + T("本机清单");
    public string HostSourceLabel => T("房主本次启动实际加载");
    public string LocalSourceLabel => T("本机本次启动实际加载");
    public string HostSourceMeta => T("由房主通过现有局域网 MOD 清单提供");
    public string LocalSourceMeta => T("来自当前游戏会话的内存快照");
    public string VersusText => "VS";
    public string VersusDetail => T("内容 + 顺序");
    public string ResultHeader => T("结果");
    public string ModHeader => "MOD";
    public string HostHeader => T("房主");
    public string LocalHeader => T("本机");
    public string ActionHeader => T("操作");
    public string RuleNote => T("比较只认完整 SHA-256 与加载顺序；版本、标题和作者只用于解释差异。短哈希只用于显示。");
    public string DetailsNote => T("“详情”只读；房主条目若与本机同哈希，可显示本机已缓存的完整详情，否则只显示基础身份信息。");
    public string RecheckLabel => _busy ? T("核对中…") : T("重新检查");
    public string CopyHostListLabel => T("复制房主清单");
    public string GoToModsLabel => T("关闭游戏并前往 MOD 管理");
    public string DetailsHeader => T("MOD 详情");
    public string DetailsCloseLabel => T("关闭详情");
    public string EmptyStateText
    {
        get
        {
            if (_busy)
                return T("正在读取房主的 MOD 清单…");
            if (_request is null)
                return T("房间详情尚未提供 MOD 校验结果。请返回房间详情后重新检查。");
            if (_request.Comparison is { Rows.Count: 0 } &&
                _request.Status == LanModCheckStatus.Compatible)
                return T("房主和本机本次启动均未加载 MOD。");
            return _request.Status switch
            {
                LanModCheckStatus.LocalUnknown => T("无法确定本机本次启动加载的 MOD。"),
                LanModCheckStatus.HostUnavailable => T("房主未提供 MOD 清单。"),
                LanModCheckStatus.HostUnsupported => T("房主不支持 MOD 清单。"),
                LanModCheckStatus.Failed => T("读取房主 MOD 清单失败。"),
                _ => T("没有可显示的 MOD 条目。")
            };
        }
    }
    private int HostCount => _request?.Comparison?.Rows.Count(row => row.Host is not null) ?? 0;
    private int LocalCount => _request?.Comparison?.Rows.Count(row => row.Local is not null) ?? 0;

    public override void OnActivated()
    {
        base.OnActivated();
        _active = true;
        LoadFromNavigationState();
    }

    public override void OnDeactivated()
    {
        _active = false;
        CancelCheck();
        Details.Close();
        base.OnDeactivated();
    }

    protected override void RefreshLocalization()
    {
        Details.Close();
        BuildRows();
        RaiseStateProperties();
    }

    private void LoadFromNavigationState()
    {
        var room = Context.LanDetail.Current?.Discovered.Room;
        var request = Context.ModViewNavigation.CurrentLanModList;
        _request = room is not null && request is not null &&
                   string.Equals(request.RoomId, room.Id, StringComparison.OrdinalIgnoreCase)
            ? request with { RoomLabel = room.Label }
            : null;
        BuildRows();
        RaiseStateProperties();
    }

    private void BuildRows()
    {
        _rows.Clear();
        if (_request?.Comparison is not { } comparison)
            return;

        var sequence = 0;
        var ordered = comparison.Rows
            .Select(row => (Row: row, Title: ResolveRowTitle(row)))
            .OrderBy(item => RowPriority(item.Row.Kind))
            .ThenBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        foreach (var item in ordered)
        {
            sequence++;
            _rows.Add(new LanModListRowViewModel(
                item.Row,
                item.Title,
                sequence,
                ShowHostDetailsAsync,
                ShowLocalDetailsAsync,
                HandleError));
        }
    }

    private string ResolveRowTitle(ModMatchRow row)
    {
        if (row.Host is not null)
            return Context.ModViews.ResolveListTitle(row.Host.Sha256, row.Host.Title);
        if (row.Local is not null)
            return Context.ModViews.ResolveListTitle(row.Local.Sha256, row.Local.Title);
        return T("未命名 MOD");
    }

    private static int RowPriority(ModMatchKind kind) => kind switch
    {
        ModMatchKind.VersionMismatch => 0,
        ModMatchKind.ContentMismatch => 1,
        ModMatchKind.Missing => 2,
        ModMatchKind.Extra => 3,
        ModMatchKind.OrderMismatch => 4,
        _ => 5
    };

    private async Task RecheckAsync()
    {
        var snapshot = Context.LanDetail.Current;
        if (snapshot is null || _busy)
            return;
        CancelCheck();
        var version = _checkVersion;
        var cts = CancellationTokenSource.CreateLinkedTokenSource(Context.Lifetime);
        _checkCts = cts;
        _busy = true;
        RaiseStateProperties();
        try
        {
            var result = await Context.LanModVerification
                .CheckAsync(snapshot.Adapter, snapshot.Discovered.Room, cts.Token)
                .ConfigureAwait(true);
            if (!_active || version != _checkVersion)
                return;
            var room = snapshot.Discovered.Room;
            var request = new LanModListRequest(
                room.Id,
                room.Label,
                result.Status,
                result.Comparison,
                result.Policy,
                DateTimeOffset.UtcNow,
                result.Error);
            Context.ModViewNavigation.SetLanModList(request);
            _request = request;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (version != _checkVersion)
                return;
            Context.Log.Warn("Could not refresh the LAN MOD list: " + ex.Message);
            var room = snapshot.Discovered.Room;
            _request = new LanModListRequest(
                room.Id,
                room.Label,
                LanModCheckStatus.Failed,
                null,
                LanModWire.DefaultPolicy,
                DateTimeOffset.UtcNow,
                null);
            Context.ModViewNavigation.SetLanModList(_request);
        }
        finally
        {
            if (version == _checkVersion)
            {
                _busy = false;
                BuildRows();
                RaiseStateProperties();
            }
        }
    }

    private async Task ShowHostDetailsAsync(LanModListRowViewModel row)
    {
        if (row.Host is not { } host)
            return;
        var entry = Context.ModViews.DescribeEntry(host, row.Sequence, AppliedModEntryOrigin.HostManifest);
        await Details.ShowAsync(Context.ModViews.CreateDetails(entry)).ConfigureAwait(true);
    }

    private async Task ShowLocalDetailsAsync(LanModListRowViewModel row)
    {
        if (row.Local is not { } local)
            return;
        var entry = Context.ModViews.DescribeEntry(local, row.Sequence, AppliedModEntryOrigin.LocalApplied);
        await Details.ShowAsync(Context.ModViews.CreateDetails(entry)).ConfigureAwait(true);
    }

    private async Task CopyHostModListAsync()
    {
        if (_request?.Comparison is not { } comparison)
            return;
        var lines = new List<string> { T("房主本次启动加载的 MOD（按加载顺序）") };
        var number = 0;
        foreach (var row in comparison.Rows.Where(row => row.Host is not null).Select(row => row.Host!))
        {
            number++;
            var title = Context.ModViews.ResolveListTitle(row.Sha256, row.Title);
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
            Context.Log.Warn("Could not copy the host MOD list: " + ex.Message);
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
        Context.ModViewNavigation.ClearLanModList();
        if (NavigateRequested is not null)
            await NavigateRequested(PageIds.Mods).ConfigureAwait(true);
    }

    private string MismatchSummary()
    {
        if (_request?.Comparison is not { IsMatch: false } comparison)
            return string.Empty;
        var parts = new List<string>();
        AddCount(ModMatchKind.VersionMismatch, T("版本不一致"));
        AddCount(ModMatchKind.ContentMismatch, T("内容不一致"));
        AddCount(ModMatchKind.Missing, T("缺少"));
        AddCount(ModMatchKind.Extra, T("多出"));
        if (comparison.Policy == ModOrderPolicy.RequireSameOrder)
            AddCount(ModMatchKind.OrderMismatch, T("顺序不一致"));
        return string.Join(" · ", parts);

        void AddCount(ModMatchKind kind, string label)
        {
            var count = comparison.CountOf(kind);
            if (count > 0)
                parts.Add(F("{0} {1}", label, count));
        }
    }

    private void RaiseStateProperties()
    {
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(CanRecheck));
        OnPropertyChanged(nameof(CanCopyHostModList));
        OnPropertyChanged(nameof(CanGoToMods));
        OnPropertyChanged(nameof(RoomText));
        OnPropertyChanged(nameof(StatusTitle));
        OnPropertyChanged(nameof(StatusDetail));
        OnPropertyChanged(nameof(StatusSeverity));
        OnPropertyChanged(nameof(HostCountText));
        OnPropertyChanged(nameof(LocalCountText));
        OnPropertyChanged(nameof(RecheckLabel));
        OnPropertyChanged(nameof(EmptyStateText));
        RecheckCommand.RaiseCanExecuteChanged();
        CopyHostModListCommand.RaiseCanExecuteChanged();
        GoToModsCommand.RaiseCanExecuteChanged();
    }

    private void CancelCheck()
    {
        _checkVersion++;
        try { _checkCts?.Cancel(); } catch { }
        _checkCts?.Dispose();
        _checkCts = null;
        _busy = false;
    }

    private void HandleError(Exception ex)
    {
        Context.Log.Warn("The read-only LAN MOD list command failed: " + ex.Message);
    }

    public override void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        CancelCheck();
        Details.Close();
        base.Dispose();
    }
}
