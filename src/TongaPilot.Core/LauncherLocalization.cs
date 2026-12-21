using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace TongaPilot.Core;

/// <summary>
/// A language shown in the launcher language selector.
/// </summary>
public sealed record LauncherLanguageOption(string Code, string NativeName)
{
    public override string ToString() => NativeName;
}

/// <summary>
/// Localization state and the English translation catalog for launcher UI text.
/// Simplified Chinese is the source language and the default. UI strings that
/// have no English entry deliberately fall back to the source text.
/// </summary>
public static class LauncherLocalization
{
    public const string SimplifiedChinese = "zh-CN";
    public const string English = "en-US";
    public const string DefaultLanguage = SimplifiedChinese;

    private const string EnglishCatalogPrefix = "TongaPilot.Core.Localization.en-US";
    private const string EnglishCatalogSuffix = ".json";

    public static IReadOnlyList<LauncherLanguageOption> SupportedLanguages { get; } = new[]
    {
        new LauncherLanguageOption(SimplifiedChinese, "简体中文"),
        new LauncherLanguageOption(English, "English")
    };

    public static string CurrentLanguage { get; private set; } = DefaultLanguage;

    /// <summary>Source (Simplified Chinese) text to English text.</summary>
    public static IReadOnlyDictionary<string, string> EnglishTranslations { get; } = LoadEnglishTranslations();

    public static string NormalizeLanguage(string? code)
    {
        var value = code?.Trim();
        if (string.IsNullOrEmpty(value))
            return DefaultLanguage;

        if (value.Equals(English, StringComparison.OrdinalIgnoreCase) ||
            value.Equals("en", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("en-", StringComparison.OrdinalIgnoreCase))
        {
            return English;
        }

        if (value.Equals(SimplifiedChinese, StringComparison.OrdinalIgnoreCase) ||
            value.Equals("zh", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("zh-", StringComparison.OrdinalIgnoreCase))
        {
            return SimplifiedChinese;
        }

        return DefaultLanguage;
    }

    public static void SetLanguage(string? code)
    {
        CurrentLanguage = NormalizeLanguage(code);
    }

    public static bool HasSource(string source) => EnglishTranslations.ContainsKey(source);

    public static string T(string source)
    {
        if (string.IsNullOrEmpty(source) || CurrentLanguage != English)
            return source;

        return EnglishTranslations.TryGetValue(source, out var translated)
            ? translated
            : source;
    }

    public static string F(string sourceFormat, params object?[] args)
    {
        return string.Format(CultureInfo.GetCultureInfo(CurrentLanguage), T(sourceFormat), args);
    }

    private static IReadOnlyDictionary<string, string> LoadEnglishTranslations()
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var assembly = typeof(LauncherLocalization).Assembly;
        var resources = assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(EnglishCatalogPrefix, StringComparison.Ordinal) &&
                           name.EndsWith(EnglishCatalogSuffix, StringComparison.Ordinal))
            .OrderBy(name => name, StringComparer.Ordinal);

        foreach (var resource in resources)
        {
            using var stream = assembly.GetManifestResourceStream(resource);
            if (stream is null)
                continue;

            try
            {
                using var reader = new StreamReader(stream);
                var json = reader.ReadToEnd();
                var loaded = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
                if (loaded is null)
                    continue;

                foreach (var pair in loaded)
                {
                    if (!string.IsNullOrEmpty(pair.Key) && pair.Value is not null)
                        result[pair.Key] = pair.Value;
                }
            }
            catch (JsonException)
            {
                // Skip malformed overlay files; other catalogs and source text
                // fallback keep the launcher usable.
            }
        }

        return result;
    }
}
