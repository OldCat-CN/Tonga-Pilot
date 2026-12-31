using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using TongaPilot.Core;

namespace TongaPilot.Application.Services;

public enum ModCatalogAttachmentDownloadState
{
    Selecting,
    Downloading,
    Verifying,
    Completed,
    Failed,
    Canceled
}

public sealed record ModCatalogAttachmentDownloadRequest(
    string Key,
    string ModId,
    string AttachmentId,
    string FileName,
    Uri Url,
    long Size,
    string Sha256,
    string SnapshotRevision);

public sealed record ModCatalogAttachmentDownloadItem(
    string Key,
    string ModId,
    string AttachmentId,
    string FileName,
    Uri Url,
    long Size,
    string Sha256,
    string SnapshotRevision,
    ModCatalogAttachmentDownloadState State,
    long ReceivedBytes,
    string Error,
    string SavedPath);

/// <summary>
/// Downloads catalog attachments independently from installable packages. Each
/// attachment is saved to a user-selected path, verified, and never imported
/// into the local MOD library or passed to the Frosty installation component.
/// </summary>
public sealed class ModCatalogAttachmentDownloadService : IAsyncDisposable
{
    private static readonly Regex Sha256Pattern = new(
        "^[a-f0-9]{64}$", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private readonly AppPaths _paths;
    private readonly IUserDialogService _dialogs;
    private readonly HttpClient _http;
    private readonly LauncherLog _log;
    private readonly CancellationToken _lifetime;
    private readonly Func<string?>? _gameDirectory;
    private readonly object _gate = new();
    private readonly Dictionary<string, MutableItem> _items = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CancellationTokenSource> _active = new(StringComparer.Ordinal);
    private readonly HashSet<Task> _operations = new();
    private bool _disposed;

    public ModCatalogAttachmentDownloadService(
        AppPaths paths,
        IUserDialogService dialogs,
        HttpClient http,
        LauncherLog log,
        CancellationToken lifetime,
        Func<string?>? gameDirectory = null)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _lifetime = lifetime;
        _gameDirectory = gameDirectory;
    }

    public event EventHandler? Changed;

    public ModCatalogAttachmentDownloadItem? Get(string key)
    {
        lock (_gate)
            return _items.TryGetValue(key, out var item) ? item.ToRecord() : null;
    }

    public async Task DownloadAsync(ModCatalogAttachmentDownloadRequest request)
    {
        var completion = new TaskCompletionSource<object?>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _operations.Add(completion.Task);
        }

