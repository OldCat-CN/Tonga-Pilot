using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace TongaPilot.Core;

public sealed record ModCatalogCacheEntry(
    ModCatalogSnapshot Snapshot,
    string SourceUrl,
    string? ETag,
    DateTimeOffset CachedAtUtc);

public sealed record ModCatalogFetchResult(
    ModCatalogSnapshot Snapshot,
    string SourceUrl,
    string? ETag,
    DateTimeOffset CheckedAtUtc,
    bool IsNotModified);

/// <summary>Stable official static entry points for the community catalog.</summary>
public static class ModCatalogSources
{
    public const string DefaultUrl =
        "https://raw.githubusercontent.com/OldCat-CN/Tonga-Pilot-Mod/main/catalog/index.json";
    public const string DefaultMirrorUrl =
        "https://cnb.cool/OldCat-CN/Tonga-Pilot-Mod/-/git/raw/main/catalog/index.json";
}

/// <summary>
/// Persists the last fully validated catalog snapshot together with its source
/// and ETag. Cache failures are treated as cache misses and never break browsing.
/// </summary>
public static class ModCatalogCache
{
    public const int CurrentSchemaVersion = 1;
    public const int MaximumCacheBytes = ModCatalogReader.MaximumIndexBytes * 2 + 64 * 1024;
    public const int MaxETagLength = 256;

    public static ModCatalogCacheEntry? TryLoad(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path))
                return null;
            var file = new FileInfo(path);
            if (!file.Exists || file.Length <= 0 || file.Length > MaximumCacheBytes)
                return null;
            var document = JsonSerializer.Deserialize<ModCatalogCacheDocument>(
                File.ReadAllText(path, Encoding.UTF8), JsonHelpers.PrettyOptions);
            if (document is null ||
                document.SchemaVersion != CurrentSchemaVersion ||
                string.IsNullOrWhiteSpace(document.SourceUrl) ||
                string.IsNullOrWhiteSpace(document.CatalogJson) ||
                Encoding.UTF8.GetByteCount(document.CatalogJson) > ModCatalogReader.MaximumIndexBytes ||
                document.ETag is { Length: > MaxETagLength } ||
                document.CachedAtUtc == default)
            {
                return null;
            }

            if (!Uri.TryCreate(document.SourceUrl, UriKind.Absolute, out var source) ||
                !string.Equals(source.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
                !string.IsNullOrEmpty(source.UserInfo))
            {
                return null;
            }

            var snapshot = ModCatalogReader.Parse(document.CatalogJson);
            return new ModCatalogCacheEntry(
                snapshot,
                source.ToString(),
                string.IsNullOrWhiteSpace(document.ETag) ? null : document.ETag,
                document.CachedAtUtc);
        }
        catch
        {
            return null;
        }
    }

    public static bool TrySave(string path, ModCatalogCacheEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (string.IsNullOrWhiteSpace(path))
            return false;
        var temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            var document = new ModCatalogCacheDocument
            {
                SchemaVersion = CurrentSchemaVersion,
                SourceUrl = entry.SourceUrl,
                ETag = entry.ETag,
                CachedAtUtc = entry.CachedAtUtc,
                CatalogJson = entry.Snapshot.RawJson
            };
            File.WriteAllText(temporaryPath,
                JsonSerializer.Serialize(document, JsonHelpers.PrettyOptions) + Environment.NewLine,
                new UTF8Encoding(false));
            File.Move(temporaryPath, path, overwrite: true);
            return true;
        }
        catch
        {
            try
            {
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
            }
            catch
            {
                // Cache cleanup is best effort.
            }

            return false;
        }
    }

    private sealed class ModCatalogCacheDocument
    {
        public int SchemaVersion { get; set; }
        public string? SourceUrl { get; set; }
        public string? ETag { get; set; }
        public DateTimeOffset CachedAtUtc { get; set; }
        public string? CatalogJson { get; set; }
    }
}

