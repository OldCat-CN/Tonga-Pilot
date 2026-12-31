using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using TongaPilot.Core;

namespace TongaPilot.Application.Services;

public enum ModCatalogDownloadState
{
    Queued,
    Downloading,
    Importing,
    Completed,
    AlreadyPresent,
    Failed,
    Canceled
}

public sealed record ModCatalogDownloadRequest(
    string Key,
    string ModId,
    string ArtifactId,
    string ModTitle,
    string FileName,
    Uri Url,
    long Size,
    string Sha256,
    string SnapshotRevision,
    ModCatalogDetailSnapshot? CatalogDetail = null);

public sealed record ModCatalogDownloadItem(
    string Key,
    string ModId,
    string ArtifactId,
    string ModTitle,
    string FileName,
    Uri Url,
    long Size,
    string Sha256,
    string SnapshotRevision,
    ModCatalogDownloadState State,
    long ReceivedBytes,
    string Error);

/// <summary>
/// Serial, in-memory download queue for catalog packages. The queue pins the
/// URL, size, digest and revision from the snapshot captured at enqueue time.
/// It only downloads and validates packages; installing remains an explicit
/// action on the MOD Management page.
/// </summary>
public sealed class ModCatalogDownloadService : IAsyncDisposable
{
    private readonly AppPaths _paths;
    private readonly ModManagerService _mods;
    private readonly ModBuildService _builder;
    private readonly HttpClient _http;
    private readonly LauncherLog _log;
    private readonly CancellationToken _lifetime;
    private readonly Func<bool>? _isGameRunning;
    private readonly object _gate = new();
    private readonly List<MutableDownloadItem> _items = new();
    private CancellationTokenSource? _workerCts;
    private CancellationTokenSource? _activeCts;
    private Task? _worker;
    private string? _activeKey;
    private bool _disposed;