        try
        {
            await DownloadCoreAsync(request).ConfigureAwait(false);
            completion.TrySetResult(null);
        }
        catch (Exception ex)
        {
            completion.TrySetException(ex);
            throw;
        }
        finally
        {
            lock (_gate)
                _operations.Remove(completion.Task);
        }
    }

    private async Task DownloadCoreAsync(ModCatalogAttachmentDownloadRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateRequest(request);
        ModCatalogAttachmentDownloadItem? previous = null;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_active.ContainsKey(request.Key))
                return;
            if (_items.TryGetValue(request.Key, out var existing) &&
                existing.State == ModCatalogAttachmentDownloadState.Completed)
                previous = existing.ToRecord();
            _active.Add(request.Key, null!);
            _items[request.Key] = new MutableItem(request, ModCatalogAttachmentDownloadState.Selecting);
        }

        RaiseChanged();
        try
        {
            var destination = await _dialogs
                .PickSaveFileAsync(LauncherLocalization.T("保存附件"), request.FileName)
                .ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(destination))
            {
                lock (_gate)
                {
                    _active.Remove(request.Key);
                    if (previous is not null)
                    {
                        _items[request.Key] = new MutableItem(request, previous.State)
                        {
                            ReceivedBytes = previous.ReceivedBytes,
                            Error = previous.Error,
                            SavedPath = previous.SavedPath
                        };
                    }
                    else
                    {
                        _items.Remove(request.Key);
                    }
                }

                RaiseChanged();
                return;
            }

            if (!IsAllowedDestination(destination))
            {
                SetFailed(request.Key, LauncherLocalization.T("无法保存到启动器或游戏目录，请选择其他位置。"));
                return;
            }

            CancellationTokenSource activeCts;
            lock (_gate)
            {
                if (!_active.ContainsKey(request.Key))
                    return;
                activeCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime);
                _active[request.Key] = activeCts;
                var item = _items[request.Key];
                item.State = ModCatalogAttachmentDownloadState.Downloading;
                item.ReceivedBytes = 0;
                item.Error = string.Empty;
                item.SavedPath = string.Empty;
            }

            RaiseChanged();
            var progress = new InlineProgress(value => UpdateProgress(request.Key, value));
            var verified = await ModAttachmentDownloader.DownloadAndVerifyAsync(
                _http,
                request.Url,
                request.Size,
                request.Sha256,
                destination,
                progress,
                activeCts.Token).ConfigureAwait(false);
            lock (_gate)
            {
                var item = _items[request.Key];
                item.State = ModCatalogAttachmentDownloadState.Completed;
                item.ReceivedBytes = verified.Size;
                item.Error = string.Empty;
                item.SavedPath = verified.FilePath;
            }

            _log.Info("Catalog attachment verified and saved to the user-selected path.");
        }
        catch (OperationCanceledException)
        {
            lock (_gate)
            {
                if (_items.TryGetValue(request.Key, out var item))
                {
                    item.State = ModCatalogAttachmentDownloadState.Canceled;
                    item.Error = string.Empty;
                    item.SavedPath = string.Empty;
                }
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or
                                       IOException or InvalidDataException or
                                       UnauthorizedAccessException or ArgumentException)
        {
            SetFailed(request.Key, DescribeFailure(ex));
            _log.Warn("Catalog attachment download failed: " + ex.GetType().Name);
        }
        catch (Exception ex)
        {
            SetFailed(request.Key, LauncherLocalization.T("附件下载失败，请重试。"));
            _log.Warn("Catalog attachment download failed unexpectedly: " + ex.GetType().Name);
        }
        finally
        {
            CancellationTokenSource? cts = null;
            lock (_gate)
            {
                if (_active.TryGetValue(request.Key, out var active))
                {
                    cts = active;
                    _active.Remove(request.Key);
                }
            }

            try { cts?.Dispose(); } catch { }
            RaiseChanged();
        }
    }

    public void Cancel(string key)
    {
        CancellationTokenSource? cts = null;
        lock (_gate)
            _active.TryGetValue(key, out cts);
        if (cts is null)
            return;
        try { cts.Cancel(); } catch { }
    }

    public async Task OpenContainingFolderAsync(string key)
    {
        ModCatalogAttachmentDownloadItem? item;
        lock (_gate)
            item = _items.TryGetValue(key, out var mutable) ? mutable.ToRecord() : null;
        if (item is null || item.State != ModCatalogAttachmentDownloadState.Completed)
            return;
        var directory = Path.GetDirectoryName(item.SavedPath);
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            return;
        await _dialogs.OpenPathAsync(directory).ConfigureAwait(false);
    }

    private void UpdateProgress(string key, long received)
    {
        lock (_gate)
        {
            if (!_items.TryGetValue(key, out var item) ||
                item.State is not (ModCatalogAttachmentDownloadState.Downloading or
                    ModCatalogAttachmentDownloadState.Verifying))
                return;
            item.ReceivedBytes = Math.Clamp(received, 0, item.Size);
            if (received >= item.Size)
                item.State = ModCatalogAttachmentDownloadState.Verifying;
        }

        RaiseChanged();
    }

    private void SetFailed(string key, string error)
    {
        lock (_gate)
        {
            if (_items.TryGetValue(key, out var item))
            {
                item.State = ModCatalogAttachmentDownloadState.Failed;
                item.Error = error;
                item.SavedPath = string.Empty;
            }
        }

        RaiseChanged();
    }

    private bool IsAllowedDestination(string destination)
    {
        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(destination);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(Path.GetFileName(fullPath)))
            return false;
        var protectedDirectories = new List<string>
        {
            _paths.BaseDirectory,
            _paths.LauncherDataDirectory,
            _paths.RoamingDirectory
        };
        var gameDirectory = ResolveGameDirectory(_gameDirectory?.Invoke());
        if (!string.IsNullOrWhiteSpace(gameDirectory))
            protectedDirectories.Add(gameDirectory);
        foreach (var directory in protectedDirectories)
        {
            try
            {
                if (IsWithinDirectory(fullPath, directory))
                    return false;
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return false;
            }
        }

        return true;
    }

    private static string? ResolveGameDirectory(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;
        try
        {
            var fullPath = Path.GetFullPath(path.Trim());
            return Path.GetExtension(fullPath).Equals(".exe", StringComparison.OrdinalIgnoreCase)
                ? Path.GetDirectoryName(fullPath)
                : fullPath;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private static bool IsWithinDirectory(string path, string directory)
    {
        var fullPath = Path.GetFullPath(path);
        var fullDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        if (string.Equals(fullPath, fullDirectory, StringComparison.OrdinalIgnoreCase))
            return true;
        var prefix = fullDirectory + Path.DirectorySeparatorChar;
        return fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static void ValidateRequest(ModCatalogAttachmentDownloadRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Key) ||
            string.IsNullOrWhiteSpace(request.ModId) ||
            string.IsNullOrWhiteSpace(request.AttachmentId) ||
            string.IsNullOrWhiteSpace(request.FileName) ||
            request.FileName.Length > 255 ||
            !string.Equals(Path.GetFileName(request.FileName), request.FileName, StringComparison.Ordinal) ||
            request.FileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            request.Url is null ||
            !string.Equals(request.Url.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrEmpty(request.Url.UserInfo) ||
            request.Size <= 0 ||
            !Sha256Pattern.IsMatch(request.Sha256))
        {
            throw new ArgumentException("The catalog attachment download request is invalid.", nameof(request));
        }
    }

    private static string DescribeFailure(Exception exception) => exception switch
    {
        HttpRequestException http when http.StatusCode is not null =>
            LauncherLocalization.F("附件下载失败（HTTP {0}）。", (int)http.StatusCode!.Value),
        HttpRequestException =>
            LauncherLocalization.T("附件下载失败，请检查网络后重试。"),
        TaskCanceledException =>
            LauncherLocalization.T("附件下载超时，请重试。"),
        InvalidDataException =>
            LauncherLocalization.T("附件大小或 SHA-256 校验失败，未保存文件。"),
        UnauthorizedAccessException =>
            LauncherLocalization.T("无法写入所选位置，请检查权限。"),
        IOException =>
            LauncherLocalization.T("无法写入所选位置，请检查磁盘空间或权限。"),
        _ => LauncherLocalization.T("附件下载失败，请重试。")
    };

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    public async ValueTask DisposeAsync()
    {
        Task[] operations;
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            foreach (var active in _active.Values)
            {
                try { active?.Cancel(); } catch { }
            }
            operations = _operations.ToArray();
        }

        try { await Task.WhenAll(operations).ConfigureAwait(false); } catch { }
    }

    private sealed class MutableItem
    {
        public MutableItem(ModCatalogAttachmentDownloadRequest request,
            ModCatalogAttachmentDownloadState state)
        {
            Key = request.Key;
            ModId = request.ModId;
            AttachmentId = request.AttachmentId;
            FileName = request.FileName;
            Url = request.Url;
            Size = request.Size;
            Sha256 = request.Sha256;
            SnapshotRevision = request.SnapshotRevision;
            State = state;
        }

        public string Key { get; }
        public string ModId { get; }
        public string AttachmentId { get; }
        public string FileName { get; }
        public Uri Url { get; }
        public long Size { get; }
        public string Sha256 { get; }
        public string SnapshotRevision { get; }
        public ModCatalogAttachmentDownloadState State { get; set; }
        public long ReceivedBytes { get; set; }
        public string Error { get; set; } = string.Empty;
        public string SavedPath { get; set; } = string.Empty;

        public ModCatalogAttachmentDownloadItem ToRecord() => new(
            Key, ModId, AttachmentId, FileName, Url, Size, Sha256, SnapshotRevision,
            State, ReceivedBytes, Error, SavedPath);
    }

    private sealed class InlineProgress : IProgress<long>
    {
        private readonly Action<long> _report;
        public InlineProgress(Action<long> report) => _report = report;
        public void Report(long value) => _report(value);
    }
}
