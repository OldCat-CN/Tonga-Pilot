using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace TongaPilot.Core;

public sealed record VerifiedModPackage(
    string FilePath,
    long Size,
    string Sha256,
    Uri FinalUri);

/// <summary>
/// Downloads one immutable HTTPS artifact to a caller-owned staging path and
/// only publishes it after exact byte-size and SHA-256 verification succeed.
/// </summary>
public static class ModPackageDownloader
{
    public static async Task<VerifiedModPackage> DownloadAndVerifyAsync(
        HttpClient client,
        Uri url,
        long expectedSize,
        string expectedSha256,
        string destinationPath,
        IProgress<long>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        if (url is null ||
            !string.Equals(url.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrEmpty(url.UserInfo))
            throw new InvalidDataException("The MOD package URL must be an absolute HTTPS URL without credentials.");
        if (expectedSize <= 0 || expectedSize > ModPackageReader.MaximumFileSize)
            throw new ArgumentOutOfRangeException(nameof(expectedSize));
        if (!ModManifestEntry.TryNormalizeSha256(expectedSha256, out var expectedHash))
            throw new ArgumentException("A valid SHA-256 value is required.", nameof(expectedSha256));
        if (string.IsNullOrWhiteSpace(destinationPath))
            throw new ArgumentException("A staging destination is required.", nameof(destinationPath));

        var destination = Path.GetFullPath(destinationPath);
        var directory = Path.GetDirectoryName(destination)
                        ?? throw new ArgumentException("The staging destination is invalid.", nameof(destinationPath));
        Directory.CreateDirectory(directory);
        var partPath = destination + ".part";
        TryDelete(partPath);
        try
        {
            using var response = await client.SendAsync(
                new HttpRequestMessage(HttpMethod.Get, url),
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);
            var finalUri = response.RequestMessage?.RequestUri;
            if (finalUri is null ||
                !string.Equals(finalUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
                !string.IsNullOrEmpty(finalUri.UserInfo))
                throw new InvalidDataException("The MOD package download redirected to a non-HTTPS address.");
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException(
                    $"The MOD package download failed with HTTP {(int)response.StatusCode}.",
                    inner: null,
                    response.StatusCode);
            if (response.Content.Headers.ContentLength is { } contentLength && contentLength != expectedSize)
                throw new InvalidDataException("The MOD package size does not match the catalog.");

            long received = 0;
            var lastReported = -1L;
            var watch = Stopwatch.StartNew();
            progress?.Report(0);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (var output = new FileStream(
                             partPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                             81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                var buffer = new byte[81920];
                while (true)
                {
                    var read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                    if (read == 0)
                        break;
                    received += read;
                    if (received > expectedSize)
                        throw new InvalidDataException("The MOD package is larger than the catalog declares.");
                    hash.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    if (progress is not null && received != lastReported &&
                        (received == expectedSize || watch.ElapsedMilliseconds >= 80))
                    {
                        lastReported = received;
                        progress.Report(received);
                    }
                }

                await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            if (received != expectedSize)
                throw new InvalidDataException("The MOD package size does not match the catalog.");
            var actualHash = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            if (!string.Equals(actualHash, expectedHash, StringComparison.Ordinal))
                throw new InvalidDataException("The MOD package SHA-256 does not match the catalog.");
            progress?.Report(received);
            File.Move(partPath, destination, overwrite: true);
            return new VerifiedModPackage(destination, received, actualHash, finalUri);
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
            // Best-effort cleanup of an incomplete staging file.
        }
    }
}
