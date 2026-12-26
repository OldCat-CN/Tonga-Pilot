using System.IO;
using TongaPilot.Application.Launcher;
using TongaPilot.Application.Mvvm;
using TongaPilot.Core;

namespace TongaPilot.Application.Services;

/// <summary>
/// Coordinates the bot plugin install/update/uninstall/check workflow from the
/// start page. The heavy file work is delegated to Core and executed away from
/// the UI thread; every completed step re-inspects the target directory.
/// </summary>
public sealed class BotPluginService : ObservableObject, IDisposable
{
    private readonly LauncherContext _context;
    private readonly DispatcherQueueRunner _dispatcher;
    private BotPluginTargetInspection? _inspection;
    private BotPluginUpdateCheck? _latestCheck;
    private BotPluginCheckState _checkState;
    private bool _operationRunning;
    private bool _targetMissing;
    private bool _inspectFailed;
    private string? _successSource;
    private string? _statusOverrideSource;
    private object?[] _statusArgs = Array.Empty<object?>();
    private RuntimeStatusSeverity _statusSeverity = RuntimeStatusSeverity.Neutral;
    private string? _detailSource;
    private object?[] _detailArgs = Array.Empty<object?>();
    private double? _progressPercent;
    private bool _progressIndeterminate;
    private CancellationTokenSource? _checkCts;
    private int _checkVersion;
    private int _operationVersion;
    private bool _acceptProgress;
    private bool _disposed;

    public BotPluginService(LauncherContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _dispatcher = new DispatcherQueueRunner(context.Dispatcher);
    }

    public string LocalCaption => T("本地");
    public string LatestCaption => T("最新");
    public bool IsInstalled => _inspection?.IsInstalled == true;
    /// <summary>
    /// The Bot behavior page is available only when the installed plugin was
    /// generated with its optional behavior-slider integration.
    /// </summary>
    public bool BehaviorSlidersInstalled =>
        _inspection?.InstallIdentity?.HasFeature("behaviorSliders") == true;
    public string InstallActionLabel => T(IsInstalled ? "更新人机插件" : "安装人机插件");
    public bool IsChecking => _checkState == BotPluginCheckState.Checking;
    public bool IsBusy => _operationRunning || IsChecking;
    public bool IsOperationRunning => _operationRunning;
    public bool IsProgressActive => _progressPercent is not null || _progressIndeterminate;
    public bool IsProgressIndeterminate => _progressIndeterminate;
    public double ProgressPercent => _progressPercent ?? 0;
    public string ProgressText => _progressPercent is double value ? $"{value:0}%" : string.Empty;

    public string LocalValueText
    {
        get
        {
            if (_inspection is not null)
            {
                if (_inspection.IsInstalled)
                {
                    var commit = _inspection.InstallIdentity?.UpstreamCommit;
                    return string.IsNullOrWhiteSpace(commit) ? T("提交未知") : ShortCommit(commit);
                }
                if (_inspection.PluginDirectoryExists || _inspection.BotEnabled)
                    return T("需修复");
                return T("未安装");
            }
            if (_inspectFailed)
                return T("无法检测插件");
            return _targetMissing ? T("—") : "—";
        }
    }

    public string LatestValueText =>
        string.IsNullOrWhiteSpace(_latestCheck?.Commit) ? "—" : ShortCommit(_latestCheck!.Commit);

    public bool ShowsLatestUpdateArrow
    {
        get
        {
            if (_checkState != BotPluginCheckState.Succeeded || _latestCheck is null || _inspection is null ||
                !_inspection.IsInstalled)
                return false;
            return _latestCheck.HasUpdateFor(_inspection.InstallIdentity?.UpstreamCommit);
        }
    }

    public string PrimaryActionLabel
    {
        get
        {
            if (IsActionableUpdateOrInstall())
            {
                if (_inspection is { IsInstalled: true })
                    return T("一键更新");
                return T("一键安装");
            }
            return T("检查更新");
        }
    }

