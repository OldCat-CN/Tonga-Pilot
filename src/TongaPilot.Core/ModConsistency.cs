using System.Security.Cryptography;
using System.Text;

namespace TongaPilot.Core;

public enum ModOrderPolicy
{
    IgnoreOrder,
    RequireSameOrder
}

public enum ModMatchKind
{
    Matched,
    Missing,
    Extra,
    VersionMismatch,
    ContentMismatch,
    OrderMismatch
}

/// <summary>
/// One loaded MOD. The package SHA-256 is the authoritative content identity;
/// title, author and version are bounded display metadata used to explain a
/// difference, never to approve a match.
/// </summary>
public sealed record ModManifestEntry(
    string Title,
    string Author,
    string Version,
    string Sha256)
{
    public const int MaxTitleLength = 160;
    public const int MaxAuthorLength = 96;
    public const int MaxVersionLength = 64;
    public const int Sha256Length = 64;

    public static ModManifestEntry Create(string? title, string? author, string? version, string? sha256)
    {
        if (!TryNormalizeSha256(sha256, out var hash))
            throw new ArgumentException("A MOD entry requires a valid SHA-256 value.", nameof(sha256));

        return new ModManifestEntry(
            SanitizeText(title, MaxTitleLength),
            SanitizeText(author, MaxAuthorLength),
            SanitizeText(version, MaxVersionLength),
            hash);
    }

    public static bool TryNormalizeSha256(string? value, out string normalized)
    {
        normalized = string.Empty;
        if (value is null || value.Length != Sha256Length)
            return false;

        var builder = new StringBuilder(Sha256Length);
        foreach (var character in value.Trim())
        {
            if (!Uri.IsHexDigit(character))
                return false;
            builder.Append(char.ToLowerInvariant(character));
        }

        if (builder.Length != Sha256Length)
            return false;
        normalized = builder.ToString();
        return true;
    }

    internal static string SanitizeText(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        var builder = new StringBuilder(Math.Min(value.Length, maxLength));
        foreach (var character in value.Trim())
        {
            if (builder.Length >= maxLength)
                break;
            builder.Append(char.IsControl(character) ? ' ' : character);
        }

        return builder.ToString().Trim();
    }

    internal bool HasValidDisplayText() =>
        Title.Length <= MaxTitleLength &&
        Author.Length <= MaxAuthorLength &&
        Version.Length <= MaxVersionLength &&
        !Title.Any(char.IsControl) &&
        !Author.Any(char.IsControl) &&
        !Version.Any(char.IsControl);
}

/// <summary>An immutable, ordered snapshot of the MODs actually loaded for one BFV session.</summary>
public sealed class ModManifest
{
    public const int MaxEntries = 256;

    private readonly ModManifestEntry[] _entries;

    private ModManifest(ModManifestEntry[] entries)
    {
        _entries = entries;
    }

    public static ModManifest Empty { get; } = new(Array.Empty<ModManifestEntry>());

    public IReadOnlyList<ModManifestEntry> Entries => _entries;

    public int Count => _entries.Length;

    public static ModManifest Create(IEnumerable<ModManifestEntry> entries)
    {
        if (!TryCreate(entries, out var manifest, out var error))
            throw new ArgumentException(error, nameof(entries));
        return manifest!;
    }

    public static bool TryCreate(
        IEnumerable<ModManifestEntry>? entries,
        out ModManifest? manifest,
        out string? error)
    {
        manifest = null;
        error = null;
        if (entries is null)
        {
            error = "A MOD manifest is required.";
            return false;
        }

        var list = new List<ModManifestEntry>();
        foreach (var entry in entries)
        {
            if (entry is null || list.Count >= MaxEntries)
            {
                error = "The MOD manifest has too many or invalid entries.";
                return false;
            }

            if (!entry.HasValidDisplayText() ||
                !ModManifestEntry.TryNormalizeSha256(entry.Sha256, out var normalized))
            {
                error = "The MOD manifest contains an invalid entry.";
                return false;
            }

            list.Add(entry with { Sha256 = normalized });
        }

        manifest = list.Count == 0 ? Empty : new ModManifest(list.ToArray());
        return true;
    }
}

public sealed record ModMatchRow(
    ModMatchKind Kind,
    ModManifestEntry? Host,
    ModManifestEntry? Local);

