using TongaPilot.Core;

namespace TongaPilot.Application.Services;

public enum AppliedModSourceKind
{
    LoadedThisSession,
    ActiveBuildFallback,
    Unknown
}

public enum AppliedModEntryOrigin
{
    LocalApplied,
    HostManifest
}

/// <summary>
/// Immutable display projection of one ordered MOD entry. It never grants
/// install, enable or launch authority.
/// </summary>
public sealed record AppliedModEntry(
    int Order,
    string Title,
    string Author,
    string Version,
    string Category,
    string Sha256,
    string IconHash,
    string? IconPath,
    string? LocalModId,
    AppliedModEntryOrigin Origin);

public sealed record AppliedModListSnapshot(
    AppliedModSourceKind SourceKind,
    bool IsKnown,
    IReadOnlyList<AppliedModEntry> Entries,
    DateTimeOffset CapturedUtc);

/// <summary>
/// The latest member-side LAN comparison used by the standalone MOD list page.
/// It is an in-memory navigation projection, not a saved verification result.
/// </summary>
public sealed record LanModListRequest(
    string RoomId,
    string RoomLabel,
    LanModCheckStatus Status,
    ModManifestComparison? Comparison,
    ModOrderPolicy Policy,
    DateTimeOffset CapturedUtc,
    string? Error = null);

public sealed class ModViewNavigationState
{
    private readonly object _gate = new();
    private LanModListRequest? _lanModList;

    public LanModListRequest? CurrentLanModList
    {
        get
        {
            lock (_gate)
                return _lanModList;
        }
    }

    public void SetLanModList(LanModListRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
            _lanModList = request;
    }

    public void ClearLanModList(string? roomId = null)
    {
        lock (_gate)
        {
            if (string.IsNullOrWhiteSpace(roomId) || _lanModList is null ||
                string.Equals(_lanModList.RoomId, roomId, StringComparison.OrdinalIgnoreCase))
            {
                _lanModList = null;
            }
        }
    }
}

/// <summary>
/// Read-only projections for the applied MOD pages. Sources are the memory-only
/// launch snapshot, a validated active build, and existing LAN manifest
/// comparisons. No method writes MOD configuration or game files.
/// </summary>
public sealed class ModReadOnlyViewService
{
    private readonly AppPaths _paths;
    private readonly ModManagerService _mods;
    private readonly ModBuildService _builder;
    private readonly ModLaunchSession _launch;
    private readonly ModCatalogDetailService _details;

