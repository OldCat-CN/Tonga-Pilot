using System;
using System.Collections.Generic;
using System.Linq;

namespace TongaPilot.Core;

public enum ModInstallIssueKind
{
    MetadataUnavailable,
    MetadataInvalid,
    DuplicateFile,
    DuplicateIdentity,
    MissingDependency,
    DependencyVersionMismatch,
    Incompatible,
    LoadAfterViolation,
    LoadBeforeViolation
}

public enum ModInstallIssueSeverity
{
    Error,
    Risk,
    Warning
}

/// <summary>
/// One structured install-queue finding. The launcher formats these into
/// localized text; the core keeps the identities and catalog reason separate so
/// checks remain deterministic and testable without UI.
/// </summary>
public sealed record ModInstallIssue(
    ModInstallIssueKind Kind,
    ModInstallIssueSeverity Severity,
    string ModId,
    string ModTitle,
    string RelatedModId,
    string RelatedModTitle,
    LocalizedCatalogText? RelatedCatalogName,
    string VersionRange,
    string ActualVersion,
    LocalizedCatalogText? Reason);

public sealed record ModInstallQueueEntry(
    InstalledMod Mod,
    ModCatalogDetailSnapshot? Metadata);

public sealed class ModInstallValidationResult
{
    public static ModInstallValidationResult Empty { get; } = new(Array.Empty<ModInstallIssue>());

    public ModInstallValidationResult(IReadOnlyList<ModInstallIssue> issues)
    {
        Issues = issues ?? throw new ArgumentNullException(nameof(issues));
    }

    public IReadOnlyList<ModInstallIssue> Issues { get; }

    public int ErrorCount => Issues.Count(issue => issue.Severity == ModInstallIssueSeverity.Error);

    public int RiskCount => Issues.Count(issue => issue.Severity == ModInstallIssueSeverity.Risk);

    public int WarningCount => Issues.Count(issue => issue.Severity == ModInstallIssueSeverity.Warning);

    public bool HasErrors => ErrorCount > 0;

    public bool RequiresConfirmation => RiskCount > 0;
}

