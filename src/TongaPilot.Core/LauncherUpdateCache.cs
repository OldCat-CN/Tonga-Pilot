using System;
using System.IO;
using System.Text;
using System.Text.Json;

namespace TongaPilot.Core;

/// <summary>
/// Last successfully validated release manifest shown on the start page
/// before the background update check completes. The raw manifest JSON is
/// kept so loading a cache reuses the same strict parser and localization
/// fallback as a network response.
/// </summary>
public sealed record LauncherUpdateCacheEntry(
    string RepositoryUrl,
    LauncherReleaseManifest Manifest,
    string ManifestJson,
    DateTimeOffset? ManifestUpdatedAtUtc,
    string? ETag,
    DateTimeOffset CachedAtUtc);

public enum LauncherUpdateCacheChange
{
    NoCache,
    Unchanged,
    Updated,
    SourceOlder
}

/// <summary>
/// Persists the latest validated launcher update manifest under the launcher
/// data directory. Cache failures are treated as a cache miss and must never
/// prevent the start page or an online update check from working.
/// </summary>
public static class LauncherUpdateCache
{
    public const int CurrentSchemaVersion = 1;
    public const int MaxCacheBytes = LauncherUpdateClient.MaxManifestBytes * 2 + 64 * 1024;
    public const int MaxETagLength = 256;

    /// <summary>
    /// Decides whether a validated network result replaces the cached release
    /// notes. An unchanged manifest or one older than the cache is not saved.
    /// A same-version manifest whose validated content changed (for example,
    /// corrected notes) is saved as an update.
    /// </summary>
    public static LauncherUpdateCacheChange Classify(
        LauncherUpdateCacheEntry? cached,
        LauncherUpdateCheckResult check)
    {
        ArgumentNullException.ThrowIfNull(check);
        if (cached is null)
        {
            if (check.IsNotModified)
                throw new InvalidOperationException("A cached update manifest is required for a not-modified result.");
            return LauncherUpdateCacheChange.NoCache;
        }

        if (check.IsNotModified)
            return LauncherUpdateCacheChange.Unchanged;

        var comparison = check.Manifest.Version.CompareTo(cached.Manifest.Version);
        if (comparison < 0)
            return LauncherUpdateCacheChange.SourceOlder;
        if (comparison > 0)
            return LauncherUpdateCacheChange.Updated;

        return string.Equals(check.ManifestJson, cached.ManifestJson, StringComparison.Ordinal)
            ? LauncherUpdateCacheChange.Unchanged
            : LauncherUpdateCacheChange.Updated;
    }

    public static LauncherUpdateCacheEntry? TryLoad(string path, LauncherUpdateRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        try
        {
            if (string.IsNullOrWhiteSpace(path))
                return null;
            var file = new FileInfo(path);
            if (!file.Exists || file.Length <= 0 || file.Length > MaxCacheBytes)
                return null;

            var json = File.ReadAllText(path, Encoding.UTF8);
            var document = JsonSerializer.Deserialize<LauncherUpdateCacheDocument>(
                json,
                JsonHelpers.PrettyOptions);
            if (document is null ||
                document.SchemaVersion != CurrentSchemaVersion ||
                !string.Equals(document.RepositoryUrl, repository.Url, StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(document.ManifestJson) ||
                Encoding.UTF8.GetByteCount(document.ManifestJson) > LauncherUpdateClient.MaxManifestBytes ||
                document.ETag is { Length: > MaxETagLength })
            {
                return null;
            }

            var manifest = LauncherReleaseManifest.Parse(document.ManifestJson);
            return new LauncherUpdateCacheEntry(
                repository.Url,
                manifest,
                document.ManifestJson,
                document.ManifestUpdatedAtUtc,
                string.IsNullOrWhiteSpace(document.ETag) ? null : document.ETag,
                document.CachedAtUtc);
        }
        catch
        {
            // Corrupt, unreadable or unauthenticated cache data is a cache miss.
            return null;
        }
    }

    public static bool TrySave(string path, LauncherUpdateCacheEntry entry)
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
            var document = new LauncherUpdateCacheDocument
            {
                SchemaVersion = CurrentSchemaVersion,
                RepositoryUrl = entry.RepositoryUrl,
                ManifestJson = entry.ManifestJson,
                ManifestUpdatedAtUtc = entry.ManifestUpdatedAtUtc,
                ETag = entry.ETag,
                CachedAtUtc = entry.CachedAtUtc
            };
            var json = JsonSerializer.Serialize(document, JsonHelpers.PrettyOptions) + Environment.NewLine;
            File.WriteAllText(temporaryPath, json, new UTF8Encoding(false));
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
                // Best-effort cleanup of an interrupted cache write.
            }
            return false;
        }
    }

    private sealed class LauncherUpdateCacheDocument
    {
        public int SchemaVersion { get; set; }
        public string? RepositoryUrl { get; set; }
        public string? ManifestJson { get; set; }
        public DateTimeOffset? ManifestUpdatedAtUtc { get; set; }
        public string? ETag { get; set; }
        public DateTimeOffset CachedAtUtc { get; set; }
    }
}
