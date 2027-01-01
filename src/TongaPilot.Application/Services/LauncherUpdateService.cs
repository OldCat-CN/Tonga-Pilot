using System.Diagnostics;
using System.IO;
using System.Net.Http;
using TongaPilot.Application.Launcher;
using TongaPilot.Application.Mvvm;
using TongaPilot.Core;

namespace TongaPilot.Application.Services;

/// <summary>
/// Coordinates launcher self-update checks, verified download, staging and
/// hand-off to the headless helper. It keeps the existing channel flavor,
/// update manifest schema and protected-path policy.
/// </summary>
public sealed class LauncherUpdateService : ObservableObject, IDisposable
{
    private static readonly TimeSpan SourceAttemptTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan DownloadResponseTimeout = TimeSpan.FromSeconds(20);
    private readonly LauncherContext _context;
    private readonly HttpClient _http;
    private readonly bool _ownsHttpClient;
    private LauncherUpdateRepository _repository;
    private LauncherUpdateRepository? _mirror;
    private LauncherUpdateRepository _activeSource;
    private bool _usedMirror;
    private LauncherUpdateCacheEntry? _cache;
    private LauncherReleaseManifest? _manifest;
    private LauncherReleaseAsset? _asset;
    private LauncherReleaseNotes? _notes;
    private ReleaseNotesDocument _notesDocument = ReleaseNotesDocument.Empty;
    private DateTimeOffset? _notesUpdatedAtUtc;
    private bool _updateAvailable;
    private UpdateState _state = UpdateState.Idle;
    private string? _statusOverrideSource;
    private object?[] _statusArgs = Array.Empty<object?>();
    private RuntimeStatusSeverity _statusSeverity = RuntimeStatusSeverity.Neutral;
    private string? _detailSource;
    private object?[] _detailArgs = Array.Empty<object?>();
    private double? _progressPercent;
    private bool _checking;
    private bool _running;
    private bool _userCanceled;
    private CancellationTokenSource? _checkCts;
    private CancellationTokenSource? _operationCts;
    private Process? _helperProcess;
    private int _checkVersion;
    private int _downloadProgressVersion;
    private bool _disposed;