    public ModReadOnlyViewService(
        AppPaths paths,
        ModManagerService mods,
        ModBuildService builder,
        ModLaunchSession launch)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _mods = mods ?? throw new ArgumentNullException(nameof(mods));
        _builder = builder ?? throw new ArgumentNullException(nameof(builder));
        _launch = launch ?? throw new ArgumentNullException(nameof(launch));
        _details = new ModCatalogDetailService(paths);
    }

    public AppliedModListSnapshot GetAppliedMods(bool allowActiveBuildFallback)
    {
        var localByHash = SnapshotLocalMods();
        if (_launch.IsKnown && _launch.Current is { } current)
        {
            var entries = new List<AppliedModEntry>(current.Entries.Count);
            for (var index = 0; index < current.Entries.Count; index++)
            {
                entries.Add(DescribeEntry(current.Entries[index], index + 1,
                    AppliedModEntryOrigin.LocalApplied, localByHash));
            }

            return new AppliedModListSnapshot(
                AppliedModSourceKind.LoadedThisSession,
                IsKnown: true,
                entries,
                DateTimeOffset.UtcNow);
        }

        if (allowActiveBuildFallback && _builder.GetActiveBuildInfo() is { } active)
        {
            var entries = new List<AppliedModEntry>(active.Mods.Count);
            for (var index = 0; index < active.Mods.Count; index++)
            {
                var mod = active.Mods[index];
                localByHash.TryGetValue(mod.Sha256, out var local);
                var iconHash = string.IsNullOrWhiteSpace(local?.IconHash) ? mod.IconHash : local.IconHash;
                entries.Add(new AppliedModEntry(
                    index + 1,
                    ResolveTitle(local, mod.Title, mod.Name, local?.Title, local?.Name,
                        LauncherLocalization.T("未命名 MOD")),
                    FirstNonEmpty(mod.Author, local?.Author, LauncherLocalization.T("未知作者")),
                    FirstNonEmpty(mod.Version, local?.Version, LauncherLocalization.T("未声明")),
                    FirstNonEmpty(mod.Category, local?.Category, LauncherLocalization.T("未分类")),
                    mod.Sha256,
                    iconHash,
                    ModIconCache.ResolvePath(_paths.ModIconsDirectory, iconHash),
                    local?.Id,
                    AppliedModEntryOrigin.LocalApplied));
            }

            return new AppliedModListSnapshot(
                AppliedModSourceKind.ActiveBuildFallback,
                IsKnown: true,
                entries,
                DateTimeOffset.UtcNow);
        }

        return new AppliedModListSnapshot(
            AppliedModSourceKind.Unknown,
            IsKnown: false,
            Array.Empty<AppliedModEntry>(),
            DateTimeOffset.UtcNow);
    }

    public AppliedModEntry DescribeEntry(
        ModManifestEntry entry,
        int order,
        AppliedModEntryOrigin origin)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return DescribeEntry(entry, order, origin, SnapshotLocalMods());
    }

    /// <summary>
    /// Resolves the display title for a manifest or installed-list row. A local
    /// catalog snapshot is used only when it is still verified for the exact
    /// package hash; all other rows keep their original manifest/package title.
    /// </summary>
    public string ResolveListTitle(string sha256, string? fallbackTitle)
    {
        var local = FindLocalMod(sha256);
        return ResolveTitle(local, fallbackTitle, local?.Title, local?.Name,
            LauncherLocalization.T("未命名 MOD"));
    }

    /// <summary>
    /// Resolves a read-only detail card for one entry. Verified local catalog
    /// details are used only when the complete SHA-256 matches. Every other
    /// entry receives an explicit basic-information presentation.
    /// </summary>
    public PluginDetailsPresentation CreateDetails(AppliedModEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var local = FindLocalMod(entry.Sha256);
        var full = local is null ? null : _details.CreatePresentation(local);
        var isHost = entry.Origin == AppliedModEntryOrigin.HostManifest;
        if (full is not null)
        {
            var badges = full.Badges
                .Concat(new[]
                {
                    new PluginDetailBadge(LauncherLocalization.T("只读"), UserMessageKind.Information),
                    new PluginDetailBadge(
                        isHost ? LauncherLocalization.T("本机同内容详情") : LauncherLocalization.T("本机已验证详情"),
                        UserMessageKind.Success)
                })
                .ToArray();
            return full with
            {
                StateText = isHost ? LauncherLocalization.T("房主清单") : LauncherLocalization.T("已加载"),
                StateKind = UserMessageKind.Information,
                Badges = badges,
                SourceMatchText = isHost
                    ? LauncherLocalization.T("按完整 SHA-256 匹配")
                    : LauncherLocalization.T("与当前制品一致")
            };
        }

        var state = isHost ? LauncherLocalization.T("房主清单") : LauncherLocalization.T("已加载");
        var description = isHost
            ? LauncherLocalization.T("房主 MOD 清单只包含标题、作者、版本、完整 SHA-256 和加载顺序，没有简介或图标。当前设备未找到内容哈希相同的 MOD，因此只能显示基础信息。")
            : LauncherLocalization.T("当前设备没有该 MOD 对应的已验证模组库详情快照，因此只能显示基础信息。本页不会联网补全或修改安装。");
        var facts = new List<PluginDetailFact>
        {
            new(LauncherLocalization.T("版本"), entry.Version),
            new(LauncherLocalization.T("大小"), "—"),
            new(LauncherLocalization.T("文件"), "—"),
            new(LauncherLocalization.T("SHA-256"), entry.Sha256, Monospace: true)
        };
        return new PluginDetailsPresentation(
            entry.Title,
            isHost
                ? LauncherLocalization.T("房主清单中的 MOD")
                : LauncherLocalization.T("本次启动加载的 MOD"),
            description,
            string.Join(" · ", new[]
            {
                entry.Category,
                LauncherLocalization.F("作者：{0}", entry.Author),
                LauncherLocalization.F("版本 {0}", entry.Version)
            }),
            state,
            UserMessageKind.Information,
            LauncherLocalization.F("版本 {0}", entry.Version),
            new[]
            {
                new PluginDetailBadge(
                    isHost ? LauncherLocalization.T("房主清单") : LauncherLocalization.T("本机加载快照"),
                    UserMessageKind.Information),
                new PluginDetailBadge(LauncherLocalization.T("仅基础信息"), UserMessageKind.Warning),
                new PluginDetailBadge(LauncherLocalization.T("只读"), UserMessageKind.Information)
            },
            Array.Empty<string>(),
            Array.Empty<PluginDetailDependency>(),
            isHost
                ? LauncherLocalization.T("房主清单仅提供标题、作者、版本、完整 SHA-256 和加载顺序。")
                : LauncherLocalization.T("没有可用的模组库详情快照时，不会联网补全简介、图标或依赖信息。"),
            isHost ? LauncherLocalization.T("房主 MOD 清单") : LauncherLocalization.T("本机加载快照"),
            entry.Version,
            LauncherLocalization.T("仅身份信息"),
            facts,
            string.Empty,
            entry.IconPath,
            "—");
    }

    private AppliedModEntry DescribeEntry(
        ModManifestEntry entry,
        int order,
        AppliedModEntryOrigin origin,
        IReadOnlyDictionary<string, InstalledMod> localByHash)
    {
        localByHash.TryGetValue(entry.Sha256, out var local);
        var iconHash = local?.IconHash ?? string.Empty;
        return new AppliedModEntry(
            order,
            ResolveTitle(local, entry.Title, local?.Title, local?.Name,
                LauncherLocalization.T("未命名 MOD")),
            FirstNonEmpty(entry.Author, local?.Author, LauncherLocalization.T("未知作者")),
            FirstNonEmpty(entry.Version, local?.Version, LauncherLocalization.T("未声明")),
            FirstNonEmpty(local?.Category, LauncherLocalization.T("未分类")),
            entry.Sha256,
            iconHash,
            ModIconCache.ResolvePath(_paths.ModIconsDirectory, iconHash),
            local?.Id,
            origin);
    }

    private string ResolveTitle(InstalledMod? local, params string?[] fallbackTitles)
    {
        var detail = local is null ? null : _details.Find(local);
        return ModTitleResolver.Resolve(detail, fallbackTitles);
    }

    private InstalledMod? FindLocalMod(string sha256)
    {
        foreach (var mod in _mods.Mods)
        {
            if (string.Equals(mod.Sha256, sha256, StringComparison.OrdinalIgnoreCase))
                return mod;
        }

        return null;
    }

    private IReadOnlyDictionary<string, InstalledMod> SnapshotLocalMods()
    {
        var result = new Dictionary<string, InstalledMod>(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in _mods.Mods)
        {
            if (!string.IsNullOrWhiteSpace(mod.Sha256))
                result.TryAdd(mod.Sha256, mod);
        }

        return result;
    }

    private static string FirstNonEmpty(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
                return value.Trim();
        }

        return string.Empty;
    }
}
