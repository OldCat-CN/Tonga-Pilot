using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace TongaPilot.Core;

public sealed record LocalizedCatalogText(string Chinese, string English)
{
    public string Resolve(string? language) =>
        string.Equals(LauncherLocalization.NormalizeLanguage(language),
            LauncherLocalization.English, StringComparison.OrdinalIgnoreCase)
            ? English
            : Chinese;
}

public sealed record ModCatalogCategory(
    string Id,
    int Order,
    LocalizedCatalogText Name,
    LocalizedCatalogText Description);

public sealed record ModCatalogReference(
    string ModId,
    string ArtifactId,
    string VersionRange);

public sealed record ModCatalogIncompatibility(
    string ModId,
    string ArtifactId,
    string VersionRange,
    LocalizedCatalogText Reason,
    string Resolution);

public sealed record ModCatalogIcon(
    string Path,
    string Sha256,
    long Size);

public sealed record ModCatalogAttachment(
    string Id,
    string Role,
    LocalizedCatalogText Title,
    string FileName,
    Uri Url,
    long Size,
    string Sha256,
    LocalizedCatalogText? Description,
    string? Language,
    string? ContentType);

public sealed record ModCatalogArtifact(
    string Id,
    string Kind,
    string Target,
    string FileName,
    Uri Url,
    long Size,
    string Sha256,
    string Strategy,
    IReadOnlyList<ModCatalogReference> Requires,
    IReadOnlyList<ModCatalogReference> Recommends,
    IReadOnlyList<ModCatalogIncompatibility> Incompatible,
    IReadOnlyList<ModCatalogReference> LoadAfter,
    IReadOnlyList<ModCatalogReference> LoadBefore,
    int DefaultOrder,
    string? ReleaseTag = null)
{
    public bool IsClientFbmod =>
        string.Equals(Kind, "fbmod", StringComparison.Ordinal) &&
        string.Equals(Target, "client", StringComparison.Ordinal) &&
        string.Equals(Strategy, "frosty-pack", StringComparison.Ordinal);
}

public sealed record ModCatalogMod(
    string Id,
    string Version,
    LocalizedCatalogText Name,
    LocalizedCatalogText Summary,
    LocalizedCatalogText Description,
    string Category,
    IReadOnlyList<string> Tags,
    IReadOnlyList<string> Authors,
    string LicenseName,
    string LicenseUrl,
    string SourceUrl,
    string? Homepage,
    DateTimeOffset UpdatedAtUtc,
    DateTimeOffset? PublishedAtUtc,
    string? Channel,
    string? Maturity,
    ModCatalogIcon? Icon,
    IReadOnlyList<ModCatalogAttachment> Attachments,
    IReadOnlyList<ModCatalogArtifact> Artifacts);

/// <summary>
/// One validated read-only view of catalog/index.json. The snapshot is replaced
/// as a whole; callers must not merge fields from two different revisions.
/// </summary>
public sealed class ModCatalogSnapshot
{
    public ModCatalogSnapshot(
        string revision,
        IReadOnlyList<ModCatalogCategory> categories,
        IReadOnlyList<ModCatalogMod> mods,
        int collectionCount,
        string rawJson)
    {
        Revision = revision;
        Categories = categories;
        Mods = mods;
        CollectionCount = collectionCount;
        RawJson = rawJson;
    }

    public string Revision { get; }
    public IReadOnlyList<ModCatalogCategory> Categories { get; }
    public IReadOnlyList<ModCatalogMod> Mods { get; }
    public int CollectionCount { get; }
    public string RawJson { get; }
}

/// <summary>
/// Strict reader for the Tonga-Pilot-Mod v1 catalog contract. The launcher
/// only trusts the parsed fields after checking the schema version, artifact
/// URLs and sizes, and the canonical revision digest.
/// </summary>
public static class ModCatalogReader
{
    public const int SupportedSchemaVersion = 1;
    public const int MaximumIndexBytes = 4 * 1024 * 1024;
    public const int MaximumIconBytes = 256 * 1024;
    public const int MaximumIconPathLength = 160;

