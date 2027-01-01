using System;
using System.Globalization;
using System.Linq;

namespace TongaPilot.Core;

/// <summary>
/// Version compatibility for MOD packages and catalog constraints. Catalog
/// versions are normalized SemVer values (for example v1 becomes 1.0.0), while
/// a manually maintained .fbmod header may still contain a shorter or v-prefixed
/// version. Comparisons normalize both sides and ignore SemVer build metadata.
/// </summary>
public static class ModVersionCompatibility
{
    public static bool TryNormalize(string? version, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(version))
            return false;

        var value = version.Trim();
        if (value.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            value = value[1..].Trim();
        if (value.Length == 0)
            return false;

        var suffixIndex = value.IndexOfAny(new[] { '-', '+' });
        var core = suffixIndex >= 0 ? value[..suffixIndex] : value;
        var suffix = suffixIndex >= 0 ? value[suffixIndex..] : string.Empty;
        var parts = core.Split('.');
        if (parts.Length is < 1 or > 3)
            return false;
        foreach (var part in parts)
        {
            if (part.Length == 0 ||
                !part.All(char.IsDigit) ||
                !int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out _))
            {
                return false;
            }
        }

        if (!IsValidSuffix(suffix))
            return false;

        while (parts.Length < 3)
            parts = parts.Append("0").ToArray();
        var candidate = string.Join(".", parts) + suffix;
        if (!LauncherSemanticVersion.TryParse(candidate, out _))
            return false;
        normalized = candidate;
        return true;
    }

    public static string NormalizeOrOriginal(string? version)
    {
        if (TryNormalize(version, out var normalized))
            return normalized;
        return version?.Trim() ?? string.Empty;
    }

    /// <summary>
    /// Compares normalized versions with SemVer precedence; pre-release
    /// versions sort before the corresponding release. Unrecognized values
    /// fall back to the existing natural version comparison.
    /// </summary>
    public static int Compare(string? left, string? right)
    {
        if (TryNormalize(left, out var normalizedLeft) &&
            TryNormalize(right, out var normalizedRight) &&
            LauncherSemanticVersion.TryParse(normalizedLeft, out var leftVersion) &&
            LauncherSemanticVersion.TryParse(normalizedRight, out var rightVersion))
        {
            return leftVersion.CompareTo(rightVersion);
        }

        return ModProfileStore.CompareVersions(left, right);
    }

    public static bool AreEquivalent(string? left, string? right) => Compare(left, right) == 0;

    private static bool IsValidSuffix(string suffix)
    {
        if (suffix.Length == 0)
            return true;
        var value = suffix;
        if (value[0] == '+')
        {
            var build = value[1..];
            return IsIdentifierList(build);
        }

        var plusIndex = value.IndexOf('+');
        var prerelease = plusIndex >= 0 ? value[1..plusIndex] : value[1..];
        if (!IsIdentifierList(prerelease))
            return false;
        return plusIndex < 0 || IsIdentifierList(value[(plusIndex + 1)..]);
    }

    private static bool IsIdentifierList(string value)
    {
        if (string.IsNullOrEmpty(value))
            return false;
        foreach (var identifier in value.Split('.'))
        {
            if (identifier.Length == 0 ||
                identifier.Any(character =>
                    !(character is >= '0' and <= '9' ||
                      character is >= 'A' and <= 'Z' ||
                      character is >= 'a' and <= 'z' ||
                      character == '-')))
            {
                return false;
            }
        }

        return true;
    }
}
