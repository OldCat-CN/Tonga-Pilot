using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;

namespace TongaPilot.Core;

/// <summary>
/// Reads and parses the public Git smart-HTTP ref advertisement. This is the
/// shared source of remote branch and commit discovery for upstream plugins
/// and the MOD catalog.
/// </summary>
internal static class GitRefAdvertisement
{
    public const int MaximumBytes = 1024 * 1024;

    public static async Task<string> ReadAsync(
        HttpClient client,
        HttpRequestMessage request,
        CancellationToken token)
    {
        using var response = await client.SendAsync(request,
            HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is > MaximumBytes)
            throw new InvalidDataException("The upstream Git ref response is unexpectedly large.");
        await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var memory = new MemoryStream();
        var buffer = new byte[16 * 1024];
        while (true)
        {
            var read = await stream.ReadAsync(buffer, token).ConfigureAwait(false);
            if (read == 0)
                break;
            if (memory.Length + read > MaximumBytes)
                throw new InvalidDataException("The upstream Git ref response is unexpectedly large.");
            memory.Write(buffer, 0, read);
        }

        return Encoding.UTF8.GetString(memory.ToArray());
    }

    public static IReadOnlyList<string> ParseBranches(string advertisement)
    {
        var branches = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var rawLine in advertisement.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (line.Length < 5 || !HasPktLengthPrefix(line))
                continue;
            var payload = line[4..];
            var nul = payload.IndexOf('\0');
            if (nul >= 0)
                payload = payload[..nul];
            var space = payload.IndexOf(' ');
            if (space < 0)
                continue;
            var refName = payload[(space + 1)..];
            const string prefix = "refs/heads/";
            if (!refName.StartsWith(prefix, StringComparison.Ordinal))
                continue;
            if (BotPluginBranchPolicy.TryParse(refName[prefix.Length..], out var branch))
                branches.Add(branch!);
        }
        return branches.ToArray();
    }

    public static string FindBranchCommit(string advertisement, string branch)
    {
        var match = Regex.Match(
            advertisement,
            @"([0-9a-fA-F]{40}) refs/heads/" + Regex.Escape(branch) + @"(?:\x00|\r?\n)",
            RegexOptions.CultureInvariant);
        if (!match.Success)
            throw new InvalidDataException(
                $"The upstream Git ref response did not contain the {branch} branch commit.");
        return match.Groups[1].Value.ToLowerInvariant();
    }

    private static bool HasPktLengthPrefix(string line)
    {
        if (line.Length < 4)
            return false;
        for (var i = 0; i < 4; i++)
            if (!Uri.IsHexDigit(line[i]))
                return false;
        return true;
    }
}
