using System.IO.Compression;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TongaPilot.Core;

public sealed record BotPluginUpdateResult(
    string Commit,
    string Snapshot,
    int UpdatedFiles,
    bool Changed,
    string Source,
    bool Forced = false);

public sealed record BotPluginBaselineState(
    bool Exists, string? Commit, string? Snapshot, string? Repository, bool Verified);

public sealed record BotPluginUpdateCheck(string Commit, string Source,
    string? Repository = null, BotPluginBaselineState? Local = null)
{
    public bool IsCurrent => Local is { Verified: true } &&
        string.Equals(Local.Repository, Repository, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(Local.Commit, Commit, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Compares the commit of the installed game plugin with the remote main
    /// commit. Unknown or missing installed commits cannot offer an update.
    /// </summary>
    public bool HasUpdateFor(string? installedCommit) =>
        !string.IsNullOrWhiteSpace(installedCommit) &&
        !string.Equals(installedCommit, Commit, StringComparison.OrdinalIgnoreCase);
}

public enum BotPluginUpdateStage
{
    Downloading,
    Verifying,
    Adapting
}

public sealed record BotPluginUpdateProgress(
    BotPluginUpdateStage Stage,
    string? Source,
    long BytesReceived,
    long? TotalBytes);

/// <summary>
/// Maintains a pristine local upstream baseline and regenerates the plugin
/// exclusively from the launcher's embedded, explicit integration definition.
/// </summary>
public sealed class BotPluginUpdater
{
    private const string Branch = BotPluginRepository.Branch;
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(7);
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromSeconds(15);
    private static readonly HttpClient SharedClient = CreateClient();
    private readonly HttpClient _client;
    private readonly string? _productVersion;
    private readonly BotPluginRepository _repository;
    private readonly Source[] _downloadSources;

    public BotPluginUpdater(
        HttpClient? client = null,
        string? productVersion = null,
        string? repositoryUrl = null)
    {
        _client = client ?? SharedClient;
        _productVersion = productVersion;
        _repository = BotPluginRepository.Resolve(repositoryUrl);
        _downloadSources = BuildSources(_repository);
    }

    private sealed record Source(string Name, BotPluginRepository Repository)
    {
        public string RefsUrl => Repository.RefsUrl;
        public string ArchiveUrl(string commit) => Repository.ArchiveUrl(commit);
    }

    private static Source[] BuildSources(BotPluginRepository repository)
    {
        var primary = new Source(repository.Name, repository);
        if (!repository.IsOfficial)
            return [primary];
        var mirror = new Source(
            BotPluginRepository.OfficialCnbMirror.Name,
            BotPluginRepository.OfficialCnbMirror);
        return [primary, mirror];
    }

    private sealed record UpstreamMetadata(string? Commit, string? SnapshotSha256, string? Repository, string? Branch);

    /// <summary>
    /// Reads the public main ref without downloading the source archive. No
    /// GitHub REST API is used; the response is the normal Git ref advert.
    /// </summary>
    public async Task<BotPluginUpdateCheck> CheckForUpdateAsync(CancellationToken cancellationToken = default)
    {
        var errors = new List<string>();
        foreach (var source in _downloadSources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            attempt.CancelAfter(CheckTimeout);
            try
            {
                var commit = await ReadMainCommitAsync(source.RefsUrl, attempt.Token).ConfigureAwait(false);
                return new(commit, source.Name, _repository.Url);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                errors.Add($"{source.Name}: ref check timed out after {(int)CheckTimeout.TotalSeconds} seconds");
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException)
            {
                errors.Add($"{source.Name}: {ex.Message}");
            }
        }

        throw new IOException("Could not read the Tonga-Bots main commit from the configured repository. " +
            string.Join(" | ", errors));
    }

    public async Task<BotPluginUpdateCheck> CheckForUpdateAsync(
        string bundledPluginDirectory, CancellationToken cancellationToken = default)
    {
        var remote = await CheckForUpdateAsync(cancellationToken).ConfigureAwait(false);
        return remote with { Repository = _repository.Url, Local = ReadBaselineState(bundledPluginDirectory) };
    }

    public Task<BotPluginUpdateResult> PrepareBundledAsync(
        string bundledPluginDirectory,
        IProgress<BotPluginUpdateProgress>? progress = null,
        CancellationToken cancellationToken = default,
        BotPluginFeatureOptions? features = null,
        bool force = false) =>
        Task.Run(() => Prepare(bundledPluginDirectory, progress, cancellationToken,
            features ?? BotPluginFeatureOptions.All, force), cancellationToken);

    private static BotPluginUpdateResult Prepare(string bundledPluginDirectory,
        IProgress<BotPluginUpdateProgress>? progress, CancellationToken token,
        BotPluginFeatureOptions features, bool force)
    {
        var bundled = Path.GetFullPath(bundledPluginDirectory);
        var botsRoot = Directory.GetParent(bundled)?.FullName
            ?? throw new IOException("The bundled Bot plugin directory has no parent.");
        RejectReparsePoints(botsRoot);
        Directory.CreateDirectory(botsRoot);
        using var updateLock = AcquireLock(botsRoot);
        var state = ReadBaselineState(bundled);
        if (!state.Verified)
            throw new InvalidDataException("The local Tonga-Bots-base is missing or its source metadata does not match. Use online update to repair it.");
        var work = Path.Combine(botsRoot, ".Tonga-Bots-update-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try { return Generate(bundled, state, "bundle", work, progress, token, features, force); }
        finally { Directory.Delete(work, recursive: true); }
    }

    /// <summary>
    /// Refreshes the pristine baseline first, applies only the embedded integration,
    /// and replaces the generated bundle after complete validation.
    /// </summary>
    public async Task<BotPluginUpdateResult> UpdateBundledAsync(
        string bundledPluginDirectory,
        IProgress<BotPluginUpdateProgress>? progress = null,
        CancellationToken cancellationToken = default,
        BotPluginUpdateCheck? previousCheck = null,
        BotPluginFeatureOptions? features = null,
        bool force = false)
    {
        var bundled = Path.GetFullPath(bundledPluginDirectory);
        var botsRoot = Directory.GetParent(bundled)?.FullName
            ?? throw new IOException("The bundled Bot plugin directory has no parent.");
        RejectReparsePoints(botsRoot);
        Directory.CreateDirectory(botsRoot);
        using var updateLock = AcquireLock(botsRoot);
        var reuseCheck = CanReuseCheck(previousCheck);
        var latest = reuseCheck
            ? previousCheck!
            : await CheckForUpdateAsync(bundled, cancellationToken).ConfigureAwait(false);
        var state = reuseCheck ? null : latest.Local;
        var work = Path.Combine(botsRoot, ".Tonga-Bots-update-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            var source = latest.Source;
            if (reuseCheck || !latest.IsCurrent)
            {
                var incoming = Path.Combine(work, "incoming");
                var downloaded = await DownloadAndExtractLatestAsync(incoming, latest.Commit,
                    latest.Source, progress, cancellationToken).ConfigureAwait(false);
                source = downloaded.Source;
                var snapshot = ComputeSnapshot(ReadPluginFiles(incoming));
                cancellationToken.ThrowIfCancellationRequested();
                ReplaceBaseline(botsRoot, incoming, _repository.Url, latest.Commit, snapshot, work);
                state = new(true, latest.Commit, snapshot, _repository.Url, true);
            }
            // Baseline refresh remains available if a future upstream change prevents adaptation.
            cancellationToken.ThrowIfCancellationRequested();
            return Generate(bundled, state!, source, work, progress, cancellationToken,
                features ?? BotPluginFeatureOptions.All, force);
        }
        finally { Directory.Delete(work, recursive: true); }
    }

    private static FileStream AcquireLock(string botsRoot)
    {
        var path = Path.Combine(botsRoot, ".Tonga-Bots-update.lock");
        RejectReparsePoints(path);
        return new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None,
            4096, FileOptions.DeleteOnClose);
    }

    private bool CanReuseCheck(BotPluginUpdateCheck? check)
    {
        if (check is null ||
            !string.Equals(check.Repository, _repository.Url, StringComparison.OrdinalIgnoreCase))
            return false;
        try
        {
            ValidateCommit(check.Commit);
        }
        catch (InvalidDataException)
        {
            return false;
        }
        return _downloadSources.Any(source =>
            string.Equals(source.Name, check.Source, StringComparison.OrdinalIgnoreCase));
    }

    private static BotPluginUpdateResult Generate(string bundled, BotPluginBaselineState state,
        string source, string work, IProgress<BotPluginUpdateProgress>? progress, CancellationToken token,
        BotPluginFeatureOptions features, bool force)
    {
        progress?.Report(new(BotPluginUpdateStage.Adapting, source, 0, null));
        RejectReparsePoints(bundled);
        var botsRoot = Directory.GetParent(bundled)!.FullName;
        var files = ReadPluginFiles(Path.Combine(botsRoot, "Tonga-Bots-base"));
        if (!string.Equals(ComputeSnapshot(files), state.Snapshot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The upstream baseline changed during integration generation.");
        var generated = BotPluginAdapter.Adapt(files, features, force);
        var staging = Path.Combine(work, "generated");
        Directory.CreateDirectory(staging);
        foreach (var file in generated)
        {
            token.ThrowIfCancellationRequested();
            WriteFile(staging, file.Key, file.Value);
        }
        ValidateIntegratedPlugin(staging, features);
        var generatedSnapshot = ComputeSnapshot(generated);
        var previous = Directory.Exists(bundled) ? ReadPluginFiles(bundled) : new(StringComparer.OrdinalIgnoreCase);
        var updated = generated.Count(x => !previous.TryGetValue(x.Key, out var bytes) ||
            !bytes.AsSpan().SequenceEqual(x.Value)) + previous.Keys.Count(x => !generated.ContainsKey(x));
        var identity = new Dictionary<string, object?>
        {
            ["commit"] = state.Commit, ["snapshotSha256"] = state.Snapshot,
            ["repository"] = state.Repository, ["generatedSnapshotSha256"] = generatedSnapshot,
            ["adapterVersion"] = BotPluginAdapter.Version,
            ["features"] = features.ToMetadata()
        };
        File.WriteAllText(Path.Combine(staging, "TongaPilot-source.json"),
            JsonSerializer.Serialize(identity, new JsonSerializerOptions { WriteIndented = true }) + "\n",
            new UTF8Encoding(false));
        token.ThrowIfCancellationRequested();
        ReplaceDirectory(bundled, staging, Path.Combine(work, "previous-plugin"));
        return new(state.Commit!, state.Snapshot!, updated, updated > 0, source, force);
    }

    private static void ReplaceDirectory(string target, string staging, string backup)
    {
        var existed = Directory.Exists(target);
        if (existed) Directory.Move(target, backup);
        try { Directory.Move(staging, target); }
        catch
        {
            if (existed) Directory.Move(backup, target);
            throw;
        }
    }

    private static void ReplaceBaseline(string botsRoot, string incoming, string repository,
        string commit, string snapshot, string work)
    {
        var baseline = Path.Combine(botsRoot, "Tonga-Bots-base");
        var metadata = Path.Combine(botsRoot, "upstream-base.json");
        RejectReparsePoints(baseline);
        RejectReparsePoints(metadata);
        var backup = Path.Combine(work, "previous-base");
        var oldMetadata = File.Exists(metadata) ? File.ReadAllText(metadata) : null;
        var existed = Directory.Exists(baseline);
        if (existed) Directory.Move(baseline, backup);
        var moved = false;
        try
        {
            Directory.Move(incoming, baseline);
            moved = true;
            WriteBaseMetadata(metadata, repository, commit, snapshot);
        }
        catch
        {
            if (moved) Directory.Move(baseline, incoming);
            if (existed) Directory.Move(backup, baseline);
            if (oldMetadata is not null) BotBehaviorBridge.AtomicWrite(metadata, oldMetadata);
            else if (File.Exists(metadata)) File.Delete(metadata);
            throw;
        }
    }

    public static BotPluginBaselineState ReadBaselineState(string bundledPluginDirectory)
    {
        var botsRoot = Directory.GetParent(Path.GetFullPath(bundledPluginDirectory))!.FullName;
        var baseline = Path.Combine(botsRoot, "Tonga-Bots-base");
        if (!Directory.Exists(baseline))
            return new(false, null, null, null, false);
        try
        {
            RejectReparsePoints(baseline);
            var metadataPath = Path.Combine(botsRoot, "upstream-base.json");
            RejectReparsePoints(metadataPath);
            var metadata = ReadBaseMetadata(metadataPath);
            ValidatePluginShape(baseline, requireIntegration: false);
            var snapshot = ComputeSnapshot(ReadPluginFiles(baseline));
            var verified = metadata.Commit is not null && metadata.SnapshotSha256 is not null &&
                metadata.Branch == Branch &&
                BotPluginRepository.TryParse(metadata.Repository, out _) &&
                string.Equals(metadata.SnapshotSha256, snapshot, StringComparison.OrdinalIgnoreCase);
            return new(true, metadata.Commit, snapshot, metadata.Repository, verified);
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException)
        {
            return new(true, null, null, null, false);
        }
    }

    private async Task<(string Source, long Bytes)> DownloadAndExtractLatestAsync(
        string destination,
        string commit,
        string? preferredSource,
        IProgress<BotPluginUpdateProgress>? progress,
        CancellationToken token)
    {
        var errors = new List<string>();
        IEnumerable<Source> sources = string.IsNullOrWhiteSpace(preferredSource)
            ? _downloadSources
            : _downloadSources.OrderByDescending(x =>
                string.Equals(x.Name, preferredSource, StringComparison.OrdinalIgnoreCase));
        foreach (var source in sources)
        {
            token.ThrowIfCancellationRequested();
            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(token);
            attempt.CancelAfter(DownloadTimeout);
            try
            {
                var archive = await DownloadSourceAsync(source.ArchiveUrl(commit), source.Name, progress, attempt.Token)
                    .ConfigureAwait(false);
                if (Directory.Exists(destination))
                    Directory.Delete(destination, recursive: true);
                progress?.Report(new(BotPluginUpdateStage.Verifying, source.Name,
                    archive.LongLength, archive.LongLength));
                await ExtractPluginAsync(archive, destination, token).ConfigureAwait(false);
                return (source.Name, archive.LongLength);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                errors.Add($"{source.Name}: request timed out after {(int)DownloadTimeout.TotalSeconds} seconds");
                if (Directory.Exists(destination))
                    Directory.Delete(destination, recursive: true);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException)
            {
                errors.Add($"{source.Name}: {ex.Message}");
                if (Directory.Exists(destination))
                    Directory.Delete(destination, recursive: true);
            }
        }

        var target = $"commit {commit}";
        throw new IOException($"Could not fetch a valid Tonga-Bots {target} archive from the configured repository. " +
            string.Join(" | ", errors));
    }

    private async Task<byte[]> DownloadSourceAsync(
        string url,
        string sourceName,
        IProgress<BotPluginUpdateProgress>? progress,
        CancellationToken token)
    {
        using var request = CreateRequest(url);
        using var response = await _client.SendAsync(request,
            HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength;
        if (total > 64 * 1024 * 1024)
            throw new InvalidDataException("The upstream Bot source archive is unexpectedly large.");
        if (total < 0)
            total = null;
        progress?.Report(new(BotPluginUpdateStage.Downloading, sourceName, 0, total));
        await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var memory = new MemoryStream(total is { } length ? (int)Math.Min(length, int.MaxValue) : 0);
        var buffer = new byte[64 * 1024];
        while (true)
        {
            var read = await stream.ReadAsync(buffer, token).ConfigureAwait(false);
            if (read == 0) break;
            if (memory.Length + read > 64 * 1024 * 1024)
                throw new InvalidDataException("The upstream Bot source archive is unexpectedly large.");
            memory.Write(buffer, 0, read);
            progress?.Report(new(BotPluginUpdateStage.Downloading, sourceName, memory.Length, total));
        }
        return memory.ToArray();
    }

    private async Task<string> ReadMainCommitAsync(string url, CancellationToken token)
    {
        using var request = CreateRequest(url);
        using var response = await _client.SendAsync(request,
            HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is > 1024 * 1024)
            throw new InvalidDataException("The upstream Git ref response is unexpectedly large.");
        await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var memory = new MemoryStream();
        var buffer = new byte[16 * 1024];
        while (true)
        {
            var read = await stream.ReadAsync(buffer, token).ConfigureAwait(false);
            if (read == 0) break;
            if (memory.Length + read > 1024 * 1024)
                throw new InvalidDataException("The upstream Git ref response is unexpectedly large.");
            memory.Write(buffer, 0, read);
        }

        var text = Encoding.UTF8.GetString(memory.ToArray());
        var match = System.Text.RegularExpressions.Regex.Match(
            text,
            @"([0-9a-fA-F]{40}) refs/heads/" + Branch + @"(?:\x00|\r?\n)",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        if (!match.Success)
            throw new InvalidDataException("The upstream Git ref response did not contain the main branch commit.");
        var commit = match.Groups[1].Value.ToLowerInvariant();
        ValidateCommit(commit);
        return commit;
    }

    private static void ValidateCommit(string commit)
    {
        if (commit.Length != 40 || commit.Any(c => !Uri.IsHexDigit(c)))
            throw new InvalidDataException("The upstream commit id is invalid.");
    }

    private static async Task ExtractPluginAsync(byte[] archive, string destination, CancellationToken token)
    {
        Directory.CreateDirectory(destination);
        using var memory = new MemoryStream(archive, writable: false);
        using var zip = new ZipArchive(memory, ZipArchiveMode.Read);
        if (zip.Entries.Count > 2048 || zip.Entries.Sum(entry => entry.Length) > 128L * 1024 * 1024)
            throw new InvalidDataException("The upstream Bot archive expands beyond the allowed size.");
        // GitHub wraps source in Tonga-Bots-<ref>/ while CNB archives the same
        // repository at the root. Detect one supported layout and ignore
        // unrelated top-level metadata (for example .github) without treating
        // it as a second root.
        var entries = new List<(ZipArchiveEntry Entry, string Normalized, string[] Segments)>();
        var directPlugin = false;
        var wrappedRoots = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in zip.Entries)
        {
            token.ThrowIfCancellationRequested();
            var normalized = entry.FullName.Replace('\\', '/').TrimEnd('/');
            if (normalized.Length == 0 || normalized.StartsWith('/') || normalized.Contains(':'))
                throw new InvalidDataException("The upstream archive contains an invalid path.");
            var segments = normalized.Split('/');
            if (segments.Any(x => x is ".." or "."))
                throw new InvalidDataException("The upstream archive contains a path traversal entry.");
            entries.Add((entry, normalized, segments));
            if (entry.FullName.EndsWith("/", StringComparison.Ordinal))
                continue;
            if (IsPluginPath(normalized))
                directPlugin = true;
            else if (segments.Length >= 2 &&
                     IsPluginPath(string.Join('/', segments.Skip(1))))
                wrappedRoots.Add(segments[0]);
        }

        if (directPlugin && wrappedRoots.Count > 0)
            throw new InvalidDataException("The upstream archive mixes direct and wrapped plugin roots.");
        if (wrappedRoots.Count > 1)
            throw new InvalidDataException("The upstream archive has multiple root directories.");
        var archiveRoot = wrappedRoots.SingleOrDefault();

        var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (entry, normalized, segments) in entries)
        {
            token.ThrowIfCancellationRequested();
            if (entry.FullName.EndsWith("/", StringComparison.Ordinal))
                continue;
            string relative;
            if (archiveRoot is null)
            {
                if (!IsPluginPath(normalized))
                    continue;
                relative = normalized;
            }
            else
            {
                if (segments.Length < 2 || !string.Equals(segments[0], archiveRoot, StringComparison.Ordinal))
                    continue;
                relative = string.Join('/', segments.Skip(1));
                if (!IsPluginPath(relative))
                    continue;
            }

            if (entry.Length > 16L * 1024 * 1024)
                throw new InvalidDataException("The upstream archive contains an oversized plugin file.");
            if (!written.Add(relative))
                throw new InvalidDataException("The upstream archive repeats a plugin file path.");
            var target = GetSafePath(destination, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await using var source = entry.Open();
            await using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await source.CopyToAsync(output, token).ConfigureAwait(false);
        }

        ValidatePluginShape(destination, requireIntegration: false);
    }

    private static Dictionary<string, byte[]> ReadPluginFiles(string directory)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            RejectReparsePoints(path);
            var relative = Path.GetRelativePath(directory, path).Replace('\\', '/');
            if (IsPluginPath(relative))
                files.Add(relative, File.ReadAllBytes(path));
        }
        return files;
    }

    internal static void ValidateIntegratedPlugin(string directory, BotPluginFeatureOptions? features = null)
    {
        ValidatePluginShape(directory, requireIntegration: false);
        if (features?.BehaviorSliders == false)
        {
            // The base plugin plus optional Firestorm changes is a valid install
            // when the behavior-slider feature was deliberately skipped. The
            // feature-specific files are absent by design in that configuration.
            var bridge = Path.Combine(directory, "Server", "LauncherBridge.lua");
            var behavior = Path.Combine(directory, "Server", "Behavior.lua");
            if (File.Exists(bridge) || File.Exists(behavior))
                throw new InvalidDataException("The generated plugin contains behavior-slider files although that feature was disabled.");
            return;
        }

        var behaviorPath = Path.Combine(directory, "Server", "Behavior.lua");
        var init = File.ReadAllText(Path.Combine(directory, "Server", "init.lua"), Encoding.UTF8);
        var commands = File.ReadAllText(Path.Combine(directory, "Server", "Commands.lua"), Encoding.UTF8);
        if (!BotPluginInstaller.SupportsCountRemoval(directory) ||
            !File.Exists(behaviorPath) ||
            !init.Contains("require('LauncherBridge').Install(BotManager)", StringComparison.Ordinal) ||
            !commands.Contains("function Commands.SaveBehavior()", StringComparison.Ordinal))
            throw new InvalidDataException("The generated plugin is missing launcher behavior integration.");
    }

    private static void ValidatePluginShape(string directory, bool requireIntegration)
    {
        var required = new[]
        {
            "plugin.json", "Server/init.lua", "Shared/Config.lua"
        };
        if (required.Any(path => !File.Exists(Path.Combine(directory, path.Replace('/', Path.DirectorySeparatorChar)))))
            throw new InvalidDataException("The upstream archive is missing required Tonga-Bots files.");
        if (!requireIntegration)
            return;
        var behaviorPath = Path.Combine(directory, "Server", "Behavior.lua");
        var init = File.ReadAllText(Path.Combine(directory, "Server", "init.lua"), Encoding.UTF8);
        var commands = File.ReadAllText(Path.Combine(directory, "Server", "Commands.lua"), Encoding.UTF8);
        if (!BotPluginInstaller.SupportsCountRemoval(directory))
            throw new InvalidDataException("Tonga-Bots is missing counted removal in LauncherBridge.lua or BotManager.lua.");
        if (!File.Exists(behaviorPath) ||
            !init.Contains("require('LauncherBridge').Install(BotManager)", StringComparison.Ordinal) ||
            !commands.Contains("function Commands.SaveBehavior()", StringComparison.Ordinal))
            throw new InvalidDataException("The generated plugin is missing launcher behavior integration.");
    }

    private static bool IsPluginPath(string relative) => relative is "plugin.json" or "README.md" ||
        relative.StartsWith("Server/", StringComparison.Ordinal) ||
        relative.StartsWith("Shared/", StringComparison.Ordinal) ||
        relative.StartsWith("Client/", StringComparison.Ordinal);

    private static void WriteFile(string directory, string relative, byte[] content)
    {
        var path = GetSafePath(directory, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
    }

    private static string GetSafePath(string directory, string relative)
    {
        var root = Path.GetFullPath(directory) + Path.DirectorySeparatorChar;
        var target = Path.GetFullPath(Path.Combine(directory, relative.Replace('/', Path.DirectorySeparatorChar)));
        if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("A plugin path escapes its destination directory.");
        return target;
    }

    private static UpstreamMetadata ReadBaseMetadata(string metadataPath)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(metadataPath, Encoding.UTF8));
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("The bundled upstream metadata must be a JSON object.");

        string? snapshot = null;
        if (root.TryGetProperty("snapshotSha256", out var snapshotElement))
        {
            snapshot = snapshotElement.GetString();
            if (snapshot is null)
                throw new InvalidDataException("The bundled upstream snapshot hash is invalid.");
            if (snapshot.Length != 64 || snapshot.Any(c => !Uri.IsHexDigit(c)))
                throw new InvalidDataException("The bundled upstream snapshot hash is invalid.");
            snapshot = snapshot.ToLowerInvariant();
        }

        string? commit = null;
        if (root.TryGetProperty("commit", out var commitElement))
        {
            commit = commitElement.GetString();
            if (commit is not null)
            {
                if (commit.Length != 40 || commit.Any(c => !Uri.IsHexDigit(c)))
                    throw new InvalidDataException("The bundled upstream commit id is invalid.");
                commit = commit.ToLowerInvariant();
            }
        }

        if (snapshot is null && commit is null)
            throw new InvalidDataException("The bundled upstream metadata has no commit or snapshot.");
        return new(commit, snapshot, root.TryGetProperty("repository", out var repository) ? repository.GetString() : null,
            root.TryGetProperty("branch", out var branch) ? branch.GetString() : null);
    }

    private static void WriteBaseMetadata(
        string metadataPath,
        string repositoryUrl,
        string? commit,
        string snapshot)
    {
        var metadata = new Dictionary<string, string>
        {
            ["repository"] = repositoryUrl,
            ["branch"] = Branch,
            ["snapshotSha256"] = snapshot
        };
        if (commit is not null)
        {
            ValidateCommit(commit);
            metadata["commit"] = commit;
        }

        BotBehaviorBridge.AtomicWrite(metadataPath,
            JsonSerializer.Serialize(metadata, new JsonSerializerOptions { WriteIndented = true }) + "\n");
    }

    public static BotPluginInstallIdentity? ReadBundledIdentity(
        string bundledPluginDirectory, string? launcherVersion = null)
    {
        try
        {
            RejectReparsePoints(bundledPluginDirectory);
            using var document = JsonDocument.Parse(File.ReadAllText(
                Path.Combine(bundledPluginDirectory, "TongaPilot-source.json"), Encoding.UTF8));
            var root = document.RootElement;
            var commit = root.GetProperty("commit").GetString()!;
            ValidateCommit(commit);
            var snapshot = root.GetProperty("snapshotSha256").GetString();
            var generated = root.GetProperty("generatedSnapshotSha256").GetString();
            if (root.GetProperty("adapterVersion").GetInt32() != BotPluginAdapter.Version ||
                !string.Equals(generated, ComputeSnapshot(ReadPluginFiles(bundledPluginDirectory)),
                    StringComparison.OrdinalIgnoreCase))
                return null;
            return new(commit, snapshot, "bundle", launcherVersion, null);
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or
            KeyNotFoundException or InvalidOperationException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static string ComputeSnapshot(IReadOnlyDictionary<string, byte[]> files)
    {
        using var content = new MemoryStream();
        using (var writer = new BinaryWriter(content, Encoding.UTF8, leaveOpen: true))
        {
            foreach (var pair in files.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
            {
                writer.Write(pair.Key.Replace('\\', '/'));
                var bytes = pair.Value;
                if (pair.Key.EndsWith(".lua", StringComparison.OrdinalIgnoreCase) ||
                    pair.Key.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ||
                    pair.Key.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                    bytes = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).Replace("\r\n", "\n", StringComparison.Ordinal));
                writer.Write(bytes.Length);
                writer.Write(bytes);
            }
        }
        return Convert.ToHexString(SHA256.HashData(content.ToArray())).ToLowerInvariant();
    }

    private static void RejectReparsePoints(string path)
    {
        for (var current = Path.GetFullPath(path); current is not null; current = Path.GetDirectoryName(current))
            if ((File.Exists(current) || Directory.Exists(current)) &&
                (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Linked Bot plugin paths are not supported.");
    }

    private HttpRequestMessage CreateRequest(string url)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (!string.IsNullOrWhiteSpace(_productVersion))
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("TongaPilotLauncher", _productVersion));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/octet-stream"));
        return request;
    }

    private static HttpClient CreateClient() => new() { Timeout = TimeSpan.FromSeconds(90) };
}

/// <summary>Line-based three-way merge used for textual Bot source files.</summary>
