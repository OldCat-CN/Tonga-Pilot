using TongaPilot.Core;

namespace TongaPilot.Application.Services;

public sealed record ModImportResult(int Added, int Skipped);

public sealed record ModRefreshResult(
    int Added,
    int Updated,
    int Removed,
    int Skipped,
    IReadOnlyList<string> RemovedInstalledIds);

public sealed record ModLibrarySummary(int Installed, int Enabled, int UpdatesAvailable);

public enum ModCatalogImportOutcome
{
    Imported,
    AlreadyPresent
}

public sealed record ModCatalogImportResult(ModCatalogImportOutcome Outcome, InstalledMod Mod);

/// <summary>
/// Owns the launcher-managed MOD library. Imported .fbmod files are stored
/// directly in the MOD directory so users can also copy files there and use
/// Refresh. A MOD becomes part of the plugin-management list only after it has
/// been installed; the original file stays in the directory for uninstalling
/// and reinstalling later.
/// </summary>
public sealed class ModManagerService
{
    private readonly AppPaths _paths;
    private readonly object _gate = new();
    private ModProfile _profile;
    private readonly Dictionary<string, bool> _pendingEnabled = new(StringComparer.Ordinal);
    private List<string>? _pendingOrder;

    public ModManagerService(AppPaths paths)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        try
        {
            _profile = ModProfileStore.Load(_paths.ModProfilePath, _paths.ModsDirectory);
            MigrateToFlatStorage();
            BackfillMissingIcons();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _profile = new ModProfile();
            LoadError = ex.Message;
        }
    }

    /// <summary>A non-null value means the saved MOD list was unreadable.</summary>
    public string? LoadError { get; }

    public event EventHandler? Changed;

    public IReadOnlyList<InstalledMod> Mods
    {
        get
        {
            lock (_gate)
            {
                return GetDraftOrderLocked()
                    .Select(mod =>
                    {
                        var clone = Clone(mod);
                        if (mod.Installed && _pendingEnabled.TryGetValue(mod.Id, out var enabled))
                            clone.Enabled = enabled;
                        return clone;
                    })
                    .ToArray();
            }
        }
    }

    public ModLibrarySummary GetSummary()
    {
        lock (_gate)
        {
            var updates = _profile.Mods.Count(HasNewerInstalledVersion);
            return new ModLibrarySummary(
                _profile.Mods.Count,
                _profile.Mods.Count(IsDraftEnabledLocked),
                updates);
        }
    }

    public ModImportResult Import(IEnumerable<string> selectedFiles)
    {
        ArgumentNullException.ThrowIfNull(selectedFiles);
        var added = 0;
        var skipped = 0;
        var changed = false;
        lock (_gate)
        {
            Directory.CreateDirectory(_paths.ModsDirectory);
            foreach (var selectedFile in selectedFiles)
            {
                string? copiedDestination = null;
                var id = Guid.NewGuid().ToString("N");
                try
                {
                    var source = ValidateSource(selectedFile);
                    var hash = ModProfileStore.ComputeSha256(source);
                    if (_profile.Mods.Any(mod => string.Equals(mod.Sha256, hash, StringComparison.OrdinalIgnoreCase)))
                    {
                        skipped++;
                        continue;
                    }

                    var metadata = ModPackageReader.ReadMetadata(source);
                    string destination;
                    string fileName;
                    if (IsDirectChildFile(source, _paths.ModsDirectory))
                    {
                        destination = source;
                        fileName = Path.GetFileName(source);
                    }
                    else
                    {
                        var reserved = _profile.Mods.Select(mod => mod.Name)
                            .Concat(Directory.EnumerateFiles(_paths.ModsDirectory, "*.fbmod", SearchOption.TopDirectoryOnly)
                                .Select(Path.GetFileName))
                            .Where(name => !string.IsNullOrWhiteSpace(name))
                            .Select(name => name!)
                            .ToHashSet(StringComparer.OrdinalIgnoreCase);
                        fileName = NextUniqueFileName(Path.GetFileName(source), reserved, _paths.ModsDirectory);
                        destination = Path.Combine(_paths.ModsDirectory, fileName);
                        File.Copy(source, destination, overwrite: false);
                        copiedDestination = destination;
                        if (!string.Equals(ModProfileStore.ComputeSha256(destination), hash,
                                StringComparison.OrdinalIgnoreCase))
                            throw new IOException("导入后的 MOD 文件校验失败。");
                    }

                    _profile.Mods.Add(new InstalledMod
                    {
                        Id = id,
                        Name = fileName,
                        Title = TitleOf(metadata, fileName),
                        Author = metadata.Author,
                        Category = metadata.Category,
                        Version = metadata.Version,
                        ModPageLink = metadata.ModPageLink,
                        IconHash = TryStoreIcon(metadata.IconData),
                        FilePath = destination,
                        Sha256 = hash,
                        Size = new FileInfo(destination).Length,
                        Installed = false,
                        Enabled = false
                    });
                    SaveProfile();
                    added++;
                    changed = true;
                }
                catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    _profile.Mods.RemoveAll(mod => mod.Id == id);
                    if (copiedDestination is not null && File.Exists(copiedDestination))
                    {
                        try { File.Delete(copiedDestination); } catch { }
                    }
                    skipped++;
                }
            }
        }

        if (changed)
            RaiseChanged();
        return new ModImportResult(added, skipped);
    }

    /// <summary>
    /// Imports a catalog package that has already been downloaded and verified
    /// into a staging file. The importer verifies the same identity again, never
    /// overwrites an existing file, stores the package metadata and optional
    /// exact-version catalog provenance, and leaves installation disabled.
    /// </summary>
    public ModCatalogImportResult ImportVerified(
        string verifiedPath,
        string expectedSha256,
        long expectedSize,
        ModCatalogDetailSnapshot? catalogDetail = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(verifiedPath);
        if (!ModManifestEntry.TryNormalizeSha256(expectedSha256, out var expectedHash))
            throw new ArgumentException("A valid SHA-256 value is required.", nameof(expectedSha256));
        if (expectedSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(expectedSize));

        var source = ValidateSource(verifiedPath);
        var existing = FindBySha256(expectedHash);
        if (existing is not null)
            return new ModCatalogImportResult(ModCatalogImportOutcome.AlreadyPresent, existing);

        Directory.CreateDirectory(_paths.ModsDirectory);
        string? stagingPath = Path.Combine(
            _paths.ModsDirectory, ".import-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            // Hashing, metadata extraction and copying can be expensive for large
            // packages. Prepare them off the library lock so UI reads of Mods
            // never wait for a download's import to finish.
            File.Copy(source, stagingPath, overwrite: false);
            var info = new FileInfo(stagingPath);
            if (info.Length != expectedSize)
                throw new InvalidDataException("The verified MOD file size changed before import.");
            var hash = ModProfileStore.ComputeSha256(stagingPath);
            if (!string.Equals(hash, expectedHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The verified MOD file changed before import.");
            var metadata = ModPackageReader.ReadMetadata(stagingPath);
            var catalogOrigin = CreateCatalogOrigin(catalogDetail, hash, info.Length);
            var iconHash = TryStoreIcon(metadata.IconData);

            ModCatalogImportResult result;
            var imported = false;
            lock (_gate)
            {
                var duplicate = _profile.Mods.FirstOrDefault(mod =>
                    string.Equals(mod.Sha256, expectedHash, StringComparison.OrdinalIgnoreCase));
                if (duplicate is not null)
                {
                    result = new ModCatalogImportResult(ModCatalogImportOutcome.AlreadyPresent, Clone(duplicate));
                }
                else
                {
                    var reserved = _profile.Mods
                        .Select(mod => mod.Name)
                        .Concat(Directory.EnumerateFiles(_paths.ModsDirectory, "*.fbmod", SearchOption.TopDirectoryOnly)
                            .Select(Path.GetFileName))
                        .Where(name => !string.IsNullOrWhiteSpace(name))
                        .Select(name => name!)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                    var fileName = NextUniqueFileName(Path.GetFileName(source), reserved, _paths.ModsDirectory);
                    var destination = Path.Combine(_paths.ModsDirectory, fileName);
                    File.Move(stagingPath, destination);
                    stagingPath = null;
                    var item = new InstalledMod
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        Name = fileName,
                        Title = TitleOf(metadata, fileName),
                        Author = metadata.Author,
                        Category = metadata.Category,
                        ModPageLink = metadata.ModPageLink,
                        IconHash = iconHash,
                        FilePath = destination,
                        Sha256 = hash,
                        Size = info.Length,
                        Installed = false,
                        Enabled = false,
                        CatalogOrigin = catalogOrigin,
                        Version = catalogOrigin?.Version ?? metadata.Version
                    };
                    _profile.Mods.Add(item);
                    try
                    {
                        SaveProfile();
                    }
                    catch
                    {
                        _profile.Mods.Remove(item);
                        try { File.Delete(destination); } catch { }
                        throw;
                    }

                    result = new ModCatalogImportResult(ModCatalogImportOutcome.Imported, Clone(item));
                    imported = true;
                }
            }

            if (imported)
                RaiseChanged();
            return result;
        }
        finally
        {
            if (stagingPath is not null)
            {
                try { File.Delete(stagingPath); } catch { }
            }
        }
    }

    public InstalledMod? FindBySha256(string sha256)
    {
        if (!ModManifestEntry.TryNormalizeSha256(sha256, out var normalized))
            return null;
        lock (_gate)
        {
            return _profile.Mods
                .FirstOrDefault(mod => string.Equals(mod.Sha256, normalized, StringComparison.OrdinalIgnoreCase))
                is { } match
                ? Clone(match)
                : null;
        }
    }

    /// <summary>
    /// Reconciles the library with the flat MOD directory. Files copied into
    /// the directory are imported, changed files refresh their metadata, and
    /// entries whose file disappeared are removed.
    /// </summary>
    public ModRefreshResult RefreshFromDirectory()
    {
        var removedInstalledIds = new List<string>();
        var added = 0;
        var updated = 0;
        var removed = 0;
        var skipped = 0;
        var changed = false;
        lock (_gate)
        {
            Directory.CreateDirectory(_paths.ModsDirectory);
            MigrateToFlatStorage();
            foreach (var mod in _profile.Mods.ToArray())
            {
                if (!File.Exists(mod.FilePath))
                {
                    _profile.Mods.Remove(mod);
                    RemovePendingModLocked(mod.Id);
                    removed++;
                    changed = true;
                    if (mod.Installed)
                        removedInstalledIds.Add(mod.Id);
                    continue;
                }
                if (!IsDirectChildFile(mod.FilePath, _paths.ModsDirectory))
                {
                    // A locked legacy file could not be migrated yet. Keep the
                    // entry and retry on the next refresh or startup.
                    skipped++;
                    continue;
                }

                try
                {
                    ValidateSource(mod.FilePath);
                    var info = new FileInfo(mod.FilePath);
                    var hash = ModProfileStore.ComputeSha256(mod.FilePath);
                    if (info.Length == mod.Size &&
                        string.Equals(hash, mod.Sha256, StringComparison.OrdinalIgnoreCase))
                        continue;
                    var metadata = ModPackageReader.ReadMetadata(mod.FilePath);
                    ApplyMetadata(mod, metadata, Path.GetFileName(mod.FilePath), mod.FilePath, hash, info.Length);
                    updated++;
                    changed = true;
                }
                catch (InvalidDataException)
                {
                    // A changed file that is no longer a valid MOD must not keep
                    // an entry whose stored hash no longer matches the disk.
                    // Keep installed plugins intact until the user replaces or
                    // explicitly deletes the broken source file.
                    if (mod.Installed)
                    {
                        skipped++;
                        continue;
                    }
                    _profile.Mods.Remove(mod);
                    RemovePendingModLocked(mod.Id);
                    removed++;
                    skipped++;
                    changed = true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // A transient sharing/lock error is not proof that the file
                    // is gone. Do not uninstall installed MOD data because an
                    // antivirus scan or Explorer copy briefly held the file.
                    if (File.Exists(mod.FilePath))
                    {
                        skipped++;
                        continue;
                    }
                    _profile.Mods.Remove(mod);
                    RemovePendingModLocked(mod.Id);
                    removed++;
                    changed = true;
                    if (mod.Installed)
                        removedInstalledIds.Add(mod.Id);
                }
            }

            var referenced = _profile.Mods
                .Select(mod => Path.GetFullPath(mod.FilePath))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var path in Directory.EnumerateFiles(
                         _paths.ModsDirectory, "*.fbmod", SearchOption.TopDirectoryOnly))
            {
                var fullPath = Path.GetFullPath(path);
                if (referenced.Contains(fullPath))
                    continue;

                try
                {
                    var source = ValidateSource(fullPath);
                    var hash = ModProfileStore.ComputeSha256(source);
                    if (_profile.Mods.Any(mod => string.Equals(mod.Sha256, hash, StringComparison.OrdinalIgnoreCase)))
                    {
                        skipped++;
                        continue;
                    }
                    var metadata = ModPackageReader.ReadMetadata(source);
                    var info = new FileInfo(source);
                    _profile.Mods.Add(new InstalledMod
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        Name = Path.GetFileName(source),
                        Title = TitleOf(metadata, Path.GetFileName(source)),
                        Author = metadata.Author,
                        Category = metadata.Category,
                        Version = metadata.Version,
                        ModPageLink = metadata.ModPageLink,
                        IconHash = TryStoreIcon(metadata.IconData),
                        FilePath = source,
                        Sha256 = hash,
                        Size = info.Length,
                        Installed = false,
                        Enabled = false
                    });
                    referenced.Add(fullPath);
                    added++;
                    changed = true;
                }
                catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    skipped++;
                }
            }

            if (changed)
            {
                NormalizeInstalledOrderLocked();
                SaveProfile();
            }
        }

        if (changed)
            RaiseChanged();
        return new ModRefreshResult(added, updated, removed, skipped, removedInstalledIds);
    }

    public void SetEnabled(string id, bool enabled)
    {
        var changed = false;
        lock (_gate)
        {
            var item = Find(id);
            if (!item.Installed)
            {
                if (enabled)
                    throw new InvalidOperationException(LauncherLocalization.T("插件尚未安装，无法启用。"));
                return;
            }
            if (item.Enabled == enabled)
            {
                if (_pendingEnabled.Remove(id))
                    changed = true;
            }
            else if (!_pendingEnabled.TryGetValue(id, out var pending) || pending != enabled)
            {
                _pendingEnabled[id] = enabled;
                changed = true;
            }
        }

        if (changed)
            RaiseChanged();
    }

    /// <summary>Moves one installed plugin within the management order.</summary>
    public void Move(string id, int offset)
    {
        if (offset is not (-1 or 1))
            throw new ArgumentOutOfRangeException(nameof(offset));

        var changed = false;
        lock (_gate)
        {
            var installed = GetDraftInstalledOrderLocked();
            var index = installed.IndexOf(id);
            if (index < 0)
            {
                var item = Find(id);
                if (!item.Installed)
                    throw new InvalidOperationException(LauncherLocalization.T("插件尚未安装，无法调整顺序。"));
                return;
            }
            var target = index + offset;
            if (target < 0 || target >= installed.Count)
                return;
            (installed[index], installed[target]) = (installed[target], installed[index]);
            SetPendingOrderLocked(installed);
            changed = true;
        }

        if (changed)
            RaiseChanged();
    }

    /// <summary>
    /// Reorders the complete installed-plugin list. Local files that are not
    /// in plugin management keep their independent catalog order.
    /// </summary>
    public void Reorder(IReadOnlyList<string> orderedIds)
    {
        ArgumentNullException.ThrowIfNull(orderedIds);
        var changed = false;
        lock (_gate)
        {
            var installed = _profile.Mods.Where(mod => mod.Installed).ToList();
            if (orderedIds.Count != installed.Count)
                throw new InvalidDataException(LauncherLocalization.T("插件顺序无效。"));
            var byId = installed.ToDictionary(mod => mod.Id, StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in orderedIds)
            {
                if (string.IsNullOrWhiteSpace(id) ||
                    !seen.Add(id) ||
                    !byId.TryGetValue(id, out var mod))
                {
                    throw new InvalidDataException(LauncherLocalization.T("插件顺序无效。"));
                }
            }

            if (GetDraftInstalledOrderLocked().SequenceEqual(orderedIds))
                return;
            SetPendingOrderLocked(orderedIds);
            changed = true;
        }

        if (changed)
            RaiseChanged();
    }

    /// <summary>
    /// Marks selected local plugins as managed and enabled after a successful
    /// installation, appending newly installed plugins to the management order.
    /// </summary>
    public bool MarkInstalled(IReadOnlyList<string> orderedIds)
    {
        ArgumentNullException.ThrowIfNull(orderedIds);
        var changed = false;
        lock (_gate)
        {
            var requested = new HashSet<string>(StringComparer.Ordinal);
            var byId = _profile.Mods.ToDictionary(mod => mod.Id, StringComparer.Ordinal);
            foreach (var id in orderedIds)
            {
                if (string.IsNullOrWhiteSpace(id) || !requested.Add(id) || !byId.ContainsKey(id))
                    throw new InvalidDataException(LauncherLocalization.T("插件选择无效。"));
            }
            changed = ApplyPendingToProfileLocked();

            var newlyInstalled = new HashSet<string>(
                orderedIds.Where(id => !byId[id].Installed), StringComparer.Ordinal);
            if (newlyInstalled.Count > 0)
            {
                var installedExisting = _profile.Mods
                    .Where(mod => mod.Installed && !newlyInstalled.Contains(mod.Id))
                    .ToList();
                var newInstalled = orderedIds
                    .Where(newlyInstalled.Contains)
                    .Select(id => byId[id])
                    .ToList();
                foreach (var id in orderedIds)
                {
                    byId[id].Installed = true;
                    byId[id].Enabled = true;
                }
                _profile.Mods = installedExisting
                    .Concat(newInstalled)
                    .Concat(_profile.Mods.Where(mod => !mod.Installed))
                    .ToList();
                changed = true;
            }
            else
            {
                foreach (var id in orderedIds)
                {
                    if (byId[id].Enabled)
                        continue;
                    byId[id].Enabled = true;
                    changed = true;
                }
            }

            if (NormalizeInstalledOrderLocked())
                changed = true;
            if (changed)
                SaveProfile();
        }

        if (changed)
            RaiseChanged();
        return changed;
    }

    /// <summary>
    /// Commits the session-scoped enabled-state and ordering drafts to the
    /// profile after a successful save or installation.
    /// </summary>
    public bool CommitPendingChanges()
    {
        var changed = false;
        lock (_gate)
        {
            changed = ApplyPendingToProfileLocked();
            if (changed)
                SaveProfile();
        }

        if (changed)
            RaiseChanged();
        return changed;
    }

    /// <summary>
    /// Drops the session-scoped enable-state and ordering drafts without
    /// changing the committed profile. This is used when there is no active
    /// build whose configuration can be restored.
    /// </summary>
    public bool DiscardPendingChanges()
    {
        var changed = false;
        lock (_gate)
        {
            changed = _pendingEnabled.Count > 0 || _pendingOrder is not null;
            _pendingEnabled.Clear();
            _pendingOrder = null;
        }

        if (changed)
            RaiseChanged();
        return changed;
    }

    /// <summary>Removes a plugin from plugin management but keeps its local file.</summary>
    public bool Uninstall(string id)
    {
        var changed = false;
        lock (_gate)
        {
            var item = Find(id);
            if (!item.Installed && !item.Enabled)
                return false;
            item.Installed = false;
            item.Enabled = false;
            RemovePendingModLocked(id);
            NormalizeInstalledOrderLocked();
            SaveProfile();
            changed = true;
        }

        if (changed)
            RaiseChanged();
        return changed;
    }

    /// <summary>Deletes the original local .fbmod file and its library entry.</summary>
    public void Remove(string id)
    {
        lock (_gate)
        {
            var item = Find(id);
            var path = Path.GetFullPath(item.FilePath);
            if (!IsDirectChildFile(path, _paths.ModsDirectory))
                throw new InvalidDataException(LauncherLocalization.T("插件路径无效。"));
            if (File.Exists(path))
                File.Delete(path);
            _profile.Mods.Remove(item);
            RemovePendingModLocked(id);
            NormalizeInstalledOrderLocked();
            SaveProfile();
        }

        RaiseChanged();
    }

    /// <summary>
    /// Reconciles management membership from the active installed build once
    /// at startup. Models saved by older versions may not have the Installed
    /// flag; only MODs that are actually part of the active build become
    /// managed. Pending old "enabled but not installed" entries are normalized
    /// back to unselected local files.
    /// </summary>
    public bool SyncFromActiveBuild(IEnumerable<string> activeModIds)
    {
        ArgumentNullException.ThrowIfNull(activeModIds);
        var active = new HashSet<string>(activeModIds, StringComparer.Ordinal);
        var changed = false;
        lock (_gate)
        {
            _pendingEnabled.Clear();
            _pendingOrder = null;
            foreach (var mod in _profile.Mods)
            {
                if (active.Contains(mod.Id))
                {
                    if (mod.Installed)
                        continue;
                    mod.Installed = true;
                    changed = true;
                }
                else if (!mod.Installed && mod.Enabled)
                {
                    mod.Enabled = false;
                    changed = true;
                }
            }
            if (NormalizeInstalledOrderLocked())
                changed = true;
            if (changed)
                SaveProfile();
        }

        if (changed)
            RaiseChanged();
        return changed;
    }

    /// <summary>
    /// Discards pending enabled-state and ordering changes by restoring the
    /// managed configuration to the active installed build. Active plugins are
    /// enabled in active order; other installed plugins stay managed but are
    /// disabled after them.
    /// </summary>
    public bool RestoreFromActiveBuild(IReadOnlyList<string> activeModIds)
    {
        ArgumentNullException.ThrowIfNull(activeModIds);
        var activeOrder = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in activeModIds)
        {
            if (string.IsNullOrWhiteSpace(id) || !activeOrder.Add(id))
                throw new InvalidDataException(LauncherLocalization.T("插件顺序无效。"));
        }

        var changed = false;
        lock (_gate)
        {
            var hadPending = _pendingEnabled.Count > 0 || _pendingOrder is not null;
            _pendingEnabled.Clear();
            _pendingOrder = null;
            var byId = _profile.Mods.ToDictionary(mod => mod.Id, StringComparer.Ordinal);
            var installed = _profile.Mods.Where(mod => mod.Installed).ToList();
            var restored = activeModIds
                .Select(id => byId.TryGetValue(id, out var mod) && mod.Installed ? mod : null)
                .Where(mod => mod is not null)
                .Select(mod => mod!)
                .ToList();
            restored.AddRange(installed.Where(mod => !activeOrder.Contains(mod.Id)));

            foreach (var mod in installed)
            {
                var enabled = activeOrder.Contains(mod.Id);
                if (mod.Enabled == enabled)
                    continue;
                mod.Enabled = enabled;
                changed = true;
            }

            var normalized = restored.Concat(_profile.Mods.Where(mod => !mod.Installed)).ToList();
            if (!_profile.Mods.SequenceEqual(normalized))
            {
                _profile.Mods = normalized;
                changed = true;
            }
            if (NormalizeInstalledOrderLocked())
                changed = true;
            if (changed)
                SaveProfile();
            changed |= hadPending;
        }

        if (changed)
            RaiseChanged();
        return changed;
    }

    public string[] GetEnabledModPaths()
    {
        lock (_gate)
        {
            var enabled = GetDraftOrderLocked().Where(IsDraftEnabledLocked).ToArray();
            foreach (var mod in enabled)
                VerifyManagedFile(mod);
            return enabled.Select(mod => mod.FilePath).ToArray();
        }
    }

    public IReadOnlyList<InstalledMod> GetEnabledMods()
    {
        lock (_gate)
        {
            var enabled = GetDraftOrderLocked()
                .Where(IsDraftEnabledLocked)
                .Select(Clone)
                .ToArray();
            foreach (var mod in enabled)
                VerifyManagedFile(mod);
            return enabled;
        }
    }

    /// <summary>Returns the newest installed same-title version of a MOD, if any.</summary>
    public InstalledMod? FindUpdate(InstalledMod mod)
    {
        ArgumentNullException.ThrowIfNull(mod);
        lock (_gate)
        {
            var identity = Identity(mod);
            return _profile.Mods
                .Where(candidate => !string.Equals(candidate.Id, mod.Id, StringComparison.Ordinal) &&
                                    string.Equals(Identity(candidate), identity, StringComparison.Ordinal) &&
                                    ModVersionCompatibility.Compare(candidate.Version, mod.Version) > 0)
                .OrderByDescending(candidate => candidate.Version, VersionComparer.Instance)
                .Select(Clone)
                .FirstOrDefault();
        }
    }

    public void ApplyUpdate(string targetId, string newerId)
    {
        lock (_gate)
        {
            var target = Find(targetId);
            var newer = Find(newerId);
            if (!string.Equals(Identity(target), Identity(newer), StringComparison.Ordinal))
                throw new InvalidOperationException("这两个 MOD 不是同一项目的不同版本。");
            if (ModVersionCompatibility.Compare(newer.Version, target.Version) <= 0)
                throw new InvalidOperationException("所选 MOD 不是更新版本。");

            var targetPath = Path.GetFullPath(target.FilePath);
            var newerPath = Path.GetFullPath(newer.FilePath);
            if (!IsDirectChildFile(targetPath, _paths.ModsDirectory) ||
                !IsDirectChildFile(newerPath, _paths.ModsDirectory) ||
                string.Equals(targetPath, newerPath, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("MOD 目录无效。");
            }

            var newerFile = File.Exists(newerPath)
                ? newerPath
                : throw new FileNotFoundException(LauncherLocalization.T("找不到更新 MOD 的文件。"), newerPath);
            var oldPath = target.FilePath;
            var targetInstalled = target.Installed;
            var targetEnabled = target.Enabled;
            var newerInstalled = newer.Installed;
            var newerEnabled = newer.Enabled;
            target.Name = newer.Name;
            target.Title = newer.Title;
            target.Author = newer.Author;
            target.Category = newer.Category;
            target.Version = newer.CatalogOrigin?.Version ?? newer.Version;
            target.ModPageLink = newer.ModPageLink;
            target.IconHash = newer.IconHash;
            target.FilePath = newerFile;
            target.Sha256 = newer.Sha256;
            target.Size = newer.Size;
            target.Installed = targetInstalled || newerInstalled;
            target.Enabled = targetEnabled || (newerInstalled && newerEnabled);
            target.CatalogOrigin = newer.CatalogOrigin?.Clone();

            _profile.Mods.Remove(newer);
            RemovePendingModLocked(newer.Id);
            NormalizeInstalledOrderLocked();
            SaveProfile();
            if (!string.Equals(oldPath, newerFile, StringComparison.OrdinalIgnoreCase) && File.Exists(oldPath))
                File.Delete(oldPath);
        }

        RaiseChanged();
    }

    private void MigrateToFlatStorage()
    {
        var root = Path.GetFullPath(_paths.ModsDirectory).TrimEnd(Path.DirectorySeparatorChar);
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in _profile.Mods)
        {
            if (IsDirectChildFile(mod.FilePath, root))
                reserved.Add(Path.GetFileName(mod.FilePath));
        }

        var changed = false;
        foreach (var mod in _profile.Mods)
        {
            var oldPath = Path.GetFullPath(mod.FilePath);
            if (IsDirectChildFile(oldPath, root) || !File.Exists(oldPath))
                continue;
            try
            {
                var oldDirectory = Path.GetDirectoryName(oldPath);
                var fileName = NextUniqueFileName(mod.Name, reserved, root);
                var target = Path.Combine(root, fileName);
                Directory.CreateDirectory(root);
                File.Move(oldPath, target);
                mod.Name = fileName;
                mod.FilePath = target;
                changed = true;
                if (oldDirectory is not null &&
                    IsChildDirectory(oldDirectory, root) &&
                    Directory.Exists(oldDirectory) &&
                    !Directory.EnumerateFileSystemEntries(oldDirectory).Any())
                {
                    Directory.Delete(oldDirectory);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Keep the old valid entry so a locked file does not discard
                // the entire library; the next startup retries the migration.
            }
        }

        if (changed)
            SaveProfile();
    }

    private bool NormalizeInstalledOrderLocked()
    {
        var installed = _profile.Mods.Where(mod => mod.Installed).ToList();
        var local = _profile.Mods.Where(mod => !mod.Installed).ToList();
        var changed = false;
        foreach (var mod in local)
        {
            if (!mod.Enabled)
                continue;
            mod.Enabled = false;
            changed = true;
        }
        var normalized = installed.Concat(local).ToList();
        if (!_profile.Mods.SequenceEqual(normalized))
            changed = true;
        _profile.Mods = normalized;
        return changed;
    }

    private static string NextUniqueFileName(
        string desiredName,
        HashSet<string> reserved,
        string directory)
    {
        var name = string.IsNullOrWhiteSpace(desiredName) ? "plugin.fbmod" : Path.GetFileName(desiredName);
        if (!Path.GetExtension(name).Equals(".fbmod", StringComparison.OrdinalIgnoreCase))
            name += ".fbmod";
        var stem = Path.GetFileNameWithoutExtension(name);
        var extension = Path.GetExtension(name);
        var candidate = name;
        var counter = 2;
        while (reserved.Contains(candidate) || File.Exists(Path.Combine(directory, candidate)))
            candidate = stem + " (" + counter++ + ")" + extension;
        reserved.Add(candidate);
        return candidate;
    }

    private static string TitleOf(ModPackageMetadata metadata, string fileName) =>
        string.IsNullOrWhiteSpace(metadata.Title)
            ? Path.GetFileNameWithoutExtension(fileName)
            : metadata.Title;

    private void ApplyMetadata(
        InstalledMod mod,
        ModPackageMetadata metadata,
        string fileName,
        string filePath,
        string hash,
        long size)
    {
        mod.Name = fileName;
        mod.Title = TitleOf(metadata, fileName);
        mod.Author = metadata.Author;
        mod.Category = metadata.Category;
        mod.Version = metadata.Version;
        mod.ModPageLink = metadata.ModPageLink;
        mod.IconHash = TryStoreIcon(metadata.IconData);
        mod.FilePath = filePath;
        mod.Sha256 = hash;
        mod.Size = size;
        mod.CatalogOrigin = null;
    }

    private string ValidateSource(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        var extension = Path.GetExtension(fullPath);
        if (!extension.Equals(".fbmod", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("当前只支持 .fbmod 文件。");
        if (!File.Exists(fullPath))
            throw new FileNotFoundException("找不到 MOD 文件。", fullPath);
        var attributes = File.GetAttributes(fullPath);
        if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new InvalidDataException("请选择普通的 .fbmod 文件。");
        var info = new FileInfo(fullPath);
        if (info.Length is <= 0 or > ModPackageReader.MaximumFileSize)
            throw new InvalidDataException("MOD 文件为空或超过 2 GB。");
        return fullPath;
    }

    private InstalledMod Find(string id) =>
        _profile.Mods.FirstOrDefault(item => item.Id == id)
        ?? throw new KeyNotFoundException("找不到所选 MOD。");

    private IReadOnlyList<InstalledMod> GetDraftOrderLocked()
    {
        if (_pendingOrder is null)
            return _profile.Mods;
        var byId = _profile.Mods.ToDictionary(mod => mod.Id, StringComparer.Ordinal);
        var installed = new List<InstalledMod>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in _pendingOrder)
        {
            if (byId.TryGetValue(id, out var mod) && mod.Installed && seen.Add(id))
                installed.Add(mod);
        }
        installed.AddRange(_profile.Mods.Where(mod => mod.Installed && !seen.Contains(mod.Id)));
        return installed.Concat(_profile.Mods.Where(mod => !mod.Installed)).ToList();
    }

    private List<string> GetDraftInstalledOrderLocked() =>
        GetDraftOrderLocked().Where(mod => mod.Installed).Select(mod => mod.Id).ToList();

    private void SetPendingOrderLocked(IReadOnlyList<string> order)
    {
        var committed = _profile.Mods
            .Where(mod => mod.Installed)
            .Select(mod => mod.Id)
            .ToList();
        _pendingOrder = order.SequenceEqual(committed) ? null : order.ToList();
    }

    private bool IsDraftEnabledLocked(InstalledMod mod) =>
        mod.Installed &&
        (_pendingEnabled.TryGetValue(mod.Id, out var enabled) ? enabled : mod.Enabled);

    private void RemovePendingModLocked(string id)
    {
        _pendingEnabled.Remove(id);
        if (_pendingOrder is null)
            return;
        _pendingOrder.RemoveAll(candidate => string.Equals(candidate, id, StringComparison.Ordinal));
        if (_pendingOrder.Count == 0)
            _pendingOrder = null;
    }

    private bool ApplyPendingToProfileLocked()
    {
        var changed = false;
        if (_pendingOrder is not null)
        {
            var byId = _profile.Mods.ToDictionary(mod => mod.Id, StringComparer.Ordinal);
            var installed = new List<InstalledMod>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in _pendingOrder)
            {
                if (byId.TryGetValue(id, out var mod) && mod.Installed && seen.Add(id))
                    installed.Add(mod);
            }
            installed.AddRange(_profile.Mods.Where(mod => mod.Installed && !seen.Contains(mod.Id)));
            var normalized = installed.Concat(_profile.Mods.Where(mod => !mod.Installed)).ToList();
            if (!_profile.Mods.SequenceEqual(normalized))
            {
                _profile.Mods = normalized;
                changed = true;
            }
            _pendingOrder = null;
        }

        foreach (var mod in _profile.Mods)
        {
            if (!mod.Installed ||
                !_pendingEnabled.TryGetValue(mod.Id, out var enabled) ||
                mod.Enabled == enabled)
            {
                continue;
            }
            mod.Enabled = enabled;
            changed = true;
        }
        _pendingEnabled.Clear();
        return changed;
    }

    private bool HasNewerInstalledVersion(InstalledMod mod)
    {
        var identity = Identity(mod);
        return _profile.Mods.Any(candidate =>
            !string.Equals(candidate.Id, mod.Id, StringComparison.Ordinal) &&
            string.Equals(Identity(candidate), identity, StringComparison.Ordinal) &&
            ModVersionCompatibility.Compare(candidate.Version, mod.Version) > 0);
    }

    private static string Identity(InstalledMod mod)
    {
        var title = string.IsNullOrWhiteSpace(mod.Title) ? mod.Name : mod.Title;
        var author = mod.Author ?? string.Empty;
        return NormalizeTitle(title, author);
    }

    private static string NormalizeTitle(string title, string author) =>
        string.Join("|", new[]
        {
            string.Join(" ", title.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant(),
            string.Join(" ", (author ?? string.Empty).Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                .ToUpperInvariant()
        });

    private void VerifyManagedFile(InstalledMod item)
    {
        var path = Path.GetFullPath(item.FilePath);
        if (!IsDirectChildFile(path, _paths.ModsDirectory) ||
            !File.Exists(path) ||
            new FileInfo(path).Length != item.Size ||
            !string.Equals(ModProfileStore.ComputeSha256(path), item.Sha256,
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(
                LauncherLocalization.F("MOD「{0}」已缺失或变化，请重新导入。", item.Name));
    }

    private void SaveProfile() =>
        ModProfileStore.Save(_paths.ModProfilePath, _paths.ModsDirectory, _profile);

    private void BackfillMissingIcons()
    {
        foreach (var mod in _profile.Mods)
        {
            if (ModIconCache.ResolvePath(_paths.ModIconsDirectory, mod.IconHash) is not null)
                continue;
            try
            {
                var metadata = ModPackageReader.ReadMetadata(mod.FilePath);
                var iconHash = TryStoreIcon(metadata.IconData);
                if (!string.IsNullOrWhiteSpace(iconHash))
                    mod.IconHash = iconHash;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // Icons are optional; keep the MOD usable when its icon is missing or unreadable.
            }
        }

        // The in-memory hash is persisted by the next profile change; avoiding
        // SaveProfile here prevents hashing every large MOD just to show icons.
    }

    private string TryStoreIcon(byte[]? iconData)
    {
        try
        {
            return ModIconCache.TryStore(_paths.ModIconsDirectory, iconData) ?? string.Empty;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return string.Empty;
        }
    }

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    private static InstalledMod Clone(InstalledMod item) => new()
    {
        Id = item.Id,
        Name = item.Name,
        Title = item.Title,
        Author = item.Author,
        Category = item.Category,
        Version = item.Version,
        ModPageLink = item.ModPageLink,
        IconHash = item.IconHash,
        FilePath = item.FilePath,
        Sha256 = item.Sha256,
        Size = item.Size,
        Installed = item.Installed,
        Enabled = item.Enabled,
        CatalogOrigin = item.CatalogOrigin?.Clone()
    };

    private ModCatalogOrigin? CreateCatalogOrigin(
        ModCatalogDetailSnapshot? detail,
        string verifiedSha256,
        long verifiedSize)
    {
        if (detail is null ||
            !string.Equals(detail.Sha256, verifiedSha256, StringComparison.OrdinalIgnoreCase) ||
            detail.Size != verifiedSize ||
            !ModCatalogDetailStore.TrySave(_paths.ModCatalogDetailsDirectory, detail))
        {
            return null;
        }

        return new ModCatalogOrigin
        {
            ModId = detail.ModId,
            ArtifactId = detail.ArtifactId,
            Version = detail.Version,
            SnapshotRevision = detail.Revision,
            ArtifactSha256 = detail.Sha256
        };
    }

    private static bool IsChildFile(string path, string directory)
    {
        var root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsDirectChildFile(string path, string directory)
    {
        var root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar);
        var fullPath = Path.GetFullPath(path);
        return string.Equals(
            Path.GetDirectoryName(fullPath)?.TrimEnd(Path.DirectorySeparatorChar),
            root,
            StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsChildDirectory(string path, string directory)
    {
        var root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class VersionComparer : IComparer<string>
    {
        public static VersionComparer Instance { get; } = new();

        public int Compare(string? x, string? y) => ModVersionCompatibility.Compare(x, y);
    }
}
