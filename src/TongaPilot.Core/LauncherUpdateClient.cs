using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace TongaPilot.Core;

public sealed record LauncherUpdateDownloadProgress(long BytesReceived, long? TotalBytes);

/// <summary>
/// Result of reading the latest official release manifest. The timestamp is
/// the manifest asset's HTTP Last-Modified value, which does not require the
/// rate-limited GitHub REST API. A not-modified response reuses the supplied
/// cached manifest without downloading its body.
/// </summary>
public sealed record LauncherUpdateCheckResult(
    LauncherReleaseManifest Manifest,
    DateTimeOffset? ManifestUpdatedAtUtc,
    string? ETag,
    string ManifestJson,
    bool IsNotModified);

/// <summary>
/// Network client for the manifest and release archive. It deliberately uses
/// the releases/latest/download asset endpoint instead of the GitHub REST API,
/// so self-update checks do not consume unauthenticated API quota.
/// </summary>
public sealed class LauncherUpdateClient
{
    public const int MaxManifestBytes = 1024 * 1024;
    public const int MaxReleaseTagAttempts = 6;
    private readonly HttpClient _client;
    private readonly LauncherUpdateRepository _repository;

    public LauncherUpdateClient(HttpClient client, LauncherUpdateRepository repository)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
    }

    public LauncherUpdateRepository Repository => _repository;

    public async Task<LauncherUpdateCheckResult> FetchLatestAsync(
        LauncherUpdateCacheEntry? cached = null,
        CancellationToken cancellationToken = default)
    {
        if (cached is not null && _repository.IsCnb)
        {
            throw new ArgumentException(
                "CNB releases are resolved by tag; a GitHub conditional cache cannot be reused for a CNB mirror.",
                nameof(cached));
        }
        if (cached is not null &&
            !string.Equals(cached.RepositoryUrl, _repository.Url, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                "The cached update manifest belongs to another repository.",
                nameof(cached));
        }

        if (_repository.IsCnb)
            return await FetchCnbLatestAsync(cancellationToken).ConfigureAwait(false);

        return await FetchManifestAsync(_repository.ManifestUrl, cached, cancellationToken).ConfigureAwait(false);
    }

    private async Task<LauncherUpdateCheckResult> FetchCnbLatestAsync(CancellationToken cancellationToken)
    {
        var tags = await ReadReleaseTagsAsync(cancellationToken).ConfigureAwait(false);
        if (tags.Count == 0)
            throw new InvalidDataException("The CNB repository did not expose any stable release tags.");

        HttpStatusCode? lastStatus = null;
        foreach (var tag in tags.Take(MaxReleaseTagAttempts))
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var request = new HttpRequestMessage(HttpMethod.Get, _repository.ManifestUrlForTag(tag));
            using var response = await _client.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);
            lastStatus = response.StatusCode;
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
                continue;
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException(
                    $"The CNB update manifest request failed with HTTP {(int)response.StatusCode}.",
                    inner: null,
                    response.StatusCode);
            return await ReadManifestResponseAsync(response, cached: null, cancellationToken).ConfigureAwait(false);
        }

        throw new HttpRequestException(
            "No CNB release manifest was found for the mirrored release tags.",
            inner: null,
            lastStatus);
    }

    private async Task<IReadOnlyList<string>> ReadReleaseTagsAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, _repository.TagsRefsUrl);
        request.Headers.Accept.ParseAdd("application/x-git-upload-pack-advertisement");
        using var response = await _client.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException(
                $"The CNB Git refs request failed with HTTP {(int)response.StatusCode}.",
                inner: null,
                response.StatusCode);
        if (response.Content.Headers.ContentLength is > 1024 * 1024)
            throw new InvalidDataException("The CNB Git refs response is unexpectedly large.");

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var memory = new MemoryStream();
        var buffer = new byte[16 * 1024];
        while (true)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
                break;
            if (memory.Length + read > 1024 * 1024)
                throw new InvalidDataException("The CNB Git refs response is unexpectedly large.");
            await memory.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        var text = Encoding.UTF8.GetString(memory.ToArray());
        var matches = Regex.Matches(
            text,
            @"refs/tags/(v\d+\.\d+\.\d+)(?:\^\{\})?(?=\x00|\r|\n|$)",
            RegexOptions.CultureInvariant);
        return matches
            .Select(match => match.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .Select(tag => (Tag: tag, Version: LauncherSemanticVersion.Parse(tag)))
            .Where(item => item.Version.Prerelease is null)
            .OrderByDescending(item => item.Version)
            .ThenByDescending(item => item.Tag, StringComparer.Ordinal)
            .Select(item => item.Tag)
            .ToArray();
    }

    private async Task<LauncherUpdateCheckResult> FetchManifestAsync(
        string manifestUrl,
        LauncherUpdateCacheEntry? cached,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, manifestUrl);
        request.Headers.Accept.ParseAdd("application/json");
        if (cached is not null)
        {
            if (!string.IsNullOrWhiteSpace(cached.ETag) &&
                EntityTagHeaderValue.TryParse(cached.ETag, out var entityTag))
            {
                request.Headers.IfNoneMatch.Add(entityTag);
            }
            else if (cached.ManifestUpdatedAtUtc is { } lastModified)
            {
                request.Headers.IfModifiedSince = lastModified;
            }
        }

        using var response = await _client
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotModified)
        {
            if (cached is null)
                throw new InvalidDataException("The update manifest was not modified but no cached manifest is available.");
            return new LauncherUpdateCheckResult(
                cached.Manifest,
                cached.ManifestUpdatedAtUtc,
                response.Headers.ETag?.ToString() ?? cached.ETag,
                cached.ManifestJson,
                IsNotModified: true);
        }
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException(
                $"The update manifest request failed with HTTP {(int)response.StatusCode}.",
                inner: null,
                response.StatusCode);
        return await ReadManifestResponseAsync(response, cached, cancellationToken).ConfigureAwait(false);
    }

    private async Task<LauncherUpdateCheckResult> ReadManifestResponseAsync(
        HttpResponseMessage response,
        LauncherUpdateCacheEntry? cached,
        CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength is > MaxManifestBytes)
            throw new InvalidDataException("The update manifest response is too large.");

        var updatedAt = response.Content.Headers.LastModified;

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var memory = new MemoryStream();
        var buffer = new byte[8192];
        while (true)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
                break;
            if (memory.Length + read > MaxManifestBytes)
                throw new InvalidDataException("The update manifest response is too large.");
            await memory.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        var manifestJson = Encoding.UTF8.GetString(memory.ToArray());
        return new LauncherUpdateCheckResult(
            LauncherReleaseManifest.Parse(manifestJson),
            updatedAt,
            response.Headers.ETag?.ToString(),
            manifestJson,
            IsNotModified: false);
    }

    public async Task DownloadAndVerifyAsync(
        LauncherReleaseManifest manifest,
        LauncherReleaseAsset asset,
        string destinationPath,
        IProgress<LauncherUpdateDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default,
        TimeSpan? responseTimeout = null)
    {
        if (string.IsNullOrWhiteSpace(destinationPath))
            throw new ArgumentException("A destination path is required.", nameof(destinationPath));

        var url = _repository.AssetUrl(manifest.Tag, asset.FileName);
        var directory = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var partPath = destinationPath + ".part";
        TryDelete(partPath);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            using var responseCts = responseTimeout is { } timeout && timeout > TimeSpan.Zero
                ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
                : null;
            responseCts?.CancelAfter(responseTimeout!.Value);
            using var response = await _client
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                    responseCts?.Token ?? cancellationToken)
                .ConfigureAwait(false);
            // The timeout only bounds waiting for response headers; large packages
            // may stream for longer with the caller's normal cancellation token.
            responseCts?.Dispose();
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException(
                    $"The update download failed with HTTP {(int)response.StatusCode}.");

            if (response.Content.Headers.ContentLength is { } contentLength &&
                contentLength != asset.Size)
            {
                throw new InvalidDataException("The update archive size does not match the manifest.");
            }

            var total = asset.Size;
            var received = 0L;
            var started = Stopwatch.StartNew();
            var lastReported = -1L;
            var nextReportAtMs = 100L;
            progress?.Report(new LauncherUpdateDownloadProgress(0, total));

            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (var output = new FileStream(
                             partPath,
                             FileMode.Create,
                             FileAccess.Write,
                             FileShare.None,
                             81920,
                             useAsync: true))
            {
                var buffer = new byte[81920];
                while (true)
                {
                    var read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                    if (read == 0)
                        break;
                    received += read;
                    if (received > total)
                        throw new InvalidDataException("The update archive is larger than the manifest declares.");
                    hash.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    if (progress is not null &&
                        received != lastReported &&
                        (received == total || started.ElapsedMilliseconds >= nextReportAtMs))
                    {
                        lastReported = received;
                        nextReportAtMs = started.ElapsedMilliseconds + 100;
                        progress.Report(new LauncherUpdateDownloadProgress(received, total));
                    }
                }

                await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            if (received != total)
                throw new InvalidDataException("The update archive size does not match the manifest.");
            var actualHash = Convert.ToHexString(hash.GetHashAndReset());
            if (!string.Equals(actualHash, asset.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The update archive SHA-256 does not match the manifest.");

            if (progress is not null && received != lastReported)
                progress.Report(new LauncherUpdateDownloadProgress(received, total));
            File.Move(partPath, destinationPath, overwrite: true);
        }
        catch
        {
            TryDelete(partPath);
            throw;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Best-effort cleanup of a partial download.
        }
    }
}
