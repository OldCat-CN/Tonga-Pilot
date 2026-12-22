using System.IO.Compression;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TongaPilot.Core;

public sealed record BotPluginUpdateResult(string Snapshot, int UpdatedFiles, bool Changed, string Source);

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
    private const string Repository = "https://github.com/MarneBF/Tonga-Bots";
    private const string GithubArchiveUrl = Repository + "/archive/refs/heads/main.zip";
    private const string CnbArchiveUrl = "https://cnb.cool/dm_tomhe/Tonga-Bots/-/git/archive/refs/heads/main.zip";
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromSeconds(15);
    private static readonly (string Name, string Url)[] DownloadSources =
    [
        ("GitHub", GithubArchiveUrl),
        ("CNB", CnbArchiveUrl)
    ];
    private static readonly HttpClient SharedClient = CreateClient();
    private readonly HttpClient _client;

    public BotPluginUpdater(HttpClient? client = null) => _client = client ?? SharedClient;

    public async Task<BotPluginUpdateResult> UpdateBundledAsync(
        string bundledPluginDirectory,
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
        var recordedBaseSnapshot = ReadBaseSnapshot(metadataPath);
        if (recordedBaseSnapshot is not null &&
            !string.Equals(recordedBaseSnapshot, baseSnapshot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The bundled upstream snapshot metadata does not match its baseline files.");
        var work = Path.Combine(botsRoot, ".Tonga-Bots-update-" + Guid.NewGuid().ToString("N"));
        var incoming = Path.Combine(work, "incoming");
        var merged = Path.Combine(work, "merged");
        var nextBase = Path.Combine(work, "base");
        Directory.CreateDirectory(work);

        try
        {
            var source = await DownloadAndExtractLatestAsync(incoming, cancellationToken).ConfigureAwait(false);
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
                return new(latestSnapshot, 0, false, source);

            ReplaceBundleAndBaseline(bundled, merged, baseline, nextBase, metadataPath, latestSnapshot, work);
            return new(latestSnapshot, updated, true, source);
        }
        finally
        {
            if (Directory.Exists(work))
                Directory.Delete(work, recursive: true);
        }
    }

    private async Task<string> DownloadAndExtractLatestAsync(string destination, CancellationToken token)
    {
        var errors = new List<string>();
        foreach (var source in DownloadSources)
        {
            token.ThrowIfCancellationRequested();
            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(token);
            attempt.CancelAfter(DownloadTimeout);
            try
            {
                var archive = await DownloadSourceAsync(source.Url, attempt.Token).ConfigureAwait(false);
                await ExtractPluginAsync(archive, destination, token).ConfigureAwait(false);
                return source.Name;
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

        throw new IOException("Could not fetch a valid Tonga-Bots main archive from GitHub or CNB. " +
            string.Join(" | ", errors));
    }

    private async Task<byte[]> DownloadSourceAsync(string url, CancellationToken token)
    {
        using var response = await _client.GetAsync(url,
            HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is > 64 * 1024 * 1024)
            throw new InvalidDataException("The upstream Bot source archive is unexpectedly large.");
        await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var memory = new MemoryStream();
        var buffer = new byte[64 * 1024];
        while (true)
        {
            var read = await stream.ReadAsync(buffer, token).ConfigureAwait(false);
            if (read == 0) break;
            if (memory.Length + read > 64 * 1024 * 1024)
                throw new InvalidDataException("The upstream Bot source archive is unexpectedly large.");
            memory.Write(buffer, 0, read);
        }
        return memory.ToArray();
    }

    private static async Task ExtractPluginAsync(byte[] archive, string destination, CancellationToken token)
    {
        Directory.CreateDirectory(destination);
        using var memory = new MemoryStream(archive, writable: false);
        using var zip = new ZipArchive(memory, ZipArchiveMode.Read);
        if (zip.Entries.Count > 2048 || zip.Entries.Sum(entry => entry.Length) > 128L * 1024 * 1024)
            throw new InvalidDataException("The upstream Bot archive expands beyond the allowed size.");
        string? archiveRoot = null;
        var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in zip.Entries)
        {
            token.ThrowIfCancellationRequested();
            var normalized = entry.FullName.Replace('\\', '/').TrimEnd('/');
            if (normalized.Length == 0 || normalized.StartsWith('/') || normalized.Contains(':'))
                throw new InvalidDataException("The upstream archive contains an invalid path.");
            var segments = normalized.Split('/');
            if (segments.Any(x => x is ".." or "."))
                throw new InvalidDataException("The upstream archive contains a path traversal entry.");
            if (segments.Length < 2)
                continue;
            if (archiveRoot is null)
                archiveRoot = segments[0];
            if (!string.Equals(archiveRoot, segments[0], StringComparison.Ordinal))
                throw new InvalidDataException("The upstream archive has multiple root directories.");
            var relative = string.Join('/', segments.Skip(1));
            if (!IsPluginPath(relative) || entry.Name.Length == 0)
                continue;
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
        string nextBase, string metadataPath, string snapshot, string work)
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
            BotBehaviorBridge.AtomicWrite(metadataPath, JsonSerializer.Serialize(new
            {
                repository = Repository,
                branch = "main",
                snapshotSha256 = snapshot
            }, new JsonSerializerOptions { WriteIndented = true }) + "\n");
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

    private static string? ReadBaseSnapshot(string metadataPath)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(metadataPath, Encoding.UTF8));
        var root = document.RootElement;
        if (root.TryGetProperty("snapshotSha256", out var snapshot))
        {
            var value = snapshot.GetString();
            if (value is null || value.Length != 64 || value.Any(c => !Uri.IsHexDigit(c)))
                throw new InvalidDataException("The bundled upstream snapshot hash is invalid.");
            return value.ToLowerInvariant();
        }

        // Compatibility with launcher packages created before direct archive downloads.
        var legacyCommit = root.TryGetProperty("commit", out var commit) ? commit.GetString() : null;
        if (legacyCommit is null || legacyCommit.Length != 40 || legacyCommit.Any(c => !Uri.IsHexDigit(c)))
            throw new InvalidDataException("The bundled upstream merge baseline has an invalid commit id.");
        return null;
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

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("TongaPilotLauncher", "0.20"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/octet-stream"));
        return client;
    }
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
