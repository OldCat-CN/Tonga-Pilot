using TongaPilot.Core;

namespace TongaPilot.Application.Presentation;

/// <summary>
/// Client-side ordering for the read-only MOD catalog list. Release groups are
/// ordered by their newest declared timestamp; within one release, explicit
/// loadAfter/loadBefore constraints win, then defaultOrder and the display title.
/// </summary>
public static class ModCatalogOrdering
{
    public static IReadOnlyList<T> OrderByRelease<T>(
        IEnumerable<T> items,
        Func<T, string?> releaseTagOf,
        Func<T, DateTimeOffset> sortTimeOf,
        Func<T, string> modIdOf,
        Func<T, string> artifactIdOf,
        Func<T, ModCatalogArtifact> artifactOf,
        Func<T, string> titleOf)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(releaseTagOf);
        ArgumentNullException.ThrowIfNull(sortTimeOf);
        ArgumentNullException.ThrowIfNull(modIdOf);
        ArgumentNullException.ThrowIfNull(artifactIdOf);
        ArgumentNullException.ThrowIfNull(artifactOf);
        ArgumentNullException.ThrowIfNull(titleOf);

        return items
            .GroupBy(
                item =>
                {
                    var tag = releaseTagOf(item);
                    return string.IsNullOrEmpty(tag)
                        ? "\0" + modIdOf(item) + ":" + artifactIdOf(item)
                        : tag;
                },
                StringComparer.Ordinal)
            .Select(group => new
            {
                IsRelease = !group.Key.StartsWith('\0'),
                group.Key,
                Time = group.Max(sortTimeOf),
                Items = OrderWithinGroup(
                    group.ToList(), modIdOf, artifactIdOf, artifactOf, titleOf)
            })
            .OrderByDescending(group => group.Time)
            .ThenByDescending(group => group.IsRelease)
            .ThenBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
            .SelectMany(group => group.Items)
            .ToList();
    }

    private static IReadOnlyList<T> OrderWithinGroup<T>(
        IReadOnlyList<T> items,
        Func<T, string> modIdOf,
        Func<T, string> artifactIdOf,
        Func<T, ModCatalogArtifact> artifactOf,
        Func<T, string> titleOf)
    {
        if (items.Count <= 1)
            return items;

        var byArtifact = new Dictionary<(string ModId, string ArtifactId), int>();
        for (var index = 0; index < items.Count; index++)
            byArtifact[(modIdOf(items[index]), artifactIdOf(items[index]))] = index;

        var outgoing = Enumerable.Range(0, items.Count).Select(_ => new HashSet<int>()).ToArray();
        var indegree = new int[items.Count];
        for (var index = 0; index < items.Count; index++)
        {
            var artifact = artifactOf(items[index]);
            foreach (var reference in artifact.LoadAfter)
            {
                if (byArtifact.TryGetValue((reference.ModId, reference.ArtifactId), out var target))
                    AddEdge(target, index);
            }

            foreach (var reference in artifact.LoadBefore)
            {
                if (byArtifact.TryGetValue((reference.ModId, reference.ArtifactId), out var target))
                    AddEdge(index, target);
            }
        }

        var remaining = new HashSet<int>(Enumerable.Range(0, items.Count));
        var ordered = new List<T>(items.Count);
        while (remaining.Count > 0)
        {
            var pick = PickNext(remaining.Where(index => indegree[index] == 0));
            if (pick < 0)
                pick = PickNext(remaining);
            remaining.Remove(pick);
            ordered.Add(items[pick]);
            foreach (var target in outgoing[pick])
                indegree[target]--;
        }

        return ordered;

        void AddEdge(int from, int to)
        {
            if (outgoing[from].Add(to))
                indegree[to]++;
        }

        int PickNext(IEnumerable<int> candidates) =>
            candidates
                .OrderBy(index => artifactOf(items[index]).DefaultOrder)
                .ThenBy(index => titleOf(items[index]), StringComparer.OrdinalIgnoreCase)
                .ThenBy(index => modIdOf(items[index]), StringComparer.Ordinal)
                .ThenBy(index => artifactIdOf(items[index]), StringComparer.Ordinal)
                .DefaultIfEmpty(-1)
                .First();
    }
}
