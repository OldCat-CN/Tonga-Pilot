using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace TongaPilot.Core;

public sealed class LauncherUpdatePlanFile
{
    public string Path { get; set; } = string.Empty;
    public long Size { get; set; }
    public string Sha256 { get; set; } = string.Empty;
}

/// <summary>
/// Hand-off document for the staged helper process. Every path is absolute so
/// the helper can work from a staging directory without mistaking it for the
/// installed launcher directory.
/// </summary>
public sealed class LauncherUpdatePlan
{
    public const int SupportedSchemaVersion = 1;

    public int SchemaVersion { get; set; } = SupportedSchemaVersion;
    public string SourceVersion { get; set; } = string.Empty;
    public string TargetVersion { get; set; } = string.Empty;
    public string RepositoryUrl { get; set; } = string.Empty;
    public string Flavor { get; set; } = string.Empty;
    public string RuntimeSha256 { get; set; } = string.Empty;
    public string AssetFileName { get; set; } = string.Empty;
    public string AssetSha256 { get; set; } = string.Empty;
    public string InstallDirectory { get; set; } = string.Empty;
    public string StagingDirectory { get; set; } = string.Empty;
    public string ExecutableName { get; set; } = LauncherUpdatePackage.ExecutableName;
    public int ParentProcessId { get; set; }
    public string ResultPath { get; set; } = string.Empty;
    public List<LauncherUpdatePlanFile> Files { get; set; } = new();

    public static LauncherUpdatePlan Create(
        string sourceVersion,
        string targetVersion,
        LauncherUpdateRepository repository,
        string flavor,
        LauncherReleaseManifest manifest,
        LauncherReleaseAsset asset,
        string installDirectory,
        string stagingDirectory,
        string resultPath,
        int parentProcessId,
        IEnumerable<LauncherUpdateFile> files)
    {
        var plan = new LauncherUpdatePlan
        {
            SchemaVersion = SupportedSchemaVersion,
            SourceVersion = sourceVersion,
            TargetVersion = targetVersion,
            RepositoryUrl = repository.Url,
            Flavor = flavor,
            RuntimeSha256 = manifest.RuntimeSha256,
            AssetFileName = asset.FileName,
            AssetSha256 = asset.Sha256,
            InstallDirectory = Path.GetFullPath(installDirectory),
            StagingDirectory = Path.GetFullPath(stagingDirectory),
            ParentProcessId = parentProcessId,
            ResultPath = Path.GetFullPath(resultPath),
            Files = files.Select(file => new LauncherUpdatePlanFile
            {
                Path = file.RelativePath,
                Size = file.Size,
                Sha256 = file.Sha256
            }).ToList()
        };
        plan.Validate();
        return plan;
    }

    public void Save(string path)
    {
        Validate();
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        var temp = path + ".tmp";
        File.WriteAllText(
            temp,
            JsonSerializer.Serialize(this, JsonHelpers.PrettyOptions) + Environment.NewLine,
            new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
    }

    public static LauncherUpdatePlan Load(string path)
    {
        var plan = JsonSerializer.Deserialize<LauncherUpdatePlan>(
            File.ReadAllText(path, Encoding.UTF8),
            JsonHelpers.PrettyOptions) ?? throw new InvalidDataException("The update plan is empty.");
        plan.Validate();
        return plan;
    }

    public void Validate()
    {
        if (SchemaVersion != SupportedSchemaVersion)
            throw new InvalidDataException($"Unsupported update plan schema: {SchemaVersion}.");
        if (!LauncherSemanticVersion.TryParse(TargetVersion, out _))
            throw new InvalidDataException("The update plan target version is invalid.");
        if (ParentProcessId < 0)
            throw new InvalidDataException("The update plan parent process is invalid.");
        if (!Path.IsPathFullyQualified(InstallDirectory) || !Path.IsPathFullyQualified(StagingDirectory))
            throw new InvalidDataException("The update plan directories must be absolute.");
        if (string.IsNullOrWhiteSpace(ResultPath) || !Path.IsPathFullyQualified(ResultPath))
            throw new InvalidDataException("The update plan result path must be absolute.");
        if (!string.Equals(ExecutableName, LauncherUpdatePackage.ExecutableName, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The update plan executable name is invalid.");
        if (string.IsNullOrWhiteSpace(AssetFileName) ||
            !string.Equals(Path.GetFileName(AssetFileName), AssetFileName, StringComparison.Ordinal))
        {
            throw new InvalidDataException("The update plan asset name is invalid.");
        }

        if (Files.Count == 0)
            throw new InvalidDataException("The update plan has no files.");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Files)
        {
            if (!LauncherUpdatePackage.IsSafeRelativePath(file.Path) ||
                LauncherUpdatePackage.IsUserManagedPath(file.Path) ||
                !seen.Add(file.Path))
            {
                throw new InvalidDataException("The update plan contains an invalid file path.");
            }
            if (file.Size <= 0 || file.Sha256.Length != 64 ||
                !file.Sha256.All(character => Uri.IsHexDigit(character)))
            {
                throw new InvalidDataException("The update plan contains an invalid file entry.");
            }
        }
        if (!Files.Any(file => string.Equals(file.Path, ExecutableName, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("The update plan does not contain the launcher executable.");
    }
}

public sealed class LauncherUpdateResult
{
    public string Status { get; set; } = "failed";
    public string FromVersion { get; set; } = string.Empty;
    public string ToVersion { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public DateTimeOffset CompletedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public bool Succeeded => string.Equals(Status, "succeeded", StringComparison.OrdinalIgnoreCase);

    public void Save(string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        var temp = path + ".tmp";
        File.WriteAllText(
            temp,
            JsonSerializer.Serialize(this, JsonHelpers.PrettyOptions) + Environment.NewLine,
            new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
    }

    public static LauncherUpdateResult? ReadAndDelete(string path)
    {
        if (!File.Exists(path))
            return null;
        try
        {
            var result = JsonSerializer.Deserialize<LauncherUpdateResult>(
                File.ReadAllText(path, Encoding.UTF8),
                JsonHelpers.PrettyOptions);
            File.Delete(path);
            return result;
        }
        catch
        {
            try { File.Delete(path); } catch { }
            return null;
        }
    }
}

public sealed record LauncherUpdateApplyOutcome(bool Success, bool RolledBack, bool ShouldRelaunch, string Message);
