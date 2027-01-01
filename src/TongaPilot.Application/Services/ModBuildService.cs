using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TongaPilot.Core;

namespace TongaPilot.Application.Services;

public sealed record BuiltModInfo(
    string Id,
    string Name,
    string Title,
    string Version,
    string Sha256,
    string Author,
    string Category,
    string IconHash);

public sealed record ModActiveBuildInfo(
    string BuildId,
    DateTime CreatedUtc,
    IReadOnlyList<BuiltModInfo> Mods);

/// <summary>
/// Builds Frosty ModData through a separately elevated helper. The launcher
/// keeps a content-addressed, self-owned pack and only reuses a pack whose
/// sidecar manifest matches the current MOD hashes, helper files and game
/// files.
/// </summary>
public sealed class ModBuildService
{
    private const int ManifestVersion = 2;
    private const int ActiveStateVersion = 1;
    private const string BuildPrefix = "TongaPilot-";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static readonly string[] RuntimeFiles =
    {
        "TongaPilot.FrostyBuilder.exe",
        "FrostyCore.dll",
        "FrostyModSupport.dll",
        "FrostySdk.dll",
        Path.Combine("Profiles", "BFVSDK.dll")
    };
    private static readonly string[] FrostyCacheFiles =
    {
        "FrostyCore.dll",
        "FrostyModSupport.dll",
        "FrostySdk.dll",
        Path.Combine("Profiles", "BFVSDK.dll")
    };
    private readonly AppPaths _paths;
    private readonly LauncherLog _log;
    private readonly object _gate = new();
    private bool _building;

    public ModBuildService(AppPaths paths, LauncherLog log)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    public bool IsBuilding
    {
        get
        {
            lock (_gate)
                return _building;
        }
    }

    public event EventHandler? Changed;

