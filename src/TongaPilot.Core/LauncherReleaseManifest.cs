using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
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
/// Release notes selected for one launcher UI language. <see cref="Language"/>
/// is the language code of the returned text and <see cref="IsFallback"/> is
/// true when that language differs from the requested UI language.
/// </summary>
public sealed record LauncherReleaseNotes(string Text, string? Language, bool IsFallback)
{
    public bool HasText => !string.IsNullOrWhiteSpace(Text);
}

/// <summary>
/// Machine-readable release manifest published as an asset of the latest
/// official GitHub Release. The launcher reads only this manifest to discover
/// the version, update notes and matching release archive.
/// </summary>
/// <remarks>
/// Schema version 1 carries the legacy <c>notes</c> field (Simplified Chinese)
/// for older clients. It is pending removal in Tonga-Pilot 1.5.0, when
/// published manifests switch to schema version 2 and carry only
/// <c>notesI18n</c>. This version accepts both schema versions so clients can
/// upgrade before the switch.
/// </remarks>
public sealed record LauncherReleaseManifest(
    int SchemaVersion,
    LauncherSemanticVersion Version,
    string Tag,
    string RuntimeSha256,
    string LegacyNotes,
    IReadOnlyDictionary<string, string> NotesI18n,
    IReadOnlyList<LauncherReleaseAsset> Assets)
{
    public const int LegacySchemaVersion = 1;
    public const int LocalizedSchemaVersion = 2;
    public const int MaxNotesCharacters = 64 * 1024;
    public const int MaxNotesLanguages = 16;
    public const int MaxLanguageCodeLength = 35;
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

    /// <summary>
    /// Selects release notes for the given launcher UI language. A missing
    /// translation falls back to Simplified Chinese, then the legacy schema v1
    /// notes, then English, then any other available language. Callers can show
    /// a localized notice when <see cref="LauncherReleaseNotes.IsFallback"/> is true.
    /// </summary>
    public LauncherReleaseNotes ResolveNotes(string? languageCode)
    {
        var language = LauncherLocalization.NormalizeLanguage(languageCode);
        if (TryGetLocalizedNotes(language, out var text))
            return new LauncherReleaseNotes(text, language, IsFallback: false);

        if (language == LauncherLocalization.SimplifiedChinese)
        {
            if (!string.IsNullOrWhiteSpace(LegacyNotes))
            {
                return new LauncherReleaseNotes(
                    LegacyNotes,
                    LauncherLocalization.SimplifiedChinese,
                    IsFallback: false);
            }
        }
        else
        {
            if (TryGetLocalizedNotes(LauncherLocalization.SimplifiedChinese, out var chinese))
            {
                return new LauncherReleaseNotes(
                    chinese,
                    LauncherLocalization.SimplifiedChinese,
                    IsFallback: true);
            }
            if (!string.IsNullOrWhiteSpace(LegacyNotes))
            {
                return new LauncherReleaseNotes(
                    LegacyNotes,
                    LauncherLocalization.SimplifiedChinese,
                    IsFallback: true);
            }
        }

        if (TryGetLocalizedNotes(LauncherLocalization.English, out var english))
        {
            return new LauncherReleaseNotes(
                english,
                LauncherLocalization.English,
                IsFallback: language != LauncherLocalization.English);
        }

        foreach (var pair in NotesI18n.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (!string.IsNullOrWhiteSpace(pair.Value))
                return new LauncherReleaseNotes(pair.Value, pair.Key, IsFallback: true);
        }

        return new LauncherReleaseNotes(string.Empty, Language: null, IsFallback: false);
    }

    private bool TryGetLocalizedNotes(string language, out string text)
    {
        foreach (var pair in NotesI18n)
        {
            if (string.Equals(pair.Key, language, StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(pair.Value))
            {
                text = pair.Value;
                return true;
            }
        }

        text = string.Empty;
        return false;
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
            if (schemaVersion is not (LegacySchemaVersion or LocalizedSchemaVersion))
                throw new InvalidDataException($"Unsupported update manifest schema: {schemaVersion}.");

            var versionText = ReadRequiredString(root, "version");
            if (!LauncherSemanticVersion.TryParse(versionText, out var version))
                throw new InvalidDataException("The update manifest version is invalid.");

            var tag = ReadRequiredString(root, "tag");
            if (!string.Equals(tag, "v" + version, StringComparison.Ordinal))
                throw new InvalidDataException("The update manifest tag does not match its version.");

            var runtimeSha256 = ReadRequiredHash(root, "runtimeSha256");

            // TODO(Tonga-Pilot 1.5.0): remove schemaVersion 1 support and the
            // legacy "notes" field; schemaVersion 2 carries only "notesI18n".
            string legacyNotes;
            if (schemaVersion == LegacySchemaVersion)
            {
                legacyNotes = ReadOptionalString(root, "notes") ?? string.Empty;
                if (legacyNotes.Length > MaxNotesCharacters)
                    throw new InvalidDataException("The update manifest notes are too long.");
            }
            else
            {
                if (root.TryGetProperty("notes", out _))
                {
                    throw new InvalidDataException(
                        "The update manifest schema 2 must not contain notes; use notesI18n.");
                }
                legacyNotes = string.Empty;
            }

            var notesI18n = ReadLocalizedNotes(
                root,
                required: schemaVersion == LocalizedSchemaVersion);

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
                legacyNotes,
                notesI18n,
                assets);
        }
    }

    private static IReadOnlyDictionary<string, string> ReadLocalizedNotes(
        JsonElement root,
        bool required)
    {
        if (!root.TryGetProperty("notesI18n", out var element))
        {
            if (required)
                throw new InvalidDataException("The update manifest is missing notesI18n.");
            return new ReadOnlyDictionary<string, string>(
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
        }

        if (element.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("The update manifest notesI18n must be an object.");

        var notes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in element.EnumerateObject())
        {
            var language = property.Name.Trim();
            if (string.IsNullOrWhiteSpace(language) || language.Length > MaxLanguageCodeLength)
                throw new InvalidDataException("The update manifest notesI18n contains an invalid language code.");
            if (property.Value.ValueKind != JsonValueKind.String)
                throw new InvalidDataException("The update manifest notesI18n values must be strings.");
            if (notes.ContainsKey(language))
                throw new InvalidDataException($"Duplicate update manifest notes language: {language}.");
            if (notes.Count >= MaxNotesLanguages)
                throw new InvalidDataException("The update manifest notesI18n contains too many languages.");

            var text = property.Value.GetString() ?? string.Empty;
            if (text.Length > MaxNotesCharacters)
                throw new InvalidDataException($"The update manifest {language} notes are too long.");
            notes[language] = text;
        }

        return new ReadOnlyDictionary<string, string>(notes);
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