    private static readonly Regex Sha256Pattern = new(
        "^[a-f0-9]{64}$", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex SlugPattern = new(
        "^[a-z0-9]+(?:-[a-z0-9]+)*$", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex IconPathPattern = new(
        "^[a-z0-9][a-z0-9._-]*(?:/[a-z0-9][a-z0-9._-]*)*$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex SemVerPattern = new(
        "^(0|[1-9][0-9]*)\\.(0|[1-9][0-9]*)\\.(0|[1-9][0-9]*)(?:-[0-9A-Za-z-]+(?:\\.[0-9A-Za-z-]+)*)?(?:\\+[0-9A-Za-z-]+(?:\\.[0-9A-Za-z-]+)*)?$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex LanguagePattern = new(
        "^[a-z]{2,3}(?:-[A-Za-z0-9]{2,8})*$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex ContentTypePattern = new(
        "^[a-z0-9!#$&^_.+-]+/[a-z0-9!#$&^_.+-]+(?:\\s*;\\s*[a-z0-9_.+-]+=[a-z0-9_.+-]+)*$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex ReleaseTagPattern = new(
        "^[A-Za-z0-9][A-Za-z0-9._-]*$", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static ModCatalogSnapshot Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidDataException("The MOD catalog is empty.");
        if (Encoding.UTF8.GetByteCount(json) > MaximumIndexBytes)
            throw new InvalidDataException("The MOD catalog is too large.");

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("The MOD catalog root must be an object.");
            var schemaVersion = RequireInt32(root, "schemaVersion");
            if (schemaVersion != SupportedSchemaVersion)
                throw new InvalidDataException("The MOD catalog schema version is not supported.");
            var revision = RequireString(root, "revision");
            if (!Sha256Pattern.IsMatch(revision))
                throw new InvalidDataException("The MOD catalog revision is invalid.");
            if (!root.TryGetProperty("collections", out var collectionsElement) ||
                collectionsElement.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("The MOD catalog collections field is invalid.");

            var categories = ParseCategories(RequireArray(root, "categories"));
            var mods = ParseMods(RequireArray(root, "mods"));
            var canonical = CanonicalRevision(json);
            if (!string.Equals(canonical, revision, StringComparison.Ordinal))
                throw new InvalidDataException("The MOD catalog revision does not match its content.");

            return new ModCatalogSnapshot(
                revision,
                categories,
                mods,
                collectionsElement.GetArrayLength(),
                json);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("The MOD catalog JSON is invalid.", ex);
        }
        catch (FormatException ex)
        {
            throw new InvalidDataException("The MOD catalog contains an invalid value.", ex);
        }
        catch (OverflowException ex)
        {
            throw new InvalidDataException("The MOD catalog contains an invalid number.", ex);
        }
    }

    private static IReadOnlyList<ModCatalogCategory> ParseCategories(JsonElement array)
    {
        var result = new List<ModCatalogCategory>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in array.EnumerateArray())
        {
            RequireObjectValue(item, "category");
            var id = RequireString(item, "id");
            if (!SlugPattern.IsMatch(id) || !ids.Add(id))
                throw new InvalidDataException("The MOD catalog contains an invalid or duplicate category id.");
            var order = RequireInt32(item, "order");
            var name = ReadLocalizedText(item, "name", required: true, maxLength: 100)!;
            var description = ReadLocalizedText(item, "description", required: true, maxLength: 4000)!;
            result.Add(new ModCatalogCategory(id, order, name, description));
        }

        if (result.Count == 0)
            throw new InvalidDataException("The MOD catalog has no categories.");
        return result.OrderBy(category => category.Order).ThenBy(category => category.Id, StringComparer.Ordinal).ToArray();
    }

    private static IReadOnlyList<ModCatalogMod> ParseMods(JsonElement array)
    {
        var result = new List<ModCatalogMod>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in array.EnumerateArray())
        {
            RequireObjectValue(item, "mod");
            if (RequireInt32(item, "schemaVersion") != 1)
                throw new InvalidDataException("A MOD catalog entry has an unsupported schema version.");
            var id = RequireString(item, "id");
            if (!SlugPattern.IsMatch(id) || !ids.Add(id))
                throw new InvalidDataException("The MOD catalog contains an invalid or duplicate MOD id.");
            var version = RequireString(item, "version");
            if (!SemVerPattern.IsMatch(version))
                throw new InvalidDataException("The MOD catalog contains an invalid SemVer version.");
            var name = ReadLocalizedText(item, "name", required: true, maxLength: 100)!;
            var summary = ReadLocalizedText(item, "summary", required: true, maxLength: 500)!;
            var description = ReadLocalizedText(item, "description", required: false, maxLength: 10000) ?? summary!;
            var category = RequireString(item, "category");
            var tags = ReadStringArray(item, "tags", required: false, maxItems: 64);
            var authors = ReadStringArray(item, "authors", required: true, maxItems: 64);
            if (authors.Count == 0)
                throw new InvalidDataException("A MOD catalog entry has no authors.");
            var license = RequireObjectProperty(item, "license");
            var licenseName = RequireString(license, "name");
            var licenseUrl = RequireHttpsUrl(license, "url").ToString();
            var source = RequireObjectProperty(item, "source");
            var sourceUrl = RequireHttpsUrl(source, "url").ToString();
            var homepage = item.TryGetProperty("homepage", out var homepageElement)
                ? RequireHttpsUrlValue(homepageElement, "homepage").ToString()
                : null;
            var updatedAt = RequireDateTimeOffset(item, "updatedAt");
            var publishedAt = item.TryGetProperty("publishedAt", out _)
                ? RequireDateTimeOffset(item, "publishedAt")
                : (DateTimeOffset?)null;
            // Display-only values are kept forward compatible: a new category,
            // channel or maturity label must not make an otherwise usable
            // catalog unreadable. Only explicitly known fbmod combinations can
            // ever be downloaded automatically.
            var channel = ReadOptionalString(item, "channel", 64);
            var maturity = ReadOptionalString(item, "maturity", 64);
            var icon = ParseIcon(item);
            var artifacts = ParseArtifacts(RequireArray(item, "artifacts"));
            if (artifacts.Count == 0)
                throw new InvalidDataException("A MOD catalog entry has no artifacts.");
            var attachments = ParseAttachments(item, artifacts);

            result.Add(new ModCatalogMod(
                id, version, name, summary, description, category, tags, authors,
                licenseName, licenseUrl, sourceUrl, homepage,
                updatedAt, publishedAt, channel, maturity, icon, attachments, artifacts));
        }

        return result;
    }