/// <summary>
/// Deterministic result of comparing the host's loaded manifest with the
/// member's loaded manifest. Version labels explain a mismatch; only content
/// hashes decide whether the manifests match.
/// </summary>
public sealed class ModManifestComparison
{
    public ModManifestComparison(
        bool isMatch,
        ModOrderPolicy policy,
        bool hasOrderDifference,
        IReadOnlyList<ModMatchRow> rows)
    {
        IsMatch = isMatch;
        Policy = policy;
        HasOrderDifference = hasOrderDifference;
        Rows = rows ?? throw new ArgumentNullException(nameof(rows));
    }

    public bool IsMatch { get; }
    public ModOrderPolicy Policy { get; }
    public bool HasOrderDifference { get; }
    public IReadOnlyList<ModMatchRow> Rows { get; }

    public int CountOf(ModMatchKind kind) => Rows.Count(row => row.Kind == kind);
}

public static class ModManifestComparer
{
    public static ModManifestComparison Compare(
        ModManifest host,
        ModManifest local,
        ModOrderPolicy policy = ModOrderPolicy.RequireSameOrder)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(local);
        if (policy is not (ModOrderPolicy.IgnoreOrder or ModOrderPolicy.RequireSameOrder))
            throw new ArgumentOutOfRangeException(nameof(policy));

        var hostEntries = host.Entries;
        var localEntries = local.Entries;
        var hostHashes = hostEntries.Select(entry => entry.Sha256).ToArray();
        var localHashes = localEntries.Select(entry => entry.Sha256).ToArray();
        var sameContent = hostHashes.OrderBy(value => value, StringComparer.Ordinal)
            .SequenceEqual(localHashes.OrderBy(value => value, StringComparer.Ordinal), StringComparer.Ordinal);

        var localByHash = BuildIndex(localEntries);
        var localUsed = new bool[localEntries.Count];
        var hostUsed = new bool[hostEntries.Count];
        var matchedLocalByHost = new int[hostEntries.Count];
        Array.Fill(matchedLocalByHost, -1);
        var rows = new List<(int HostIndex, ModMatchRow Row)>();
        var hostRows = new ModMatchRow?[hostEntries.Count];

        for (var hostIndex = 0; hostIndex < hostEntries.Count; hostIndex++)
        {
            if (!localByHash.TryGetValue(hostHashes[hostIndex], out var candidates))
                continue;

            while (candidates.Count > 0)
            {
                var localIndex = candidates.Dequeue();
                if (localUsed[localIndex])
                    continue;

                localUsed[localIndex] = true;
                hostUsed[hostIndex] = true;
                matchedLocalByHost[hostIndex] = localIndex;
                hostRows[hostIndex] = new ModMatchRow(
                    ModMatchKind.Matched, hostEntries[hostIndex], localEntries[localIndex]);
                break;
            }
        }

        var hostByKey = BuildUnmatchedIdentityIndex(hostEntries, hostUsed);
        var localByKey = BuildUnmatchedIdentityIndex(localEntries, localUsed);
        foreach (var pair in hostByKey)
        {
            if (!localByKey.TryGetValue(pair.Key, out var localCandidates) ||
                pair.Value.Count != 1 || localCandidates.Count != 1)
            {
                continue;
            }

            var hostIndex = pair.Value[0];
            var localIndex = localCandidates[0];
            if (hostUsed[hostIndex] || localUsed[localIndex])
                continue;

            var hostEntry = hostEntries[hostIndex];
            var localEntry = localEntries[localIndex];
            var sameVersion = string.Equals(
                hostEntry.Version.Trim(), localEntry.Version.Trim(), StringComparison.OrdinalIgnoreCase);
            hostUsed[hostIndex] = true;
            localUsed[localIndex] = true;
            hostRows[hostIndex] = new ModMatchRow(
                sameVersion ? ModMatchKind.ContentMismatch : ModMatchKind.VersionMismatch,
                hostEntry,
                localEntry);
        }

        var movedHostEntries = FindOutOfOrderHostEntries(matchedLocalByHost);
        var hasOrderDifference = movedHostEntries.Any(moved => moved);
        if (policy == ModOrderPolicy.RequireSameOrder)
        {
            for (var hostIndex = 0; hostIndex < movedHostEntries.Length; hostIndex++)
            {
                if (!movedHostEntries[hostIndex] || hostRows[hostIndex] is null)
                    continue;
                hostRows[hostIndex] = hostRows[hostIndex]! with { Kind = ModMatchKind.OrderMismatch };
            }
        }

        for (var hostIndex = 0; hostIndex < hostEntries.Count; hostIndex++)
        {
            var row = hostRows[hostIndex] ??
                      new ModMatchRow(ModMatchKind.Missing, hostEntries[hostIndex], null);
            rows.Add((hostIndex, row));
        }

