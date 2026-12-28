using System.Text.RegularExpressions;

namespace TongaPilot.Core;

/// <summary>
/// Validated Tonga-Bots source repository. Only GitHub and CNB HTTPS
/// repositories are supported; the branch remains the plugin's fixed main.
/// </summary>
public sealed record BotPluginRepository(string Host, string Path, string Url)
{
    public const string DefaultUrl = "https://github.com/mkswel/Tonga-Bots";
    public const string LegacyDefaultUrl = "https://github.com/MarneBF/Tonga-Bots";
    public const string OfficialCnbMirrorUrl = "https://cnb.cool/dm_tomhe/Tonga-Bots";
    public const string Branch = "main";

    public static BotPluginRepository Default { get; } = Resolve(DefaultUrl);
    public static BotPluginRepository OfficialCnbMirror { get; } = Resolve(OfficialCnbMirrorUrl);

    public bool IsOfficial => string.Equals(Url, DefaultUrl, StringComparison.OrdinalIgnoreCase);
    public string Name => Host == "github.com" ? "GitHub" : "CNB";

    public string RefsUrl => Url + ".git/info/refs?service=git-upload-pack";

    public string ArchiveUrl(string? commit) => commit is null
        ? Host == "github.com"
            ? Url + "/archive/refs/heads/" + Branch + ".zip"
            : Url + "/-/git/archive/refs/heads/" + Branch + ".zip"
        : Host == "github.com"
            ? Url + "/archive/" + commit + ".zip"
            : Url + "/-/git/archive/" + commit + ".zip";

    public static bool TryParse(string? value, out BotPluginRepository? repository)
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
            !uri.IsDefaultPort)
            return false;

        var host = uri.Host.ToLowerInvariant();
        if (host is not ("github.com" or "cnb.cool"))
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
        if (host == "cnb.cool" && segments.Length < 2)
            return false;

        var path = string.Join('/', segments);
        repository = new(host, path, "https://" + host + "/" + path);
        return true;
    }

    public static BotPluginRepository Resolve(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return Default;
        if (TryParse(value, out var repository) && repository is not null)
            return repository;
        throw new FormatException("The configured Bot plugin repository address is invalid.");
    }
}