    public bool CanUninstall =>
        !IsBusy && (_inspection is not null && (_inspection.PluginDirectoryExists || _inspection.BotEnabled) ||
                    _successSource == T("已卸载"));

    public bool CanRunPrimary => !IsBusy;
    public bool CanRunCheck => !IsBusy;
    public bool CanRunUninstall => !IsBusy && _inspection is not null &&
                                   (_inspection.PluginDirectoryExists || _inspection.BotEnabled);

    public string StatusText =>
        _statusOverrideSource is not null
            ? Format(_statusOverrideSource, _statusArgs)
            : Format(ComputeDefaultStatusSource(), Array.Empty<object?>());
    public RuntimeStatusSeverity StatusSeverity
    {
        get
        {
            if (_statusOverrideSource is not null)
                return _statusSeverity;
            if (_successSource is not null)
                return RuntimeStatusSeverity.Success;
            if (_inspectFailed || _checkState == BotPluginCheckState.Failed)
                return RuntimeStatusSeverity.Warning;
            if (_inspection is { IsInstalled: true })
                return RuntimeStatusSeverity.Success;
            if (_inspection is { IsInstalled: false } && (_inspection.PluginDirectoryExists || _inspection.BotEnabled))
                return RuntimeStatusSeverity.Warning;
            return RuntimeStatusSeverity.Neutral;
        }
    }
    public string DetailText => _detailSource is null ? string.Empty : Format(_detailSource, _detailArgs);
    public bool HasDetail => !string.IsNullOrEmpty(DetailText);

    public async Task RefreshLocalStateAsync(bool preserveSuccess = false)
    {
        if (_disposed)
            return;
        if (!preserveSuccess)
            _successSource = null;
        var instance = ResolveInstanceDirectory();
        if (instance is null)
        {
            _inspection = null;
            _targetMissing = true;
            _inspectFailed = false;
            NotifyAll();
            return;
        }
        try
        {
            var inspection = await Task.Run(() => InspectBotPluginTarget(instance)).ConfigureAwait(true);
            _inspection = inspection;
            _targetMissing = false;
            _inspectFailed = false;
        }
        catch (Exception ex)
        {
            _context.Log.Warn("Bot target inspection failed: " + ex.Message);
            _inspection = null;
            _targetMissing = false;
            _inspectFailed = true;
        }
        NotifyAll();
    }

    public async Task CheckAsync(bool manual)
    {
        if (_disposed || _operationRunning || IsChecking)
            return;
        var version = Interlocked.Increment(ref _checkVersion);
        _checkCts?.Cancel();
        _checkCts?.Dispose();
        _checkCts = CancellationTokenSource.CreateLinkedTokenSource(_context.Lifetime);
        _checkState = BotPluginCheckState.Checking;
        _successSource = null;
        SetOverride(null, null, RuntimeStatusSeverity.Neutral);
        NotifyAll();
        try
        {
            var repository = BotPluginRepository.Resolve(_context.Settings.BotPluginRepositoryUrl);
            var updater = new BotPluginUpdater(productVersion: _context.Version.Number, repositoryUrl: repository.Url);
            var check = await updater.CheckForUpdateAsync(_checkCts.Token).ConfigureAwait(true);
            if (version != _checkVersion || _disposed)
                return;
            _latestCheck = check;
            _checkState = BotPluginCheckState.Succeeded;
            _context.Log.Info($"Bot plugin update check: upstream {check.Commit} from {check.Source}.");
            SetOverride(null, null, RuntimeStatusSeverity.Neutral);
        }
        catch (OperationCanceledException)
        {
            if (version != _checkVersion)
                return;
            _checkState = _latestCheck is null ? BotPluginCheckState.NotChecked : BotPluginCheckState.Succeeded;
        }
        catch (Exception ex)
        {
            if (version != _checkVersion)
                return;
            _context.Log.Warn("Bot plugin update check failed: " + ex.Message);
            _checkState = BotPluginCheckState.Failed;
        }
        NotifyAll();
    }

