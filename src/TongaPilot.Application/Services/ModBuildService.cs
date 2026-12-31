using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TongaPilot.Core;

namespace TongaPilot.Application.Services;

/// <summary>
/// Builds Frosty ModData through a separately elevated helper. The launcher
/// keeps a content-addressed, self-owned pack and only reuses a pack whose
/// sidecar manifest matches the current MOD hashes, helper files and game
/// files.
/// </summary>
public sealed class ModBuildService
{
    private const int ManifestVersion = 1;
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
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gamePath);
        ArgumentNullException.ThrowIfNull(enabledMods);
        if (enabledMods.Count == 0)
            throw new InvalidOperationException("请至少启用一个 MOD。");
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (_building)
                throw new InvalidOperationException("已有 MOD 构建任务正在进行，请等待完成。");
            _building = true;
        }

        Changed?.Invoke(this, EventArgs.Empty);
        try
        {
            var plan = await Task.Run(
                () => CreateBuildPlan(gamePath, enabledMods, cancellationToken),
                cancellationToken).ConfigureAwait(false);
            if (TryGetReusablePack(plan, out var reusablePath))
            {
                _log.Info($"Reused generated MOD data {plan.ModDataName}.");
                return reusablePath;
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (!File.Exists(_paths.ModBuilderPath))
                throw new FileNotFoundException("启动器内置 MOD 构建组件缺失，请重新解压完整启动器目录。", _paths.ModBuilderPath);
            Directory.CreateDirectory(_paths.ModBuildsDirectory);
            var result = await RunBuilderAsync(plan).ConfigureAwait(false);
            var modDataPath = ValidateBuilderResult(plan, result);
            WriteManifest(plan, modDataPath);
            _log.Info($"Built MOD data {plan.ModDataName} with {enabledMods.Count} enabled MOD(s).");
            return modDataPath;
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

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        AppendText(hash, "tongapilot-mod-build-v1");
        var runtimeDigest = HashFiles(RuntimeFiles.Select(
            relative => Path.Combine(_paths.ModRuntimeDirectory, relative)).ToArray(), cancellationToken);
        AppendText(hash, runtimeDigest);
        AppendText(hash, HashFiles(new[]
        {
            gameExecutable,
            Path.Combine(gameDirectory, "Data", "layout.toc")
        }, cancellationToken));

        var fileNames = new string[mods.Count];
        var modPaths = new string[mods.Count];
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
            AppendText(hash, string.Join("|", "mod-v1", info.Name.ToUpperInvariant(), actualHash.ToUpperInvariant(), info.Length));
        }

        var fingerprint = Convert.ToHexString(hash.GetHashAndReset());
        var buildId = fingerprint[..12].ToLowerInvariant();
        var modDataName = BuildPrefix + buildId;
        var modDataPath = Path.Combine(gameDirectory, "ModData", modDataName);
        return new BuildPlan(
            gameDirectory,
            fingerprint,
            buildId,
            modDataName,
            modDataPath,
            fileNames,
            modPaths);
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
            var manifest = JsonSerializer.Deserialize<BuildManifest>(File.ReadAllText(manifestPath), JsonOptions);
            if (manifest is null ||
                manifest.Version != ManifestVersion ||
                !string.Equals(manifest.Fingerprint, plan.Fingerprint, StringComparison.Ordinal) ||
                !string.Equals(manifest.ModDataName, plan.ModDataName, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(Path.GetFullPath(manifest.GameDirectory), Path.GetFullPath(plan.GameDirectory),
                    StringComparison.OrdinalIgnoreCase) ||
                !IsCompleteData(plan.ModDataPath, plan.ModFileNames))
            {
                return false;
            }

            modDataPath = plan.ModDataPath;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }

    private async Task<BuildResult> RunBuilderAsync(BuildPlan plan)
    {
        var jobId = Guid.NewGuid().ToString("N");
        var requestPath = Path.Combine(_paths.ModBuildsDirectory, jobId + ".json");
        var resultPath = Path.Combine(_paths.ModBuildsDirectory, jobId + ".result.json");
        var logPath = Path.Combine(_paths.ModBuildsDirectory, jobId + ".log");
        var stagingDirectory = Path.Combine(_paths.ModBuildsDirectory, jobId + ".mods");
        var request = new BuildRequest
        {
            GamePath = plan.GameDirectory,
            ModDataName = plan.ModDataName,
            ModPaths = plan.ModPaths
        };

        try
        {
            await File.WriteAllTextAsync(requestPath, JsonSerializer.Serialize(request, JsonOptions)).ConfigureAwait(false);
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = _paths.ModBuilderPath,
                Arguments = Quote(requestPath),
                WorkingDirectory = _paths.ModRuntimeDirectory,
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            }) ?? throw new InvalidOperationException("无法启动 MOD 构建组件。");

            // A builder launched with UAC is independent from the launcher.
            // Canceling only the wait would leave it writing after its job
            // files were deleted, so the build is deliberately allowed to
            // finish once started.
            await process.WaitForExitAsync().ConfigureAwait(false);
            if (process.ExitCode != 0)
                throw new InvalidOperationException(ReadFailure(resultPath, "MOD 构建组件返回失败。"));

            var result = await ReadResultAsync(resultPath).ConfigureAwait(false)
                         ?? throw new InvalidDataException("MOD 构建组件没有返回结果。");
            if (!result.Success)
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(result.Error)
                    ? "MOD 构建失败，请重试或检查 BFV 游戏文件。"
                    : result.Error);
            return result;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            throw new InvalidOperationException("Windows 权限确认已取消，未生成 MOD 数据。", ex);
        }
        finally
        {
            // Only reached after the elevated process has exited (or failed to
            // start), so cleanup cannot race a running builder.
            TryDelete(requestPath);
            TryDelete(resultPath);
            TryDelete(logPath);
            TryDeleteDirectory(stagingDirectory);
        }
    }

    private string ValidateBuilderResult(BuildPlan plan, BuildResult result)
    {
        if (!string.Equals(Path.GetFullPath(result.ModDataPath ?? string.Empty),
                Path.GetFullPath(plan.ModDataPath), StringComparison.OrdinalIgnoreCase) ||
            !IsCompleteData(plan.ModDataPath, plan.ModFileNames))
        {
            throw new InvalidDataException("MOD 构建结果校验失败，游戏不会带着不完整的 MOD 数据启动。");
        }

        return plan.ModDataPath;
    }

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
            GameDirectory = plan.GameDirectory,
            ModDataName = plan.ModDataName,
            ModDataPath = modDataPath,
            ModFileNames = plan.ModFileNames,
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
        string BuildId,
        string ModDataName,
        string ModDataPath,
        string[] ModFileNames,
        string[] ModPaths);

    private sealed class BuildRequest
    {
        public string GamePath { get; set; } = string.Empty;
        public string ModDataName { get; set; } = string.Empty;
        public string[] ModPaths { get; set; } = Array.Empty<string>();
    }

    private sealed class BuildResult
    {
        public bool Success { get; set; }
        public string ModDataPath { get; set; } = string.Empty;
        public string Error { get; set; } = string.Empty;
    }

    private sealed class BuildManifest
    {
        public int Version { get; set; }
        public string BuildId { get; set; } = string.Empty;
        public string Fingerprint { get; set; } = string.Empty;
        public string GameDirectory { get; set; } = string.Empty;
        public string ModDataName { get; set; } = string.Empty;
        public string ModDataPath { get; set; } = string.Empty;
        public string[] ModFileNames { get; set; } = Array.Empty<string>();
        public DateTime CreatedUtc { get; set; }
    }
}
