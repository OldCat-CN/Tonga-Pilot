using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TongaPilot.Core;

/// <summary>
/// The verified catalog artifact that introduced this local FBMod. The origin
/// is display provenance only; the package hash still comes from the file.
/// </summary>
public sealed class ModCatalogOrigin
{
    public string ModId { get; set; } = string.Empty;
    public string ArtifactId { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string SnapshotRevision { get; set; } = string.Empty;
    public string ArtifactSha256 { get; set; } = string.Empty;

    public ModCatalogOrigin Clone() => new()
    {
        ModId = ModId,
        ArtifactId = ArtifactId,
        Version = Version,
        SnapshotRevision = SnapshotRevision,
        ArtifactSha256 = ArtifactSha256
    };
}

/// <summary>An installed, launcher-managed .fbmod file.</summary>
public sealed class InstalledMod
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string ModPageLink { get; set; } = string.Empty;
    public string IconHash { get; set; } = string.Empty;
    public string FilePath { get; set; } = string.Empty;
    public string Sha256 { get; set; } = string.Empty;
    public long Size { get; set; }
    public bool Installed { get; set; }
    public bool Enabled { get; set; }
    public ModCatalogOrigin? CatalogOrigin { get; set; }
}

public sealed class ModProfile
{
    public int Version { get; set; } = 1;
    public List<InstalledMod> Mods { get; set; } = new();
}