    public async Task<string> BuildAsync(
        string gamePath,
        IReadOnlyList<InstalledMod> enabledMods,
        CancellationToken cancellationToken,
        IProgress<OperationProgressUpdate>? progress = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gamePath);
        ArgumentNullException.ThrowIfNull(enabledMods);
        if (enabledMods.Count == 0)
            throw new InvalidOperationException("请至少启用一个 MOD。");
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (_building)
                throw new InvalidOperationException("已有 MOD 安装任务正在进行，请等待完成。");
            _building = true;
        }

        Changed?.Invoke(this, EventArgs.Empty);
        try
        {
            progress?.Report(new OperationProgressUpdate(
                null,
                LauncherLocalization.T("正在校验 MOD 与游戏资源…"),
                ModBuildSteps.Verify));
            var plan = await Task.Run(
                () => CreateBuildPlan(gamePath, enabledMods, cancellationToken),
                cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (TryGetReusablePack(plan, out var reusablePath))
            {
                if (!IsGameLoaderLayoutValid(plan.GameDirectory))
                    await EnsureGameLoaderAsync(plan.GameDirectory, progress, cancellationToken).ConfigureAwait(false);
                ValidateGameLoaderLayout(plan.GameDirectory);
                _log.Info("MOD game loader layout verified.");
                WriteActiveBuildState(plan.BuildId);
                progress?.Report(new OperationProgressUpdate(100,
                    LauncherLocalization.T("已复用现有安装结果。"),
                    ModBuildSteps.Activate, AllowCancel: false));
                _log.Info($"Reused generated MOD data {plan.ModDataName}.");
                return reusablePath;
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (!File.Exists(_paths.ModBuilderPath))
                throw new FileNotFoundException("启动器内置 MOD 安装组件缺失，请重新解压完整启动器目录。", _paths.ModBuilderPath);
            Directory.CreateDirectory(_paths.ModBuildsDirectory);
            BuildResult result;
            try
            {
                result = await RunBuilderAsync(plan, progress, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // The helper cleans up a cancellation it observes itself. If
                // the user cancels just after the helper exits successfully,
                // the launcher is responsible for removing that unactivated output.
                TryDeleteDirectory(plan.ModDataPath);
                TryDelete(GetManifestPath(plan.BuildId));
                throw;
            }
            var activated = false;
            try
            {
                progress?.Report(new OperationProgressUpdate(
                    null,
                    LauncherLocalization.T("正在校验安装结果…"),
                    ModBuildSteps.Activate,
                    AllowCancel: false));
                cancellationToken.ThrowIfCancellationRequested();
                var modDataPath = ValidateBuilderResult(plan, result);
                cancellationToken.ThrowIfCancellationRequested();
                ValidateGameLoaderLayout(plan.GameDirectory);
                _log.Info("MOD game loader layout verified.");
                WriteManifest(plan, modDataPath);
                cancellationToken.ThrowIfCancellationRequested();
                WriteActiveBuildState(plan.BuildId);
                activated = true;
                progress?.Report(new OperationProgressUpdate(100,
                    LauncherLocalization.T("MOD 安装完成。"),
                    ModBuildSteps.Activate, AllowCancel: false));
                _log.Info($"Built MOD data {plan.ModDataName} with {enabledMods.Count} enabled MOD(s).");
                return modDataPath;
            }
            catch (OperationCanceledException)
            {
                if (!activated)
                {
                    TryDeleteDirectory(plan.ModDataPath);
                    TryDelete(GetManifestPath(plan.BuildId));
                }
                throw;
            }
        }
        finally
        {
            lock (_gate)
                _building = false;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public async Task<string> PrepareLaunchPathAsync(string modDataPath, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modDataPath);
        var fullModDataPath = Path.GetFullPath(modDataPath);
        if (!Directory.Exists(fullModDataPath))
            throw new DirectoryNotFoundException("找不到已生成的 MOD 数据目录。");
        if (!fullModDataPath.Any(char.IsWhiteSpace))
            return fullModDataPath;

        var pathHash = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(fullModDataPath.ToUpperInvariant())))[..16].ToLowerInvariant();
        var launchPath = Path.Combine(_paths.ModBuildsDirectory, "launch-data-" + pathHash);
        if (launchPath.Any(char.IsWhiteSpace))
            throw new InvalidOperationException("启动器数据目录包含空格，无法安全传递 MOD 数据路径。");

        if (Directory.Exists(launchPath))
        {
            var attributes = File.GetAttributes(launchPath);
            if ((attributes & FileAttributes.ReparsePoint) == 0)
                throw new InvalidDataException("MOD 启动路径已被普通目录占用。");

            var target = new DirectoryInfo(launchPath).ResolveLinkTarget(returnFinalTarget: true);
            if (target is not null && string.Equals(
                    Path.GetFullPath(target.FullName), fullModDataPath, StringComparison.OrdinalIgnoreCase))
                return launchPath;

            Directory.Delete(launchPath);
        }
        else if (File.Exists(launchPath))
        {
            throw new InvalidDataException("MOD 启动路径已被文件占用。");
        }

        Directory.CreateDirectory(_paths.ModBuildsDirectory);
        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            Arguments = "/d /c mklink /J " + Quote(launchPath) + " " + Quote(fullModDataPath),
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        }) ?? throw new InvalidOperationException("无法创建 MOD 启动路径。");

        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        if (process.ExitCode != 0 || !Directory.Exists(launchPath))
            throw new IOException("无法创建无空格的 MOD 启动路径，请检查启动器数据目录权限。");

        return launchPath;
    }

    internal BuildPlan CreateBuildPlan(
        string gamePath,
        IReadOnlyList<InstalledMod> mods,
        CancellationToken cancellationToken)
    {
        var gameExecutable = BfvLocator.NormalizeGamePath(gamePath)
                             ?? throw new FileNotFoundException("找不到 BFV 游戏程序。请在设置与诊断中重新选择 bfv.exe。");
        var gameDirectory = Path.GetDirectoryName(gameExecutable)
                            ?? throw new InvalidDataException("BFV 游戏目录无效。");

        var environment = ComputeEnvironmentDigests(gameExecutable, gameDirectory, cancellationToken);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        AppendText(hash, "tongapilot-mod-build-v2");
        AppendText(hash, environment.RuntimeDigest);
        AppendText(hash, environment.GameDigest);

        var fileNames = new string[mods.Count];
        var modPaths = new string[mods.Count];
        var builtMods = new BuiltModSnapshot[mods.Count];
        var seenFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < mods.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var mod = mods[index];
            var path = Path.GetFullPath(mod.FilePath);
            var info = new FileInfo(path);
            if (!info.Exists || info.Length != mod.Size)
                throw new InvalidDataException($"MOD「{mod.Name}」已缺失或变化，请重新导入。");
            var actualHash = ModProfileStore.ComputeSha256(path);
            if (!string.Equals(actualHash, mod.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"MOD「{mod.Name}」已变化，请重新导入。");
            fileNames[index] = info.Name;
            if (!seenFileNames.Add(info.Name))
                throw new InvalidDataException("已启用的 MOD 文件名不能重复，请调整启用的 MOD。");
            modPaths[index] = path;
            builtMods[index] = new BuiltModSnapshot
            {
                Id = mod.Id,
                Name = info.Name,
                Title = string.IsNullOrWhiteSpace(mod.Title) ? info.Name : mod.Title,
                Version = mod.Version,
                Sha256 = actualHash,
                Author = mod.Author,
                Category = mod.Category,
                IconHash = mod.IconHash
            };
            AppendText(hash, string.Join("|", "mod-v1", info.Name.ToUpperInvariant(), actualHash.ToUpperInvariant(), info.Length));
        }

        var fingerprint = Convert.ToHexString(hash.GetHashAndReset());
        var buildId = fingerprint[..12].ToLowerInvariant();
        var modDataName = BuildPrefix + buildId;
        var modDataPath = Path.Combine(gameDirectory, "ModData", modDataName);
        return new BuildPlan(
            gameDirectory,
            fingerprint,
            environment.RuntimeDigest,
            environment.GameDigest,
            environment.FrostyCacheDigest,
            buildId,
            modDataName,
            modDataPath,
            fileNames,
            modPaths,
            builtMods);
    }

    internal bool TryGetReusablePack(BuildPlan plan, out string modDataPath)
    {
        modDataPath = string.Empty;
        var manifestPath = GetManifestPath(plan.BuildId);
        if (!File.Exists(manifestPath))
            return false;
        try
        {
            var info = new FileInfo(manifestPath);
            if (info.Length > 64 * 1024)
                return false;
            var manifest = ReadManifest(manifestPath);
            if (manifest is null ||
                manifest.Version != ManifestVersion ||
                !string.Equals(manifest.Fingerprint, plan.Fingerprint, StringComparison.Ordinal) ||
                !string.Equals(manifest.RuntimeDigest, plan.RuntimeDigest, StringComparison.Ordinal) ||
                !string.Equals(manifest.GameDigest, plan.GameDigest, StringComparison.Ordinal) ||
                !string.Equals(manifest.ModDataName, plan.ModDataName, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(manifest.ModDataPath, plan.ModDataPath, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(Path.GetFullPath(manifest.GameDirectory), Path.GetFullPath(plan.GameDirectory),
                    StringComparison.OrdinalIgnoreCase) ||
                !IsCompleteData(plan.ModDataPath, plan.ModFileNames))
            {
                return false;
            }

            modDataPath = plan.ModDataPath;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            return false;
        }
    }

    private async Task<BuildResult> RunBuilderAsync(
        BuildPlan plan,
        IProgress<OperationProgressUpdate>? progress,
        CancellationToken cancellationToken)
    {
        var jobId = Guid.NewGuid().ToString("N");
        var requestPath = Path.Combine(_paths.ModBuildsDirectory, jobId + ".json");
        var resultPath = Path.Combine(_paths.ModBuildsDirectory, jobId + ".result.json");
        var logPath = Path.Combine(_paths.ModBuildsDirectory, jobId + ".log");
        var progressPath = Path.Combine(_paths.ModBuildsDirectory, jobId + ".progress");
        var cancelPath = Path.Combine(_paths.ModBuildsDirectory, jobId + ".cancel");
        var stagingDirectory = Path.Combine(_paths.ModBuildsDirectory, jobId + ".mods");
        var request = new BuildRequest
        {
            GamePath = plan.GameDirectory,
            ModDataName = plan.ModDataName,
            ModPaths = plan.ModPaths,
            CacheDirectory = _paths.ModFrostyCacheDirectory,
            CacheKey = BuildCacheKey(plan)
        };

        try
        {
            await File.WriteAllTextAsync(requestPath, JsonSerializer.Serialize(request, JsonOptions)).ConfigureAwait(false);
            using var signalStop = new CancellationTokenSource();
            var signalTask = SignalCancellationAsync(cancelPath, cancellationToken, signalStop.Token);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(new OperationProgressUpdate(null,
                    LauncherLocalization.T("正在等待 Windows 权限确认…"),
                    ModBuildSteps.Permission));
                using var process = Process.Start(new ProcessStartInfo
                {
                    FileName = _paths.ModBuilderPath,
                    Arguments = Quote(requestPath),
                    WorkingDirectory = _paths.ModRuntimeDirectory,
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden
                }) ?? throw new InvalidOperationException("无法启动 MOD 安装组件。");
                progress?.Report(new OperationProgressUpdate(null,
                    LauncherLocalization.T("正在启动 MOD 安装组件…"),
                    ModBuildSteps.Prepare));

                using var pollCancellation = new CancellationTokenSource();
                var pollTask = progress is null
                    ? Task.CompletedTask
                    : PollProgressAsync(progressPath, progress, pollCancellation.Token);
                try
                {
                    await process.WaitForExitAsync().ConfigureAwait(false);
                }
                finally
                {
                    pollCancellation.Cancel();
                    if (progress is not null)
                    {
                        try { await pollTask.ConfigureAwait(false); }
                        catch (OperationCanceledException) { }
                    }
                }

                var result = await ReadResultAsync(resultPath).ConfigureAwait(false);
                if (cancellationToken.IsCancellationRequested || result?.Cancelled == true)
                    throw new OperationCanceledException(cancellationToken);
                if (process.ExitCode != 0 || result is null || !result.Success)
                    PreserveInstallerFailureLog(logPath, plan);
                if (process.ExitCode != 0)
                {
                    throw new InvalidOperationException(
                        string.IsNullOrWhiteSpace(result?.Error)
                            ? ReadFailure(resultPath, "MOD 安装组件返回失败。")
                            : result.Error);
                }
                if (result is null)
                    throw new InvalidDataException("MOD 安装组件没有返回结果。");
                if (!result.Success)
                    throw new InvalidOperationException(string.IsNullOrWhiteSpace(result.Error)
                        ? "MOD 安装失败，请重试或检查 BFV 游戏文件。"
                        : result.Error);
                return result;
            }
            finally
            {
                signalStop.Cancel();
                try { await signalTask.ConfigureAwait(false); } catch (OperationCanceledException) { }
            }
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new InvalidOperationException("Windows 权限确认已取消，未生成 MOD 数据。", ex);
        }
        finally
        {
            // Only reached after the elevated process has exited (or failed to
            // start), so cleanup cannot race a running builder.
            TryDelete(requestPath);
            TryDelete(resultPath);
            TryDelete(logPath);
            TryDelete(progressPath);
            TryDelete(cancelPath);
            TryDelete(Path.Combine(_paths.ModBuildsDirectory, jobId + ".worker.json"));
            TryDelete(Path.Combine(_paths.ModBuildsDirectory, jobId + ".seed.cache"));
            TryDeleteDirectory(stagingDirectory);
        }
    }

    private string ValidateBuilderResult(BuildPlan plan, BuildResult result)
    {
        if (!string.Equals(Path.GetFullPath(result.ModDataPath ?? string.Empty),
                Path.GetFullPath(plan.ModDataPath), StringComparison.OrdinalIgnoreCase) ||
            !IsCompleteData(plan.ModDataPath, plan.ModFileNames))
        {
            throw new InvalidDataException("MOD 安装结果校验失败，游戏不会带着不完整的 MOD 数据启动。");
        }

        return plan.ModDataPath;
    }

    private bool IsGameLoaderLayoutValid(string gameDirectory)
    {
        try
        {
            ValidateGameLoaderLayout(gameDirectory);
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }

    private void ValidateGameLoaderLayout(string gameDirectory)
    {
        try
        {
            var state = ReadGameLoaderState();
            ModGameLoader.ValidateInstalledLayout(
                gameDirectory, _paths.LauncherDataDirectory, state);
        }
        catch (InvalidDataException ex)
        {
            throw new InvalidDataException(LauncherLocalization.T(ex.Message), ex);
        }
    }

    private void ValidateGameLoaderLaunchLayout(string gameDirectory)
    {
        try
        {
            ModGameLoader.ValidateLaunchLayout(gameDirectory);
        }
        catch (InvalidDataException ex)
        {
            throw new InvalidDataException(LauncherLocalization.T(ex.Message), ex);
        }
    }

    private GameLoaderLayoutState? ReadGameLoaderState()
    {
        var path = _paths.ModGameLoaderStatePath;
        if (!File.Exists(path))
            return null;
        if (new FileInfo(path).Length > 64 * 1024)
            throw new InvalidDataException("MOD 启动组件状态记录缺失或损坏，请前往 MOD 管理页点击“保存修改”修复。");
        try
        {
            return JsonSerializer.Deserialize<GameLoaderLayoutState>(
                File.ReadAllText(path), JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException(
                "MOD 启动组件状态记录缺失或损坏，请前往 MOD 管理页点击“保存修改”修复。", ex);
        }
    }

    private void RestoreGameLoaderLayout()
    {
        if (!File.Exists(_paths.ModGameLoaderStatePath))
            return;
        try
        {
            var state = ReadGameLoaderState()
                        ?? throw new InvalidDataException(
                            "MOD 启动组件状态记录缺失或损坏，请前往 MOD 管理页点击“保存修改”修复。");
            ModGameLoader.RestoreOriginalLayout(
                state.GameDirectory, _paths.LauncherDataDirectory, state);
            var restoredLauncherOwnedLayout = state.LoaderCreatedByLauncher || state.BcryptWasPresent;
            if (!restoredLauncherOwnedLayout)
            {
                _log.Info("The pre-existing BFV game loader layout was preserved.");
                return;
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            _log.Warn("Could not restore the MOD game loader layout: " + ex.GetType().Name);
            if (ex is InvalidDataException)
                throw new InvalidDataException(LauncherLocalization.T(ex.Message), ex);
            throw;
        }

        TryDelete(_paths.ModGameLoaderStatePath);
        _log.Info("Restored the BFV game loader layout.");
    }

    private void RestoreGameLoaderIfInactive()
    {
        if (HasActiveBuild)
            return;
        RestoreGameLoaderLayout();
    }

    private async Task EnsureGameLoaderAsync(
        string gameDirectory,
        IProgress<OperationProgressUpdate>? progress,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!File.Exists(_paths.ModBuilderPath))
            throw new FileNotFoundException(
                "启动器内置 MOD 安装组件缺失，请重新解压完整启动器目录。", _paths.ModBuilderPath);
        Directory.CreateDirectory(_paths.ModBuildsDirectory);

        var jobId = Guid.NewGuid().ToString("N");
        var requestPath = Path.Combine(_paths.ModBuildsDirectory, jobId + ".loader.json");
        var resultPath = requestPath + ".result.json";
        var logPath = requestPath + ".log";
        try
        {
            await File.WriteAllTextAsync(
                    requestPath,
                    JsonSerializer.Serialize(
                        new GameLoaderRequest { GamePath = gameDirectory }, JsonOptions))
                .ConfigureAwait(false);
            progress?.Report(new OperationProgressUpdate(null,
                LauncherLocalization.T("正在部署 MOD 启动组件…"),
                ModBuildSteps.Activate, AllowCancel: false));
            cancellationToken.ThrowIfCancellationRequested();

            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = _paths.ModBuilderPath,
                Arguments = "--ensure-game-loader " + Quote(requestPath),
                WorkingDirectory = _paths.ModRuntimeDirectory,
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            }) ?? throw new InvalidOperationException("无法启动 MOD 安装组件。");
            await process.WaitForExitAsync().ConfigureAwait(false);

            var result = await ReadResultAsync(resultPath).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested)
                throw new OperationCanceledException(cancellationToken);
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    string.IsNullOrWhiteSpace(result?.Error)
                        ? ReadFailure(resultPath, "MOD 启动组件部署失败，请重试或检查 BFV 游戏目录权限。")
                        : result.Error);
            }
            if (result is null)
                throw new InvalidDataException("MOD 安装组件没有返回结果。");
            if (!result.Success)
            {
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(result.Error)
                    ? "MOD 启动组件部署失败，请重试或检查 BFV 游戏目录权限。"
                    : result.Error);
            }
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new InvalidOperationException("Windows 权限确认已取消，未部署 MOD 启动组件。", ex);
        }
        finally
        {
            TryDelete(requestPath);
            TryDelete(resultPath);
            TryDelete(logPath);
        }
    }

    private void PreserveInstallerFailureLog(string logPath, BuildPlan plan)
    {
        try
        {
            if (!File.Exists(logPath))
                return;
            var text = File.ReadAllText(logPath, Encoding.UTF8);
            text = ReplacePath(text, _paths.ModRuntimeDirectory, "<Frosty>");
            text = ReplacePath(text, plan.GameDirectory, "<BFV>");
            text = ReplacePath(text, _paths.LauncherDataDirectory, "<TongaPilot>");
            foreach (var modPath in plan.ModPaths)
            {
                text = ReplacePath(text, modPath, Path.GetFileName(modPath));
                var modDirectory = Path.GetDirectoryName(modPath);
                if (!string.IsNullOrWhiteSpace(modDirectory))
                    text = ReplacePath(text, modDirectory, "<mods>");
            }
            Directory.CreateDirectory(_paths.LauncherLogDirectory);
            File.WriteAllText(
                Path.Combine(_paths.LauncherLogDirectory, "mod-install.log"),
                text,
                new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Keeping a diagnostic copy must never hide the original failure.
        }
    }

    private static string ReplacePath(string text, string path, string replacement) =>
        string.IsNullOrWhiteSpace(path)
            ? text
            : text.Replace(path, replacement, StringComparison.OrdinalIgnoreCase);

    internal void WriteManifest(BuildPlan plan, string modDataPath)
    {
        Directory.CreateDirectory(_paths.ModBuildsDirectory);
        var path = GetManifestPath(plan.BuildId);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var manifest = new BuildManifest
        {
            Version = ManifestVersion,
            BuildId = plan.BuildId,
            Fingerprint = plan.Fingerprint,
            RuntimeDigest = plan.RuntimeDigest,
            GameDigest = plan.GameDigest,
            GameDirectory = plan.GameDirectory,
            ModDataName = plan.ModDataName,
            ModDataPath = modDataPath,
            ModFileNames = plan.ModFileNames,
            BuiltMods = plan.BuiltMods,
            CreatedUtc = DateTime.UtcNow
        };
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                       4096, FileOptions.WriteThrough))
            {
                JsonSerializer.Serialize(stream, manifest, JsonOptions);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            TryDelete(temporary);
        }
    }

    private string GetManifestPath(string buildId) =>
        Path.Combine(_paths.ModBuildsDirectory, buildId + ".json");

    private static bool IsCompleteData(string modDataPath, IReadOnlyList<string> modFileNames)
    {
        var dataDirectory = Path.Combine(modDataPath, "Data");
        if (!File.Exists(Path.Combine(dataDirectory, "layout.toc")) ||
            !(File.Exists(Path.Combine(dataDirectory, "initfs_Win32")) ||
              File.Exists(Path.Combine(dataDirectory, "initfs_win32"))) ||
            !File.Exists(Path.Combine(dataDirectory, "chunkmanifest")))
        {
            return false;
        }

        var manifestPath = Path.Combine(dataDirectory, "mods.json");
        if (!File.Exists(manifestPath) || new FileInfo(manifestPath).Length > 1024 * 1024)
            return false;
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(manifestPath));
            if (document.RootElement.ValueKind != JsonValueKind.Array)
                return false;
            var actual = document.RootElement.EnumerateArray()
                .Select(item => item.TryGetProperty("file_name", out var fileName) ? fileName.GetString() : null)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .ToArray();
            return actual.Length == modFileNames.Count &&
                   actual.SequenceEqual(modFileNames, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static async Task<BuildResult?> ReadResultAsync(string path)
    {
        if (!File.Exists(path) || new FileInfo(path).Length > 64 * 1024)
            return null;
        var json = await File.ReadAllTextAsync(path).ConfigureAwait(false);
        return JsonSerializer.Deserialize<BuildResult>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });
    }

    private static string ReadFailure(string resultPath, string fallback)
    {
        try
        {
            if (File.Exists(resultPath) && new FileInfo(resultPath).Length <= 64 * 1024)
            {
                var result = JsonSerializer.Deserialize<BuildResult>(
                    File.ReadAllText(resultPath), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (!string.IsNullOrWhiteSpace(result?.Error))
                    return result.Error;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Fall back to the stable launcher message below.
        }

        return fallback;
    }

    public bool HasActiveBuild => File.Exists(_paths.ModActiveBuildPath);

    public ModActiveBuildInfo? GetActiveBuildInfo()
    {
        if (!File.Exists(_paths.ModActiveBuildPath))
            return null;
        try
        {
            var state = ReadActiveBuildState();
            if (state is null || !IsValidBuildId(state.BuildId))
                return null;
            var manifest = ReadManifest(GetManifestPath(state.BuildId));
            if (manifest is null ||
                manifest.Version != ManifestVersion ||
                !string.Equals(manifest.BuildId, state.BuildId, StringComparison.OrdinalIgnoreCase) ||
                !IsCompleteData(manifest.ModDataPath, manifest.ModFileNames))
            {
                return null;
            }

            return new ModActiveBuildInfo(
                manifest.BuildId,
                manifest.CreatedUtc,
                manifest.BuiltMods.Select(mod => new BuiltModInfo(
                    mod.Id, mod.Name, mod.Title, mod.Version, mod.Sha256,
                    mod.Author, mod.Category, mod.IconHash)).ToArray());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            return null;
        }
    }

    public void ClearActiveBuild()
    {
        RestoreGameLoaderLayout();
        if (File.Exists(_paths.ModActiveBuildPath))
            File.Delete(_paths.ModActiveBuildPath);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Removes every installed MOD-data output and cache manifest that contains
    /// the given plugin. Original .fbmod files are owned by ModManagerService
    /// and are never touched here.
    /// </summary>
    public void RemoveInstalledDataForMod(string modId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modId);
        if (IsBuilding)
            throw new InvalidOperationException(
                LauncherLocalization.T("正在安装 MOD 数据，请等待完成后再操作。"));

        var manifests = new List<(string Path, BuildManifest Manifest)>();
        var removedBuildIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(_paths.ModBuildsDirectory))
        {
            foreach (var path in Directory.EnumerateFiles(
                         _paths.ModBuildsDirectory, "*.json", SearchOption.TopDirectoryOnly))
            {
                var name = Path.GetFileNameWithoutExtension(path);
                if (!IsValidBuildId(name))
                    continue;
                var manifest = ReadManifest(path);
                if (manifest is null ||
                    manifest.Version != ManifestVersion ||
                    !string.Equals(manifest.BuildId, name, StringComparison.OrdinalIgnoreCase) ||
                    manifest.BuiltMods is null ||
                    !manifest.BuiltMods.Any(built =>
                        string.Equals(built.Id, modId, StringComparison.OrdinalIgnoreCase)))
                    continue;
                manifests.Add((path, manifest));
                removedBuildIds.Add(manifest.BuildId);
            }
        }

        if (removedBuildIds.Count == 0)
        {
            RestoreGameLoaderIfInactive();
            return;
        }

        var validated = new List<(string Path, BuildManifest Manifest, string DataPath)>();
        foreach (var item in manifests)
        {
            var dataPath = GetValidatedModDataPath(item.Manifest);
            if (dataPath is null)
                throw new IOException(LauncherLocalization.T("已安装的 MOD 数据路径无效，无法安全清理。"));
            validated.Add((item.Path, item.Manifest, dataPath));
        }

        var failed = false;
        var removedDataPaths = new List<string>();
        foreach (var item in validated)
        {
            try
            {
                if (Directory.Exists(item.DataPath))
                    Directory.Delete(item.DataPath, recursive: true);
                removedDataPaths.Add(item.DataPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed = true;
                _log.Warn("Could not remove installed MOD data output: " + ex.GetType().Name);
            }
        }

        if (failed)
        {
            // Keep manifests for a retry, but never leave an active record that
            // could load output which may already be partially deleted.
            ClearActiveBuildIfAffected(removedBuildIds);
            RestoreGameLoaderIfInactive();
            Changed?.Invoke(this, EventArgs.Empty);
            throw new IOException(LauncherLocalization.T("部分已安装文件无法删除，请关闭占用程序后重试。"));
        }

        ClearActiveBuildIfAffected(removedBuildIds);
        RestoreGameLoaderIfInactive();
        var manifestCleanupFailed = false;
        foreach (var item in validated)
        {
            try
            {
                if (File.Exists(item.Path))
                    File.Delete(item.Path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                manifestCleanupFailed = true;
                _log.Warn("Could not remove MOD cache manifest: " + ex.GetType().Name);
            }
        }
        RemoveLaunchLinksFor(removedDataPaths);
        Changed?.Invoke(this, EventArgs.Empty);
        if (manifestCleanupFailed)
            throw new IOException(LauncherLocalization.T("已删除安装数据，但部分安装记录无法清理，请重试。"));
    }

    private void ClearActiveBuildIfAffected(IReadOnlySet<string> removedBuildIds)
    {
        if (!File.Exists(_paths.ModActiveBuildPath))
            return;
        var state = ReadActiveBuildState();
        if (state is not null &&
            IsValidBuildId(state.BuildId) &&
            removedBuildIds.Contains(state.BuildId))
            File.Delete(_paths.ModActiveBuildPath);
    }

    private static string? GetValidatedModDataPath(BuildManifest manifest)
    {
        if (!IsValidBuildId(manifest.BuildId) ||
            string.IsNullOrWhiteSpace(manifest.GameDirectory) ||
            string.IsNullOrWhiteSpace(manifest.ModDataPath) ||
            !string.Equals(manifest.ModDataName, BuildPrefix + manifest.BuildId, StringComparison.OrdinalIgnoreCase))
            return null;
        var gameDirectory = Path.GetFullPath(manifest.GameDirectory);
        var modDataRoot = Path.Combine(gameDirectory, "ModData");
        var modDataPath = Path.GetFullPath(manifest.ModDataPath);
        var expected = Path.GetFullPath(Path.Combine(modDataRoot, manifest.ModDataName));
        if (!string.Equals(modDataPath, expected, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(
                Path.GetDirectoryName(modDataPath)?.TrimEnd(Path.DirectorySeparatorChar),
                modDataRoot.TrimEnd(Path.DirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase))
            return null;
        return modDataPath;
    }

    private void RemoveLaunchLinksFor(IReadOnlyList<string> removedDataPaths)
    {
        if (removedDataPaths.Count == 0 || !Directory.Exists(_paths.ModBuildsDirectory))
            return;
        var targets = removedDataPaths
            .Select(Path.GetFullPath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var directory in Directory.EnumerateDirectories(
                     _paths.ModBuildsDirectory, "launch-data-*", SearchOption.TopDirectoryOnly))
        {
            try
            {
                if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) == 0)
                    continue;
                var target = new DirectoryInfo(directory).ResolveLinkTarget(returnFinalTarget: true);
                if (target is null || !targets.Contains(Path.GetFullPath(target.FullName)))
                    continue;
                Directory.Delete(directory);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.Warn("Could not remove MOD launch link: " + ex.GetType().Name);
            }
        }
    }

    public async Task<string?> GetActiveModDataPathAsync(string gamePath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!File.Exists(_paths.ModActiveBuildPath))
            return null;

        var state = ReadActiveBuildState();
        if (state is null || !IsValidBuildId(state.BuildId))
            throw new InvalidDataException("已安装的 MOD 记录损坏，请前往 MOD 管理页重新安装。");
        var manifest = ReadManifest(GetManifestPath(state.BuildId));
        if (manifest is null ||
            manifest.Version != ManifestVersion ||
            !string.Equals(manifest.BuildId, state.BuildId, StringComparison.OrdinalIgnoreCase) ||
            manifest.BuiltMods is null)
            throw new InvalidDataException("已安装的 MOD 记录损坏，请前往 MOD 管理页重新安装。");
        if (!IsCompleteData(manifest.ModDataPath, manifest.ModFileNames))
            throw new InvalidOperationException("已安装的 MOD 数据不完整，请前往 MOD 管理页重新安装。");

        var gameExecutable = BfvLocator.NormalizeGamePath(gamePath)
                             ?? throw new FileNotFoundException("找不到 BFV 游戏程序。请在设置与诊断中重新选择 bfv.exe。");
        var gameDirectory = Path.GetDirectoryName(gameExecutable)
                            ?? throw new InvalidDataException("BFV 游戏目录无效。");
        if (!string.Equals(Path.GetFullPath(gameDirectory), Path.GetFullPath(manifest.GameDirectory),
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("已安装的 MOD 属于其他 BFV 游戏目录，请前往 MOD 管理页重新安装。");
        if (!string.Equals(manifest.ModDataName, BuildPrefix + manifest.BuildId, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.GetFullPath(manifest.ModDataPath),
                Path.GetFullPath(Path.Combine(gameDirectory, "ModData", manifest.ModDataName)),
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("已安装的 MOD 路径无效，请前往 MOD 管理页重新安装。");

        var environment = await Task.Run(
            () => ComputeEnvironmentDigests(gameExecutable, gameDirectory, cancellationToken),
            cancellationToken).ConfigureAwait(false);
        // The Frosty helper and installer components are used only to create
        // ModData. They are not loaded by the game when an already complete
        // pack is launched; a later explicit rebuild uses the current tools.
        // Only BFV files that define the generated data version invalidate an
        // existing complete active pack at launch time.
        if (!string.Equals(environment.GameDigest, manifest.GameDigest, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "BFV 游戏文件已更新，已安装的 MOD 数据需要重新安装。");
        }

        ValidateGameLoaderLaunchLayout(gameDirectory);
        return manifest.ModDataPath;
    }

    private EnvironmentDigests ComputeEnvironmentDigests(
        string gameExecutable,
        string gameDirectory,
        CancellationToken cancellationToken)
    {
        var runtimeDigest = HashFiles(RuntimeFiles.Select(
            relative => Path.Combine(_paths.ModRuntimeDirectory, relative)).ToArray(), cancellationToken);
        var gameDigest = HashFiles(new[]
        {
            gameExecutable,
            Path.Combine(gameDirectory, "Data", "layout.toc")
        }, cancellationToken);
        var frostyCacheDigest = HashFiles(FrostyCacheFiles.Select(
            relative => Path.Combine(_paths.ModRuntimeDirectory, relative)).ToArray(), cancellationToken);
        return new EnvironmentDigests(runtimeDigest, gameDigest, frostyCacheDigest);
    }

    private static string BuildCacheKey(BuildPlan plan) =>
        plan.GameDigest[..16].ToLowerInvariant() + "-" + plan.FrostyCacheDigest[..16].ToLowerInvariant();

    private static async Task SignalCancellationAsync(
        string cancelPath,
        CancellationToken cancellationToken,
        CancellationToken stopToken)
    {
        if (!cancellationToken.CanBeCanceled)
            return;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, stopToken);
        try
        {
            await Task.Delay(Timeout.Infinite, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        if (!cancellationToken.IsCancellationRequested)
            return;
        try
        {
            await File.WriteAllTextAsync(cancelPath, "cancel").ConfigureAwait(false);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static async Task PollProgressAsync(
        string progressPath,
        IProgress<OperationProgressUpdate> progress,
        CancellationToken cancellationToken)
    {
        string? lastStepId = null;
        string? lastMessage = null;
        string? lastSubphase = null;
        double? lastPercent = null;
        bool? lastAllowCancel = null;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (File.Exists(progressPath))
                {
                    var text = await File.ReadAllTextAsync(progressPath, cancellationToken).ConfigureAwait(false);
                    var snapshot = ParseBuilderProgress(text);
                    if (snapshot is not null)
                    {
                        var label = string.IsNullOrWhiteSpace(snapshot.Label)
                            ? null
                            : LauncherLocalization.T(snapshot.Label);
                        var subphase = string.IsNullOrWhiteSpace(snapshot.Subphase)
                            ? null
                            : LauncherLocalization.T(snapshot.Subphase);
                        var message = subphase ?? label;
                        if (!string.Equals(snapshot.StepId, lastStepId, StringComparison.Ordinal) ||
                            !string.Equals(message, lastMessage, StringComparison.Ordinal) ||
                            !string.Equals(subphase, lastSubphase, StringComparison.Ordinal) ||
                            snapshot.Percent != lastPercent ||
                            snapshot.AllowCancel != lastAllowCancel)
                        {
                            lastStepId = snapshot.StepId;
                            lastMessage = message;
                            lastSubphase = subphase;
                            lastPercent = snapshot.Percent;
                            lastAllowCancel = snapshot.AllowCancel;
                            progress.Report(new OperationProgressUpdate(
                                snapshot.Percent,
                                message,
                                snapshot.StepId,
                                subphase,
                                snapshot.AllowCancel));
                        }
                    }
                }
            }
            catch (IOException)
            {
                // The builder may be replacing the small progress file.
            }
            catch (UnauthorizedAccessException)
            {
                // A transient sharing conflict is retried on the next poll.
            }

            await Task.Delay(200, cancellationToken).ConfigureAwait(false);
        }
    }

    internal static BuilderProgressSnapshot? ParseBuilderProgress(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        if (text.TrimStart().StartsWith('{'))
        {
            try
            {
                var payload = JsonSerializer.Deserialize<BuilderProgressPayload>(
                    text, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (payload is null)
                    return null;
                return new BuilderProgressSnapshot(
                    payload.StepId,
                    payload.Label,
                    payload.Subphase,
                    payload.Percent is double percent ? Math.Clamp(percent, 0, 100) : null,
                    payload.CanCancel);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var label = lines.Length > 0 ? lines[0].Trim() : string.Empty;
        double? legacyPercent = null;
        if (lines.Length > 1 &&
            double.TryParse(lines[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            legacyPercent = Math.Clamp(value, 0, 100);
        }

        return new BuilderProgressSnapshot(null, label, null, legacyPercent, null);
    }

    private void WriteActiveBuildState(string buildId)
    {
        if (!IsValidBuildId(buildId))
            throw new InvalidDataException("安装标识无效。");
        Directory.CreateDirectory(Path.GetDirectoryName(_paths.ModActiveBuildPath)!);
        var temporary = _paths.ModActiveBuildPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                       4096, FileOptions.WriteThrough))
            {
                JsonSerializer.Serialize(stream, new ActiveBuildState
                {
                    Version = ActiveStateVersion,
                    BuildId = buildId
                }, JsonOptions);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, _paths.ModActiveBuildPath, overwrite: true);
        }
        finally
        {
            TryDelete(temporary);
        }
    }

    private ActiveBuildState? ReadActiveBuildState()
    {
        if (!File.Exists(_paths.ModActiveBuildPath) ||
            new FileInfo(_paths.ModActiveBuildPath).Length > 64 * 1024)
            return null;
        try
        {
            var state = JsonSerializer.Deserialize<ActiveBuildState>(
                File.ReadAllText(_paths.ModActiveBuildPath), JsonOptions);
            return state is { Version: ActiveStateVersion } ? state : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static BuildManifest? ReadManifest(string path)
    {
        if (!File.Exists(path) || new FileInfo(path).Length > 64 * 1024)
            return null;
        try
        {
            return JsonSerializer.Deserialize<BuildManifest>(File.ReadAllText(path), JsonOptions);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static bool IsValidBuildId(string? buildId) =>
        buildId is { Length: 12 } && buildId.All(Uri.IsHexDigit);

    private static string HashFiles(IEnumerable<string> paths, CancellationToken cancellationToken)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                81920, FileOptions.SequentialScan);
            var buffer = new byte[81920];
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                hash.AppendData(buffer, 0, read);
            }
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static void AppendText(IncrementalHash hash, string value) =>
        hash.AppendData(Encoding.UTF8.GetBytes(value + "\n"));

    private static string Quote(string value) => "\"" + value.Replace("\"", "\\\"") + "\"";

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Leftover job files are harmless and are replaced by unique names.
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Leftover staged copies are harmless and use a unique job name.
        }
    }

    internal sealed record BuildPlan(
        string GameDirectory,
        string Fingerprint,
        string RuntimeDigest,
        string GameDigest,
        string FrostyCacheDigest,
        string BuildId,
        string ModDataName,
        string ModDataPath,
        string[] ModFileNames,
        string[] ModPaths,
        BuiltModSnapshot[] BuiltMods);

    private sealed class BuildRequest
    {
        public string GamePath { get; set; } = string.Empty;
        public string ModDataName { get; set; } = string.Empty;
        public string[] ModPaths { get; set; } = Array.Empty<string>();
        public string CacheDirectory { get; set; } = string.Empty;
        public string CacheKey { get; set; } = string.Empty;
    }

    private sealed class GameLoaderRequest
    {
        public string GamePath { get; set; } = string.Empty;
    }

    private sealed class BuildResult
    {
        public bool Success { get; set; }
        public bool Cancelled { get; set; }
        public string ModDataPath { get; set; } = string.Empty;
        public string Error { get; set; } = string.Empty;
    }

    private sealed class BuilderProgressPayload
    {
        public string? StepId { get; set; }
        public string? Label { get; set; }
        public string? Subphase { get; set; }
        public double? Percent { get; set; }
        public bool? CanCancel { get; set; }
    }

    internal sealed record BuilderProgressSnapshot(
        string? StepId,
        string? Label,
        string? Subphase,
        double? Percent,
        bool? AllowCancel);

    private sealed class BuildManifest
    {
        public int Version { get; set; }
        public string BuildId { get; set; } = string.Empty;
        public string Fingerprint { get; set; } = string.Empty;
        public string RuntimeDigest { get; set; } = string.Empty;
        public string GameDigest { get; set; } = string.Empty;
        public string GameDirectory { get; set; } = string.Empty;
        public string ModDataName { get; set; } = string.Empty;
        public string ModDataPath { get; set; } = string.Empty;
        public string[] ModFileNames { get; set; } = Array.Empty<string>();
        public BuiltModSnapshot[] BuiltMods { get; set; } = Array.Empty<BuiltModSnapshot>();
        public DateTime CreatedUtc { get; set; }
    }

    internal sealed class BuiltModSnapshot
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Version { get; set; } = string.Empty;
        public string Sha256 { get; set; } = string.Empty;
        public string Author { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string IconHash { get; set; } = string.Empty;
    }

    private sealed class ActiveBuildState
    {
        public int Version { get; set; }
        public string BuildId { get; set; } = string.Empty;
    }

    private sealed record EnvironmentDigests(string RuntimeDigest, string GameDigest, string FrostyCacheDigest);
}
