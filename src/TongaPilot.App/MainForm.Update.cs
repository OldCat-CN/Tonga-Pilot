using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

public sealed partial class MainForm
{
    private readonly HttpClient _launcherUpdateHttp = CreateLauncherUpdateHttpClient();
    private LauncherUpdateCard _launcherUpdateCard = null!;
    private LauncherUpdateRepository _launcherUpdateRepository = LauncherUpdateRepository.Default;
    private LauncherUpdateRepository _launcherUpdateCheckedRepository = LauncherUpdateRepository.Default;
    private LauncherReleaseManifest? _launcherUpdateManifest;
    private LauncherReleaseAsset? _launcherUpdateAsset;
    private LauncherUpdateCacheEntry? _launcherUpdateCache;
    private CancellationTokenSource? _launcherUpdateCheckCts;
    private CancellationTokenSource? _launcherUpdateOperationCts;
    private int _launcherUpdateCheckVersion;
    private int _launcherUpdateOperationVersion;
    private bool _launcherUpdateOperationRunning;
    private bool _launcherUpdateApplying;
    private bool _launcherUpdateUserCanceled;
    private Process? _launcherUpdateHelper;

    private static HttpClient CreateLauncherUpdateHttpClient()
    {
        var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Tonga-Pilot/" + LauncherVersion.Number);
        return client;
    }

    private void InitializeLauncherUpdateCard()
    {
        _launcherUpdateRepository = LauncherUpdateRepository.Resolve(_settings.LauncherUpdateRepositoryUrl);
        _launcherUpdateCard.CheckRequested += async (_, _) => await CheckLauncherUpdatesAsync(manual: true);
        _launcherUpdateCard.UpdateRequested += async (_, _) => await StartLauncherUpdateAsync();
        _launcherUpdateCard.CancelRequested += (_, _) => CancelLauncherUpdateDownload();
        _launcherUpdateCard.OpenReleaseRequested += (_, _) => OpenLauncherReleasePage();
        _launcherUpdateCard.ResetForRepository(_launcherUpdateRepository);
        _launcherUpdateCard.SetRepository(_launcherUpdateRepository);
        RestoreLauncherUpdateCache(_launcherUpdateRepository);
        if (_settings.AutoCheckLauncherUpdates && !_uiSmokeTest)
        {
            // Prepare only the display here; the network check still starts
            // after the shell is visible in MainForm_Shown.
            _launcherUpdateCard.PrepareCheckDisplay();
        }
    }

    private void RestoreLauncherUpdateCache(LauncherUpdateRepository repository)
    {
        _launcherUpdateCache = LauncherUpdateCache.TryLoad(_paths.LauncherUpdateCachePath, repository);
        if (_launcherUpdateCache is not { } cached)
            return;

        _launcherUpdateManifest = cached.Manifest;
        _launcherUpdateAsset = null;
        _launcherUpdateCheckedRepository = repository;
        _launcherUpdateCard.ShowCachedManifest(cached.Manifest, cached.ManifestUpdatedAtUtc);
        _log.Info($"Loaded cached launcher release notes: v{cached.Manifest.Version} from {repository.Url}.");
    }