    public async Task RunPrimaryActionAsync()
    {
        if (IsBusy)
            return;
        if (IsActionableUpdateOrInstall())
            await InstallOrUpdateAsync(allowChoice: false).ConfigureAwait(true);
        else
            await CheckAsync(manual: true).ConfigureAwait(true);
    }

    public async Task InstallAsync(bool allowChoice)
    {
        if (IsBusy)
            return;
        await InstallOrUpdateAsync(allowChoice).ConfigureAwait(true);
    }

    private bool IsActionableUpdateOrInstall()
    {
        if (_checkState != BotPluginCheckState.Succeeded || _inspection is null || _latestCheck is null)
            return false;
        if (!_inspection.IsInstalled)
            return true;
        return _latestCheck.HasUpdateFor(_inspection.InstallIdentity?.UpstreamCommit);
    }

    private async Task InstallOrUpdateAsync(bool allowChoice)
    {
        CancelCheck();
        if (_checkState == BotPluginCheckState.Checking)
            _checkState = _latestCheck is null ? BotPluginCheckState.NotChecked : BotPluginCheckState.Succeeded;
        if (BfvLocator.FindAllRunning().Count > 0)
        {
            await _context.Dialogs.ShowMessageAsync(T("更新人机插件"),
                T("请先完全退出 Battlefield V，再更新人机插件。"), UserMessageKind.Information).ConfigureAwait(true);
            return;
        }
        var instance = ResolveInstanceDirectory();
        if (instance is null)
        {
            var picked = await _context.Dialogs.PickFolderAsync(T("选择 BFV 游戏根目录或服务器实例目录。"))
                .ConfigureAwait(true);
            if (string.IsNullOrWhiteSpace(picked))
                return;
            instance = Path.GetFullPath(picked);
        }
        BotPluginTargetInspection inspection;
        try
        {
            inspection = await Task.Run(() => InspectBotPluginTarget(instance)).ConfigureAwait(true);
            _inspection = inspection;
            _targetMissing = false;
            _inspectFailed = false;
        }
        catch (Exception ex)
        {
            _context.Log.Warn("Bot target preflight failed: " + ex.Message);
            await _context.Dialogs.ShowMessageAsync(T("安装人机插件"),
                T("无法使用所选游戏目录，请检查目录和插件文件是否完整。"), UserMessageKind.Warning).ConfigureAwait(true);
            return;
        }

        var useBundled = false;
        var features = BotPluginFeatureOptions.All;
        if (!allowChoice && inspection.InstallIdentity?.Features is { Count: > 0 } installedFeatures)
            features = BotPluginFeatureOptions.FromMetadata(installedFeatures);
        if (allowChoice)
        {
            var choice = await _context.Dialogs.ChooseAsync(T("安装人机插件"),
                T("选择人机插件的来源。在线安装会从配置的仓库下载并适配当前游戏版本；安装随附版使用本机已经下载的插件基线。"),
                new[] { T("在线安装或更新"), T("安装随附版"), T("取消") }).ConfigureAwait(true);
            if (choice is < 0 or > 1)
                return;
            useBundled = choice == 1;

            var behavior = await _context.Dialogs.ConfirmAsync(
                T("Bot 插件功能"),
                T("安装 Bot 行为滑块适配？关闭后 Bot 行为页面和对应控制按钮会保持禁用。"),
                T("安装"), T("跳过")).ConfigureAwait(true);
            var firestorm = await _context.Dialogs.ConfirmAsync(
                T("Bot 插件功能"),
                T("安装火线风暴适配？"),
                T("安装"), T("跳过")).ConfigureAwait(true);
            features = new BotPluginFeatureOptions(behavior, firestorm);
        }
        var wasInstalled = inspection.IsInstalled;
        var previousCheck = useBundled ? null : _latestCheck;
        var repository = BotPluginRepository.Resolve(_context.Settings.BotPluginRepositoryUrl);
        _operationRunning = true;
        _successSource = null;
        _statusOverrideSource = useBundled ? "正在安装人机插件…" : previousCheck is null ? "正在检查更新…" : "正在从 {0} 下载…";
        _statusArgs = previousCheck is null ? Array.Empty<object?>() :
            new object?[] { string.IsNullOrWhiteSpace(previousCheck.Source) ? "—" : previousCheck.Source };
        _statusSeverity = RuntimeStatusSeverity.Neutral;
        ClearProgress();
        NotifyAll();
        var operation = Interlocked.Increment(ref _operationVersion);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_context.Lifetime);
        var upstreamReady = false;
        var installing = false;
        var forceAttempted = false;
        var bundled = _context.Paths.BotPluginBundleDirectory;