/// <summary>
/// Validates the exact ordered set that will be passed to Frosty. Catalog
/// metadata is authoritative only for packages with a verified catalog origin;
/// manual imports remain installable but are reported as unverified instead of
/// being treated as conflict-free.
/// </summary>
public static class ModInstallValidator
{
    public static ModInstallValidationResult Validate(IReadOnlyList<ModInstallQueueEntry> queue)
    {
        ArgumentNullException.ThrowIfNull(queue);
        if (queue.Count == 0)
            return ModInstallValidationResult.Empty;

        var issues = new List<ModInstallIssue>();
        var seenIssues = new HashSet<string>(StringComparer.Ordinal);
        var entries = queue.ToArray();

        for (var index = 0; index < entries.Length; index++)
        {
            var entry = entries[index];
            if (entry.Mod is null)
                continue;
            if (entry.Metadata is null ||
                entry.Metadata.CompatibilityVersion < ModCatalogDetailSnapshot.CurrentCompatibilityVersion)
            {
                Add(
                    ModInstallIssueKind.MetadataUnavailable,
                    ModInstallIssueSeverity.Warning,
                    entry.Mod,
                    null,
                    null,
                    string.Empty,
                    string.Empty,
                    null);
            }
        }

        for (var index = 0; index < entries.Length; index++)
        {
            var current = entries[index].Mod;
            if (current is null)
                continue;
            for (var otherIndex = index + 1; otherIndex < entries.Length; otherIndex++)
            {
                var other = entries[otherIndex].Mod;
                if (other is null)
                    continue;
                if (string.Equals(current.Name, other.Name, StringComparison.OrdinalIgnoreCase))
                {
                    Add(
                        ModInstallIssueKind.DuplicateFile,
                        ModInstallIssueSeverity.Error,
                        current,
                        other,
                        null,
                        string.Empty,
                        string.Empty,
                        null);
                }

                if (string.Equals(Identity(current), Identity(other), StringComparison.Ordinal))
                {
                    Add(
                        ModInstallIssueKind.DuplicateIdentity,
                        ModInstallIssueSeverity.Error,
                        current,
                        other,
                        null,
                        string.Empty,
                        string.Empty,
                        null);
                }
            }
        }

        var incompatiblePairs = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < entries.Length; index++)
        {
            var entry = entries[index];
            if (entry.Mod is null ||
                entry.Metadata is null ||
                entry.Metadata.CompatibilityVersion < ModCatalogDetailSnapshot.CurrentCompatibilityVersion)
            {
                continue;
            }

            foreach (var relation in entry.Metadata.Relations ?? Array.Empty<ModCatalogDetailRelation>())
            {
                if (relation is null)
                    continue;
                if (string.IsNullOrWhiteSpace(relation.ModId) ||
                    string.IsNullOrWhiteSpace(relation.ArtifactId))
                {
                    Add(
                        ModInstallIssueKind.MetadataInvalid,
                        ModInstallIssueSeverity.Warning,
                        entry.Mod,
                        null,
                        relation.Name,
                        relation.VersionRange,
                        string.Empty,
                        relation.Reason);
                    continue;
                }

                var targetIndex = FindTargetIndex(entries, relation);
                switch (relation.Kind)
                {
                    case "requires":
                        if (targetIndex < 0)
                        {
                            Add(
                                ModInstallIssueKind.MissingDependency,
                                ModInstallIssueSeverity.Risk,
                                entry.Mod,
                                null,
                                relation.Name,
                                relation.VersionRange,
                                string.Empty,
                                relation.Reason,
                                relation.ModId);
                            break;
                        }

                        ValidateRange(
                            entry.Mod,
                            entries[targetIndex],
                            relation,
                            ModInstallIssueKind.DependencyVersionMismatch,
                            ModInstallIssueSeverity.Risk);
                        break;

                    case "incompatible":
                        if (targetIndex < 0 || targetIndex == index)
                            break;
                        if (!ModVersionConstraint.TryMatch(
                                CatalogVersionOf(entries[targetIndex]),
                                relation.VersionRange,
                                out var incompatible))
                        {
                            AddInvalidRange(entry.Mod, relation);
                            break;
                        }

                        if (!incompatible)
                            break;
                        var pair = string.CompareOrdinal(entry.Mod.Id, entries[targetIndex].Mod.Id) < 0
                            ? entry.Mod.Id + "\n" + entries[targetIndex].Mod.Id
                            : entries[targetIndex].Mod.Id + "\n" + entry.Mod.Id;
                        if (incompatiblePairs.Add(pair))
                        {
                            Add(
                                ModInstallIssueKind.Incompatible,
                                ModInstallIssueSeverity.Risk,
                                entry.Mod,
                                entries[targetIndex].Mod,
                                relation.Name,
                                relation.VersionRange,
                                CatalogVersionOf(entries[targetIndex]),
                                relation.Reason);
                        }
                        break;

                    case "load-after":
                    case "load-before":
                        if (targetIndex < 0 || targetIndex == index)
                            break;
                        if (!ModVersionConstraint.TryMatch(
                                CatalogVersionOf(entries[targetIndex]),
                                relation.VersionRange,
                                out var orderApplies))
                        {
                            AddInvalidRange(entry.Mod, relation);
                            break;
                        }
                        if (!orderApplies)
                            break;
                        var violated = relation.Kind == "load-after"
                            ? targetIndex > index
                            : index > targetIndex;
                        if (violated)
                        {
                            Add(
                                relation.Kind == "load-after"
                                    ? ModInstallIssueKind.LoadAfterViolation
                                    : ModInstallIssueKind.LoadBeforeViolation,
                                ModInstallIssueSeverity.Risk,
                                entry.Mod,
                                entries[targetIndex].Mod,
                                relation.Name,
                                relation.VersionRange,
                                CatalogVersionOf(entries[targetIndex]),
                                relation.Reason);
                        }
                        break;
                }
            }
        }

        return new ModInstallValidationResult(
            issues
                .OrderBy(issue => issue.Severity switch
                {
                    ModInstallIssueSeverity.Error => 0,
                    ModInstallIssueSeverity.Risk => 1,
                    _ => 2
                })
                .ThenBy(issue => issue.Kind)
                .ThenBy(issue => issue.ModTitle, StringComparer.OrdinalIgnoreCase)
                .ThenBy(issue => issue.RelatedModTitle, StringComparer.OrdinalIgnoreCase)
                .ToArray());

        void ValidateRange(
            InstalledMod source,
            ModInstallQueueEntry targetEntry,
            ModCatalogDetailRelation relation,
            ModInstallIssueKind mismatchKind,
            ModInstallIssueSeverity severity)
        {
            var target = targetEntry.Mod;
            var actualVersion = CatalogVersionOf(targetEntry);
            if (!ModVersionConstraint.TryMatch(actualVersion, relation.VersionRange, out var matched))
            {
                AddInvalidRange(source, relation);
                return;
            }

            if (!matched)
            {
                Add(
                    mismatchKind,
                    severity,
                    source,
                    target,
                    relation.Name,
                    relation.VersionRange,
                    actualVersion,
                    relation.Reason);
            }
        }

        void AddInvalidRange(InstalledMod source, ModCatalogDetailRelation relation)
        {
            Add(
                ModInstallIssueKind.MetadataInvalid,
                ModInstallIssueSeverity.Warning,
                source,
                null,
                relation.Name,
                relation.VersionRange,
                string.Empty,
                relation.Reason);
        }