    private async Task CheckLauncherUpdatesAsync(bool manual)
    {
        if (_closing || IsDisposed || _launcherUpdateCard is null || _launcherUpdateOperationRunning)
            return;
        if (_launcherUpdateCheckCts is not null)
            return;

        var repository = LauncherUpdateRepository.Resolve(_settings.LauncherUpdateRepositoryUrl);
        _launcherUpdateRepository = repository;
        _launcherUpdateCard.SetRepository(repository);
        var checkVersion = ++_launcherUpdateCheckVersion;
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        cancellation.CancelAfter(TimeSpan.FromSeconds(20));
        _launcherUpdateCheckCts = cancellation;
        _launcherUpdateCard.BeginCheck();
        _log.Info($"Checking launcher update: current {LauncherVersion.Number}, source {repository.Url}.");

        try
        {
            var cached = _launcherUpdateCache is { } candidate &&
                         string.Equals(candidate.RepositoryUrl, repository.Url, StringComparison.OrdinalIgnoreCase)
                ? candidate
                : null;
            var client = new LauncherUpdateClient(_launcherUpdateHttp, repository);
            var check = await client.FetchLatestAsync(cached, cancellation.Token).ConfigureAwait(true);
            var manifest = check.Manifest;
            if (checkVersion != _launcherUpdateCheckVersion || _closing || IsDisposed)
                return;

            var cacheChange = LauncherUpdateCache.Classify(cached, check);
            if (cacheChange == LauncherUpdateCacheChange.SourceOlder)
            {
                _log.Warn($"Launcher update source returned {manifest.Version}, " +
                          $"older than cached {cached!.Manifest.Version}; keeping cached release notes.");
                _launcherUpdateManifest = cached.Manifest;
                _launcherUpdateAsset = null;
                _launcherUpdateCheckedRepository = repository;
                _launcherUpdateCard.SetSourceRegression();
                return;
            }

            var displayManifest = manifest;
            var displayUpdatedAt = check.ManifestUpdatedAtUtc;
            if (cacheChange is LauncherUpdateCacheChange.NoCache or LauncherUpdateCacheChange.Updated)
            {
                var entry = new LauncherUpdateCacheEntry(
                    repository.Url,
                    manifest,
                    check.ManifestJson,
                    check.ManifestUpdatedAtUtc,
                    check.ETag,
                    DateTimeOffset.UtcNow);
                _launcherUpdateCache = entry;
                if (!LauncherUpdateCache.TrySave(_paths.LauncherUpdateCachePath, entry))
                    _log.Warn("Could not save the launcher update manifest cache.");
            }
            else if (cached is not null)
            {
                // A successful re-check without a changed manifest must not
                // replace the cached notes or their original update time.
                displayManifest = cached.Manifest;
                displayUpdatedAt = cached.ManifestUpdatedAtUtc;
            }

            var current = LauncherSemanticVersion.Parse(LauncherVersion.Number);
            var updateAvailable = manifest.Version.CompareTo(current) > 0;
            var flavor = LauncherVersion.UpdateFlavor;
            var asset = updateAvailable && flavor is not null ? manifest.FindAsset(flavor) : null;
            _launcherUpdateManifest = manifest;
            _launcherUpdateAsset = asset;
            _launcherUpdateCheckedRepository = repository;
            _launcherUpdateCard.ApplyCheckResult(
                displayManifest,
                asset,
                updateAvailable,
                displayUpdatedAt);
            _log.Info($"Launcher update check: latest {manifest.Version} from {repository.Url}" +
                      $" (available={updateAvailable}, cache={cacheChange}, flavor={flavor ?? "unknown"}, " +
                      $"asset={asset?.FileName ?? "none"}).");
        }
        catch (OperationCanceledException)
        {
            if (checkVersion != _launcherUpdateCheckVersion || _closing || IsDisposed)
                return;
            _log.Warn("Launcher update check timed out.");
            _launcherUpdateCard.SetCheckFailed();
        }
        catch (Exception ex)
        {
            if (checkVersion != _launcherUpdateCheckVersion || _closing || IsDisposed)
                return;
            _log.Warn("Launcher update check failed: " + ex.Message);
            _launcherUpdateCard.SetCheckFailed();
        }
        finally
        {
            if (checkVersion == _launcherUpdateCheckVersion &&
                ReferenceEquals(_launcherUpdateCheckCts, cancellation))
            {
                _launcherUpdateCheckCts = null;
            }
            cancellation.Dispose();
        }
    }

    private void CancelLauncherUpdateCheck()
    {
        _launcherUpdateCheckVersion++;
        var check = _launcherUpdateCheckCts;
        _launcherUpdateCheckCts = null;
        try { check?.Cancel(); } catch { }
    }

    private void OnLauncherUpdateRepositoryChanged()
    {
        if (_closing || _launcherUpdateOperationRunning)
            return;

        CancelLauncherUpdateCheck();
        _launcherUpdateManifest = null;
        _launcherUpdateAsset = null;
        _launcherUpdateCache = null;
        _launcherUpdateRepository = LauncherUpdateRepository.Resolve(_settings.LauncherUpdateRepositoryUrl);
        _launcherUpdateCheckedRepository = _launcherUpdateRepository;
        _launcherUpdateCard.ResetForRepository(_launcherUpdateRepository);
        _launcherUpdateCard.SetRepository(_launcherUpdateRepository);
        RestoreLauncherUpdateCache(_launcherUpdateRepository);
        _log.Info("Launcher update repository changed to " + _launcherUpdateRepository.Url + ".");
        _ = CheckLauncherUpdatesAsync(manual: true);
    }

