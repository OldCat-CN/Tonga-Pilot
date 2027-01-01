using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace TongaPilot.Core;

/// <summary>
/// One dependency edge captured with the catalog entry that produced a local
/// FBMod package. The snapshot is display data only and never grants install
/// or launch authority.
/// </summary>
public sealed record ModCatalogDetailDependency(
    string Kind,
    LocalizedCatalogText Name,
    string VersionRange,
    LocalizedCatalogText? Reason = null);

/// <summary>
/// One structured dependency, incompatibility or load-order edge from the exact
/// catalog artifact. Unlike <see cref="ModCatalogDetailDependency"/> this keeps
/// the target mod/artifact identity needed by install-time validation.
/// </summary>
public sealed record ModCatalogDetailRelation(
    string Kind,
    string ModId,
    string ArtifactId,
    string VersionRange,
    LocalizedCatalogText Name,
    LocalizedCatalogText? Reason = null);

/// <summary>
/// Immutable, localized catalog information for one exact artifact. It is
/// stored beside the verified package so the detail dialog keeps describing the
/// version that was actually downloaded even after the catalog advances.
/// </summary>
public sealed record ModCatalogDetailSnapshot(
    string ModId,
    string ArtifactId,
    string Version,
    string Revision,
    LocalizedCatalogText Name,
    LocalizedCatalogText Summary,
    LocalizedCatalogText Description,
    string CategoryId,
    LocalizedCatalogText Category,
    IReadOnlyList<string> Tags,
    IReadOnlyList<string> Authors,
    string SourceUrl,
    DateTimeOffset UpdatedAtUtc,
    DateTimeOffset? PublishedAtUtc,
    string? Channel,
    string? Maturity,
    string FileName,
    long Size,
    string Sha256,
    IReadOnlyList<ModCatalogDetailDependency> Dependencies)
{
    public const int CurrentCompatibilityVersion = 1;

    /// <summary>
    /// Zero means a snapshot written before structured compatibility relations
    /// were stored. Such snapshots remain displayable but cannot prove that an
    /// install queue has no conflicts or unmet dependencies.
    /// </summary>
    public int CompatibilityVersion { get; init; }

    public IReadOnlyList<ModCatalogDetailRelation> Relations { get; init; } =
        Array.Empty<ModCatalogDetailRelation>();

    public static ModCatalogDetailSnapshot Create(
        ModCatalogSnapshot snapshot,
        ModCatalogMod mod,
        ModCatalogArtifact artifact)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(mod);
        ArgumentNullException.ThrowIfNull(artifact);
        if (!snapshot.Mods.Any(candidate => string.Equals(candidate.Id, mod.Id, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException("The catalog entry is not part of this snapshot.");
        }

        var category = snapshot.Categories.FirstOrDefault(item =>
            string.Equals(item.Id, mod.Category, StringComparison.Ordinal));
        var dependencies = new List<ModCatalogDetailDependency>();
        AddDependencies(dependencies, snapshot, artifact.Requires, "requires");
        AddDependencies(dependencies, snapshot, artifact.Recommends, "recommends");
        foreach (var incompatible in artifact.Incompatible)
        {
            dependencies.Add(new ModCatalogDetailDependency(
                "incompatible",
                ResolveName(snapshot, incompatible.ModId, incompatible.ArtifactId),
                incompatible.VersionRange,
                incompatible.Reason));
        }

        var relations = new List<ModCatalogDetailRelation>();
        AddRelations(relations, snapshot, artifact.Requires, "requires");
        AddRelations(relations, snapshot, artifact.Recommends, "recommends");
        foreach (var incompatible in artifact.Incompatible)
        {
            relations.Add(new ModCatalogDetailRelation(
                "incompatible",
                incompatible.ModId,
                incompatible.ArtifactId,
                incompatible.VersionRange,
                ResolveName(snapshot, incompatible.ModId, incompatible.ArtifactId),
                incompatible.Reason));
        }
        AddRelations(relations, snapshot, artifact.LoadAfter, "load-after");
        AddRelations(relations, snapshot, artifact.LoadBefore, "load-before");

        return new ModCatalogDetailSnapshot(
            mod.Id,
            artifact.Id,
            mod.Version,
            snapshot.Revision,
            mod.Name,
            mod.Summary,
            mod.Description,
            mod.Category,
            category?.Name ?? new LocalizedCatalogText(mod.Category, mod.Category),
            mod.Tags.ToArray(),
            mod.Authors.ToArray(),
            mod.SourceUrl,
            mod.UpdatedAtUtc,
            mod.PublishedAtUtc,
            mod.Channel,
            mod.Maturity,
            artifact.FileName,
            artifact.Size,
            artifact.Sha256,
            dependencies.ToArray())
        {
            CompatibilityVersion = CurrentCompatibilityVersion,
            Relations = relations.ToArray()
        };
    }

    private static void AddDependencies(
        ICollection<ModCatalogDetailDependency> target,
        ModCatalogSnapshot snapshot,
        IReadOnlyList<ModCatalogReference> references,
        string kind)
    {
        foreach (var reference in references)
        {
            target.Add(new ModCatalogDetailDependency(
                kind,
                ResolveName(snapshot, reference.ModId, reference.ArtifactId),
                reference.VersionRange));
        }
    }

    private static void AddRelations(
        ICollection<ModCatalogDetailRelation> target,
        ModCatalogSnapshot snapshot,
        IReadOnlyList<ModCatalogReference> references,
        string kind)
    {
        foreach (var reference in references)
        {
            target.Add(new ModCatalogDetailRelation(
                kind,
                reference.ModId,
                reference.ArtifactId,
                reference.VersionRange,
                ResolveName(snapshot, reference.ModId, reference.ArtifactId)));
        }
    }

    private static LocalizedCatalogText ResolveName(
        ModCatalogSnapshot snapshot,
        string modId,
        string artifactId)
    {
        var target = snapshot.Mods.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, modId, StringComparison.Ordinal));
        return target?.Name ?? new LocalizedCatalogText(
            modId + "/" + artifactId,
            modId + "/" + artifactId);
    }
}