        async Task<BotPluginInstallIdentity> PrepareAndInstallAsync(bool force)
        {
            if (useBundled && !BotPluginUpdater.ReadBaselineState(bundled).Verified)
                throw new InvalidDataException("The local Bot plugin baseline is not installed. Install it online first.");

            _acceptProgress = true;
            var progress = new Progress<BotPluginUpdateProgress>(value => OnProgress(operation, value));
            BotPluginInstallIdentity identity;
            if (!useBundled)
            {
                var updater = new BotPluginUpdater(productVersion: _context.Version.Number, repositoryUrl: repository.Url);
                var result = await updater.UpdateBundledAsync(bundled, progress, cancellation.Token,
                    previousCheck, features, force).ConfigureAwait(true);
                upstreamReady = true;
                identity = new BotPluginInstallIdentity(result.Commit, result.Snapshot, result.Source,
                    _context.Version.Number, DateTimeOffset.UtcNow, features.ToMetadata());
                _latestCheck = new BotPluginUpdateCheck(result.Commit, result.Source, repository.Url);
                _checkState = BotPluginCheckState.Succeeded;
                _context.Log.Info($"Bot plugin cache updated from {result.Source} archive ({repository.Url}, {result.Commit}), snapshot {result.Snapshot}. Files changed: {result.UpdatedFiles}.");
            }
            else
            {
                var result = await new BotPluginUpdater(productVersion: _context.Version.Number)
                    .PrepareBundledAsync(bundled, progress, cancellation.Token, features, force).ConfigureAwait(true);
                upstreamReady = true;
                identity = new BotPluginInstallIdentity(result.Commit, result.Snapshot, result.Source,
                    _context.Version.Number, DateTimeOffset.UtcNow, features.ToMetadata());
            }

            _acceptProgress = false;
            if (BfvLocator.FindAllRunning().Count > 0)
                throw new InvalidOperationException("Battlefield V must be closed before installing the Bot plugin.");

            SetProgress(100, indeterminate: false);
            SetOverride("正在安装人机插件…", Array.Empty<object?>(), RuntimeStatusSeverity.Neutral);
            NotifyAll();
            installing = true;
            var installed = await Task.Run(() => BotPluginInstaller.Install(bundled, instance, identity), cancellation.Token)
                .ConfigureAwait(true);
            _context.BotLaunchSession.Prepare(instance);
            _context.Settings.BotServerInstancePath = instance;
            _context.SaveSettings();
            _context.Log.Info($"Tonga-Bots installed to {installed.PluginDirectory}. Identity: {identity.UpstreamCommit ?? "unknown"} from {identity.Source ?? "unknown"}. Backup created: {installed.BackupDirectory ?? "none"}. Existing Config.lua and plugin data were preserved.");
            return identity;
        }

