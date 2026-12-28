using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace TongaPilot.Core;

/// <summary>
/// Validated release source used by the launcher self-updater. The configured
/// primary repository is a public GitHub repository; the optional fallback is
/// a public CNB mirror. Release assets are read without API tokens.
/// </summary>
public sealed record LauncherUpdateRepository(string Host, string Path, string Url)
{
    public const string DefaultUrl = "https://github.com/OldCat-CN/Tonga-Pilot";
    public const string DefaultCnbMirrorUrl = "https://cnb.cool/OldCat-CN/Tonga-Pilot";

    public static LauncherUpdateRepository Default { get; } = Resolve(DefaultUrl);
    public static LauncherUpdateRepository DefaultCnbMirror { get; } = ResolveMirror(DefaultCnbMirrorUrl)!;

    public bool IsOfficial => string.Equals(Url, DefaultUrl, StringComparison.OrdinalIgnoreCase);
    public bool IsOfficialCnbMirror =>
        string.Equals(Url, DefaultCnbMirrorUrl, StringComparison.OrdinalIgnoreCase);
    public bool IsGitHub => string.Equals(Host, "github.com", StringComparison.OrdinalIgnoreCase);
    public bool IsCnb => string.Equals(Host, "cnb.cool", StringComparison.OrdinalIgnoreCase);
    public string Name => IsGitHub ? "GitHub" : IsCnb ? "CNB" : Host;
    public string OwnerRepository => Path;

    /// <summary>The GitHub latest-release manifest endpoint.</summary>
    public string ManifestUrl => IsGitHub
        ? Url + "/releases/latest/download/update-manifest.json"
        : throw new InvalidOperationException("CNB releases are resolved by tag, not by a latest manifest URL.");

    public string ManifestUrlForTag(string tag) => IsGitHub
        ? ManifestUrl
        : Url + "/-/releases/download/" + Uri.EscapeDataString(tag) + "/update-manifest.json";

    public string AssetUrl(string tag, string fileName) => IsGitHub
        ? Url + "/releases/download/" + Uri.EscapeDataString(tag) + "/" + Uri.EscapeDataString(fileName)
        : Url + "/-/releases/download/" + Uri.EscapeDataString(tag) + "/" + Uri.EscapeDataString(fileName);

    /// <summary>Public Git ref advertisement used to discover CNB release tags.</summary>
    public string TagsRefsUrl => Url + ".git/info/refs?service=git-upload-pack";

    /// <summary>
    /// Stable release listing that does not depend on a successfully loaded
    /// manifest. It is the manual-download fallback for update failures and
    /// unsupported update sources.
    /// </summary>
    public string ReleasesUrl => IsGitHub ? Url + "/releases" : Url + "/-/releases";

    public string ReleaseUrl(string tag) => IsGitHub
        ? Url + "/releases/tag/" + Uri.EscapeDataString(tag)
        : Url + "/-/releases/tag/" + Uri.EscapeDataString(tag);

    public static bool TryParse(string? value, out LauncherUpdateRepository? repository)
        => TryParseCore(value, allowShorthand: true, allowCnb: false, out repository);

    /// <summary>
    /// Parses an optional CNB HTTPS mirror. An empty value means that fallback
    /// is disabled and is not an error.
    /// </summary>
    public static bool TryParseMirror(string? value, out LauncherUpdateRepository? repository)
        => TryParseCore(value, allowShorthand: false, allowCnb: true, out repository);

    private static bool TryParseCore(string? value, bool allowShorthand, bool allowCnb,
        out LauncherUpdateRepository? repository)
    {
        repository = null;
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text))
            return false;

        if (!text.Contains("://", StringComparison.Ordinal))
        {
            if (!allowShorthand ||
                !Regex.IsMatch(text, @"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$", RegexOptions.CultureInvariant))
                return false;
            text = "https://github.com/" + text;
        }

        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment) ||
            !uri.IsDefaultPort)
        {
            return false;
        }

        var host = uri.Host.ToLowerInvariant();
        var github = host == "github.com";
        var cnb = host == "cnb.cool";
        if (allowCnb ? !cnb : !github)
            return false;

        var segments = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(segment => segment is "." or ".."))
            return false;
        if (segments.Length > 0 && segments[^1].EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            segments[^1] = segments[^1][..^4];
        if (github && segments.Length != 2)
            return false;
        if (cnb && (segments.Length < 2 || segments.Any(segment => segment == "-")))
            return false;
        if (segments.Any(segment => string.IsNullOrWhiteSpace(segment) ||
                                    !Regex.IsMatch(segment, @"^[A-Za-z0-9_.-]+$", RegexOptions.CultureInvariant)))
        {
            return false;
        }

        var path = string.Join('/', segments);
        repository = new(host, path, "https://" + host + "/" + path);
        return true;
    }

    public static LauncherUpdateRepository Resolve(string? value) =>
        TryParse(value, out var repository) ? repository! : Default;

    public static LauncherUpdateRepository? ResolveMirror(string? value) =>
        TryParseMirror(value, out var repository) ? repository : null;
}
