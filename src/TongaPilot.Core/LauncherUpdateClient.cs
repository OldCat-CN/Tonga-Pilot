using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace TongaPilot.Core;

public sealed record LauncherUpdateDownloadProgress(long BytesReceived, long? TotalBytes);

/// <summary>
/// Result of reading the latest official release manifest. The timestamp is
/// the manifest asset's HTTP Last-Modified value, which does not require the
/// rate-limited GitHub REST API.
/// </summary>
public sealed record LauncherUpdateCheckResult(
    LauncherReleaseManifest Manifest,
    DateTimeOffset? ManifestUpdatedAtUtc);

/// <summary>
/// Network client for the manifest and release archive. It deliberately uses
/// the releases/latest/download asset endpoint instead of the GitHub REST API,
/// so self-update checks do not consume unauthenticated API quota.
/// </summary>
public sealed class LauncherUpdateClient
{
    public const int MaxManifestBytes = 1024 * 1024;
    private readonly HttpClient _client;
    private readonly LauncherUpdateRepository _repository;

    public LauncherUpdateClient(HttpClient client, LauncherUpdateRepository repository)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
    }

    public LauncherUpdateRepository Repository => _repository;

    public async Task<LauncherUpdateCheckResult> FetchLatestAsync(CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, _repository.ManifestUrl);
        request.Headers.Accept.ParseAdd("application/json");
        using var response = await _client
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException(
                $"The update manifest request failed with HTTP {(int)response.StatusCode}.");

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

        return new LauncherUpdateCheckResult(
            LauncherReleaseManifest.Parse(Encoding.UTF8.GetString(memory.ToArray())),
            updatedAt);
    }

    public async Task DownloadAndVerifyAsync(
        LauncherReleaseManifest manifest,
        LauncherReleaseAsset asset,
        string destinationPath,
        IProgress<LauncherUpdateDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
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
            using var response = await _client
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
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
                        (started.ElapsedMilliseconds >= 100 || received == total) &&
                        received != lastReported)
                    {
                        lastReported = received;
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

            progress?.Report(new LauncherUpdateDownloadProgress(received, total));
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
