using System.IO.Compression;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;

namespace TongaPilot.Core;

public sealed record BotPluginUpdateResult(
    string Commit,
    string Snapshot,
    string Source,
    string PluginDirectory,
    string WorkingDirectory,
    bool UsedMirror = false,
    string Branch = BotPluginBranchPolicy.DefaultBranch);

public sealed record BotPluginUpdateCheck(string Commit, string Source,
    string? Repository = null, bool UsedMirror = false,
    string Branch = BotPluginBranchPolicy.DefaultBranch)
{
    public bool HasUpdateFor(string? installedCommit) =>
        !string.IsNullOrWhiteSpace(installedCommit) &&
        !string.Equals(installedCommit, Commit, StringComparison.OrdinalIgnoreCase);
}

public enum BotPluginUpdateStage
{
    Downloading,
    Verifying
}

public sealed record BotPluginUpdateProgress(
    BotPluginUpdateStage Stage,
    string? Source,
    long BytesReceived,
    long? TotalBytes);

public sealed record BotPluginBranchList(
    IReadOnlyList<string> Branches,
    string Source,
    bool UsedMirror = false);

/// <summary>
/// Downloads and validates the upstream Bot plugin. Integration code is kept in
/// the upstream repository, so the launcher never builds a local variant.
/// </summary>
public sealed class BotPluginUpdater
{
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(7);
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromSeconds(15);
    private static readonly HttpClient SharedClient = CreateClient();
    private readonly HttpClient _client;
    private readonly string? _productVersion;
    private readonly BotPluginRepository _repository;
    private readonly string _branch;
    private readonly Source[] _downloadSources;

    public BotPluginUpdater(
        HttpClient? client = null,
        string? productVersion = null,
        string? repositoryUrl = null,
        string? mirrorUrl = null,
        string? branch = null,
        bool? allowBranchSelection = null)
    {
        _client = client ?? SharedClient;
        _productVersion = productVersion;
        _repository = BotPluginRepository.Resolve(repositoryUrl);
        _branch = BotPluginBranchPolicy.Resolve(branch,
            allowBranchSelection ?? BotPluginBranchPolicy.AllowSelection);
        _downloadSources = BuildSources(_repository, BotPluginRepository.ResolveMirror(mirrorUrl));
    }

    public string Branch => _branch;

    private sealed record Source(string Name, BotPluginRepository Repository, bool IsMirror)
    {
        public string RefsUrl => Repository.RefsUrl;
        public string ArchiveUrl(string commit) => Repository.ArchiveUrl(commit);
    }

    private static Source[] BuildSources(BotPluginRepository repository, BotPluginRepository? mirror)
    {
        var sources = new List<Source> { new(repository.Name, repository, IsMirror: false) };
        if (repository.IsGitHub && mirror is not null &&
            !string.Equals(repository.Url, mirror.Url, StringComparison.OrdinalIgnoreCase))
            sources.Add(new Source(mirror.Name, mirror, IsMirror: true));
        return sources.ToArray();
    }

    /// <summary>
    /// Reads the configured repository's branch ref without downloading its source.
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
                var commit = await ReadBranchCommitAsync(source.RefsUrl, _branch, attempt.Token).ConfigureAwait(false);
                return new(commit, source.Name, _repository.Url, source.IsMirror, _branch);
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

