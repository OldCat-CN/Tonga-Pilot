using System.Text.RegularExpressions;

namespace TongaPilot.Core;

/// <summary>
/// Validated Tonga-Bots source repository. Only GitHub and CNB HTTPS
/// repositories are supported. The launcher resolves the selected branch
/// (main in Release builds) to a fixed commit before downloading.
/// </summary>
public sealed record BotPluginRepository(string Host, string Path, string Url)
{
    public const string DefaultUrl = "https://github.com/mkswel/Tonga-Bots";
    public const string LegacyDefaultUrl = "https://github.com/MarneBF/Tonga-Bots";
    public const string DefaultCnbMirrorUrl = "https://cnb.cool/OldCat-CN/Tonga-Bots";

    public static BotPluginRepository Default { get; } = Resolve(DefaultUrl);
    public static BotPluginRepository DefaultCnbMirror { get; } = ResolveMirror(DefaultCnbMirrorUrl)!;

    public bool IsOfficial => string.Equals(Url, DefaultUrl, StringComparison.OrdinalIgnoreCase);
    public bool IsOfficialCnbMirror =>
        string.Equals(Url, DefaultCnbMirrorUrl, StringComparison.OrdinalIgnoreCase);
    public bool IsGitHub => Host == "github.com";
    public bool IsCnb => Host == "cnb.cool";
    public string Name => IsGitHub ? "GitHub" : "CNB";

    public string RefsUrl => Url + ".git/info/refs?service=git-upload-pack";

    public string ArchiveUrl(string? commit) => commit is null
        ? Host == "github.com"
            ? Url + "/archive/refs/heads/" + BotPluginBranchPolicy.DefaultBranch + ".zip"
            : Url + "/-/git/archive/refs/heads/" + BotPluginBranchPolicy.DefaultBranch + ".zip"
        : Host == "github.com"
            ? Url + "/archive/" + commit + ".zip"
            : Url + "/-/git/archive/" + commit + ".zip";

    public static bool TryParse(string? value, out BotPluginRepository? repository)
        => TryParseCore(value, allowShorthand: true, cnbOnly: false, out repository);

    /// <summary>Parses an optional CNB mirror; empty input disables fallback.</summary>
    public static bool TryParseMirror(string? value, out BotPluginRepository? repository)
        => TryParseCore(value, allowShorthand: false, cnbOnly: true, out repository);

    private static bool TryParseCore(string? value, bool allowShorthand, bool cnbOnly,
        out BotPluginRepository? repository)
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
            return false;

        var host = uri.Host.ToLowerInvariant();
        if (host is not ("github.com" or "cnb.cool") || cnbOnly && host != "cnb.cool")
            return false;

        var segments = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(segment => segment is "." or ".."))
            return false;
        if (segments.Length > 0 && segments[^1].EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            segments[^1] = segments[^1][..^4];
        if (segments.Length == 0 || segments.Any(string.IsNullOrWhiteSpace))
            return false;
        if (host == "github.com" && segments.Length != 2)
            return false;
        if (host == "cnb.cool" && (segments.Length < 2 || segments.Any(segment => segment == "-")))
            return false;

        var path = string.Join('/', segments);
        repository = new(host, path, "https://" + host + "/" + path);
        return true;
    }

    public static BotPluginRepository Resolve(string? value) =>
        TryParse(value, out var repository) ? repository! : Default;

    public static BotPluginRepository? ResolveMirror(string? value) =>
        TryParseMirror(value, out var repository) ? repository : null;
}
