using System;
using System.Globalization;

namespace TongaPilot.Core;

/// <summary>
/// Small SemVer-compatible version value used by the launcher updater. Build
/// metadata is ignored for ordering; prerelease identifiers are compared only
/// when all numeric components are equal.
/// </summary>
public readonly record struct LauncherSemanticVersion(
    int Major,
    int Minor,
    int Patch,
    string? Prerelease) : IComparable<LauncherSemanticVersion>
{
    public static bool TryParse(string? text, out LauncherSemanticVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var value = text.Trim();
        if (value.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            value = value[1..];
        var metadataIndex = value.IndexOf('+');
        if (metadataIndex >= 0)
            value = value[..metadataIndex];
        string? prerelease = null;
        var prereleaseIndex = value.IndexOf('-');
        if (prereleaseIndex >= 0)
        {
            prerelease = value[(prereleaseIndex + 1)..];
            value = value[..prereleaseIndex];
            if (string.IsNullOrWhiteSpace(prerelease) ||
                prerelease.Split('.').Any(part => string.IsNullOrEmpty(part)))
            {
                return false;
            }
        }

        var parts = value.Split('.');
        if (parts.Length != 3 ||
            !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var major) ||
            !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var minor) ||
            !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var patch))
        {
            return false;
        }

        version = new LauncherSemanticVersion(major, minor, patch, prerelease);
        return true;
    }

    public static LauncherSemanticVersion Parse(string? text) =>
        TryParse(text, out var version)
            ? version
            : throw new FormatException($"Invalid launcher version: {text}");

    public int CompareTo(LauncherSemanticVersion other)
    {
        var numeric = Major.CompareTo(other.Major);
        if (numeric != 0)
            return numeric;
        numeric = Minor.CompareTo(other.Minor);
        if (numeric != 0)
            return numeric;
        numeric = Patch.CompareTo(other.Patch);
        if (numeric != 0)
            return numeric;

        if (string.IsNullOrEmpty(Prerelease) && string.IsNullOrEmpty(other.Prerelease))
            return 0;
        if (string.IsNullOrEmpty(Prerelease))
            return 1;
        if (string.IsNullOrEmpty(other.Prerelease))
            return -1;

        var left = Prerelease!.Split('.');
        var right = other.Prerelease!.Split('.');
        for (var i = 0; i < Math.Min(left.Length, right.Length); i++)
        {
            var leftNumeric = int.TryParse(left[i], NumberStyles.None, CultureInfo.InvariantCulture, out var l);
            var rightNumeric = int.TryParse(right[i], NumberStyles.None, CultureInfo.InvariantCulture, out var r);
            int comparison;
            if (leftNumeric && rightNumeric)
                comparison = l.CompareTo(r);
            else if (leftNumeric)
                comparison = -1;
            else if (rightNumeric)
                comparison = 1;
            else
                comparison = string.Compare(left[i], right[i], StringComparison.OrdinalIgnoreCase);
            if (comparison != 0)
                return comparison;
        }

        return left.Length.CompareTo(right.Length);
    }

    public override string ToString() =>
        $"{Major}.{Minor}.{Patch}" + (string.IsNullOrEmpty(Prerelease) ? string.Empty : "-" + Prerelease);
}
