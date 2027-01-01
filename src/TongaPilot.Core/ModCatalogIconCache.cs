using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace TongaPilot.Core;

/// <summary>
/// Fetches the small catalog thumbnails on demand and keeps an immutable,
/// content-addressed copy in %LOCALAPPDATA%. The catalog never points at the
/// original icon inside a .fbmod; only the generated thumbnail is requested.
/// </summary>
public static class ModCatalogIconCache
{
    private const int BufferSize = 8192;
    private static readonly object Sync = new();
    private static readonly Dictionary<string, Task<byte[]>> Inflight = new(StringComparer.Ordinal);

    /// <summary>
    /// Resolves a catalog-relative icon path against the index URL, so the
    /// GitHub primary and the CNB mirror each stay on their own source host.
    /// </summary>
    public static Uri ResolveUrl(string catalogSourceUrl, string iconPath)
    {
        if (string.IsNullOrWhiteSpace(catalogSourceUrl) ||
            !Uri.TryCreate(catalogSourceUrl, UriKind.Absolute, out var source) ||
            !string.Equals(source.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrEmpty(source.UserInfo))
            throw new ArgumentException(
                "The catalog source must be an absolute HTTPS URL without credentials.",
                nameof(catalogSourceUrl));
        if (!IsSafeRelativePath(iconPath))
            throw new ArgumentException("The catalog icon path is invalid.", nameof(iconPath));
        if (!Uri.TryCreate(source, iconPath, out var resolved) ||
            !string.Equals(resolved.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrEmpty(resolved.UserInfo))
            throw new ArgumentException("The catalog icon URL must remain on HTTPS.", nameof(iconPath));
        return resolved;
    }

    public static async Task<byte[]> GetAsync(
        HttpClient client,
        Uri iconUrl,
        string sha256,
        long size,
        string cacheDirectory,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(iconUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(sha256);
        if (!string.Equals(iconUrl.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrEmpty(iconUrl.UserInfo))
            throw new ArgumentException("Catalog icon URLs must use HTTPS without credentials.", nameof(iconUrl));
        if (!IsSha256(sha256) || size <= 0 || size > ModCatalogReader.MaximumIconBytes)
            throw new ArgumentException("The catalog icon identity is invalid.", nameof(sha256));
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheDirectory);

        var directory = Path.GetFullPath(cacheDirectory);
        var path = Path.Combine(directory, sha256 + ".img");
        var cached = TryReadCached(path, sha256, size);
        if (cached is not null)
            return cached;

        Task<byte[]> task;
        lock (Sync)
        {
            if (!Inflight.TryGetValue(path, out task!))
            {
                task = DownloadAndStoreAsync(
                    client, iconUrl, sha256, size, directory, path, cancellationToken);
                Inflight[path] = task;
            }
        }

        try
        {
            return await task.ConfigureAwait(false);
        }
        finally
        {
            lock (Sync)
            {
                if (Inflight.TryGetValue(path, out var current) && ReferenceEquals(current, task))
                    Inflight.Remove(path);
            }
        }
    }

    private static async Task<byte[]> DownloadAndStoreAsync(
        HttpClient client,
        Uri iconUrl,
        string sha256,
        long size,
        string directory,
        string path,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, iconUrl);
        request.Headers.Accept.ParseAdd("image/png");
        request.Headers.Accept.ParseAdd("image/jpeg");
        using var response = await client.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        var finalUri = response.RequestMessage?.RequestUri;
        if (finalUri is null ||
            !string.Equals(finalUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrEmpty(finalUri.UserInfo))
        {
            throw new InvalidDataException("The catalog icon redirected to a non-HTTPS address.");
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"The catalog icon request failed with HTTP {(int)response.StatusCode}.",
                inner: null,
                response.StatusCode);
        }

        if (response.Content.Headers.ContentLength is > ModCatalogReader.MaximumIconBytes)
            throw new InvalidDataException("The catalog icon response is too large.");

        await using var stream = await response.Content
            .ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var memory = new MemoryStream((int)size);
        var buffer = new byte[BufferSize];
        while (true)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)
                .ConfigureAwait(false);
            if (read == 0)
                break;
            if (memory.Length + read > ModCatalogReader.MaximumIconBytes)
                throw new InvalidDataException("The catalog icon response is too large.");
            await memory.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        var bytes = memory.ToArray();
        if (bytes.LongLength != size || !MatchesHash(bytes, sha256))
            throw new InvalidDataException("The catalog icon size or SHA-256 does not match the catalog.");
        if (!LooksLikeImage(bytes))
            throw new InvalidDataException("The catalog icon is not a supported image.");
        TryWriteCache(directory, path, bytes);
        return bytes;
    }

    private static byte[]? TryReadCached(string path, string sha256, long size)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
                return null;
            if (info.Length != size || info.Length > ModCatalogReader.MaximumIconBytes)
            {
                TryDelete(path);
                return null;
            }

            var bytes = File.ReadAllBytes(path);
            if (bytes.LongLength != size || !MatchesHash(bytes, sha256) || !LooksLikeImage(bytes))
            {
                TryDelete(path);
                return null;
            }

            return bytes;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void TryWriteCache(string directory, string path, byte[] bytes)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(temporary, bytes);
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDelete(temporary);
            // A read-only or full cache must not prevent showing a verified thumbnail.
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static bool MatchesHash(byte[] bytes, string sha256) =>
        string.Equals(
            Convert.ToHexString(SHA256.HashData(bytes)),
            sha256,
            StringComparison.OrdinalIgnoreCase);

    private static bool IsSha256(string? value) =>
        value is { Length: 64 } &&
        value.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static bool IsSafeRelativePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > ModCatalogReader.MaximumIconPathLength)
            return false;
        if (path.StartsWith('/') || path.Contains('\\') || path.Contains('?') || path.Contains('#') || path.Contains(':'))
            return false;
        foreach (var segment in path.Split('/'))
        {
            if (segment.Length == 0 || segment is "." or "..")
                return false;
            foreach (var character in segment)
            {
                if (character is not ((>= 'a' and <= 'z') or (>= '0' and <= '9') or '.' or '_' or '-'))
                    return false;
            }
        }

        return true;
    }

    private static bool LooksLikeImage(byte[] data)
    {
        if (data.Length >= 8 &&
            data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47 &&
            data[4] == 0x0D && data[5] == 0x0A && data[6] == 0x1A && data[7] == 0x0A)
            return true;
        if (data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF)
            return true;
        if (data.Length >= 6 &&
            data[0] == (byte)'G' && data[1] == (byte)'I' && data[2] == (byte)'F' &&
            data[3] == (byte)'8' && (data[4] == (byte)'7' || data[4] == (byte)'9') &&
            data[5] == (byte)'a')
            return true;
        if (data.Length >= 2 && data[0] == (byte)'B' && data[1] == (byte)'M')
            return true;
        return data.Length >= 4 &&
               ((data[0] == (byte)'I' && data[1] == (byte)'I' && data[2] == 0x2A && data[3] == 0x00) ||
                (data[0] == (byte)'M' && data[1] == (byte)'M' && data[2] == 0x00 && data[3] == 0x2A));
    }
}