    public ModCatalogDownloadService(
        AppPaths paths,
        ModManagerService mods,
        ModBuildService builder,
        HttpClient http,
        LauncherLog log,
        CancellationToken lifetime,
        Func<bool>? isGameRunning = null)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _mods = mods ?? throw new ArgumentNullException(nameof(mods));
        _builder = builder ?? throw new ArgumentNullException(nameof(builder));
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _lifetime = lifetime;
        _isGameRunning = isGameRunning;
    }

    public event EventHandler? Changed;

    public bool IsBusy
    {
        get
        {
            lock (_gate)
                return _worker is not null;
        }
    }

    public bool IsLibraryBusy
    {
        get
        {
            try
            {
                return _builder.IsBuilding || (_isGameRunning?.Invoke() ?? BfvLocator.FindRunning() is not null);
            }
            catch
            {
                return true;
            }
        }
    }

    public IReadOnlyList<ModCatalogDownloadItem> Items
    {
        get
        {
            lock (_gate)
                return _items.Select(item => item.ToRecord()).ToArray();
        }
    }

    public async Task EnqueueAsync(IReadOnlyList<ModCatalogDownloadRequest> requests)
    {
        ArgumentNullException.ThrowIfNull(requests);
        if (requests.Count == 0)
            return;
        var startWorker = false;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_worker is not null)
                throw new InvalidOperationException(LauncherLocalization.T("已有下载任务正在执行，请等待完成。"));
        }

        if (IsLibraryBusy)
            throw new InvalidOperationException(LauncherLocalization.T("BFV 正在运行或正在安装 MOD，请退出游戏并等待结束后再下载。"));

        var normalized = new List<ModCatalogDownloadRequest>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var request in requests)
        {
            if (request is null)
                continue;
            ValidateRequest(request);
            var key = request.ModId + ":" + request.ArtifactId + ":" + request.Sha256;
            if (!seen.Add(key))
                continue;
            normalized.Add(request with { Key = key });
        }

        if (normalized.Count == 0)
            return;

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_worker is not null)
                throw new InvalidOperationException(LauncherLocalization.T("已有下载任务正在执行，请等待完成。"));
            _items.RemoveAll(item => item.State is ModCatalogDownloadState.Completed or
                ModCatalogDownloadState.AlreadyPresent or ModCatalogDownloadState.Failed or
                ModCatalogDownloadState.Canceled);
            foreach (var request in normalized)
                _items.Add(new MutableDownloadItem(request));
            _workerCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime);
            var token = _workerCts.Token;
            _worker = Task.Run(() => ProcessAsync(token), CancellationToken.None);
            startWorker = true;
        }

        if (startWorker)
            RaiseChanged();
        await Task.CompletedTask;
    }

    public void CancelItem(string key)
    {
        CancellationTokenSource? cancel = null;
        var changed = false;
        lock (_gate)
        {
            var item = _items.FirstOrDefault(candidate => string.Equals(candidate.Key, key, StringComparison.Ordinal));
            if (item is null)
                return;
            if (item.State == ModCatalogDownloadState.Queued)
            {
                item.State = ModCatalogDownloadState.Canceled;
                item.Error = string.Empty;
                changed = true;
            }
            else if (string.Equals(_activeKey, key, StringComparison.Ordinal) && _activeCts is not null)
            {
                cancel = _activeCts;
            }
        }

        if (cancel is not null)
        {
            try { cancel.Cancel(); } catch { }
        }

        if (changed)
            RaiseChanged();
    }

    public void CancelAll()
    {
        CancellationTokenSource? active = null;
        var changed = false;
        lock (_gate)
        {
            foreach (var item in _items.Where(item => item.State == ModCatalogDownloadState.Queued))
            {
                item.State = ModCatalogDownloadState.Canceled;
                item.Error = string.Empty;
                changed = true;
            }

            if (_activeCts is not null)
                active = _activeCts;
        }

        if (active is not null)
        {
            try { active.Cancel(); } catch { }
        }

        if (changed)
            RaiseChanged();
    }

    public void ClearFinished()
    {
        lock (_gate)
        {
            if (_worker is not null)
                return;
            _items.RemoveAll(item => item.State is not (ModCatalogDownloadState.Queued or
                ModCatalogDownloadState.Downloading or ModCatalogDownloadState.Importing));
        }

        RaiseChanged();
    }

    public Task WaitForIdleAsync()
    {
        Task? worker;
        lock (_gate)
            worker = _worker;
        return worker ?? Task.CompletedTask;
    }

    private async Task ProcessAsync(CancellationToken workerToken)
    {
        try
        {
            while (true)
            {
                MutableDownloadItem? next;
                CancellationTokenSource? activeCts;
                lock (_gate)
                {
                    next = _items.FirstOrDefault(item => item.State == ModCatalogDownloadState.Queued);
                    if (next is null)
                        break;
                    next.State = ModCatalogDownloadState.Downloading;
                    next.ReceivedBytes = 0;
                    _activeKey = next.Key;
                    activeCts = CancellationTokenSource.CreateLinkedTokenSource(workerToken);
                    _activeCts = activeCts;
                }

                RaiseChanged();
                var stagingDirectory = Path.Combine(
                    _paths.ModCatalogDownloadsDirectory, Guid.NewGuid().ToString("N"));
                try
                {
                    activeCts.Token.ThrowIfCancellationRequested();
                    var existing = _mods.FindBySha256(next.Sha256);
                    if (existing is not null)
                    {
                        lock (_gate)
                        {
                            next.State = ModCatalogDownloadState.AlreadyPresent;
                            next.Error = string.Empty;
                        }

                        continue;
                    }

                    Directory.CreateDirectory(stagingDirectory);
                    var destination = Path.Combine(stagingDirectory, next.FileName);
                    var progress = new InlineProgress(value => UpdateProgress(next.Key, value));
                    var verified = await ModPackageDownloader.DownloadAndVerifyAsync(
                        _http,
                        next.Url,
                        next.Size,
                        next.Sha256,
                        destination,
                        progress,
                        activeCts.Token).ConfigureAwait(false);
                    activeCts.Token.ThrowIfCancellationRequested();
                    if (_builder.IsBuilding || (_isGameRunning?.Invoke() ?? BfvLocator.FindRunning() is not null))
                        throw new InvalidOperationException(LauncherLocalization.T("BFV 正在运行或正在安装 MOD，下载文件已校验但尚未加入本地插件目录。"));

                    lock (_gate)
                    {
                        next.State = ModCatalogDownloadState.Importing;
                        next.Error = string.Empty;
                    }
                    RaiseChanged();
                    var imported = _mods.ImportVerified(
                        verified.FilePath, next.Sha256, next.Size, next.CatalogDetail);
                    lock (_gate)
                    {
                        next.State = imported.Outcome == ModCatalogImportOutcome.Imported
                            ? ModCatalogDownloadState.Completed
                            : ModCatalogDownloadState.AlreadyPresent;
                        next.Error = string.Empty;
                    }

                    _log.Info("Catalog MOD package verified and added to the local library.");
                }
                catch (OperationCanceledException)
                {
                    lock (_gate)
                    {
                        next.State = ModCatalogDownloadState.Canceled;
                        next.Error = string.Empty;
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or
                                               IOException or InvalidDataException or UnauthorizedAccessException or
                                               InvalidOperationException or ArgumentException)
                {
                    lock (_gate)
                    {
                        next.State = ModCatalogDownloadState.Failed;
                        next.Error = DescribeFailure(ex);
                    }

                    _log.Warn("Catalog MOD package download failed: " + ex.GetType().Name);
                }
                finally
                {
                    lock (_gate)
                    {
                        _activeCts?.Dispose();
                        _activeCts = null;
                        _activeKey = null;
                    }

                    try
                    {
                        if (Directory.Exists(stagingDirectory))
                            Directory.Delete(stagingDirectory, recursive: true);
                    }
                    catch
                    {
                        // The staging folder is disposable and may be retried by the OS.
                    }

                    RaiseChanged();
                }
            }
        }
        finally
        {
            lock (_gate)
            {
                if (workerToken.IsCancellationRequested)
                {
                    foreach (var item in _items.Where(item => item.State == ModCatalogDownloadState.Queued))
                    {
                        item.State = ModCatalogDownloadState.Canceled;
                        item.Error = string.Empty;
                    }
                }

                _worker = null;
                if (_workerCts is not null)
                {
                    try { _workerCts.Dispose(); } catch { }
                    _workerCts = null;
                }
            }

            RaiseChanged();
        }
    }

    private void UpdateProgress(string key, long received)
    {
        var changed = false;
        lock (_gate)
        {
            var item = _items.FirstOrDefault(candidate => string.Equals(candidate.Key, key, StringComparison.Ordinal));
            if (item is not null &&
                item.State == ModCatalogDownloadState.Downloading &&
                item.ReceivedBytes != received)
            {
                item.ReceivedBytes = Math.Clamp(received, 0, item.Size);
                changed = true;
            }
        }

        if (changed)
            RaiseChanged();
    }

    private static void ValidateRequest(ModCatalogDownloadRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.ModId) ||
            string.IsNullOrWhiteSpace(request.ArtifactId) ||
            string.IsNullOrWhiteSpace(request.FileName) ||
            request.Url is null ||
            !string.Equals(request.Url.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrEmpty(request.Url.UserInfo) ||
            request.Size <= 0 ||
            request.Size > ModPackageReader.MaximumFileSize ||
            !ModManifestEntry.TryNormalizeSha256(request.Sha256, out _) ||
            !Path.GetExtension(request.FileName).Equals(".fbmod", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.GetFileName(request.FileName), request.FileName, StringComparison.Ordinal) ||
            request.FileName.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 ||
            request.FileName.Any(character => character < 32 || character == 127))
        {
            throw new ArgumentException("The catalog download request is invalid.");
        }
    }

    private static string DescribeFailure(Exception exception) => exception switch
    {
        HttpRequestException http when http.StatusCode is not null =>
            LauncherLocalization.F("下载失败（HTTP {0}）。", (int)http.StatusCode.Value),
        HttpRequestException => LauncherLocalization.T("下载失败，请检查网络或目录来源后重试。"),
        TaskCanceledException => LauncherLocalization.T("下载超时，请重试。"),
        UnauthorizedAccessException => LauncherLocalization.T("无法写入本地插件目录，请检查启动器数据目录权限。"),
        _ => exception.Message
    };

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    public async ValueTask DisposeAsync()
    {
        Task? worker;
        CancellationTokenSource? cts;
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            worker = _worker;
            cts = _workerCts;
            _activeCts?.Cancel();
        }

        try { cts?.Cancel(); } catch { }
        if (worker is not null)
        {
            try { await worker.ConfigureAwait(false); } catch { }
        }

        lock (_gate)
        {
            try { cts?.Dispose(); } catch { }
            _workerCts = null;
            _activeCts?.Dispose();
            _activeCts = null;
        }
    }

    private sealed class MutableDownloadItem
    {
        public MutableDownloadItem(ModCatalogDownloadRequest request)
        {
            Key = request.Key;
            ModId = request.ModId;
            ArtifactId = request.ArtifactId;
            ModTitle = request.ModTitle;
            FileName = request.FileName;
            Url = request.Url;
            Size = request.Size;
            Sha256 = request.Sha256;
            SnapshotRevision = request.SnapshotRevision;
            CatalogDetail = request.CatalogDetail;
        }

        public string Key { get; }
        public string ModId { get; }
        public string ArtifactId { get; }
        public string ModTitle { get; }
        public string FileName { get; }
        public Uri Url { get; }
        public long Size { get; }
        public string Sha256 { get; }
        public string SnapshotRevision { get; }
        public ModCatalogDetailSnapshot? CatalogDetail { get; }
        public ModCatalogDownloadState State { get; set; } = ModCatalogDownloadState.Queued;
        public long ReceivedBytes { get; set; }
        public string Error { get; set; } = string.Empty;

        public ModCatalogDownloadItem ToRecord() => new(
            Key, ModId, ArtifactId, ModTitle, FileName, Url, Size, Sha256, SnapshotRevision,
            State, ReceivedBytes, Error);
    }

    private sealed class InlineProgress : IProgress<long>
    {
        private readonly Action<long> _report;

        public InlineProgress(Action<long> report) => _report = report;

        public void Report(long value) => _report(value);
    }
}