    private static ModCatalogIcon? ParseIcon(JsonElement item)
    {
        if (!item.TryGetProperty("icon", out var icon) || icon.ValueKind == JsonValueKind.Null)
            return null;
        RequireObjectValue(icon, "icon");
        var path = RequireString(icon, "path");
        if (path.Length > MaximumIconPathLength ||
            path.Contains("..", StringComparison.Ordinal) ||
            !IconPathPattern.IsMatch(path))
            throw new InvalidDataException("The MOD catalog icon path is invalid.");
        var sha256 = RequireString(icon, "sha256");
        if (!Sha256Pattern.IsMatch(sha256))
            throw new InvalidDataException("The MOD catalog icon digest is invalid.");
        var size = RequireInt64(icon, "size");
        if (size <= 0 || size > MaximumIconBytes)
            throw new InvalidDataException("The MOD catalog icon size is invalid.");
        return new ModCatalogIcon(path, sha256, size);
    }

    private static IReadOnlyList<ModCatalogAttachment> ParseAttachments(
        JsonElement item,
        IReadOnlyList<ModCatalogArtifact> artifacts)
    {
        if (!item.TryGetProperty("attachments", out var array) || array.ValueKind == JsonValueKind.Null)
            return Array.Empty<ModCatalogAttachment>();
        if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() == 0)
            throw new InvalidDataException("A MOD catalog attachment list is invalid.");