/// <summary>
/// Chooses the title shown in MOD management. Catalog metadata is supplied only
/// after exact source and package validation by the caller; otherwise the
/// verified package title is the fallback.
/// </summary>
public static class ModTitleResolver
{
    public static string Resolve(InstalledMod mod, ModCatalogDetailSnapshot? catalogDetail)
        => Resolve(catalogDetail, mod.Title, mod.Name);

    public static string Resolve(
        ModCatalogDetailSnapshot? catalogDetail,
        params string?[] fallbackTitles)
    {
        var catalogTitle = catalogDetail?.Name.Resolve(LauncherLocalization.CurrentLanguage);
        if (!string.IsNullOrWhiteSpace(catalogTitle))
            return catalogTitle.Trim();
        if (fallbackTitles is not null)
        {
            foreach (var title in fallbackTitles)
            {
                if (!string.IsNullOrWhiteSpace(title))
                    return title.Trim();
            }
        }

        return string.Empty;
    }
}

/// <summary>
/// Content-addressed storage for exact-version catalog detail snapshots.
/// Files are named by the verified package SHA-256; a malformed or mismatched
/// file is treated as a cache miss.
/// </summary>
public static class ModCatalogDetailStore
{
    public const int CurrentSchemaVersion = 1;
    public const int MaximumSnapshotBytes = 256 * 1024;

    public static string? PathFor(string directory, string? sha256)
    {
        if (string.IsNullOrWhiteSpace(directory) || !IsSha256(sha256))
            return null;
        return Path.Combine(directory, sha256!.ToLowerInvariant() + ".json");
    }

    public static bool TrySave(string directory, ModCatalogDetailSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var path = PathFor(directory, snapshot.Sha256);
        if (path is null || !IsValid(snapshot))
            return false;
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(directory);
            var document = new DetailDocument
            {
                SchemaVersion = CurrentSchemaVersion,
                Snapshot = snapshot
            };
            File.WriteAllText(
                temporary,
                JsonSerializer.Serialize(document, JsonHelpers.PrettyOptions) + Environment.NewLine,
                new UTF8Encoding(false));
            File.Move(temporary, path, overwrite: true);
            return true;
        }
        catch
        {
            try
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
            catch
            {
                // Cache cleanup is best effort.
            }

            return false;
        }
    }

    public static ModCatalogDetailSnapshot? TryLoad(string directory, string? sha256)
    {
        var path = PathFor(directory, sha256);
        if (path is null)
            return null;
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length <= 0 || file.Length > MaximumSnapshotBytes)
                return null;
            var document = JsonSerializer.Deserialize<DetailDocument>(
                File.ReadAllText(path, Encoding.UTF8), JsonHelpers.PrettyOptions);
            if (document?.Snapshot is not { } snapshot ||
                document.SchemaVersion != CurrentSchemaVersion ||
                !IsValid(snapshot) ||
                !string.Equals(snapshot.Sha256, sha256, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return snapshot;
        }
        catch
        {
            return null;
        }
    }

    public static bool MatchesOrigin(ModCatalogOrigin? origin, ModCatalogDetailSnapshot? snapshot)
    {
        if (origin is null || snapshot is null)
            return false;
        return string.Equals(origin.ModId, snapshot.ModId, StringComparison.Ordinal) &&
               string.Equals(origin.ArtifactId, snapshot.ArtifactId, StringComparison.Ordinal) &&
               string.Equals(origin.Version, snapshot.Version, StringComparison.Ordinal) &&
               string.Equals(origin.SnapshotRevision, snapshot.Revision, StringComparison.Ordinal) &&
               string.Equals(origin.ArtifactSha256, snapshot.Sha256, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsValid(ModCatalogDetailSnapshot snapshot) =>
        !string.IsNullOrWhiteSpace(snapshot.ModId) &&
        !string.IsNullOrWhiteSpace(snapshot.ArtifactId) &&
        !string.IsNullOrWhiteSpace(snapshot.Version) &&
        !string.IsNullOrWhiteSpace(snapshot.Revision) &&
        !string.IsNullOrWhiteSpace(snapshot.FileName) &&
        snapshot.Size > 0 &&
        IsSha256(snapshot.Sha256) &&
        snapshot.Name is not null &&
        snapshot.Summary is not null &&
        snapshot.Description is not null &&
        snapshot.Category is not null &&
        snapshot.Tags is not null &&
        snapshot.Authors is not null &&
        snapshot.Dependencies is not null &&
        snapshot.Relations is not null &&
        snapshot.CompatibilityVersion >= 0 &&
        snapshot.CompatibilityVersion <= ModCatalogDetailSnapshot.CurrentCompatibilityVersion;

    private static bool IsSha256(string? value) =>
        value is { Length: 64 } && value.All(Uri.IsHexDigit);

    private sealed class DetailDocument
    {
        public int SchemaVersion { get; set; }
        public ModCatalogDetailSnapshot? Snapshot { get; set; }
    }
}