        for (var localIndex = 0; localIndex < localEntries.Count; localIndex++)
        {
            if (!localUsed[localIndex])
                rows.Add((int.MaxValue, new ModMatchRow(ModMatchKind.Extra, null, localEntries[localIndex])));
        }

        var orderedRows = rows
            .OrderBy(item => item.HostIndex)
            .ThenBy(item => item.Row.Local?.Sha256, StringComparer.Ordinal)
            .Select(item => item.Row)
            .ToArray();
        var isMatch = sameContent &&
                      (policy == ModOrderPolicy.IgnoreOrder || !hasOrderDifference);
        return new ModManifestComparison(isMatch, policy, hasOrderDifference, orderedRows);
    }

    private static bool[] FindOutOfOrderHostEntries(int[] matchedLocalByHost)
    {
        var hostIndices = new List<int>();
        var localSequence = new List<int>();
        for (var hostIndex = 0; hostIndex < matchedLocalByHost.Length; hostIndex++)
        {
            if (matchedLocalByHost[hostIndex] < 0)
                continue;
            hostIndices.Add(hostIndex);
            localSequence.Add(matchedLocalByHost[hostIndex]);
        }

        var moved = new bool[matchedLocalByHost.Length];
        if (localSequence.Count < 2)
            return moved;

        // A longest increasing subsequence is the largest subset already in
        // host order. Only the remaining matched entries are out of order, so
        // a simple swap reports one moved entry rather than every shifted slot.
        var tails = new int[localSequence.Count];
        var previous = new int[localSequence.Count];
        Array.Fill(previous, -1);
        var length = 0;
        for (var index = 0; index < localSequence.Count; index++)
        {
            var low = 0;
            var high = length;
            while (low < high)
            {
                var middle = (low + high) / 2;
                if (localSequence[tails[middle]] < localSequence[index])
                    low = middle + 1;
                else
                    high = middle;
            }

            if (low > 0)
                previous[index] = tails[low - 1];
            tails[low] = index;
            if (low == length)
                length++;
        }

        var inOrder = new bool[localSequence.Count];
        for (var index = tails[length - 1]; index >= 0; index = previous[index])
            inOrder[index] = true;
        for (var index = 0; index < localSequence.Count; index++)
        {
            if (!inOrder[index])
                moved[hostIndices[index]] = true;
        }

        return moved;
    }

    private static Dictionary<string, Queue<int>> BuildIndex(IReadOnlyList<ModManifestEntry> entries)
    {
        var index = new Dictionary<string, Queue<int>>(StringComparer.Ordinal);
        for (var entryIndex = 0; entryIndex < entries.Count; entryIndex++)
        {
            var hash = entries[entryIndex].Sha256;
            if (!index.TryGetValue(hash, out var queue))
            {
                queue = new Queue<int>();
                index[hash] = queue;
            }

            queue.Enqueue(entryIndex);
        }

        return index;
    }

    private static Dictionary<string, List<int>> BuildUnmatchedIdentityIndex(
        IReadOnlyList<ModManifestEntry> entries,
        bool[] used)
    {
        var index = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (var entryIndex = 0; entryIndex < entries.Count; entryIndex++)
        {
            if (used[entryIndex])
                continue;

            var key = BuildIdentityKey(entries[entryIndex]);
            if (key is null)
                continue;
            if (!index.TryGetValue(key, out var list))
            {
                list = new List<int>();
                index[key] = list;
            }

            list.Add(entryIndex);
        }

        return index;
    }

    private static string? BuildIdentityKey(ModManifestEntry entry)
    {
        var title = NormalizeIdentity(entry.Title);
        if (title.Length == 0)
            return null;
        return NormalizeIdentity(entry.Author) + "\u001f" + title;
    }

    private static string NormalizeIdentity(string value) =>
        value.Trim().Normalize(NormalizationForm.FormKC).ToUpperInvariant();
}

public static class ModManifestDigest
{
    /// <summary>
    /// Order-independent content digest over the sorted, full SHA-256 values.
    /// It is a correlation value, not a signature or authentication mechanism.
    /// </summary>
    public static string ComputeUnordered(ModManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes("TongaPilot-ModManifest-v1\n"));
        foreach (var entry in manifest.Entries
                     .Select(item => item.Sha256)
                     .OrderBy(value => value, StringComparer.Ordinal))
        {
            hash.AppendData(Encoding.ASCII.GetBytes(entry));
            hash.AppendData(new byte[] { (byte)'\n' });
        }

        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }
}
