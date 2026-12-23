using System.IO.Compression;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TongaPilot.Core;

public sealed record BotPluginUpdateResult(string? Commit, string Snapshot, int UpdatedFiles, bool Changed, string Source);

public sealed record BotPluginUpdateCheck(string Commit, string Source);

public enum BotPluginUpdateStage
{
    Downloading,
    Verifying,
    Merging
}

public sealed record BotPluginUpdateProgress(
    BotPluginUpdateStage Stage,
    string? Source,
    long BytesReceived,
    long? TotalBytes);

public sealed class BotPluginMergeConflictException(string relativePath)
    : IOException($"Upstream and local Bot integration both changed {relativePath}.")
{
    public string RelativePath { get; } = relativePath;
}

/// <summary>
/// Downloads MarneBF/Tonga-Bots main into the launcher bundle and merges it
/// against the last pristine upstream snapshot. Local behavior and launcher
/// integration changes are kept, with overlapping changes rejected safely.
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
        public string ArchiveUrl(string? commit) => Repository.ArchiveUrl(commit);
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

    private sealed record UpstreamMetadata(string? Commit, string? SnapshotSha256);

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
                return new(commit, source.Name);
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

    /// <summary>
    /// Updates the launcher bundle. When a commit is known, only that immutable
    /// commit archive is accepted. If no commit can be resolved, the legacy
    /// branch archive remains available, but the result and metadata carry no
    /// commit and the UI must not present one as verified.
    /// </summary>
    public async Task<BotPluginUpdateResult> UpdateBundledAsync(
        string bundledPluginDirectory,
        IProgress<BotPluginUpdateProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        await UpdateBundledAsync(bundledPluginDirectory, null, progress, cancellationToken).ConfigureAwait(false);

    public async Task<BotPluginUpdateResult> UpdateBundledAsync(
        string bundledPluginDirectory,
        BotPluginUpdateCheck? knownLatest,
        IProgress<BotPluginUpdateProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var bundled = Path.GetFullPath(bundledPluginDirectory);
        var botsRoot = Directory.GetParent(bundled)?.FullName
            ?? throw new IOException("The bundled Bot plugin directory has no parent.");
        if (!Directory.Exists(bundled))
            throw new DirectoryNotFoundException("The bundled Bot plugin source is missing.");

        RejectReparsePoints(botsRoot);
        RejectReparsePoints(bundled);
        var baseline = Path.Combine(botsRoot, "Tonga-Bots-base");
        var metadataPath = Path.Combine(botsRoot, "upstream-base.json");
        if (!Directory.Exists(baseline) || !File.Exists(metadataPath))
            throw new InvalidDataException("The launcher package is missing its upstream merge baseline.");

        using var updateLock = new FileStream(Path.Combine(botsRoot, ".Tonga-Bots-update.lock"),
            FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var baseFiles = ReadPluginFiles(baseline);
        var currentFiles = ReadPluginFiles(bundled);
        var baseSnapshot = ComputeSnapshot(baseFiles);
        var metadata = ReadBaseMetadata(metadataPath);
        if (metadata.SnapshotSha256 is not null &&
            !string.Equals(metadata.SnapshotSha256, baseSnapshot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The bundled upstream snapshot metadata does not match its baseline files.");
        var work = Path.Combine(botsRoot, ".Tonga-Bots-update-" + Guid.NewGuid().ToString("N"));
        var incoming = Path.Combine(work, "incoming");
        var merged = Path.Combine(work, "merged");
        var nextBase = Path.Combine(work, "base");
        Directory.CreateDirectory(work);

        try
        {
            string? commit = knownLatest?.Commit;
            string? preferredSource = knownLatest?.Source;
            if (commit is not null)
                ValidateCommit(commit);
            if (commit is null)
            {
                try
                {
                    var check = await CheckForUpdateAsync(cancellationToken).ConfigureAwait(false);
                    commit = check.Commit;
                    preferredSource = check.Source;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (IOException)
                {
                    // Ref discovery can be blocked while a branch archive is
                    // still available. Keep that fallback, but do not invent a
                    // commit for the downloaded content.
                }
            }

            var downloaded = await DownloadAndExtractLatestAsync(incoming, commit, preferredSource, progress,
                cancellationToken).ConfigureAwait(false);
            progress?.Report(new(BotPluginUpdateStage.Merging, downloaded.Source,
                downloaded.Bytes, downloaded.Bytes));
            Directory.CreateDirectory(merged);
            Directory.CreateDirectory(nextBase);

            var upstreamFiles = ReadPluginFiles(incoming);
            var latestSnapshot = ComputeSnapshot(upstreamFiles);
            var allPaths = baseFiles.Keys.Concat(currentFiles.Keys).Concat(upstreamFiles.Keys)
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase);
            var updated = 0;

            foreach (var relative in allPaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var hasBase = baseFiles.TryGetValue(relative, out var baseBytes);
                var hasCurrent = currentFiles.TryGetValue(relative, out var currentBytes);
                var hasUpstream = upstreamFiles.TryGetValue(relative, out var upstreamBytes);
                var mergedBytes = MergeFile(relative, hasBase, baseBytes, hasCurrent, currentBytes,
                    hasUpstream, upstreamBytes);
                if (hasUpstream)
                    WriteFile(nextBase, relative, upstreamBytes!);
                if (mergedBytes is null)
                    continue;
                WriteFile(merged, relative, mergedBytes);
                if (!hasCurrent || !currentBytes!.AsSpan().SequenceEqual(mergedBytes))
                    updated++;
            }

            if (Directory.Exists(Path.Combine(bundled, "tests")))
                CopyDirectory(Path.Combine(bundled, "tests"), Path.Combine(merged, "tests"));
            ValidateIntegratedPlugin(merged);

            var changed = updated > 0 || !string.Equals(baseSnapshot, latestSnapshot, StringComparison.OrdinalIgnoreCase);
            if (!changed)
            {
                if (!string.Equals(metadata.Commit, commit, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(metadata.SnapshotSha256, latestSnapshot, StringComparison.OrdinalIgnoreCase))
                    WriteBaseMetadata(metadataPath, _repository.Url, commit, latestSnapshot);
                return new(commit, latestSnapshot, 0, false, downloaded.Source);
            }

            ReplaceBundleAndBaseline(bundled, merged, baseline, nextBase, metadataPath,
                _repository.Url, commit, latestSnapshot, work);
            return new(commit, latestSnapshot, updated, true, downloaded.Source);
        }
        finally
        {
            if (Directory.Exists(work))
                Directory.Delete(work, recursive: true);
        }
    }

    private async Task<(string Source, long Bytes)> DownloadAndExtractLatestAsync(
        string destination,
        string? commit,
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

        var target = commit is null ? "branch" : $"commit {commit}";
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

    private static byte[]? MergeFile(string relative, bool hasBase, byte[]? baseBytes,
        bool hasCurrent, byte[]? currentBytes, bool hasUpstream, byte[]? upstreamBytes)
    {
        if (!hasBase)
        {
            if (!hasCurrent) return upstreamBytes;
            if (!hasUpstream) return currentBytes;
            if (currentBytes!.AsSpan().SequenceEqual(upstreamBytes)) return currentBytes;
            throw new BotPluginMergeConflictException(relative);
        }
        if (!hasCurrent && !hasUpstream) return null;
        if (!hasCurrent)
        {
            if (baseBytes!.AsSpan().SequenceEqual(upstreamBytes)) return null;
            throw new BotPluginMergeConflictException(relative);
        }
        if (!hasUpstream)
        {
            if (baseBytes!.AsSpan().SequenceEqual(currentBytes)) return null;
            throw new BotPluginMergeConflictException(relative);
        }
        if (currentBytes!.AsSpan().SequenceEqual(baseBytes)) return upstreamBytes;
        if (upstreamBytes!.AsSpan().SequenceEqual(baseBytes) || currentBytes.AsSpan().SequenceEqual(upstreamBytes))
            return currentBytes;

        try
        {
            var utf8 = new UTF8Encoding(false, true);
            var text = ThreeWayTextMerge.Merge(utf8.GetString(baseBytes!), utf8.GetString(currentBytes!),
                utf8.GetString(upstreamBytes!));
            return new UTF8Encoding(false).GetBytes(text);
        }
        catch (DecoderFallbackException)
        {
            throw new BotPluginMergeConflictException(relative);
        }
        catch (InvalidOperationException)
        {
            throw new BotPluginMergeConflictException(relative);
        }
    }

    private static void ReplaceBundleAndBaseline(string bundle, string merged, string baseline,
        string nextBase, string metadataPath, string repositoryUrl, string? commit, string snapshot, string work)
    {
        var oldBundle = Path.Combine(work, "previous-plugin");
        var oldBase = Path.Combine(work, "previous-base");
        var oldMetadata = File.ReadAllBytes(metadataPath);
        var movedBundle = false;
        var movedBase = false;
        var installedBundle = false;
        var installedBase = false;
        try
        {
            Directory.Move(bundle, oldBundle);
            movedBundle = true;
            Directory.Move(baseline, oldBase);
            movedBase = true;
            Directory.Move(merged, bundle);
            installedBundle = true;
            Directory.Move(nextBase, baseline);
            installedBase = true;
            WriteBaseMetadata(metadataPath, repositoryUrl, commit, snapshot);
        }
        catch
        {
            if (installedBase && Directory.Exists(baseline)) Directory.Move(baseline, nextBase);
            if (installedBundle && Directory.Exists(bundle)) Directory.Move(bundle, merged);
            if (movedBase && Directory.Exists(oldBase)) Directory.Move(oldBase, baseline);
            if (movedBundle && Directory.Exists(oldBundle)) Directory.Move(oldBundle, bundle);
            BotBehaviorBridge.AtomicWrite(metadataPath, Encoding.UTF8.GetString(oldMetadata));
            throw;
        }
    }

    internal static void ValidateIntegratedPlugin(string directory)
    {
        ValidatePluginShape(directory, requireIntegration: true);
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
            throw new InvalidDataException("The upstream merge did not preserve launcher behavior integration.");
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
        return new(commit, snapshot);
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
        string bundledPluginDirectory,
        string? launcherVersion = null)
    {
        var bundled = Path.GetFullPath(bundledPluginDirectory);
        var botsRoot = Directory.GetParent(bundled)?.FullName;
        if (botsRoot is null)
            return null;
        var metadataPath = Path.Combine(botsRoot, "upstream-base.json");
        if (!File.Exists(metadataPath))
            return null;
        try
        {
            var metadata = ReadBaseMetadata(metadataPath);
            return new(metadata.Commit, metadata.SnapshotSha256, "bundle", launcherVersion, null);
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException)
        {
            return null;
        }
    }

    private static string ComputeSnapshot(IReadOnlyDictionary<string, byte[]> files)
    {
        using var content = new MemoryStream();
        using (var writer = new BinaryWriter(content, Encoding.UTF8, leaveOpen: true))
        {
            foreach (var pair in files.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
            {
                writer.Write(pair.Key.Replace('\\', '/'));
                writer.Write(pair.Value.Length);
                writer.Write(pair.Value);
            }
        }
        return Convert.ToHexString(SHA256.HashData(content.ToArray())).ToLowerInvariant();
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, file);
            var target = Path.Combine(destination, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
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
public static class ThreeWayTextMerge
{
    private sealed record Hunk(int Start, int End, string[] Replacement);

    public static string Merge(string baseText, string currentText, string upstreamText)
    {
        var baseLines = Split(baseText);
        var currentLines = Split(currentText);
        var upstreamLines = Split(upstreamText);
        if (currentLines.SequenceEqual(baseLines, StringComparer.Ordinal)) return Join(upstreamLines);
        if (upstreamLines.SequenceEqual(baseLines, StringComparer.Ordinal) ||
            currentLines.SequenceEqual(upstreamLines, StringComparer.Ordinal)) return Join(currentLines);

        var currentHunks = Diff(baseLines, currentLines);
        var upstreamHunks = Diff(baseLines, upstreamLines);
        var combined = new List<Hunk>(currentHunks);
        foreach (var candidate in upstreamHunks)
        {
            var duplicate = false;
            foreach (var existing in combined)
            {
                if (Same(existing, candidate))
                {
                    duplicate = true;
                    break;
                }
                if (Conflicts(existing, candidate))
                    throw new InvalidOperationException("Overlapping text changes cannot be merged automatically.");
            }
            if (!duplicate) combined.Add(candidate);
        }

        combined.Sort((left, right) => left.Start != right.Start
            ? left.Start.CompareTo(right.Start)
            : left.End.CompareTo(right.End));
        var result = new List<string>(baseLines.Length + currentLines.Length + upstreamLines.Length);
        var cursor = 0;
        foreach (var hunk in combined)
        {
            if (hunk.Start < cursor)
                throw new InvalidOperationException("Overlapping text changes cannot be merged automatically.");
            for (; cursor < hunk.Start; cursor++) result.Add(baseLines[cursor]);
            result.AddRange(hunk.Replacement);
            cursor = hunk.End;
        }
        for (; cursor < baseLines.Length; cursor++) result.Add(baseLines[cursor]);
        return Join(result);
    }

    private static List<Hunk> Diff(string[] basis, string[] variant)
    {
        var n = basis.Length;
        var m = variant.Length;
        if ((long)(n + 1) * (m + 1) > 80_000_000)
            throw new InvalidOperationException("The source file is too large for automatic merging.");
        var lcs = new int[n + 1, m + 1];
        for (var i = n - 1; i >= 0; i--)
            for (var j = m - 1; j >= 0; j--)
                lcs[i, j] = string.Equals(basis[i], variant[j], StringComparison.Ordinal)
                    ? lcs[i + 1, j + 1] + 1
                    : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);

        var hunks = new List<Hunk>();
        var baseIndex = 0;
        var variantIndex = 0;
        int? start = null;
        var end = 0;
        var replacement = new List<string>();
        void Finish()
        {
            if (start is not { } value) return;
            hunks.Add(new Hunk(value, end, replacement.ToArray()));
            start = null;
            replacement.Clear();
        }

        while (baseIndex < n || variantIndex < m)
        {
            if (baseIndex < n && variantIndex < m &&
                string.Equals(basis[baseIndex], variant[variantIndex], StringComparison.Ordinal))
            {
                Finish();
                baseIndex++;
                variantIndex++;
                continue;
            }
            start ??= baseIndex;
            if (variantIndex < m && (baseIndex == n || lcs[baseIndex, variantIndex + 1] > lcs[baseIndex + 1, variantIndex]))
            {
                replacement.Add(variant[variantIndex++]);
            }
            else if (baseIndex < n)
            {
                baseIndex++;
                end = baseIndex;
            }
        }
        Finish();
        return hunks;
    }

    private static bool Same(Hunk left, Hunk right) => left.Start == right.Start && left.End == right.End &&
        left.Replacement.SequenceEqual(right.Replacement, StringComparer.Ordinal);

    private static bool Conflicts(Hunk left, Hunk right)
    {
        var leftInsert = left.Start == left.End;
        var rightInsert = right.Start == right.End;
        if (leftInsert && rightInsert)
            return left.Start == right.Start;
        if (leftInsert)
            return left.Start >= right.Start && left.Start < right.End;
        if (rightInsert)
            return right.Start >= left.Start && right.Start < left.End;
        return left.Start < right.End && right.Start < left.End;
    }

    private static string[] Split(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal)
        .Replace('\r', '\n').Split('\n');

    private static string Join(IEnumerable<string> lines) => string.Join("\n", lines);
}