        var artifactFileNames = artifacts
            .Select(artifact => artifact.FileName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var fileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<ModCatalogAttachment>();
        foreach (var attachment in array.EnumerateArray())
        {
            RequireObjectValue(attachment, "attachment");
            var id = RequireString(attachment, "id");
            if (id.Length > 32 || !SlugPattern.IsMatch(id) || !ids.Add(id))
                throw new InvalidDataException("A MOD catalog attachment id is invalid or duplicated.");
            var role = RequireString(attachment, "role");
            if (role is not ("guide" or "source" or "prompt" or "attribution" or "checksum" or "other"))
                throw new InvalidDataException("A MOD catalog attachment role is invalid.");
            var title = ReadLocalizedText(attachment, "title", required: true, maxLength: 100)!;
            var fileName = RequireString(attachment, "fileName");
            if (fileName.Length > 255 || !IsSafeFileName(fileName) || !fileNames.Add(fileName))
                throw new InvalidDataException("A MOD catalog attachment has an invalid or duplicate file name.");
            if (artifactFileNames.Contains(fileName))
                throw new InvalidDataException("A MOD catalog attachment reuses an artifact file name.");
            var url = RequireHttpsUrl(attachment, "url");
            var size = RequireInt64(attachment, "size");
            if (size <= 0)
                throw new InvalidDataException("A MOD catalog attachment has an invalid size.");
            var sha256 = RequireString(attachment, "sha256");
            if (!Sha256Pattern.IsMatch(sha256))
                throw new InvalidDataException("A MOD catalog attachment has an invalid SHA-256 digest.");
            var description = ReadLocalizedText(attachment, "description", required: false, maxLength: 4000);
            var language = ReadOptionalString(attachment, "language", 35);
            if (language is not null && !LanguagePattern.IsMatch(language))
                throw new InvalidDataException("A MOD catalog attachment has an invalid language tag.");
            var contentType = ReadOptionalString(attachment, "contentType", 128);
            if (contentType is not null && !ContentTypePattern.IsMatch(contentType))
                throw new InvalidDataException("A MOD catalog attachment has an invalid content type.");
            result.Add(new ModCatalogAttachment(
                id, role, title, fileName, url, size, sha256,
                description, language, contentType));
        }

        return result;
    }

    private static IReadOnlyList<ModCatalogArtifact> ParseArtifacts(JsonElement array)
    {
        var result = new List<ModCatalogArtifact>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in array.EnumerateArray())
        {
            RequireObjectValue(item, "artifact");
            var id = RequireString(item, "id");
            if (!SlugPattern.IsMatch(id) || !ids.Add(id))
                throw new InvalidDataException("A MOD catalog entry contains an invalid or duplicate artifact id.");
            var kind = RequireString(item, "kind");
            var target = RequireString(item, "target");
            var strategy = RequireString(RequireObjectProperty(item, "install"), "strategy");
            var fileName = RequireString(item, "fileName");
            if (!IsSafeFileName(fileName))
                throw new InvalidDataException("A MOD catalog artifact has an unsafe file name.");
            if (string.Equals(kind, "fbmod", StringComparison.Ordinal) &&
                !Path.GetExtension(fileName).Equals(".fbmod", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("A Frosty artifact must use the .fbmod extension.");
            var url = RequireHttpsUrl(item, "url");
            var releaseTag = ReadOptionalString(item, "releaseTag", 128);
            if (releaseTag is not null && !ReleaseTagPattern.IsMatch(releaseTag))
                throw new InvalidDataException("The MOD catalog artifact release tag is invalid.");
            var size = RequireInt64(item, "size");
            if (size <= 0)
                throw new InvalidDataException("A MOD catalog artifact has an invalid size.");
            if (string.Equals(kind, "fbmod", StringComparison.Ordinal) &&
                size > ModPackageReader.MaximumFileSize)
                throw new InvalidDataException("A Frosty artifact is too large.");
            var sha256 = RequireString(item, "sha256");
            if (!Sha256Pattern.IsMatch(sha256))
                throw new InvalidDataException("A MOD catalog artifact has an invalid SHA-256 digest.");
            var requires = ParseReferences(item, "requires");
            var recommends = ParseReferences(item, "recommends");
            var incompatible = ParseIncompatibilities(item);
            var loadAfter = ParseReferences(item, "loadAfter");
            var loadBefore = ParseReferences(item, "loadBefore");
            var defaultOrder = item.TryGetProperty("defaultOrder", out _)
                ? RequireInt32(item, "defaultOrder")
                : 100;
            result.Add(new ModCatalogArtifact(
                id, kind, target, fileName, url, size, sha256, strategy,
                requires, recommends, incompatible, loadAfter, loadBefore, defaultOrder,
                releaseTag));
        }

        return result;
    }

    private static IReadOnlyList<ModCatalogReference> ParseReferences(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var array) || array.ValueKind == JsonValueKind.Null)
            return Array.Empty<ModCatalogReference>();
        if (array.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("A MOD catalog relation list is invalid.");
        var result = new List<ModCatalogReference>();
        foreach (var item in array.EnumerateArray())
        {
            RequireObjectValue(item, name);
            result.Add(new ModCatalogReference(
                RequireString(item, "mod"),
                RequireString(item, "artifact"),
                RequireString(item, "version")));
        }

        return result;
    }

