using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TongaPilot.Core;

namespace TongaPilot.Application.Services;

/// <summary>
/// Resolves exact-version catalog details for local plugins that entered the
/// library through a verified catalog download. A manual import has no origin
/// and therefore never receives a detail snapshot.
/// </summary>
public sealed class ModCatalogDetailService
{
    private readonly AppPaths _paths;

    public ModCatalogDetailService(AppPaths paths)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
    }

    public ModCatalogDetailSnapshot? Find(InstalledMod mod)
    {
        ArgumentNullException.ThrowIfNull(mod);
        var origin = mod.CatalogOrigin;
        if (origin is null ||
            !string.Equals(origin.ArtifactSha256, mod.Sha256, StringComparison.OrdinalIgnoreCase) ||
            mod.Size <= 0)
        {
            return null;
        }

        var snapshot = ModCatalogDetailStore.TryLoad(
            _paths.ModCatalogDetailsDirectory, origin.ArtifactSha256);
        if (snapshot is null || !ModCatalogDetailStore.MatchesOrigin(origin, snapshot))
        {
            snapshot = TryRebuildFromMatchingCache(origin);
        }
        else if (snapshot.CompatibilityVersion < ModCatalogDetailSnapshot.CurrentCompatibilityVersion)
        {
            // Older display-only snapshots can be upgraded from the exact
            // matching catalog revision so install-time validation has its
            // structured dependency and load-order edges.
            var upgraded = TryRebuildFromMatchingCache(origin);
            if (ModCatalogDetailStore.MatchesOrigin(origin, upgraded))
                snapshot = upgraded;
        }
        if (!ModCatalogDetailStore.MatchesOrigin(origin, snapshot) ||
            snapshot is null ||
            snapshot.Size != mod.Size ||
            !string.Equals(snapshot.Sha256, mod.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return snapshot;
    }

    public PluginDetailsPresentation? CreatePresentation(InstalledMod mod)
    {
        var detail = Find(mod);
        return detail is null ? null : CreatePresentation(mod, detail);
    }

    public PluginDetailsPresentation CreatePresentation(
        InstalledMod mod,
        ModCatalogDetailSnapshot detail)
    {
        ArgumentNullException.ThrowIfNull(mod);
        ArgumentNullException.ThrowIfNull(detail);
        var language = LauncherLocalization.CurrentLanguage;
        var author = detail.Authors.Count > 0
            ? string.Join(", ", detail.Authors)
            : mod.Author;
        var category = detail.Category.Resolve(language);
        var updatedDate = detail.UpdatedAtUtc.ToLocalTime()
            .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var updated = LauncherLocalization.F("更新于 {0}", updatedDate);
        var meta = string.Join(" · ", new[]
        {
            category,
            string.IsNullOrWhiteSpace(author) ? string.Empty : LauncherLocalization.F("作者：{0}", author),
            updated
        }.Where(value => !string.IsNullOrWhiteSpace(value)));

        var stateText = !mod.Installed
            ? LauncherLocalization.T("尚未安装")
            : mod.Enabled
                ? LauncherLocalization.T("已启用 · 已安装")
                : LauncherLocalization.T("未启用");
        var stateKind = mod.Installed && mod.Enabled
            ? UserMessageKind.Success
            : UserMessageKind.Information;

        var badges = new List<PluginDetailBadge>
        {
            new(LauncherLocalization.T("插件库"), UserMessageKind.Information)
        };
        if (!string.IsNullOrWhiteSpace(detail.Channel))
        {
            badges.Add(new PluginDetailBadge(
                ResolveChannelLabel(detail.Channel),
                string.Equals(detail.Channel, "stable", StringComparison.OrdinalIgnoreCase)
                    ? UserMessageKind.Success
                    : UserMessageKind.Warning));
        }
        if (!string.IsNullOrWhiteSpace(detail.Maturity))
        {
            badges.Add(new PluginDetailBadge(
                ResolveMaturityLabel(detail.Maturity),
                detail.Maturity is "stable" or "tested"
                    ? UserMessageKind.Success
                    : detail.Maturity == "experimental"
                        ? UserMessageKind.Warning
                        : UserMessageKind.Information));
        }

        var dependencies = new List<PluginDetailDependency>();
        foreach (var dependency in detail.Dependencies)
        {
            var label = dependency.Kind switch
            {
                "requires" => LauncherLocalization.T("安装前需要"),
                "recommends" => LauncherLocalization.T("建议搭配"),
                "incompatible" => LauncherLocalization.T("不兼容"),
                _ => dependency.Kind
            };
            var value = dependency.Name.Resolve(language);
            if (!string.IsNullOrWhiteSpace(dependency.VersionRange))
                value += " · " + dependency.VersionRange;
            dependencies.Add(new PluginDetailDependency(
                label,
                value,
                dependency.Reason?.Resolve(language) ?? string.Empty));
        }

        var facts = new List<PluginDetailFact>
        {
            new(LauncherLocalization.T("版本"), detail.Version),
            new(LauncherLocalization.T("大小"), FormatBytes(detail.Size)),
            new(LauncherLocalization.T("文件"), detail.FileName, Monospace: true),
            new(LauncherLocalization.T("SHA-256"), ShortHash(detail.Sha256), Monospace: true)
        };

        return new PluginDetailsPresentation(
            detail.Name.Resolve(language),
            detail.Summary.Resolve(language),
            detail.Description.Resolve(language),
            meta,
            stateText,
            stateKind,
            LauncherLocalization.F("版本 {0}", detail.Version),
            badges,
            detail.Tags.Where(value => !string.IsNullOrWhiteSpace(value)).ToArray(),
            dependencies,
            LauncherLocalization.T("仅安装时检查；下载不会自动带入依赖。"),
            LauncherLocalization.T("插件库快照"),
            detail.Version,
            LauncherLocalization.T("与当前制品一致"),
            facts,
            detail.SourceUrl,
            ModIconCache.ResolvePath(_paths.ModIconsDirectory, mod.IconHash),
            updatedDate);
    }

    private ModCatalogDetailSnapshot? TryRebuildFromMatchingCache(ModCatalogOrigin origin)
    {
        var cache = ModCatalogCache.TryLoad(_paths.ModCatalogCachePath);
        if (cache is null ||
            !string.Equals(cache.Snapshot.Revision, origin.SnapshotRevision, StringComparison.Ordinal))
        {
            return null;
        }

        var catalogMod = cache.Snapshot.Mods.FirstOrDefault(mod =>
            string.Equals(mod.Id, origin.ModId, StringComparison.Ordinal));
        var artifact = catalogMod?.Artifacts.FirstOrDefault(item =>
            string.Equals(item.Id, origin.ArtifactId, StringComparison.Ordinal) &&
            string.Equals(item.Sha256, origin.ArtifactSha256, StringComparison.OrdinalIgnoreCase));
        if (catalogMod is null || artifact is null)
            return null;
        var snapshot = ModCatalogDetailSnapshot.Create(cache.Snapshot, catalogMod, artifact);
        _ = ModCatalogDetailStore.TrySave(_paths.ModCatalogDetailsDirectory, snapshot);
        return snapshot;
    }

    public static string ResolveChannelLabel(string? channel) => channel switch
    {
        "stable" => LauncherLocalization.T("稳定版"),
        "beta" => "BETA",
        null or "" => LauncherLocalization.T("未声明"),
        _ => channel
    };

    public static string ResolveMaturityLabel(string? maturity) => maturity switch
    {
        "experimental" => LauncherLocalization.T("实验性"),
        "tested" => LauncherLocalization.T("已测试"),
        "stable" => LauncherLocalization.T("稳定版"),
        null or "" => LauncherLocalization.T("未声明"),
        _ => maturity
    };

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024)
            return bytes.ToString(CultureInfo.InvariantCulture) + " B";
        var kib = bytes / 1024d;
        if (kib < 1024d)
            return kib.ToString("0.#", CultureInfo.InvariantCulture) + " KB";
        var mib = kib / 1024d;
        if (mib < 1024)
            return mib.ToString("0.0", CultureInfo.InvariantCulture) + " MB";
        return (mib / 1024d).ToString("0.00", CultureInfo.InvariantCulture) + " GB";
    }

    private static string ShortHash(string value) =>
        value.Length > 17 ? value[..8] + "…" + value[^7..] : value;
}