    public LauncherUpdateService(LauncherContext context, HttpClient? httpClient = null)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _ownsHttpClient = httpClient is null;
        _http = httpClient ?? new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        if (_ownsHttpClient)
            _http.DefaultRequestHeaders.UserAgent.ParseAdd(context.Version.UserAgent);
        _repository = LauncherUpdateRepository.Resolve(context.Settings.LauncherUpdateRepositoryUrl);
        _mirror = LauncherUpdateRepository.ResolveMirror(context.Settings.LauncherUpdateMirrorUrl);
        _activeSource = _repository;
        LoadCacheForRepository();
        _context.Localization.LanguageChanged += OnLanguageChanged;
    }

    /// <summary>Set by the start view model to include bot/launch gating.</summary>
    public Func<bool>? ExternalBusyCheck { get; set; }

    public LauncherUpdateRepository Repository => _repository;
    public bool IsUsingMirror => _usedMirror;
    public string CurrentVersionText => _context.Version.Display;
    public string LatestVersionText =>
        _manifest is null ? "—" : "v" + _manifest.Version;
    public string SourceLabel =>
        $"{(_usedMirror ? T("CNB 镜像") : _repository.Name)} · {_activeSource.OwnerRepository}";
    public bool CanOpenRelease => !_running;
    public bool CanCheck => !_checking && !_running;
    public bool CanUpdate => !_checking && !_running && _updateAvailable && _asset is not null && _manifest is not null &&
                            _state is UpdateState.Available or UpdateState.CheckFailed or UpdateState.UpdateFailed;
    public bool CanCancel => _state == UpdateState.Downloading && _running;
    public bool IsProgressActive => _state is UpdateState.Downloading or UpdateState.Verifying or
        UpdateState.Extracting or UpdateState.Applying;
    public bool IsProgressIndeterminate => _state is not UpdateState.Downloading;
    public double ProgressPercent => _progressPercent ?? 0;
    public string ProgressText => _progressPercent is double value ? $"{value:0}%" : string.Empty;
    public bool IsBusy => _checking || _running;
    public bool IsOperationRunning => _running;

    public string StateBadgeText => _state switch
    {
        UpdateState.Checking => T("检查中…"),
        UpdateState.UpToDate => T("已是最新"),
        UpdateState.Available => T("有新版本"),
        UpdateState.NoAsset => T("无可用更新包"),
        UpdateState.Downloading => T("下载中"),
        UpdateState.Verifying => T("校验中"),
        UpdateState.Extracting => T("展开中"),
        UpdateState.Applying => T("重启中"),
        UpdateState.CheckFailed => T("检查失败"),
        UpdateState.SourceRegression => T("更新源异常"),
        UpdateState.UpdateFailed => T("更新失败"),
        _ => T("待检查")
    };

    public RuntimeStatusSeverity StateSeverity => _state switch
    {
        UpdateState.UpToDate => RuntimeStatusSeverity.Success,
        UpdateState.Available => RuntimeStatusSeverity.Success,
        UpdateState.CheckFailed or UpdateState.SourceRegression or UpdateState.UpdateFailed => RuntimeStatusSeverity.Error,
        UpdateState.NoAsset => RuntimeStatusSeverity.Warning,
        _ => RuntimeStatusSeverity.Info
    };

    public string StatusText => _statusOverrideSource is not null
        ? Format(_statusOverrideSource, _statusArgs)
        : _state switch
        {
            UpdateState.Checking => T("正在连接更新源…"),
            UpdateState.UpToDate => T("已是最新正式版本。"),
            UpdateState.Available => F("发现新版本 {0}。", "v" + _manifest?.Version),
            UpdateState.NoAsset => T("暂无适配当前安装方式的更新包。"),
            UpdateState.Downloading => T("正在下载更新包…"),
            UpdateState.Verifying => T("正在校验更新包…"),
            UpdateState.Extracting => T("正在展开更新包…"),
            UpdateState.Applying => T("正在重启并应用更新…"),
            UpdateState.CheckFailed => T("无法检查更新，请稍后重试。"),
            UpdateState.SourceRegression => T("更新源返回的版本低于本地缓存，已保留缓存。"),
            UpdateState.UpdateFailed => T("更新失败，现有文件未被替换。"),
            _ => string.Empty
        };
    public RuntimeStatusSeverity StatusSeverity => _statusSeverity;
    public string DetailText => _detailSource is null ? string.Empty : Format(_detailSource, _detailArgs);
    public bool HasDetail => !string.IsNullOrEmpty(DetailText);
    public string NotesHeading => _manifest is null ? T("更新日志") : F("v{0} 更新日志", _manifest.Version);
    public ReleaseNotesDocument NotesDocument => _notesDocument;
    public bool HasNotes => !_notesDocument.IsEmpty;
    public string NotesPlaceholder => T("检查更新后在此显示版本更新日志。");
    public string NotesUpdatedText =>
        _notesUpdatedAtUtc is { } at ? F("更新于 {0:yyyy-MM-dd HH:mm}", at.ToLocalTime()) : string.Empty;
    public string FallbackNotice => _notes is { IsFallback: true, HasText: true }
        ? T("此版本暂无当前语言的更新说明，以下显示可用的原文。")
        : string.Empty;
    public bool HasFallbackNotice => !string.IsNullOrEmpty(FallbackNotice);

    private void LoadCacheForRepository()
    {
        _cache = LauncherUpdateCache.TryLoad(_context.Paths.LauncherUpdateCachePath, _repository);
        if (_cache is not null)
        {
            _manifest = _cache.Manifest;
            _asset = _manifest.FindAsset(_context.Version.UpdateFlavor);
            _notes = _manifest.ResolveNotes(_context.Localization.CurrentLanguage);
            _notesUpdatedAtUtc = _cache.ManifestUpdatedAtUtc;
            _updateAvailable = false;
        }
        else
        {
            _manifest = null;
            _asset = null;
            _notes = null;
            _notesUpdatedAtUtc = null;
            _updateAvailable = false;
        }
        RefreshNotesDocument();
    }

    public void ResetForRepository(string repositoryUrl, string? mirrorUrl = null)
    {
        if (_running)
            return;
        CancelCheck();
        var repository = LauncherUpdateRepository.Resolve(repositoryUrl);
        _repository = repository;
        _mirror = LauncherUpdateRepository.ResolveMirror(mirrorUrl);
        _activeSource = _repository;
        _usedMirror = false;
        _state = UpdateState.Idle;
        _statusOverrideSource = null;
        _detailSource = null;
        _progressPercent = null;
        LoadCacheForRepository();
        NotifyAll();
    }

    public async Task ShowStartupResultAsync()
    {
        try
        {
            var result = LauncherUpdateResult.ReadAndDelete(_context.Paths.LauncherUpdateResultPath);
            if (result is not null)
            {
                if (result.Succeeded && string.Equals(result.ToVersion, _context.Version.Number, StringComparison.OrdinalIgnoreCase))
                {
                    _statusOverrideSource = "启动器已更新到 {0}。";
                    _statusArgs = new object?[] { "v" + result.ToVersion };
                    _statusSeverity = RuntimeStatusSeverity.Success;
                    NotifyAll();
                }
                else if (!result.Succeeded)
                {
                    await _context.Dialogs.ShowMessageAsync(T("Tonga-Pilot 更新"),
                        T("启动器更新失败，已保留或恢复原版本。请查看日志后重试。"), UserMessageKind.Warning).ConfigureAwait(true);
                }
            }
            LauncherUpdateStorage.Cleanup(_context.Paths.LauncherUpdateDownloadsDirectory,
                _context.Paths.LauncherUpdateStagingDirectory);
        }
        catch (Exception ex)
        {
            _context.Log.Warn("Could not process the launcher update result: " + ex.Message);
        }
    }

    public async Task CheckAsync(bool manual = true)
    {
        if (_disposed || _checking || _running)
            return;
        var version = Interlocked.Increment(ref _checkVersion);
        _checkCts?.Cancel();
        _checkCts?.Dispose();
        _checkCts = CancellationTokenSource.CreateLinkedTokenSource(_context.Lifetime);
        _checkCts.CancelAfter(TimeSpan.FromSeconds(20));
        _checking = true;
        _usedMirror = false;
        _activeSource = _repository;
        _state = UpdateState.Checking;
        _statusOverrideSource = null;
        _statusSeverity = RuntimeStatusSeverity.Neutral;
        NotifyAll();
        try
        {
            var cache = _cache;
            var fetched = await FetchLatestWithFallbackAsync(cache, _checkCts.Token).ConfigureAwait(true);
            var check = fetched.Check;
            if (version != _checkVersion || _disposed)
                return;
            _activeSource = fetched.Source;
            _usedMirror = !string.Equals(_activeSource.Url, _repository.Url, StringComparison.OrdinalIgnoreCase);
            if (cache is not null && check.Manifest.Version.CompareTo(cache.Manifest.Version) < 0)
            {
                _activeSource = _repository;
                _usedMirror = false;
                _manifest = cache.Manifest;
                _asset = _manifest.FindAsset(_context.Version.UpdateFlavor);
                _notes = _manifest.ResolveNotes(_context.Localization.CurrentLanguage);
                _notesUpdatedAtUtc = cache.ManifestUpdatedAtUtc;
                RefreshNotesDocument();
                _updateAvailable = false;
                _state = UpdateState.SourceRegression;
                _context.Log.Warn("Launcher update source returned a version older than the cached manifest; the cache was retained.");
                NotifyAll();
                return;
            }

            var change = LauncherUpdateCache.Classify(cache, check);
            var now = DateTimeOffset.UtcNow;
            var entry = new LauncherUpdateCacheEntry(
                _repository.Url,
                check.Manifest,
                check.ManifestJson,
                _usedMirror ? null : check.ManifestUpdatedAtUtc,
                _usedMirror ? null : check.ETag,
                now);
            if (change is LauncherUpdateCacheChange.NoCache or LauncherUpdateCacheChange.Updated)
            {
                if (LauncherUpdateCache.TrySave(_context.Paths.LauncherUpdateCachePath, entry))
                    _cache = entry;
            }

            _manifest = check.Manifest;
            _asset = _manifest.FindAsset(_context.Version.UpdateFlavor);
            _notes = _manifest.ResolveNotes(_context.Localization.CurrentLanguage);
            _notesUpdatedAtUtc = check.ManifestUpdatedAtUtc;
            RefreshNotesDocument();
            var current = LauncherSemanticVersion.Parse(_context.Version.Number);
            _updateAvailable = _manifest.Version.CompareTo(current) > 0 && _asset is not null;
            _state = _updateAvailable ? UpdateState.Available :
                _manifest.Version.CompareTo(current) > 0 && _asset is null ? UpdateState.NoAsset : UpdateState.UpToDate;
            _statusOverrideSource = null;
            _statusSeverity = RuntimeStatusSeverity.Neutral;
            if (manual || _usedMirror || _updateAvailable || _state != UpdateState.UpToDate ||
                change is LauncherUpdateCacheChange.NoCache or LauncherUpdateCacheChange.Updated)
            {
                _context.Log.Info($"Launcher update check: remote {check.Manifest.Version}, current {_context.Version.Number}, " +
                                  $"flavor {_context.Version.UpdateFlavor ?? "(unknown)"}, source={_activeSource.Url}, " +
                                  $"updateAvailable={_updateAvailable}, notModified={check.IsNotModified}.");
            }
        }
        catch (OperationCanceledException) when (version != _checkVersion || _disposed)
        {
            return;
        }
        catch (OperationCanceledException)
        {
            _state = _manifest is null ? UpdateState.CheckFailed : UpdateState.CheckFailed;
            _context.Log.Warn("Launcher update check timed out.");
        }
        catch (Exception ex)
        {
            if (version != _checkVersion)
                return;
            _state = UpdateState.CheckFailed;
            _context.Log.Warn("Launcher update check failed: " + ex.Message);
        }
        finally
        {
            if (version == _checkVersion)
            {
                _checking = false;
                NotifyAll();
            }
        }
    }

    public void CancelCheck()
    {
        Interlocked.Increment(ref _checkVersion);
        try { _checkCts?.Cancel(); } catch { }
        if (_checking)
        {
            _checking = false;
            if (_state == UpdateState.Checking)
                _state = _manifest is null ? UpdateState.Idle : UpdateState.CheckFailed;
        }
        NotifyAll();
    }

    public void CancelDownload()
    {
        if (_state != UpdateState.Downloading || !_running)
            return;
        _userCanceled = true;
        try { _operationCts?.Cancel(); } catch { }
    }

    public async Task StartUpdateAsync()
    {
        if (_disposed || _checking || _running)
            return;
        if (_context.IsRconAuthenticated || _context.Runtime.IsFeatureUiShown)
        {
            await _context.Dialogs.ShowMessageAsync(T("Tonga-Pilot 更新"),
                T("请先返回启动页，完全退出游戏后再更新启动器。"), UserMessageKind.Information).ConfigureAwait(true);
            return;
        }
        if (ExternalBusyCheck?.Invoke() == true || _context.Runtime.IsRuntimeBusy || _context.Runtime.IsWaitingForLaunch)
        {
            await _context.Dialogs.ShowMessageAsync(T("Tonga-Pilot 更新"),
                T("正在启动、清理或操作人机插件，请完成后再更新启动器。"), UserMessageKind.Information).ConfigureAwait(true);
            return;
        }
        if (BfvLocator.FindAllRunning().Count > 0)
        {
            await _context.Dialogs.ShowMessageAsync(T("Tonga-Pilot 更新"),
                T("请先完全退出 Battlefield V，再更新启动器。"), UserMessageKind.Information).ConfigureAwait(true);
            return;
        }
        var manifest = _manifest;
        var asset = _asset;
        if (manifest is null || asset is null || !_updateAvailable)
            return;

        _running = true;
        _userCanceled = false;
        _operationCts?.Dispose();
        _operationCts = CancellationTokenSource.CreateLinkedTokenSource(_context.Lifetime);
        _operationCts.CancelAfter(TimeSpan.FromMinutes(30));
        var token = _operationCts.Token;
        var progressVersion = Interlocked.Increment(ref _downloadProgressVersion);
        _state = UpdateState.Downloading;
        _statusOverrideSource = null;
        _detailSource = null;
        _progressPercent = 0;
        NotifyAll();
        try
        {
            var downloads = Path.Combine(_context.Paths.LauncherUpdateDownloadsDirectory, manifest.Version.ToString());
            var archivePath = Path.Combine(downloads, asset.FileName);
            var progress = new CoalescingUiProgress<LauncherUpdateDownloadProgress>(
                _context.Dispatcher,
                value =>
                {
                    if (Volatile.Read(ref _downloadProgressVersion) != progressVersion ||
                        _state is not (UpdateState.Downloading or UpdateState.Verifying))
                        return;
                    OnDownloadProgress(value, asset.Size);
                });
            await DownloadVerifiedWithFallbackAsync(manifest, asset, archivePath, progress, token).ConfigureAwait(true);
            Interlocked.Increment(ref _downloadProgressVersion);
            _state = UpdateState.Verifying;
            _detailSource = null;
            _progressPercent = 100;
            NotifyAll();

            var stagingVersion = Path.Combine(_context.Paths.LauncherUpdateStagingDirectory,
                manifest.Version + "-" + Guid.NewGuid().ToString("N")[..8]);
            var packageDirectory = Path.Combine(stagingVersion, "package");
            Directory.CreateDirectory(stagingVersion);
            var extraction = await Task.Run(
                    () => LauncherUpdatePackage.Extract(archivePath, packageDirectory, manifest, asset.Flavor),
                    token)
                .ConfigureAwait(true);

            _state = UpdateState.Extracting;
            _detailSource = null;
            _progressPercent = 100;
            NotifyAll();

            var plan = LauncherUpdatePlan.Create(
                _context.Version.Number,
                manifest.Version.ToString(),
                _repository,
                _context.Version.UpdateFlavor ?? asset.Flavor,
                manifest,
                asset,
                _context.Paths.BaseDirectory,
                packageDirectory,
                _context.Paths.LauncherUpdateResultPath,
                Environment.ProcessId,
                extraction);
            var planPath = Path.Combine(stagingVersion, "apply-plan.json");
            plan.Save(planPath);

            if (BfvLocator.FindAllRunning().Count > 0 || _context.IsRconAuthenticated || _context.Runtime.IsFeatureUiShown)
            {
                _state = UpdateState.UpdateFailed;
                _statusOverrideSource = "请先完全退出 Battlefield V，再更新启动器。";
                _statusArgs = Array.Empty<object?>();
                _statusSeverity = RuntimeStatusSeverity.Warning;
                return;
            }

            var stagedExe = Path.Combine(packageDirectory, LauncherUpdatePackage.ExecutableName);
            var startInfo = new ProcessStartInfo(stagedExe)
            {
                WorkingDirectory = packageDirectory,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add("--apply-update");
            startInfo.ArgumentList.Add(planPath);
            _helperProcess = Process.Start(startInfo)
                ?? throw new InvalidOperationException("The staged update helper could not be started.");
            _context.Log.Info($"Started the staged update helper for {manifest.Version} from {packageDirectory}.");
            _state = UpdateState.Applying;
            _detailSource = null;
            NotifyAll();
            _context.RequestCloseForUpdate();
        }
        catch (OperationCanceledException) when (_userCanceled)
        {
            _context.Log.Info("Launcher update download was canceled by the user.");
            _state = UpdateState.Available;
            _detailSource = null;
            _progressPercent = null;
            _statusOverrideSource = "已取消下载。";
            _statusArgs = Array.Empty<object?>();
            _statusSeverity = RuntimeStatusSeverity.Warning;
        }
        catch (OperationCanceledException)
        {
            _context.Log.Error("Launcher update timed out or was interrupted.");
            _state = UpdateState.UpdateFailed;
            _detailSource = null;
            _progressPercent = null;
            _statusOverrideSource = null;
            _statusSeverity = RuntimeStatusSeverity.Error;
        }
        catch (Exception ex)
        {
            _context.Log.Error("Launcher update failed: " + ex.Message);
            _state = UpdateState.UpdateFailed;
            _detailSource = null;
            _progressPercent = null;
            _statusOverrideSource = null;
            _statusSeverity = RuntimeStatusSeverity.Error;
        }
        finally
        {
            Interlocked.Increment(ref _downloadProgressVersion);
            _running = false;
            if (_state != UpdateState.Applying)
                NotifyAll();
        }
    }

    private void OnDownloadProgress(LauncherUpdateDownloadProgress value, long total)
    {
        if (_state != UpdateState.Downloading && _state != UpdateState.Verifying)
            return;
        var receivedMb = value.BytesReceived / 1024d / 1024d;
        var totalMb = (value.TotalBytes ?? total) / 1024d / 1024d;
        _detailSource = "{0:0.0} / {1:0.0} MB";
        _detailArgs = new object?[] { receivedMb, totalMb };
        _progressPercent = total > 0 ? Math.Clamp(value.BytesReceived * 100d / total, 0, 100) : null;
        OnPropertyChanged(nameof(ProgressPercent));
        OnPropertyChanged(nameof(ProgressText));
        OnPropertyChanged(nameof(DetailText));
        OnPropertyChanged(nameof(HasDetail));
    }

    public async Task OpenReleaseAsync()
    {
        if (_running)
            return;
        try
        {
            await _context.Dialogs.OpenUrlAsync(_activeSource.ReleasesUrl).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _context.Log.Warn("Could not open the launcher release page: " + ex.Message);
            await _context.Dialogs.ShowMessageAsync(T("Tonga-Pilot 更新"),
                T("无法打开更新发布页，请检查默认浏览器设置。"), UserMessageKind.Warning).ConfigureAwait(true);
        }
    }

    public async Task OpenNotesLinkAsync(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return;
        try
        {
            await _context.Dialogs.OpenUrlAsync(uri.AbsoluteUri).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _context.Log.Warn("Could not open a link from the launcher release notes: " + ex.Message);
            await _context.Dialogs.ShowMessageAsync(T("Tonga-Pilot 更新"),
                T("无法打开更新说明中的链接，请检查默认浏览器设置。"), UserMessageKind.Warning).ConfigureAwait(true);
        }
    }

    private void RefreshNotesDocument()
    {
        _notesDocument = _notes?.HasText == true
            ? ReleaseNotesMarkdown.Parse(_notes.Text, _manifest?.Version.ToString())
            : ReleaseNotesDocument.Empty;
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        if (_manifest is not null)
        {
            _notes = _manifest.ResolveNotes(_context.Localization.CurrentLanguage);
            RefreshNotesDocument();
        }
        NotifyAll();
    }

    private async Task<(LauncherUpdateCheckResult Check, LauncherUpdateRepository Source)>
        FetchLatestWithFallbackAsync(LauncherUpdateCacheEntry? cache, CancellationToken cancellationToken)
    {
        var sources = new List<(LauncherUpdateRepository Repository, LauncherUpdateCacheEntry? Cache)>
        {
            (_repository, cache)
        };
        if (_mirror is not null &&
            !string.Equals(_mirror.Url, _repository.Url, StringComparison.OrdinalIgnoreCase))
            sources.Add((_mirror, null));

        var errors = new List<string>();
        foreach (var (source, cached) in sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            attempt.CancelAfter(SourceAttemptTimeout);
            try
            {
                var client = new LauncherUpdateClient(_http, source);
                var check = await client.FetchLatestAsync(cached, attempt.Token).ConfigureAwait(false);
                return (check, source);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                errors.Add($"{source.Name}: timed out after {(int)SourceAttemptTimeout.TotalSeconds} seconds");
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException)
            {
                errors.Add($"{source.Name}: {ex.Message}");
            }
        }

        throw new IOException("Could not read the launcher update manifest from the configured update sources. " +
                              string.Join(" | ", errors));
    }

    private async Task DownloadVerifiedWithFallbackAsync(
        LauncherReleaseManifest manifest,
        LauncherReleaseAsset asset,
        string destinationPath,
        IProgress<LauncherUpdateDownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        var hasDistinctMirror = _mirror is not null &&
                                !string.Equals(_mirror.Url, _repository.Url, StringComparison.OrdinalIgnoreCase);
        var sources = new List<LauncherUpdateRepository>();
        if (_usedMirror && hasDistinctMirror)
        {
            sources.Add(_mirror!);
            sources.Add(_repository);
        }
        else
        {
            sources.Add(_repository);
            if (hasDistinctMirror)
                sources.Add(_mirror!);
        }

        var errors = new List<string>();
        foreach (var source in sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var client = new LauncherUpdateClient(_http, source);
                await client.DownloadAndVerifyAsync(
                        manifest, asset, destinationPath, progress, cancellationToken, DownloadResponseTimeout)
                    .ConfigureAwait(false);
                _activeSource = source;
                _usedMirror = !string.Equals(source.Url, _repository.Url, StringComparison.OrdinalIgnoreCase);
                return;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                errors.Add($"{source.Name}: no download response within {(int)DownloadResponseTimeout.TotalSeconds} seconds");
                _context.Log.Warn($"Launcher update package response from {source.Url} timed out.");
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException)
            {
                errors.Add($"{source.Name}: {ex.Message}");
                _context.Log.Warn($"Launcher update package download from {source.Url} failed: {ex.Message}");
            }
        }

        throw new IOException("Could not download a verified launcher update package from the configured update sources. " +
                              string.Join(" | ", errors));
    }

    private void NotifyAll() => RaiseAllPropertiesChanged();
    private static string T(string source) => LauncherLocalization.T(source);
    private static string F(string source, params object?[] args) => LauncherLocalization.F(source, args);
    private static string Format(string source, object?[] args) => args.Length == 0 ? T(source) : F(source, args);

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _context.Localization.LanguageChanged -= OnLanguageChanged;
        CancelCheck();
        if (_state != UpdateState.Applying)
        {
            try { _operationCts?.Cancel(); } catch { }
            try
            {
                if (_helperProcess is { HasExited: false } helper)
                    helper.Kill(entireProcessTree: true);
            }
            catch { }
        }
        _operationCts?.Dispose();
        if (_ownsHttpClient)
            _http.Dispose();
        _helperProcess?.Dispose();
    }

    private enum UpdateState
    {
        Idle,
        Checking,
        UpToDate,
        Available,
        NoAsset,
        Downloading,
        Verifying,
        Extracting,
        Applying,
        CheckFailed,
        SourceRegression,
        UpdateFailed
    }
}
