using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;

namespace TongaPilot.Core;

/// <summary>
/// Validated MOD catalog repository. The primary source is a public GitHub
/// repository and the optional fallback is a public CNB mirror. The catalog
/// itself is always read from catalog/index.json on the selected branch.
/// </summary>
public sealed record ModCatalogRepository(string Host, string Path, string Url)
{
    public const string DefaultGitHubUrl = "https://github.com/OldCat-CN/Tonga-Pilot-Mod";
    public const string DefaultCnbUrl = "https://cnb.cool/OldCat-CN/Tonga-Pilot-Mod";

    public static ModCatalogRepository Default { get; } = Resolve(DefaultGitHubUrl);
    public static ModCatalogRepository DefaultCnbMirror { get; } = ResolveMirror(DefaultCnbUrl)!;

    public bool IsOfficial => string.Equals(Url, DefaultGitHubUrl, StringComparison.OrdinalIgnoreCase);
    public bool IsOfficialCnbMirror =>
        string.Equals(Url, DefaultCnbUrl, StringComparison.OrdinalIgnoreCase);
    public bool IsGitHub => string.Equals(Host, "github.com", StringComparison.OrdinalIgnoreCase);
    public bool IsCnb => string.Equals(Host, "cnb.cool", StringComparison.OrdinalIgnoreCase);
    public string Name => IsGitHub ? "GitHub" : "CNB";
    public string RefsUrl => Url + ".git/info/refs?service=git-upload-pack";

    public string IndexUrl(string? branch)
    {
        if (!ModCatalogBranchPolicy.TryParse(branch, out var normalized) || normalized is null)
            throw new ArgumentException("A valid Git branch name is required.", nameof(branch));
        var escapedBranch = string.Join('/', normalized.Split('/').Select(Uri.EscapeDataString));
        return IsGitHub
            ? "https://raw.githubusercontent.com/" + Path + "/" + escapedBranch + "/catalog/index.json"
            : Url + "/-/git/raw/" + escapedBranch + "/catalog/index.json";
    }

    public static bool TryParse(string? value, out ModCatalogRepository? repository)
        => TryParseCore(value, allowShorthand: true, cnbOnly: false, out repository);

    /// <summary>Parses an optional CNB mirror; empty input disables fallback.</summary>
    public static bool TryParseMirror(string? value, out ModCatalogRepository? repository)
        => TryParseCore(value, allowShorthand: false, cnbOnly: true, out repository);

    private static bool TryParseCore(
        string? value,
        bool allowShorthand,
        bool cnbOnly,
        out ModCatalogRepository? repository)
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
        if (cnbOnly ? host != "cnb.cool" : host != "github.com")
            return false;

        var segments = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(segment => segment is "." or ".."))
            return false;
        if (segments.Length > 0 && segments[^1].EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            segments[^1] = segments[^1][..^4];
        if (segments.Any(segment => string.IsNullOrWhiteSpace(segment) ||
                                    !Regex.IsMatch(segment, @"^[A-Za-z0-9_.-]+$",
                                        RegexOptions.CultureInvariant)))
            return false;
        if (!cnbOnly && segments.Length != 2)
            return false;
        if (cnbOnly && (segments.Length < 2 || segments.Any(segment => segment == "-")))
            return false;

        var path = string.Join('/', segments);
        repository = new(host, path, "https://" + host + "/" + path);
        return true;
    }

    public static ModCatalogRepository Resolve(string? value) =>
        TryParse(value, out var repository) ? repository! : Default;

    public static ModCatalogRepository? ResolveMirror(string? value) =>
        TryParseMirror(value, out var repository) ? repository : null;
}

/// <summary>Validates the branch used for catalog index requests.</summary>
public static class ModCatalogBranchPolicy
{
    public const string DefaultBranch = "main";

    public static bool TryParse(string? value, out string? branch) =>
        BotPluginBranchPolicy.TryParse(value, out branch);

    public static string Resolve(string? value) =>
        TryParse(value, out var branch) ? branch! : DefaultBranch;
}

public sealed record ModCatalogBranchList(
    IReadOnlyList<string> Branches,
    string Source,
    bool UsedMirror = false);

/// <summary>
/// Lists real remote branches for the MOD catalog repository. The primary
/// GitHub refs are tried first and the configured CNB mirror is used only
/// when GitHub is unreachable.
/// </summary>
public sealed class ModCatalogBranchClient
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(7);
    private readonly HttpClient _client;

    public ModCatalogBranchClient(HttpClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    public async Task<ModCatalogBranchList> ListBranchesAsync(
        ModCatalogRepository repository,
        ModCatalogRepository? mirror = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repository);
        var sources = new List<(ModCatalogRepository Repository, bool IsMirror)>
        {
            (repository, false)
        };
        if (repository.IsGitHub && mirror is not null &&
            !string.Equals(repository.Url, mirror.Url, StringComparison.OrdinalIgnoreCase))
            sources.Add((mirror, true));

        var errors = new List<string>();
        foreach (var source in sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            attempt.CancelAfter(Timeout);
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, source.Repository.RefsUrl);
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/octet-stream"));
                var text = await GitRefAdvertisement.ReadAsync(_client, request, attempt.Token)
                    .ConfigureAwait(false);
                var branches = GitRefAdvertisement.ParseBranches(text);
                if (branches.Count == 0)
                    throw new InvalidDataException(
                        "The upstream Git ref response did not contain any branch refs.");
                return new(branches, source.Repository.Name, source.IsMirror);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                errors.Add($"{source.Repository.Name}: ref check timed out after " +
                           $"{(int)Timeout.TotalSeconds} seconds");
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException)
            {
                errors.Add($"{source.Repository.Name}: {ex.Message}");
            }
        }

        throw new IOException(
            "Could not read the MOD catalog branches from the configured repository. " +
            string.Join(" | ", errors));
    }
}