        throw new IOException($"Could not read the Tonga-Bots {_branch} branch commit from the configured repository. " +
            string.Join(" | ", errors));
    }

    /// <summary>
    /// Reads the branch list from the configured repository. When the primary
    /// GitHub repository is unreachable, the configured CNB mirror is tried.
    /// </summary>
    public async Task<BotPluginBranchList> ListBranchesAsync(CancellationToken cancellationToken = default)
    {
        var errors = new List<string>();
        foreach (var source in _downloadSources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            attempt.CancelAfter(CheckTimeout);
            try
            {
                var text = await ReadRefAdvertisementAsync(source.RefsUrl, attempt.Token).ConfigureAwait(false);
                var branches = ParseBranches(text);
                if (branches.Count == 0)
                    throw new InvalidDataException("The upstream Git ref response did not contain any branch refs.");
                return new(branches, source.Name, source.IsMirror);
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

        throw new IOException("Could not read the Tonga-Bots branches from the configured repository. " +
            string.Join(" | ", errors));
    }

    /// <summary>
    /// Downloads one fixed upstream commit into an isolated temporary directory.
    /// The caller owns WorkingDirectory and removes it after installation.
    /// </summary>
    public async Task<BotPluginUpdateResult> DownloadLatestAsync(
        IProgress<BotPluginUpdateProgress>? progress = null,
        CancellationToken cancellationToken = default,
        BotPluginUpdateCheck? previousCheck = null)
    {
        var latest = CanReuseCheck(previousCheck)
            ? previousCheck!
            : await CheckForUpdateAsync(cancellationToken).ConfigureAwait(false);
        var working = Directory.CreateTempSubdirectory("TongaPilot-Bot-").FullName;
        var incoming = Path.Combine(working, "plugin");
        try
        {
            var downloaded = await DownloadAndExtractLatestAsync(incoming, latest.Commit,
                latest.Source, progress, cancellationToken).ConfigureAwait(false);
            var files = ReadPluginFiles(incoming);
            var snapshot = ComputeSnapshot(files);
            cancellationToken.ThrowIfCancellationRequested();
            return new(latest.Commit, snapshot, downloaded.Source, incoming, working, downloaded.IsMirror, _branch);
        }
        catch
        {
            TryDelete(working);
            throw;
        }
    }

    private bool CanReuseCheck(BotPluginUpdateCheck? check)
    {
        if (check is null ||
            !string.Equals(check.Repository, _repository.Url, StringComparison.OrdinalIgnoreCase))
            return false;
        if (!string.Equals(check.Branch, _branch, StringComparison.Ordinal))
            return false;
        if (check.Commit.Length != 40 || check.Commit.Any(c => !Uri.IsHexDigit(c)))
            return false;
        return _downloadSources.Any(source =>
            string.Equals(source.Name, check.Source, StringComparison.OrdinalIgnoreCase));
    }

    private async Task<(string Source, bool IsMirror, long Bytes)> DownloadAndExtractLatestAsync(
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
                return (source.Name, source.IsMirror, archive.LongLength);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                errors.Add($"{source.Name}: request timed out after {(int)DownloadTimeout.TotalSeconds} seconds");
                TryDelete(destination);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException)
            {
                errors.Add($"{source.Name}: {ex.Message}");
                TryDelete(destination);
            }
        }

        throw new IOException($"Could not fetch a valid Tonga-Bots commit {commit} ({_branch}) archive from the configured repository. " +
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
            if (read == 0)
                break;
            if (memory.Length + read > 64 * 1024 * 1024)
                throw new InvalidDataException("The upstream Bot source archive is unexpectedly large.");
            memory.Write(buffer, 0, read);
            progress?.Report(new(BotPluginUpdateStage.Downloading, sourceName, memory.Length, total));
        }
        return memory.ToArray();
    }

    private async Task<string> ReadBranchCommitAsync(string url, string branch, CancellationToken token)
    {
        var text = await ReadRefAdvertisementAsync(url, token).ConfigureAwait(false);
        var match = System.Text.RegularExpressions.Regex.Match(
            text,
            @"([0-9a-fA-F]{40}) refs/heads/" +
            System.Text.RegularExpressions.Regex.Escape(branch) + @"(?:\x00|\r?\n)",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        if (!match.Success)
            throw new InvalidDataException($"The upstream Git ref response did not contain the {branch} branch commit.");
        return match.Groups[1].Value.ToLowerInvariant();
    }

    private async Task<string> ReadRefAdvertisementAsync(string url, CancellationToken token)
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
            if (read == 0)
                break;
            if (memory.Length + read > 1024 * 1024)
                throw new InvalidDataException("The upstream Git ref response is unexpectedly large.");
            memory.Write(buffer, 0, read);
        }

        return Encoding.UTF8.GetString(memory.ToArray());
    }

    private static IReadOnlyList<string> ParseBranches(string advertisement)
    {
        var branches = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var rawLine in advertisement.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (line.Length < 5 || !HasPktLengthPrefix(line))
                continue;
            var payload = line[4..];
            var nul = payload.IndexOf('\0');
            if (nul >= 0)
                payload = payload[..nul];
            var space = payload.IndexOf(' ');
            if (space < 0)
                continue;
            var refName = payload[(space + 1)..];
            const string prefix = "refs/heads/";
            if (!refName.StartsWith(prefix, StringComparison.Ordinal))
                continue;
            if (BotPluginBranchPolicy.TryParse(refName[prefix.Length..], out var branch))
                branches.Add(branch!);
        }
        return branches.ToArray();
    }

    private static bool HasPktLengthPrefix(string line)
    {
        if (line.Length < 4)
            return false;
        for (var i = 0; i < 4; i++)
            if (!Uri.IsHexDigit(line[i]))
                return false;
        return true;
    }

    private static async Task ExtractPluginAsync(byte[] archive, string destination, CancellationToken token)
    {
        Directory.CreateDirectory(destination);
        using var memory = new MemoryStream(archive, writable: false);
        using var zip = new ZipArchive(memory, ZipArchiveMode.Read);
        if (zip.Entries.Count > 2048 || zip.Entries.Sum(entry => entry.Length) > 128L * 1024 * 1024)
            throw new InvalidDataException("The upstream Bot archive expands beyond the allowed size.");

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
            else if (segments.Length >= 2 && IsPluginPath(string.Join('/', segments.Skip(1))))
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

            if (entry.Length > 16L * 1024 * 1024 || !written.Add(relative))
                throw new InvalidDataException("The upstream archive contains an invalid or repeated plugin file.");
            var target = GetSafePath(destination, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await using var source = entry.Open();
            await using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await source.CopyToAsync(output, token).ConfigureAwait(false);
        }

        ValidatePluginShape(destination);
    }

    internal static void ValidatePluginShape(string directory)
    {
        // The launcher can install older or partial plugins so that the
        // compatibility report can explain which optional capabilities are
        // unavailable after installation.
        var required = new[] { "plugin.json", "Server/init.lua" };
        if (required.Any(path => !File.Exists(Path.Combine(directory, path.Replace('/', Path.DirectorySeparatorChar)))))
            throw new InvalidDataException("The upstream archive is missing required Tonga-Bots files.");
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

    private static bool IsPluginPath(string relative) => relative is "plugin.json" or "README.md" ||
        relative.StartsWith("Server/", StringComparison.Ordinal) ||
        relative.StartsWith("Shared/", StringComparison.Ordinal) ||
        relative.StartsWith("Client/", StringComparison.Ordinal);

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
                    bytes = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes)
                        .Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n'));
                writer.Write(bytes.Length);
                writer.Write(bytes);
            }
        }
        return Convert.ToHexString(SHA256.HashData(content.ToArray())).ToLowerInvariant();
    }

    private static string GetSafePath(string directory, string relative)
    {
        var root = Path.GetFullPath(directory) + Path.DirectorySeparatorChar;
        var target = Path.GetFullPath(Path.Combine(directory, relative.Replace('/', Path.DirectorySeparatorChar)));
        if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("A plugin path escapes its destination directory.");
        return target;
    }

    private static void RejectReparsePoints(string path)
    {
        for (var current = Path.GetFullPath(path); current is not null; current = Path.GetDirectoryName(current))
            if ((File.Exists(current) || Directory.Exists(current)) &&
                (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Linked Bot plugin paths are not supported.");
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
        }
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