/// <summary>
/// Reads one complete static catalog snapshot. Network or HTTP failures fall
/// back to the configured mirror; malformed catalog data never triggers a
/// silent fallback to a different revision.
/// </summary>
public sealed class ModCatalogClient
{
    private readonly HttpClient _client;
    private readonly string[] _sources;

    public ModCatalogClient(HttpClient client, string? primaryUrl = null, string? mirrorUrl = null)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        var primary = NormalizeSourceUrl(primaryUrl ?? ModCatalogSources.DefaultUrl);
        var mirrorText = mirrorUrl ?? ModCatalogSources.DefaultMirrorUrl;
        var sources = new List<string> { primary };
        if (!string.IsNullOrWhiteSpace(mirrorText))
        {
            var mirror = NormalizeSourceUrl(mirrorText);
            if (!string.Equals(mirror, primary, StringComparison.OrdinalIgnoreCase))
                sources.Add(mirror);
        }

        _sources = sources.ToArray();
    }

    public IReadOnlyList<string> Sources => _sources;

    public async Task<ModCatalogFetchResult> FetchAsync(
        ModCatalogCacheEntry? cached,
        CancellationToken cancellationToken = default)
    {
        Exception? primaryFailure = null;
        for (var index = 0; index < _sources.Length; index++)
        {
            var source = _sources[index];
            try
            {
                return await FetchSourceAsync(source, cached, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException &&
                                       !cancellationToken.IsCancellationRequested)
            {
                if (index == 0)
                    primaryFailure = ex;
            }
        }

        throw new HttpRequestException("The MOD catalog could not be loaded from any configured source.", primaryFailure);
    }

    private async Task<ModCatalogFetchResult> FetchSourceAsync(
        string source, ModCatalogCacheEntry? cached, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, source);
        request.Headers.Accept.ParseAdd("application/json");
        var sameSource = cached is not null &&
                         string.Equals(cached.SourceUrl, source, StringComparison.OrdinalIgnoreCase);
        if (sameSource && !string.IsNullOrWhiteSpace(cached!.ETag) &&
            EntityTagHeaderValue.TryParse(cached.ETag, out var entityTag))
            request.Headers.IfNoneMatch.Add(entityTag);

        using var response = await _client.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        EnsureHttpsResponse(response);
        if (response.StatusCode == HttpStatusCode.NotModified)
        {
            if (!sameSource || cached is null)
                throw new InvalidDataException("The catalog returned 304 without a matching cached snapshot.");
            return new ModCatalogFetchResult(
                cached.Snapshot,
                source,
                response.Headers.ETag?.ToString() ?? cached.ETag,
                DateTimeOffset.UtcNow,
                IsNotModified: true);
        }

        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException(
                $"The MOD catalog request failed with HTTP {(int)response.StatusCode}.",
                inner: null,
                response.StatusCode);
        if (response.Content.Headers.ContentLength is > ModCatalogReader.MaximumIndexBytes)
            throw new InvalidDataException("The MOD catalog response is too large.");

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var memory = new MemoryStream();
        var buffer = new byte[8192];
        while (true)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
                break;
            if (memory.Length + read > ModCatalogReader.MaximumIndexBytes)
                throw new InvalidDataException("The MOD catalog response is too large.");
            await memory.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        var json = Encoding.UTF8.GetString(memory.ToArray());
        var snapshot = ModCatalogReader.Parse(json);
        return new ModCatalogFetchResult(
            snapshot,
            source,
            response.Headers.ETag?.ToString(),
            DateTimeOffset.UtcNow,
            IsNotModified: false);
    }

    private static void EnsureHttpsResponse(HttpResponseMessage response)
    {
        var finalUri = response.RequestMessage?.RequestUri;
        if (finalUri is null ||
            !string.Equals(finalUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrEmpty(finalUri.UserInfo))
        {
            throw new InvalidDataException("The MOD catalog redirected to a non-HTTPS address.");
        }
    }

    private static string NormalizeSourceUrl(string value)
    {
        if (!Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Fragment))
            throw new ArgumentException("The MOD catalog source must be an absolute HTTPS URL.", nameof(value));
        return uri.ToString();
    }
}