        void Add(
            ModInstallIssueKind kind,
            ModInstallIssueSeverity severity,
            InstalledMod source,
            InstalledMod? related,
            LocalizedCatalogText? relatedCatalogName,
            string versionRange,
            string actualVersion,
            LocalizedCatalogText? reason,
            string? relatedModIdOverride = null)
        {
            var relatedId = related?.Id ?? relatedModIdOverride ?? string.Empty;
            var relatedTitle = related is null ? string.Empty : TitleOf(related);
            var issue = new ModInstallIssue(
                kind,
                severity,
                source.Id,
                TitleOf(source),
                relatedId,
                relatedTitle,
                relatedCatalogName,
                versionRange ?? string.Empty,
                actualVersion ?? string.Empty,
                reason);
            var key = string.Join("\n", new[]
            {
                kind.ToString(),
                severity.ToString(),
                issue.ModId,
                issue.RelatedModId,
                issue.VersionRange,
                issue.ActualVersion,
                issue.Reason?.Chinese ?? string.Empty
            });
            if (seenIssues.Add(key))
                issues.Add(issue);
        }
    }

    private static int FindTargetIndex(
        IReadOnlyList<ModInstallQueueEntry> entries,
        ModCatalogDetailRelation relation)
    {
        for (var index = 0; index < entries.Count; index++)
        {
            var origin = entries[index].Mod?.CatalogOrigin;
            if (origin is null ||
                !string.Equals(origin.ModId, relation.ModId, StringComparison.Ordinal) ||
                !string.Equals(origin.ArtifactId, relation.ArtifactId, StringComparison.Ordinal))
            {
                continue;
            }

            return index;
        }

        return -1;
    }

    private static string CatalogVersionOf(ModInstallQueueEntry entry)
    {
        if (!string.IsNullOrWhiteSpace(entry.Metadata?.Version))
            return entry.Metadata.Version;
        if (!string.IsNullOrWhiteSpace(entry.Mod.CatalogOrigin?.Version))
            return entry.Mod.CatalogOrigin.Version;
        return ModVersionCompatibility.NormalizeOrOriginal(entry.Mod.Version);
    }

    private static string Identity(InstalledMod mod) =>
        TitleOf(mod).Trim().ToUpperInvariant() + "|" +
        (mod.Author ?? string.Empty).Trim().ToUpperInvariant();

    private static string TitleOf(InstalledMod mod) =>
        string.IsNullOrWhiteSpace(mod.Title) ? mod.Name : mod.Title;
}

/// <summary>
/// Matches catalog version constraints against local MOD versions. Supports
/// wildcard, exact version and comparison clauses, comma-separated AND groups
/// and <c>||</c> OR groups.
/// </summary>
public static class ModVersionConstraint
{
    public static bool TryMatch(string? version, string? range, out bool matched)
    {
        matched = false;
        if (string.IsNullOrWhiteSpace(range))
            return false;

        var orGroups = range.Split("||", StringSplitOptions.None);
        foreach (var orGroup in orGroups)
        {
            var clauses = orGroup.Split(',', StringSplitOptions.None);
            if (clauses.Length == 0)
                return false;
            var groupMatches = true;
            foreach (var rawClause in clauses)
            {
                var clause = rawClause.Trim();
                if (clause.Length == 0)
                    return false;
                if (!TryMatchClause(version, clause, out var clauseMatches))
                    return false;
                groupMatches &= clauseMatches;
            }

            if (groupMatches)
                matched = true;
        }

        return true;
    }

    private static bool TryMatchClause(string? version, string clause, out bool matched)
    {
        matched = false;
        if (clause == "*")
        {
            matched = true;
            return true;
        }

        var comparison = "=";
        var target = clause;
        foreach (var candidate in new[] { ">=", "<=", "!=", "==", ">", "<", "=" })
        {
            if (!clause.StartsWith(candidate, StringComparison.Ordinal))
                continue;
            comparison = candidate == "==" ? "=" : candidate;
            target = clause[candidate.Length..].Trim();
            break;
        }

        if (target.Length == 0)
            return false;
        if (target == "*")
        {
            matched = comparison is "=" or ">=" or "<=";
            return true;
        }
        if (string.IsNullOrWhiteSpace(version))
        {
            matched = false;
            return true;
        }

        var result = ModVersionCompatibility.Compare(version, target);
        matched = comparison switch
        {
            "=" => result == 0,
            "!=" => result != 0,
            ">=" => result >= 0,
            "<=" => result <= 0,
            ">" => result > 0,
            "<" => result < 0,
            _ => false
        };
        return true;
    }
}
