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
    }

    public string LocalCaption => T("本地");
    public string LatestCaption => T("最新");
    public bool IsInstalled => _inspection?.IsInstalled == true;
    public bool BehaviorSlidersInstalled =>
        _inspection is { IsInstalled: true } inspection &&
        inspection.Compatibility.Supports(BotPluginCapability.BehaviorControl);
    public string PluginCompatibilityText =>
        _inspection is { IsInstalled: true, Compatibility: { HasWarnings: true } } inspection
            ? FormatCompatibility(inspection.Compatibility)
            : string.Empty;
    public string InstallActionLabel => T(IsInstalled ? "更新人机插件" : "安装人机插件");
    public bool IsChecking => _checkState == BotPluginCheckState.Checking;
    public bool IsBusy => _operationRunning || IsChecking;
    public bool IsOperationRunning => _operationRunning;
    public bool ShowBranch => BotPluginBranchPolicy.AllowSelection;
    public string BranchBadgeText => BotPluginBranchPolicy.AllowSelection
        ? F("分支 {0}", BotPluginBranchPolicy.Resolve(_context.Settings.BotPluginBranch))
        : string.Empty;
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
            {
                if (_statusSeverity == RuntimeStatusSeverity.Success &&
                    _inspection is { IsInstalled: true, Compatibility: { HasWarnings: true } })
                    return RuntimeStatusSeverity.Warning;
                return _statusSeverity;
            }
            if (_successSource is not null)
                return RuntimeStatusSeverity.Success;
            if (_inspectFailed || _checkState == BotPluginCheckState.Failed)
                return RuntimeStatusSeverity.Warning;
            if (_inspection is { IsInstalled: true, Compatibility: { HasWarnings: true } })
                return RuntimeStatusSeverity.Warning;
            if (_inspection is { IsInstalled: true })
                return RuntimeStatusSeverity.Success;
            if (_inspection is { IsInstalled: false } && (_inspection.PluginDirectoryExists || _inspection.BotEnabled))
                return RuntimeStatusSeverity.Warning;
            return RuntimeStatusSeverity.Neutral;
        }
    }
    public string DetailText => _detailSource is null
        ? PluginCompatibilityText
        : Format(_detailSource, _detailArgs);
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
            var updater = CreateUpdater(repository);
            var check = await updater.CheckForUpdateAsync(_checkCts.Token).ConfigureAwait(true);
            if (version != _checkVersion || _disposed)
                return;
            var previousCheck = _latestCheck;
            var checkChanged = previousCheck is not null &&
                               (!string.Equals(previousCheck.Commit, check.Commit, StringComparison.OrdinalIgnoreCase) ||
                                !string.Equals(previousCheck.Branch, check.Branch, StringComparison.Ordinal) ||
                                !string.Equals(previousCheck.Source, check.Source, StringComparison.OrdinalIgnoreCase) ||
                                previousCheck.UsedMirror != check.UsedMirror);
            var hasUpdate = check.HasUpdateFor(_inspection?.InstallIdentity?.UpstreamCommit);
            _latestCheck = check;
            _checkState = BotPluginCheckState.Succeeded;
            if (manual || check.UsedMirror || hasUpdate || checkChanged)
            {
                _context.Log.Info($"Bot plugin update check: upstream {check.Commit} on {check.Branch} from {check.Source}" +
                                  $"{(check.UsedMirror ? " (configured CNB mirror)" : string.Empty)}.");
            }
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

    /// <summary>
    /// Fetches the remote branch list for the settings page. Release builds
    /// expose only the fixed main branch; Debug builds use the configured
    /// repository and its CNB mirror fallback.
    /// </summary>
    public async Task<BotPluginBranchList> FetchBranchesAsync(
        string repositoryUrl,
        string? mirrorUrl,
        CancellationToken cancellationToken = default)
    {
        var repository = BotPluginRepository.Resolve(repositoryUrl);
        if (!BotPluginBranchPolicy.AllowSelection)
            return new(new[] { BotPluginBranchPolicy.DefaultBranch }, repository.Name);
        var mirror = BotPluginRepository.ResolveMirror(mirrorUrl ?? string.Empty);
        var updater = new BotPluginUpdater(
            productVersion: _context.Version.Number,
            repositoryUrl: repository.Url,
            mirrorUrl: mirror?.Url,
            allowBranchSelection: true);
        return await updater.ListBranchesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task RunPrimaryActionAsync()
    {
        if (IsBusy)
            return;
        if (IsActionableUpdateOrInstall())
            await InstallOrUpdateAsync().ConfigureAwait(true);
        else
            await CheckAsync(manual: true).ConfigureAwait(true);
    }

    public async Task InstallAsync()
    {
        if (IsBusy)
            return;
        await InstallOrUpdateAsync().ConfigureAwait(true);
    }

    private bool IsActionableUpdateOrInstall()
    {
        if (_checkState != BotPluginCheckState.Succeeded || _inspection is null || _latestCheck is null)
            return false;
        if (!_inspection.IsInstalled)
            return true;
        return _latestCheck.HasUpdateFor(_inspection.InstallIdentity?.UpstreamCommit);
    }

    private async Task InstallOrUpdateAsync()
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

        var wasInstalled = inspection.IsInstalled;
        var previousCheck = _latestCheck;
        var repository = BotPluginRepository.Resolve(_context.Settings.BotPluginRepositoryUrl);
        _operationRunning = true;
        _successSource = null;
        _statusOverrideSource = previousCheck is null ? "正在检查更新…" : "正在从 {0} 下载…";
        _statusArgs = previousCheck is null ? Array.Empty<object?>() :
            new object?[] { string.IsNullOrWhiteSpace(previousCheck.Source) ? "—" : previousCheck.Source };
        _statusSeverity = RuntimeStatusSeverity.Neutral;
        ClearProgress();
        NotifyAll();
        var operation = Interlocked.Increment(ref _operationVersion);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_context.Lifetime);
        var installing = false;
        BotPluginUpdateResult? downloaded = null;

        try
        {
            _acceptProgress = true;
            var progress = new CoalescingUiProgress<BotPluginUpdateProgress>(
                _context.Dispatcher,
                value => OnProgress(operation, value));
            var updater = CreateUpdater(repository);
            downloaded = await updater.DownloadLatestAsync(progress, cancellation.Token, previousCheck).ConfigureAwait(true);
            _latestCheck = new BotPluginUpdateCheck(downloaded.Commit, downloaded.Source, repository.Url,
                downloaded.UsedMirror, downloaded.Branch);
            _checkState = BotPluginCheckState.Succeeded;
            _acceptProgress = false;
            if (BfvLocator.FindAllRunning().Count > 0)
                throw new InvalidOperationException("Battlefield V must be closed before installing the Bot plugin.");

            SetProgress(100, indeterminate: false);
            SetOverride("正在安装人机插件…", Array.Empty<object?>(), RuntimeStatusSeverity.Neutral);
            NotifyAll();
            installing = true;
            var identity = new BotPluginInstallIdentity(downloaded.Commit, downloaded.Snapshot,
                downloaded.Source, _context.Version.Number, DateTimeOffset.UtcNow, downloaded.Branch);
            var installed = await Task.Run(() => BotPluginInstaller.Install(downloaded.PluginDirectory, instance, identity), cancellation.Token)
                .ConfigureAwait(true);
            _context.BotLaunchSession.Prepare(instance);
            _context.Settings.BotServerInstancePath = instance;
            _context.SaveSettings();
            _context.Log.Info($"Tonga-Bots installed to {installed.PluginDirectory}. Identity: {identity.UpstreamCommit ?? "unknown"} on {identity.UpstreamBranch ?? "unknown"} from {identity.Source ?? "unknown"}. Backup created: {installed.BackupDirectory ?? "none"}.");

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
        catch (Exception ex) when (installing && IsPluginDirectoryAccessConflict(ex))
        {
            _context.Log.Error("Bot plugin installation failed because the game directory is in use.");
            SetOverride("安装或更新失败，游戏根目录可能被占用，请关闭游戏根目录后重试",
                Array.Empty<object?>(), RuntimeStatusSeverity.Error);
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
            _context.Log.Error("Bot plugin update failed: " + ex.Message);
            SetOverride("更新失败，请检查网络和启动器文件", Array.Empty<object?>(), RuntimeStatusSeverity.Error);
            ClearProgress();
        }
        finally
        {
            if (downloaded is not null)
            {
                try { Directory.Delete(downloaded.WorkingDirectory, recursive: true); } catch { }
            }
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
        }
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusSeverity));
        OnPropertyChanged(nameof(ProgressPercent));
        OnPropertyChanged(nameof(ProgressText));
        OnPropertyChanged(nameof(IsProgressActive));
        OnPropertyChanged(nameof(IsProgressIndeterminate));
        OnPropertyChanged(nameof(DetailText));
        OnPropertyChanged(nameof(HasDetail));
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
        var status = _latestCheck?.HasUpdateFor(commit) == true ? "发现更新" : "已是最新";
        return _latestCheck?.UsedMirror == true ? status + "（CNB 镜像）" : status;
    }

    private static string FormatCompatibility(BotPluginCompatibilityReport report)
    {
        var separator = LauncherLocalization.CurrentLanguage == LauncherLocalization.English ? ", " : "、";
        var lines = new List<string>();
        if (report.Missing.Count > 0)
        {
            var capabilities = report.Missing.OrderBy(x => x).Select(CapabilityLabel);
            lines.Add(F("插件已安装，但以下功能不能使用：{0}", string.Join(separator, capabilities)));
        }
        if (report.Unverified.Count > 0)
        {
            var capabilities = report.Unverified.OrderBy(x => x).Select(CapabilityLabel);
            lines.Add(F("未发现可验证的 TPBP 1.0 能力声明，以下功能无法确认：{0}",
                string.Join(separator, capabilities)));
        }
        return string.Join("\n", lines);
    }

    private static string CapabilityLabel(BotPluginCapability capability) => capability switch
    {
        BotPluginCapability.ServerRules => T("Bot 服从服务器设置"),
        BotPluginCapability.BotManagement => T("Bot 列表和数量管理"),
        BotPluginCapability.BehaviorControl => T("Bot 行为控制"),
        _ => capability.ToString()
    };

    private BotPluginUpdater CreateUpdater(BotPluginRepository repository)
    {
        var mirror = BotPluginRepository.ResolveMirror(_context.Settings.BotPluginMirrorUrl);
        return new BotPluginUpdater(
            productVersion: _context.Version.Number,
            repositoryUrl: repository.Url,
            mirrorUrl: mirror?.Url,
            branch: BotPluginBranchPolicy.Resolve(_context.Settings.BotPluginBranch),
            allowBranchSelection: BotPluginBranchPolicy.AllowSelection);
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

    private static bool IsPluginDirectoryAccessConflict(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is UnauthorizedAccessException)
                return true;
            if (current is not IOException)
                continue;

            var message = current.Message;
            if ((message.Contains("Access to the path", StringComparison.OrdinalIgnoreCase) &&
                 message.Contains("denied", StringComparison.OrdinalIgnoreCase)) ||
                message.Contains("拒绝访问", StringComparison.OrdinalIgnoreCase) ||
                message.Contains("being used by another process", StringComparison.OrdinalIgnoreCase) ||
                message.Contains("另一个进程正在使用", StringComparison.OrdinalIgnoreCase) ||
                (message.Contains("另一个进程", StringComparison.OrdinalIgnoreCase) &&
                 message.Contains("使用", StringComparison.OrdinalIgnoreCase)))
                return true;
        }
        return false;
    }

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
