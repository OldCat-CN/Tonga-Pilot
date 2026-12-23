using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TongaPilot.Core;

public sealed record LauncherReleaseAsset(
    string Flavor,
    string FileName,
    long Size,
    string Sha256);

/// <summary>
/// Machine-readable release manifest published as an asset of the latest
/// official GitHub Release. The launcher reads only this manifest to discover
/// the version, update notes and matching release archive.
/// </summary>
public sealed record LauncherReleaseManifest(
    int SchemaVersion,
    LauncherSemanticVersion Version,
    string Tag,
    string RuntimeSha256,
    string Notes,
    IReadOnlyList<LauncherReleaseAsset> Assets)
{
    public const int SupportedSchemaVersion = 1;
    public const int MaxNotesCharacters = 64 * 1024;
    public const long MaxAssetBytes = 512L * 1024 * 1024;
    private static readonly Regex Sha256Pattern = new(
        @"^[0-9A-Fa-f]{64}$",
        RegexOptions.CultureInvariant);

    public LauncherReleaseAsset? FindAsset(string? flavor)
    {
        if (string.IsNullOrWhiteSpace(flavor))
            return null;
        return Assets.FirstOrDefault(asset =>
            string.Equals(asset.Flavor, flavor, StringComparison.OrdinalIgnoreCase));
    }

    public static bool TryParseSafe(string json, out LauncherReleaseManifest? manifest)
    {
        try
        {
            manifest = Parse(json);
            return true;
        }
        catch (InvalidDataException)
        {
            manifest = null;
            return false;
        }
    }

    public static LauncherReleaseManifest Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidDataException("The update manifest is empty.");

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("The update manifest is not valid JSON.", ex);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("The update manifest must be a JSON object.");

            var schemaVersion = ReadRequiredInt(root, "schemaVersion");
            if (schemaVersion != SupportedSchemaVersion)
                throw new InvalidDataException($"Unsupported update manifest schema: {schemaVersion}.");

            var versionText = ReadRequiredString(root, "version");
            if (!LauncherSemanticVersion.TryParse(versionText, out var version))
                throw new InvalidDataException("The update manifest version is invalid.");

            var tag = ReadRequiredString(root, "tag");
            if (!string.Equals(tag, "v" + version, StringComparison.Ordinal))
                throw new InvalidDataException("The update manifest tag does not match its version.");

            var runtimeSha256 = ReadRequiredHash(root, "runtimeSha256");
            var notes = ReadOptionalString(root, "notes") ?? string.Empty;
            if (notes.Length > MaxNotesCharacters)
                throw new InvalidDataException("The update manifest notes are too long.");

            if (!root.TryGetProperty("assets", out var assetsElement) ||
                assetsElement.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidDataException("The update manifest has no assets array.");
            }

            var assets = new List<LauncherReleaseAsset>();
            var seenFlavors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var element in assetsElement.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("The update manifest contains an invalid asset.");

                var flavor = ReadRequiredString(element, "flavor");
                if (flavor is not ("framework-dependent" or "self-contained"))
                    throw new InvalidDataException($"Unsupported update asset flavor: {flavor}.");
                if (!seenFlavors.Add(flavor))
                    throw new InvalidDataException($"Duplicate update asset flavor: {flavor}.");

                var fileName = ReadRequiredString(element, "file");
                if (string.IsNullOrWhiteSpace(fileName) ||
                    !string.Equals(Path.GetFileName(fileName), fileName, StringComparison.Ordinal) ||
                    fileName.IndexOfAny(['/', '\\']) >= 0 ||
                    !fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("The update manifest asset file name is invalid.");
                }

                var size = ReadRequiredLong(element, "size");
                if (size <= 0 || size > MaxAssetBytes)
                    throw new InvalidDataException("The update manifest asset size is invalid.");

                var sha256 = ReadRequiredHash(element, "sha256");
                assets.Add(new LauncherReleaseAsset(flavor, fileName, size, sha256));
            }

            if (assets.Count == 0)
                throw new InvalidDataException("The update manifest has no assets.");
            if (assets.GroupBy(asset => asset.Flavor, StringComparer.OrdinalIgnoreCase).Any(group => group.Count() > 1))
                throw new InvalidDataException("The update manifest has duplicate asset flavors.");

            return new LauncherReleaseManifest(
                schemaVersion,
                version,
                tag,
                runtimeSha256,
                notes,
                assets);
        }
    }

    private static string ReadRequiredString(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
            throw new InvalidDataException($"The update manifest is missing {name}.");
        var text = value.GetString()?.Trim();
        if (string.IsNullOrWhiteSpace(text))
            throw new InvalidDataException($"The update manifest is missing {name}.");
        return text;
    }

    private static string? ReadOptionalString(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value))
            return null;
        if (value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind != JsonValueKind.String)
            throw new InvalidDataException($"The update manifest {name} must be a string.");
        return value.GetString();
    }

    private static int ReadRequiredInt(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number ||
            !value.TryGetInt32(out var number))
        {
            throw new InvalidDataException($"The update manifest is missing {name}.");
        }
        return number;
    }

    private static long ReadRequiredLong(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number ||
            !value.TryGetInt64(out var number))
        {
            throw new InvalidDataException($"The update manifest is missing {name}.");
        }
        return number;
    }

    private static string ReadRequiredHash(JsonElement element, string name)
    {
        var hash = ReadRequiredString(element, name);
        if (!Sha256Pattern.IsMatch(hash))
            throw new InvalidDataException($"The update manifest {name} is not a SHA-256 hash.");
        return hash.ToUpperInvariant();
    }
}
