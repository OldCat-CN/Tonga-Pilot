using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace TongaPilot.Core;

/// <summary>
/// Validated GitHub repository used by the launcher self-updater. Only public
/// GitHub repositories are supported; release assets are read from the latest
/// official Release manifest without a GitHub API token.
/// </summary>
public sealed record LauncherUpdateRepository(string Host, string Path, string Url)
{
    public const string DefaultUrl = "https://github.com/OldCat-CN/Tonga-Pilot";

    public static LauncherUpdateRepository Default { get; } = Resolve(DefaultUrl);

    public bool IsOfficial => string.Equals(Url, DefaultUrl, StringComparison.OrdinalIgnoreCase);
    public string Name => string.Equals(Host, "github.com", StringComparison.OrdinalIgnoreCase)
        ? "GitHub"
        : Host;
    public string OwnerRepository => Path;

    public string ManifestUrl => Url + "/releases/latest/download/update-manifest.json";

    public string AssetUrl(string tag, string fileName) =>
        Url + "/releases/download/" + tag + "/" + fileName;

    /// <summary>
    /// Stable release listing that does not depend on a successfully loaded
    /// manifest. It is the manual-download fallback for update failures and
    /// unsupported update sources.
    /// </summary>
    public string ReleasesUrl => Url + "/releases";

    public string ReleaseUrl(string tag) => Url + "/releases/tag/" + tag;

    public static bool TryParse(string? value, out LauncherUpdateRepository? repository)
    {
        repository = null;
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text))
            return false;

        if (!text.Contains("://", StringComparison.Ordinal))
        {
            if (!Regex.IsMatch(text, @"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$", RegexOptions.CultureInvariant))
                return false;
            text = "https://github.com/" + text;
        }

        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment) ||
            !uri.IsDefaultPort ||
            !string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var segments = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(segment => segment is "." or ".."))
            return false;
        if (segments.Length != 2)
            return false;
        if (segments[^1].EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            segments[^1] = segments[^1][..^4];
        if (segments.Any(segment => string.IsNullOrWhiteSpace(segment) ||
                                    !Regex.IsMatch(segment, @"^[A-Za-z0-9_.-]+$", RegexOptions.CultureInvariant)))
        {
            return false;
        }

        var path = string.Join('/', segments);
        repository = new("github.com", path, "https://github.com/" + path);
        return true;
    }

    public static LauncherUpdateRepository Resolve(string? value) =>
        TryParse(value, out var repository) ? repository! : Default;
}