    private static IReadOnlyList<ModCatalogIncompatibility> ParseIncompatibilities(JsonElement parent)
    {
        if (!parent.TryGetProperty("incompatible", out var array) || array.ValueKind == JsonValueKind.Null)
            return Array.Empty<ModCatalogIncompatibility>();
        if (array.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("A MOD catalog incompatibility list is invalid.");
        var result = new List<ModCatalogIncompatibility>();
        foreach (var item in array.EnumerateArray())
        {
            RequireObjectValue(item, "incompatible");
            var resolution = RequireString(item, "resolution");
            if (resolution is not ("choose-one" or "compatibility-patch" or "unknown"))
                throw new InvalidDataException("A MOD catalog incompatibility has an invalid resolution.");
            result.Add(new ModCatalogIncompatibility(
                RequireString(item, "mod"),
                RequireString(item, "artifact"),
                RequireString(item, "version"),
                ReadLocalizedText(item, "reason", required: true, maxLength: 4000)!,
                resolution));
        }

        return result;
    }

    private static bool IsSafeFileName(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) ||
            fileName is "." or ".." ||
            fileName.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 ||
            fileName.Any(character => character < 32 || character == 127) ||
            !string.Equals(Path.GetFileName(fileName), fileName, StringComparison.Ordinal) ||
            fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            return false;
        }