    private async Task StartLauncherUpdateAsync()
    {
        if (_closing || IsDisposed || _launcherUpdateOperationRunning || _launcherUpdateCheckCts is not null)
            return;
        if (_launcherUpdateManifest is null || _launcherUpdateAsset is null)
            return;

        var manifest = _launcherUpdateManifest;
        var asset = _launcherUpdateAsset;
        var repository = _launcherUpdateCheckedRepository;
        if (manifest.Version.CompareTo(LauncherSemanticVersion.Parse(LauncherVersion.Number)) <= 0 ||
            LauncherVersion.UpdateFlavor is null)
        {
            return;
        }

        if (_featureUiShown || _rcon?.IsAuthenticated == true)
        {
            ShowLauncherUpdateBlocked("请先返回启动页，完全退出游戏后再更新启动器。");
            return;
        }

        if (_launchWaitCts is not null || _startGameButton is { Enabled: false } ||
            _backgroundCleanupRunning || _botPluginOperationRunning)
        {
            ShowLauncherUpdateBlocked("正在启动、清理或操作人机插件，请完成后再更新启动器。");
            return;
        }

        if (BfvLocator.FindAllRunning().Count > 0)
        {
            ShowLauncherUpdateBlocked("请先完全退出 Battlefield V，再更新启动器。");
            return;
        }

        _launcherUpdateOperationRunning = true;
        _launcherUpdateUserCanceled = false;
        var operation = ++_launcherUpdateOperationVersion;
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        cancellation.CancelAfter(TimeSpan.FromMinutes(30));
        _launcherUpdateOperationCts = cancellation;
        _startGameButton.Enabled = false;
        _updateBotsButton.Enabled = false;
        _botPluginCard.Enabled = false;
        _launcherUpdateCard.BeginDownload();
        _log.Info($"Launcher update started: {manifest.Version} ({asset.FileName}, " +
                  $"{asset.Size} bytes, {repository.Url}).");

        string? stagingRoot = null;
        try
        {
            var versionText = manifest.Version.ToString();
            var downloadDirectory = Path.Combine(_paths.LauncherUpdateDownloadsDirectory, versionText);
            Directory.CreateDirectory(downloadDirectory);
            stagingRoot = Path.Combine(
                _paths.LauncherUpdateStagingDirectory,
                versionText + "-" + Guid.NewGuid().ToString("N")[..8]);
            var packageDirectory = Path.Combine(stagingRoot, "package");

            var client = new LauncherUpdateClient(_launcherUpdateHttp, repository);
            var archivePath = Path.Combine(downloadDirectory, asset.FileName);
            var progress = new Progress<LauncherUpdateDownloadProgress>(value =>
            {
                if (!_closing && !IsDisposed && operation == _launcherUpdateOperationVersion)
                    _launcherUpdateCard.SetDownloadProgress(value);
            });
            await client.DownloadAndVerifyAsync(manifest, asset, archivePath, progress, cancellation.Token)
                .ConfigureAwait(true);
            if (_closing || IsDisposed || operation != _launcherUpdateOperationVersion)
                return;

            _launcherUpdateCard.SetDownloadStage("正在展开更新包…");
            var files = await Task.Run(
                () => LauncherUpdatePackage.Extract(archivePath, packageDirectory, manifest),
                cancellation.Token).ConfigureAwait(true);
            if (_closing || IsDisposed || operation != _launcherUpdateOperationVersion)
                return;

            var planPath = Path.Combine(stagingRoot, "apply-plan.json");
            var plan = LauncherUpdatePlan.Create(
                LauncherVersion.Number,
                versionText,
                repository,
                LauncherVersion.UpdateFlavor,
                manifest,
                asset,
                _paths.BaseDirectory,
                packageDirectory,
                _paths.LauncherUpdateResultPath,
                Environment.ProcessId,
                files);
            plan.Save(planPath);

            if (BfvLocator.FindAllRunning().Count > 0)
            {
                ShowLauncherUpdateBlocked("检测到 Battlefield V 正在运行，已取消更新。");
                AbortLauncherUpdateOperation();
                return;
            }

            if (_featureUiShown || _rcon?.IsAuthenticated == true)
            {
                ShowLauncherUpdateBlocked("游戏会话已连接，已取消更新。");
                AbortLauncherUpdateOperation();
                return;
            }

            var helperPath = Path.Combine(packageDirectory, LauncherUpdatePackage.ExecutableName);
            if (!File.Exists(helperPath))
                throw new FileNotFoundException("The staged launcher executable is missing.", helperPath);

            _launcherUpdateCard.SetDownloadStage("正在重启并应用更新…");
            var startInfo = new ProcessStartInfo(helperPath)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = packageDirectory
            };
            startInfo.ArgumentList.Add("--apply-update");
            startInfo.ArgumentList.Add(planPath);
            _launcherUpdateApplying = true;
            _launcherUpdateHelper = Process.Start(startInfo)
                ?? throw new InvalidOperationException("Could not start the launcher update helper.");
            _log.Info("Launcher update helper started; closing the current launcher.");

            Close();
            if (!_closing && !IsDisposed)
                throw new InvalidOperationException("The launcher could not close for the update.");
        }
        catch (OperationCanceledException)
        {
            if (!_closing && !IsDisposed)
            {
                _log.Warn(_launcherUpdateUserCanceled
                    ? "Launcher update canceled by the user."
                    : "Launcher update timed out.");
                AbortLauncherUpdateOperation();
                if (_launcherUpdateUserCanceled)
                    _launcherUpdateCard.SetCanceled();
                else
                    _launcherUpdateCard.SetUpdateFailed();
            }
        }
        catch (Exception ex)
        {
            if (!_closing && !IsDisposed)
            {
                _log.Warn("Launcher update failed: " + ex.Message);
                AbortLauncherUpdateOperation();
                _launcherUpdateCard.SetUpdateFailed();
            }
        }
        finally
        {
            if (!_closing && operation == _launcherUpdateOperationVersion &&
                ReferenceEquals(_launcherUpdateOperationCts, cancellation))
            {
                _launcherUpdateOperationCts = null;
                _launcherUpdateOperationRunning = false;
                _launcherUpdateApplying = false;
            }
            cancellation.Dispose();
        }
    }

    private void AbortLauncherUpdateOperation()
    {
        _launcherUpdateOperationVersion++;
        _launcherUpdateApplying = false;
        var cancellation = _launcherUpdateOperationCts;
        _launcherUpdateOperationCts = null;
        try { cancellation?.Cancel(); } catch { }
        try { cancellation?.Dispose(); } catch { }
        KillLauncherUpdateHelper();
        if (!_closing && !IsDisposed)
        {
            _launcherUpdateOperationRunning = false;
            _startGameButton.Enabled = true;
            _updateBotsButton.Enabled = true;
            _botPluginCard.Enabled = true;
            _launcherUpdateCard.SetCanceled();
        }
    }

    private void CancelLauncherUpdateDownload()
    {
        if (!_launcherUpdateOperationRunning || _launcherUpdateApplying)
            return;
        _launcherUpdateUserCanceled = true;
        try { _launcherUpdateOperationCts?.Cancel(); } catch { }
    }

    private void KillLauncherUpdateHelper()
    {
        var helper = _launcherUpdateHelper;
        _launcherUpdateHelper = null;
        if (helper is null)
            return;
        try
        {
            if (!helper.HasExited)
                helper.Kill(entireProcessTree: true);
        }
        catch
        {
            // The helper may have exited just before it was killed.
        }
        finally
        {
            helper.Dispose();
        }
    }

    private void ShowLauncherUpdateBlocked(string source)
    {
        _log.Warn(Loc.T(source));
        UiMessageBox.Show(this, Loc.T(source), Loc.T("Tonga-Pilot 更新"),
            MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void OpenLauncherReleasePage()
    {
        var manifest = _launcherUpdateManifest;
        if (manifest is null)
            return;

        try
        {
            var url = _launcherUpdateCheckedRepository.ReleaseUrl(manifest.Tag);
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _log.Warn("Could not open the launcher release page: " + ex.Message);
            UiMessageBox.Show(this,
                Loc.T("无法打开更新发布页，请检查默认浏览器设置。"),
                Loc.T("Tonga-Pilot 更新"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void CleanupLauncherUpdateCache()
    {
        // Runs on the UI thread after the result has been consumed and before
        // the automatic update check can start an operation, so it cannot
        // remove files belonging to the current download.
        LauncherUpdateStorage.Cleanup(
            _paths.LauncherUpdateDownloadsDirectory,
            _paths.LauncherUpdateStagingDirectory);
    }

    private void ShowLauncherUpdateResultIfAny()
    {
        var result = LauncherUpdateResult.ReadAndDelete(_paths.LauncherUpdateResultPath);
        if (result is null)
            return;

        if (result.Succeeded)
        {
            _log.Info($"Launcher update result: {result.FromVersion} -> {result.ToVersion} succeeded.");
            if (string.Equals(result.ToVersion, LauncherVersion.Number, StringComparison.OrdinalIgnoreCase))
                SetStartPageStatus("启动器已更新到 {0}。", StartOkColor, "v" + result.ToVersion);
            return;
        }

        _log.Warn($"Launcher update failed: {result.FromVersion} -> {result.ToVersion}: {result.Message}");
        UiMessageBox.Show(this,
            Loc.T("启动器更新失败，已保留或恢复原版本。请查看日志后重试。"),
            Loc.T("Tonga-Pilot 更新"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private void DisposeLauncherUpdateResources()
    {
        CancelLauncherUpdateCheck();
        var cancellation = _launcherUpdateOperationCts;
        _launcherUpdateOperationCts = null;
        try { cancellation?.Cancel(); } catch { }
        try { cancellation?.Dispose(); } catch { }
        try { _launcherUpdateHttp.Dispose(); } catch { }
        if (!_launcherUpdateApplying)
            KillLauncherUpdateHelper();
    }
}