        try
        {
            BotPluginInstallIdentity identity;
            while (true)
            {
                try
                {
                    identity = await PrepareAndInstallAsync(forceAttempted).ConfigureAwait(true);
                    break;
                }
                catch (BotPluginAdaptationException ex) when (!forceAttempted && ex.CanForce)
                {
                    _acceptProgress = false;
                    ClearProgress();
                    var detail = $"{ex.RelativePath}: {ex.Reason}";
                    var force = await _context.Dialogs.ConfirmAsync(
                        T("上游适配冲突"),
                        F("检测到上游文件与适配定义不一致。\n\n{0}\n\n是否强制生成并继续安装？", detail),
                        T("强制继续"), T("取消")).ConfigureAwait(true);
                    if (!force)
                    {
                        SetOverride("上游适配不兼容，当前插件未替换", Array.Empty<object?>(), RuntimeStatusSeverity.Warning);
                        return;
                    }
                    forceAttempted = true;
                }
            }

            try
            {
                _inspection = await Task.Run(() => InspectBotPluginTarget(instance)).ConfigureAwait(true);
                _inspectFailed = false;
            }
            catch (Exception ex)
            {
                _context.Log.Warn("Bot plugin installed but its final inspection failed: " + ex.Message);
                _inspectFailed = true;
            }
            _targetMissing = false;
            _successSource = wasInstalled ? "更新完成" : "安装完成";
            SetOverride(_successSource, Array.Empty<object?>(), RuntimeStatusSeverity.Success);
            ClearProgress();
        }
        catch (OperationCanceledException ex) when (!cancellation.IsCancellationRequested)
        {
            _context.Log.Error("Bot plugin update request timed out or was interrupted: " + ex.Message);
            SetOverride("更新超时，请重试", Array.Empty<object?>(), RuntimeStatusSeverity.Error);
            ClearProgress();
        }
        catch (OperationCanceledException)
        {
            SetOverride("更新已取消", Array.Empty<object?>(), RuntimeStatusSeverity.Warning);
            ClearProgress();
        }
        catch (BotPluginAdaptationException ex)
        {
            _context.Log.Error("Bot upstream adaptation failed: " + ex.RelativePath);
            SetOverride("上游适配不兼容，当前插件未替换", Array.Empty<object?>(), RuntimeStatusSeverity.Warning);
            ClearProgress();
        }
        catch (InvalidDataException ex) when (useBundled && !upstreamReady)
        {
            _context.Log.Warn("Bundled Bot plugin cache is unavailable or invalid: " + ex.Message);
            SetOverride("本地随附版不存在，请先在线安装一次", Array.Empty<object?>(), RuntimeStatusSeverity.Warning);
            ClearProgress();
        }
        catch (Exception ex) when (installing)
        {
            _context.Log.Error("Bot plugin installation failed: " + ex.Message);
            SetOverride("安装失败，请检查游戏目录", Array.Empty<object?>(), RuntimeStatusSeverity.Error);
            ClearProgress();
        }
        catch (Exception ex)
        {
            _context.Log.Error("Bot plugin update failed (" + (useBundled ? "bundled" : "online") + "): " + ex.Message);
            SetOverride(upstreamReady ? "下载完成，但未能写入启动器文件，请重试" :
                useBundled ? "安装失败，请检查启动器文件" : "更新失败，请检查网络和启动器文件",
                Array.Empty<object?>(), RuntimeStatusSeverity.Error);
            ClearProgress();
        }
        finally
        {
            _acceptProgress = false;
            Interlocked.Increment(ref _operationVersion);
            _operationRunning = false;
            NotifyAll();
        }
    }

    public async Task UninstallAsync()
    {
        if (IsBusy)
            return;
        if (BfvLocator.FindAllRunning().Count > 0)
        {
            await _context.Dialogs.ShowMessageAsync(T("卸载人机插件"),
                T("请先完全退出 Battlefield V，再卸载人机插件。"), UserMessageKind.Information).ConfigureAwait(true);
            return;
        }
        var instance = ResolveInstanceDirectory();
        if (instance is null)
        {
            SetOverride("未检测到游戏目录", Array.Empty<object?>(), RuntimeStatusSeverity.Warning);
            NotifyAll();
            return;
        }
        BotPluginTargetInspection inspection;
        try
        {
            inspection = await Task.Run(() => InspectBotPluginTarget(instance)).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _context.Log.Warn("Bot uninstall preflight failed: " + ex.Message);
            SetOverride("卸载失败，请检查游戏目录", Array.Empty<object?>(), RuntimeStatusSeverity.Error);
            NotifyAll();
            return;
        }
        if (!inspection.PluginDirectoryExists && !inspection.BotEnabled)
        {
            await RefreshLocalStateAsync();
            return;
        }
        if (!await _context.Dialogs.ConfirmAsync(T("卸载人机插件"),
                F("目标游戏目录：{0}\n将备份并移除人机插件，并移除 modlist 登记。继续吗？", inspection.InstanceDirectory),
                T("卸载"), T("取消"), dangerous: true).ConfigureAwait(true))
            return;
        _operationRunning = true;
        _successSource = null;
        SetOverride("正在卸载人机插件…", Array.Empty<object?>(), RuntimeStatusSeverity.Neutral);
        ClearProgress();
        NotifyAll();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_context.Lifetime);
        try
        {
            var result = await Task.Run(() => BotPluginInstaller.Uninstall(instance), cancellation.Token).ConfigureAwait(true);
            _context.Log.Info($"Tonga-Bots uninstalled from {instance}. Backup: {result.BackupDirectory ?? "none"}. Modlist changed: {result.ModListChanged}.");
            _inspection = null;
            _targetMissing = false;
            _inspectFailed = false;
            _successSource = "已卸载";
            SetOverride("已卸载", Array.Empty<object?>(), RuntimeStatusSeverity.Success);
            await RefreshLocalStateAsync(preserveSuccess: true).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            SetOverride("卸载已取消", Array.Empty<object?>(), RuntimeStatusSeverity.Warning);
        }
        catch (Exception ex)
        {
            _context.Log.Error("Bot plugin uninstall failed: " + ex.Message);
            SetOverride("卸载失败，请检查游戏目录", Array.Empty<object?>(), RuntimeStatusSeverity.Error);
        }
        finally
        {
            _operationRunning = false;
            NotifyAll();
        }
    }

    public async Task OnRepositoryChangedAsync()
    {
        CancelCheck();
        _latestCheck = null;
        _checkState = BotPluginCheckState.NotChecked;
        _successSource = null;
        SetOverride(null, null, RuntimeStatusSeverity.Neutral);
        _context.Log.Info("Bot plugin repository changed; resetting update state.");
        await RefreshLocalStateAsync().ConfigureAwait(true);
        await CheckAsync(manual: true).ConfigureAwait(true);
    }

    public void CancelCheck()
    {
        Interlocked.Increment(ref _checkVersion);
        try { _checkCts?.Cancel(); } catch { }
        if (_checkState == BotPluginCheckState.Checking)
            _checkState = _latestCheck is null ? BotPluginCheckState.NotChecked : BotPluginCheckState.Succeeded;
        NotifyAll();
    }

    private void CancelCheckPublic(LauncherContext _) => CancelCheck();

    private void OnProgress(int operation, BotPluginUpdateProgress progress)
    {
        _dispatcher.Post(() =>
        {
            if (operation != _operationVersion || !_acceptProgress || _disposed)
                return;
            var source = string.IsNullOrWhiteSpace(progress.Source) ? "—" : progress.Source!;
            switch (progress.Stage)
            {
                case BotPluginUpdateStage.Downloading:
                    var percent = progress.TotalBytes is > 0
                        ? Math.Clamp(progress.BytesReceived * 100d / progress.TotalBytes.Value, 0, 100)
                        : (double?)null;
                    SetOverride("正在从 {0} 下载…", new object?[] { source }, RuntimeStatusSeverity.Neutral);
                    _detailSource = "{0:0.0} / {1:0.0} MB";
                    _detailArgs = new object?[]
                    {
                        progress.BytesReceived / 1024d / 1024d,
                        progress.TotalBytes is long total ? total / 1024d / 1024d : 0d
                    };
                    SetProgress(percent, percent is null);
                    break;
                case BotPluginUpdateStage.Verifying:
                    SetProgress(100, false);
                    _detailSource = null;
                    SetOverride("正在校验更新包…", Array.Empty<object?>(), RuntimeStatusSeverity.Neutral);
                    break;
                case BotPluginUpdateStage.Adapting:
                    SetProgress(100, false);
                    _detailSource = null;
                    SetOverride("正在生成适配插件…", Array.Empty<object?>(), RuntimeStatusSeverity.Neutral);
                    break;
            }
            NotifyAll();
        });
    }

    private string? ResolveInstanceDirectory()
    {
        var configured = _context.Settings.BotServerInstancePath?.Trim();
        if (!string.IsNullOrEmpty(configured) && Directory.Exists(configured))
            return Path.GetFullPath(configured);
        var gamePath = BfvLocator.NormalizeGamePath(_context.Settings.BfvPath);
        if (gamePath is not null)
        {
            var directory = Path.GetDirectoryName(gamePath);
            if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory))
                return directory;
        }
        return null;
    }

    private static BotPluginTargetInspection InspectBotPluginTarget(string instance) =>
        BotPluginInstaller.InspectTarget(instance);

    private string ComputeDefaultStatusSource()
    {
        if (_successSource is not null)
            return _successSource;
        if (_checkState == BotPluginCheckState.Failed)
            return "检查失败";
        if (_checkState == BotPluginCheckState.Checking)
            return "正在检查更新…";
        if (_inspectFailed)
            return "无法检测插件";
        if (_targetMissing)
            return "未检测到游戏目录";
        if (_inspection is null)
            return "正在检测插件…";
        if (!_inspection.IsInstalled)
            return _inspection.PluginDirectoryExists || _inspection.BotEnabled ? "插件需要修复" : "未安装";
        if (_checkState != BotPluginCheckState.Succeeded)
            return "已安装";
        var commit = _inspection.InstallIdentity?.UpstreamCommit;
        if (string.IsNullOrWhiteSpace(commit))
            return "提交未知";
        return _latestCheck?.HasUpdateFor(commit) == true ? "发现更新" : "已是最新";
    }

    private void SetOverride(string? source, object?[]? args, RuntimeStatusSeverity severity)
    {
        _statusOverrideSource = source;
        _statusArgs = args ?? Array.Empty<object?>();
        _statusSeverity = severity;
    }

    private void SetProgress(double? percent, bool indeterminate)
    {
        _progressPercent = percent;
        _progressIndeterminate = indeterminate;
    }

    private void ClearProgress()
    {
        _progressPercent = null;
        _progressIndeterminate = false;
        _detailSource = null;
        _detailArgs = Array.Empty<object?>();
    }

    private void NotifyAll() => RaiseAllPropertiesChanged();

    private static string ShortCommit(string commit) => commit.Length <= 8 ? commit : commit[..8];
    private static string T(string source) => LauncherLocalization.T(source);
    private static string F(string source, params object?[] args) => LauncherLocalization.F(source, args);
    private static string Format(string source, object?[] args) =>
        args.Length == 0 ? T(source) : F(source, args);

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        CancelCheck();
        _checkCts?.Dispose();
    }

    private enum BotPluginCheckState
    {
        NotChecked,
        Checking,
        Succeeded,
        Failed
    }
}

/// <summary>Small helper around IUiDispatcher for services that post callbacks.</summary>
public sealed class DispatcherQueueRunner
{
    private readonly IUiDispatcher _dispatcher;
    public DispatcherQueueRunner(IUiDispatcher dispatcher) => _dispatcher = dispatcher;
    public void Post(Action action) => _dispatcher.Post(action);
}