/// <summary>Persistence and validation for the launcher-owned MOD load order.</summary>
public static class ModProfileStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    public static ModProfile Load(string profilePath, string modsDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(profilePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(modsDirectory);
        if (!File.Exists(profilePath))
            return new ModProfile();
        if (new FileInfo(profilePath).Length > 1024 * 1024)
            throw new InvalidDataException("MOD 清单文件过大。");

        var profile = JsonSerializer.Deserialize<ModProfile>(
                          File.ReadAllText(profilePath), JsonOptions)
                      ?? throw new InvalidDataException("MOD 列表为空或格式无效。");
        ClearInvalidCatalogOrigins(profile);
        // File contents are verified when a build uses a MOD, not on every
        // startup or profile save, so externally added/changed files can be
        // reconciled through the explicit refresh action.
        Validate(profile, modsDirectory, verifyFiles: false);
        return profile;
    }

    public static void Save(string profilePath, string modsDirectory, ModProfile profile)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(profilePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(modsDirectory);
        ArgumentNullException.ThrowIfNull(profile);
        Validate(profile, modsDirectory, verifyFiles: false);

        var fullPath = Path.GetFullPath(profilePath);
        var directory = Path.GetDirectoryName(fullPath)
                        ?? throw new InvalidOperationException("MOD 配置目录无效。");
        Directory.CreateDirectory(directory);
        var temporary = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(profile, JsonOptions);
            using (var stream = new FileStream(
                       temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                       4096, FileOptions.WriteThrough))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, fullPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    public static string ComputeSha256(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    /// <summary>
    /// Compares simple natural version strings such as 1.2.3, v2, or 2026.12.
    /// Numeric components are compared numerically and text components
    /// case-insensitively.
    /// </summary>
    public static int CompareVersions(string? left, string? right)
    {
        var leftParts = TokenizeVersion(left);
        var rightParts = TokenizeVersion(right);
        for (var index = 0; index < Math.Max(leftParts.Count, rightParts.Count); index++)
        {
            if (index >= leftParts.Count)
                return IsZeroToken(rightParts[index]) ? 0 : -1;
            if (index >= rightParts.Count)
                return IsZeroToken(leftParts[index]) ? 0 : 1;

            var a = leftParts[index];
            var b = rightParts[index];
            int comparison;
            if (a.All(char.IsDigit) && b.All(char.IsDigit))
            {
                var normalizedA = a.TrimStart('0');
                var normalizedB = b.TrimStart('0');
                normalizedA = normalizedA.Length == 0 ? "0" : normalizedA;
                normalizedB = normalizedB.Length == 0 ? "0" : normalizedB;
                comparison = normalizedA.Length.CompareTo(normalizedB.Length);
                if (comparison == 0)
                    comparison = string.CompareOrdinal(normalizedA, normalizedB);
            }
            else
            {
                comparison = string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
            }

            if (comparison != 0)
                return comparison;
        }

        return 0;
    }

    private static List<string> TokenizeVersion(string? value) =>
        Regex.Matches(value?.Trim() ?? string.Empty, @"\d+|[^\d]+")
            .Select(match => match.Value.Trim())
            .Where(part => part.Length > 0)
            .ToList();

    private static bool IsZeroToken(string value) =>
        value.All(char.IsDigit) && value.Trim('0').Length == 0;

    private static void Validate(ModProfile profile, string modsDirectory, bool verifyFiles)
    {
        if (profile.Version != 1 || profile.Mods is null || profile.Mods.Count > 256)
            throw new InvalidDataException("MOD 列表版本不受支持。");

        var root = Path.GetFullPath(modsDirectory).TrimEnd(Path.DirectorySeparatorChar) +
                   Path.DirectorySeparatorChar;
        RejectReparseChain(root);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in profile.Mods)
        {
            if (entry is null ||
                string.IsNullOrWhiteSpace(entry.Id) ||
                string.IsNullOrWhiteSpace(entry.Name) ||
                string.IsNullOrWhiteSpace(entry.FilePath) ||
                string.IsNullOrWhiteSpace(entry.Sha256) ||
                !Guid.TryParseExact(entry.Id, "N", out _) ||
                !ids.Add(entry.Id) ||
                entry.Name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                entry.Size <= 0 ||
                entry.Sha256.Length != 64 ||
                !entry.Sha256.All(Uri.IsHexDigit) ||
                (!string.IsNullOrEmpty(entry.IconHash) && !ModIconCache.IsValidHash(entry.IconHash)))
            {
                throw new InvalidDataException("MOD 列表中有无效条目。");
            }

            if (!Path.GetExtension(entry.Name).Equals(".fbmod", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("当前只支持 .fbmod 文件。");

            var fullPath = Path.GetFullPath(entry.FilePath);
            if (!fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("MOD 文件必须保存在 Tonga-Pilot 的 MOD 目录中。");
            if (!Path.GetFileName(fullPath).Equals(entry.Name, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("MOD 名称和文件路径不一致。");
            if (!verifyFiles)
            {
                RejectReparseChain(fullPath);
                if (File.Exists(fullPath))
                {
                    var fileAttributes = File.GetAttributes(fullPath);
                    if ((fileAttributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                        throw new InvalidDataException("MOD 路径不是普通文件。");
                }
                continue;
            }

            RejectReparseChain(fullPath);
            var attributes = File.GetAttributes(fullPath);
            if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                throw new InvalidDataException("MOD 路径不是普通文件。");
            var info = new FileInfo(fullPath);
            if (info.Length != entry.Size ||
                !string.Equals(ComputeSha256(fullPath), entry.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("MOD 文件已变化，请重新导入后再启动。");
            }
        }
    }

    private static void RejectReparseChain(string path)
    {
        var full = Path.GetFullPath(path);
        var current = File.Exists(full) ? Path.GetDirectoryName(full)! : full;
        for (var directory = new DirectoryInfo(current); directory is not null; directory = directory.Parent)
        {
            if (directory.Exists && (directory.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("MOD 目录包含链接或重定向目录。");
        }
    }

    private static void ClearInvalidCatalogOrigins(ModProfile profile)
    {
        if (profile.Mods is null)
            return;
        foreach (var entry in profile.Mods)
        {
            if (entry?.CatalogOrigin is not { } origin)
                continue;
            var valid = !string.IsNullOrWhiteSpace(origin.ModId) &&
                        !string.IsNullOrWhiteSpace(origin.ArtifactId) &&
                        !string.IsNullOrWhiteSpace(origin.Version) &&
                        !string.IsNullOrWhiteSpace(origin.SnapshotRevision) &&
                        origin.ArtifactSha256.Length == 64 &&
                        origin.ArtifactSha256.All(Uri.IsHexDigit) &&
                        string.Equals(origin.ArtifactSha256, entry.Sha256, StringComparison.OrdinalIgnoreCase);
            if (!valid)
                entry.CatalogOrigin = null;
        }
    }
}
