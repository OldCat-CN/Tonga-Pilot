using TongaPilot.Core;

namespace TongaPilot.Application.Services;

public sealed record ModImportResult(int Added, int Skipped);

public sealed record ModLibrarySummary(int Installed, int Enabled, int UpdatesAvailable);

/// <summary>
/// Owns the launcher-managed MOD library. Files are copied into launcher data
/// before they become part of the load order, so a later change to the source
/// download cannot silently alter an enabled MOD.
/// </summary>
public sealed class ModManagerService
{
    private readonly AppPaths _paths;
    private readonly object _gate = new();
    private ModProfile _profile;

    public ModManagerService(AppPaths paths)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        try
        {
            _profile = ModProfileStore.Load(_paths.ModProfilePath, _paths.ModsDirectory);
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
                return _profile.Mods.Select(Clone).ToArray();
        }
    }

    public ModLibrarySummary GetSummary()
    {
        lock (_gate)
        {
            var updates = _profile.Mods.Count(HasNewerInstalledVersion);
            return new ModLibrarySummary(
                _profile.Mods.Count,
                _profile.Mods.Count(mod => mod.Enabled),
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
            foreach (var selectedFile in selectedFiles)
            {
                string source;
                try
                {
                    source = ValidateSource(selectedFile);
                }
                catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    skipped++;
                    continue;
                }

                var hash = ModProfileStore.ComputeSha256(source);
                if (_profile.Mods.Any(mod => string.Equals(mod.Sha256, hash, StringComparison.OrdinalIgnoreCase)))
                {
                    skipped++;
                    continue;
                }

                ModPackageMetadata metadata;
                try
                {
                    metadata = ModPackageReader.ReadMetadata(source);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    skipped++;
                    continue;
                }

                var id = Guid.NewGuid().ToString("N");
                var destinationDirectory = Path.Combine(_paths.ModsDirectory, id);
                Directory.CreateDirectory(destinationDirectory);
                var destination = Path.Combine(destinationDirectory, Path.GetFileName(source));
                try
                {
                    File.Copy(source, destination, overwrite: false);
                    if (!string.Equals(ModProfileStore.ComputeSha256(destination), hash,
                            StringComparison.OrdinalIgnoreCase))
                        throw new IOException("导入后的 MOD 文件校验失败。");

                    var title = string.IsNullOrWhiteSpace(metadata.Title)
                        ? Path.GetFileNameWithoutExtension(source)
                        : metadata.Title;
                    var pending = new InstalledMod
                    {
                        Name = Path.GetFileName(source),
                        Title = title,
                        Author = metadata.Author
                    };
                    bool duplicateTitle;
                    lock (_gate)
                    {
                        duplicateTitle = _profile.Mods.Any(mod =>
                            string.Equals(Identity(mod), Identity(pending), StringComparison.Ordinal));
                    }

                    _profile.Mods.Add(new InstalledMod
                    {
                        Id = id,
                        Name = Path.GetFileName(source),
                        Title = title,
                        Author = metadata.Author,
                        Category = metadata.Category,
                        Version = metadata.Version,
                        ModPageLink = metadata.ModPageLink,
                        IconHash = TryStoreIcon(metadata.IconData),
                        FilePath = destination,
                        Sha256 = hash,
                        Size = new FileInfo(destination).Length,
                        // A newer/duplicate-title package starts disabled so it
                        // cannot silently merge with the existing version.
                        Enabled = !duplicateTitle
                    });
                    SaveProfile();
                    added++;
                    changed = true;
                }
                catch
                {
                    _profile.Mods.RemoveAll(mod => mod.Id == id);
                    if (Directory.Exists(destinationDirectory))
                        Directory.Delete(destinationDirectory, recursive: true);
                    skipped++;
                }
            }
        }

        if (changed)
            RaiseChanged();
        return new ModImportResult(added, skipped);
    }

    public void SetEnabled(string id, bool enabled)
    {
        var changed = false;
        lock (_gate)
        {
            var item = Find(id);
            if (item.Enabled == enabled)
                return;
            item.Enabled = enabled;
            SaveProfile();
            changed = true;
        }

        if (changed)
            RaiseChanged();
    }

    public void Move(string id, int offset)
    {
        if (offset is not (-1 or 1))
            throw new ArgumentOutOfRangeException(nameof(offset));

        lock (_gate)
        {
            var index = _profile.Mods.FindIndex(item => item.Id == id);
            var target = index + offset;
            if (index < 0 || target < 0 || target >= _profile.Mods.Count)
                return;
            (_profile.Mods[index], _profile.Mods[target]) =
                (_profile.Mods[target], _profile.Mods[index]);
            SaveProfile();
        }

        RaiseChanged();
    }

    public void Reorder(IReadOnlyList<string> orderedIds)
    {
        ArgumentNullException.ThrowIfNull(orderedIds);
        var changed = false;
        lock (_gate)
        {
            if (orderedIds.Count != _profile.Mods.Count)
                throw new InvalidDataException("MOD 顺序无效。");
            var byId = _profile.Mods.ToDictionary(mod => mod.Id, StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var reordered = new List<InstalledMod>(orderedIds.Count);
            foreach (var id in orderedIds)
            {
                if (string.IsNullOrWhiteSpace(id) ||
                    !seen.Add(id) ||
                    !byId.TryGetValue(id, out var mod))
                {
                    throw new InvalidDataException("MOD 顺序无效。");
                }
                reordered.Add(mod);
            }

            if (_profile.Mods.SequenceEqual(reordered))
                return;
            _profile.Mods = reordered;
            SaveProfile();
            changed = true;
        }

        if (changed)
            RaiseChanged();
    }

    public void Remove(string id)
    {
        lock (_gate)
        {
            var item = Find(id);
            var directory = Path.GetDirectoryName(item.FilePath)
                            ?? throw new InvalidDataException("MOD 路径无效。");
            _profile.Mods.Remove(item);
            SaveProfile();
            if (IsChildDirectory(directory, _paths.ModsDirectory) && Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }

        RaiseChanged();
    }

    public string[] GetEnabledModPaths()
    {
        lock (_gate)
        {
            var enabled = _profile.Mods.Where(mod => mod.Enabled).ToArray();
            foreach (var mod in enabled)
                VerifyManagedFile(mod);
            return enabled.Select(mod => mod.FilePath).ToArray();
        }
    }

    public IReadOnlyList<InstalledMod> GetEnabledMods()
    {
        lock (_gate)
        {
            var enabled = _profile.Mods.Where(mod => mod.Enabled).Select(Clone).ToArray();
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
                                    ModProfileStore.CompareVersions(candidate.Version, mod.Version) > 0)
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
            if (ModProfileStore.CompareVersions(newer.Version, target.Version) <= 0)
                throw new InvalidOperationException("所选 MOD 不是更新版本。");

            var targetDirectory = Path.GetDirectoryName(target.FilePath)
                                  ?? throw new InvalidDataException("目标 MOD 路径无效。");
            var newerDirectory = Path.GetDirectoryName(newer.FilePath)
                                 ?? throw new InvalidDataException("更新 MOD 路径无效。");
            if (!IsChildDirectory(targetDirectory, _paths.ModsDirectory) ||
                !IsChildDirectory(newerDirectory, _paths.ModsDirectory) ||
                string.Equals(targetDirectory, newerDirectory, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("MOD 目录无效。");
            }

            var destination = Path.Combine(targetDirectory, newer.Name);
            var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.Copy(newer.FilePath, temporary, overwrite: false);
                if (!string.Equals(ModProfileStore.ComputeSha256(temporary), newer.Sha256,
                        StringComparison.OrdinalIgnoreCase))
                    throw new IOException("更新 MOD 的文件校验失败。");
                File.Move(temporary, destination, overwrite: true);

                var oldFile = target.FilePath;
                target.Name = newer.Name;
                target.Title = newer.Title;
                target.Author = newer.Author;
                target.Category = newer.Category;
                target.Version = newer.Version;
                target.ModPageLink = newer.ModPageLink;
                target.IconHash = newer.IconHash;
                target.FilePath = destination;
                target.Sha256 = newer.Sha256;
                target.Size = newer.Size;

                _profile.Mods.Remove(newer);
                SaveProfile();
                if (!string.Equals(oldFile, destination, StringComparison.OrdinalIgnoreCase) && File.Exists(oldFile))
                    File.Delete(oldFile);
                if (Directory.Exists(newerDirectory))
                    Directory.Delete(newerDirectory, recursive: true);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }

        RaiseChanged();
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

    private bool HasNewerInstalledVersion(InstalledMod mod)
    {
        var identity = Identity(mod);
        return _profile.Mods.Any(candidate =>
            !string.Equals(candidate.Id, mod.Id, StringComparison.Ordinal) &&
            string.Equals(Identity(candidate), identity, StringComparison.Ordinal) &&
            ModProfileStore.CompareVersions(candidate.Version, mod.Version) > 0);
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
        if (!IsChildFile(path, _paths.ModsDirectory) ||
            !File.Exists(path) ||
            new FileInfo(path).Length != item.Size ||
            !string.Equals(ModProfileStore.ComputeSha256(path), item.Sha256,
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"MOD「{item.Name}」已缺失或变化，请重新导入。");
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
        Enabled = item.Enabled
    };

    private static bool IsChildFile(string path, string directory)
    {
        var root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return path.StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsChildDirectory(string path, string directory)
    {
        var root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class VersionComparer : IComparer<string>
    {
        public static VersionComparer Instance { get; } = new();

        public int Compare(string? x, string? y) => ModProfileStore.CompareVersions(x, y);
    }
}