        var stem = Path.GetFileNameWithoutExtension(fileName).ToUpperInvariant();
        return stem is not ("CON" or "PRN" or "AUX" or "NUL" or "CLOCK$") &&
               !Regex.IsMatch(stem, "^(COM|LPT)[1-9]$", RegexOptions.CultureInvariant);
    }

    private static LocalizedCatalogText? ReadLocalizedText(
        JsonElement parent, string name, bool required, int maxLength)
    {
        if (!parent.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            if (required)
                throw new InvalidDataException($"The MOD catalog field '{name}' is missing.");
            return null;
        }

        if (value.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"The MOD catalog field '{name}' must be localized.");
        var chinese = ReadLocalizedValue(value, "zh-CN", maxLength);
        var english = ReadLocalizedValue(value, "en", maxLength);
        return new LocalizedCatalogText(chinese, english);
    }

    private static string ReadLocalizedValue(JsonElement value, string language, int maxLength)
    {
        if (!value.TryGetProperty(language, out var element) || element.ValueKind != JsonValueKind.String)
            throw new InvalidDataException("A localized MOD catalog field is missing a language.");
        var text = element.GetString();
        if (string.IsNullOrWhiteSpace(text) || text.Length > maxLength)
            throw new InvalidDataException("A localized MOD catalog field is invalid.");
        return text;
    }

    private static IReadOnlyList<string> ReadStringArray(
        JsonElement parent, string name, bool required, int maxItems)
    {
        if (!parent.TryGetProperty(name, out var array) || array.ValueKind == JsonValueKind.Null)
        {
            if (required)
                throw new InvalidDataException($"The MOD catalog field '{name}' is missing.");
            return Array.Empty<string>();
        }

        if (array.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException($"The MOD catalog field '{name}' must be an array.");
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
                throw new InvalidDataException($"The MOD catalog field '{name}' contains a non-string value.");
            var text = item.GetString();
            if (string.IsNullOrWhiteSpace(text) || text.Length > 100 || !seen.Add(text))
                throw new InvalidDataException($"The MOD catalog field '{name}' contains an invalid value.");
            result.Add(text);
            if (result.Count > maxItems)
                throw new InvalidDataException($"The MOD catalog field '{name}' has too many values.");
        }

        return result;
    }

    private static string? ReadOptionalString(JsonElement parent, string name, int maxLength)
    {
        if (!parent.TryGetProperty(name, out var element) || element.ValueKind == JsonValueKind.Null)
            return null;
        if (element.ValueKind != JsonValueKind.String)
            throw new InvalidDataException($"The MOD catalog field '{name}' has an invalid value.");
        var text = element.GetString();
        if (string.IsNullOrWhiteSpace(text) || text.Length > maxLength)
            throw new InvalidDataException($"The MOD catalog field '{name}' has an invalid value.");
        return text;
    }

    private static JsonElement RequireObjectProperty(JsonElement parent, string name)
    {
        var value = Require(parent, name);
        RequireObjectValue(value, name);
        return value;
    }

    private static void RequireObjectValue(JsonElement value, string name)
    {
        if (value.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"The MOD catalog field '{name}' must be an object.");
    }

    private static JsonElement Require(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var value))
            throw new InvalidDataException($"The MOD catalog field '{name}' is missing.");
        return value;
    }

    private static JsonElement RequireArray(JsonElement parent, string name)
    {
        var value = Require(parent, name);
        if (value.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException($"The MOD catalog field '{name}' must be an array.");
        return value;
    }

    private static string RequireString(JsonElement parent, string name)
    {
        var value = Require(parent, name);
        if (value.ValueKind != JsonValueKind.String)
            throw new InvalidDataException($"The MOD catalog field '{name}' must be a string.");
        var text = value.GetString();
        if (string.IsNullOrWhiteSpace(text))
            throw new InvalidDataException($"The MOD catalog field '{name}' is empty.");
        return text;
    }

    private static int RequireInt32(JsonElement parent, string name)
    {
        var value = Require(parent, name);
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var number))
            throw new InvalidDataException($"The MOD catalog field '{name}' must be a 32-bit integer.");
        return number;
    }

    private static long RequireInt64(JsonElement parent, string name)
    {
        var value = Require(parent, name);
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var number))
            throw new InvalidDataException($"The MOD catalog field '{name}' must be a 64-bit integer.");
        return number;
    }

    private static DateTimeOffset RequireDateTimeOffset(JsonElement parent, string name)
    {
        var value = RequireString(parent, name);
        if (!DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
            throw new InvalidDataException($"The MOD catalog field '{name}' is not a valid timestamp.");
        return parsed;
    }

    private static Uri RequireHttpsUrl(JsonElement parent, string name) =>
        RequireHttpsUrlValue(Require(parent, name), name);

    private static Uri RequireHttpsUrlValue(JsonElement value, string name)
    {
        if (value.ValueKind != JsonValueKind.String)
            throw new InvalidDataException($"The MOD catalog field '{name}' must be an HTTPS URL.");
        if (!Uri.TryCreate(value.GetString(), UriKind.Absolute, out var url) ||
            !string.Equals(url.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrEmpty(url.UserInfo))
            throw new InvalidDataException($"The MOD catalog field '{name}' must be an HTTPS URL without credentials.");
        return url;
    }

    private static string CanonicalRevision(string json)
    {
        var node = JsonNode.Parse(json)?.AsObject()
                   ?? throw new InvalidDataException("The MOD catalog root must be an object.");
        node.Remove("revision");
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions
               {
                   Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                   Indented = false
               }))
        {
            WriteCanonical(writer, node);
        }

        var digest = SHA256.HashData(stream.ToArray());
        return Convert.ToHexString(digest).ToLowerInvariant();
    }

    private static void WriteCanonical(Utf8JsonWriter writer, JsonNode? node)
    {
        switch (node)
        {
            case null:
                writer.WriteNullValue();
                break;
            case JsonObject obj:
                writer.WriteStartObject();
                foreach (var property in obj.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Key);
                    WriteCanonical(writer, property.Value);
                }
                writer.WriteEndObject();
                break;
            case JsonArray array:
                writer.WriteStartArray();
                foreach (var item in array)
                    WriteCanonical(writer, item);
                writer.WriteEndArray();
                break;
            default:
                node.WriteTo(writer);
                break;
        }
    }
}
