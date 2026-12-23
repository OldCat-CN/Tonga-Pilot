using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace TongaPilot.Core;

/// <summary>
/// Applies an already verified staged update after the old launcher process
/// has exited. Files are verified again before replacement; a failure rolls
/// back every completed replacement.
/// </summary>
public static class LauncherUpdateApplier
{
    private const int ParentWaitMilliseconds = 60_000;

    public static LauncherUpdateApplyOutcome Apply(
        LauncherUpdatePlan plan,
        Action<string>? log = null,
        Func<bool>? isGameRunning = null)
    {
        try
        {
            plan.Validate();
            if (plan.ParentProcessId > 0 && !WaitForParent(plan.ParentProcessId, log))
                return new(false, false, false, "The previous launcher process did not exit in time.");

            if (isGameRunning?.Invoke() == true)
                return new(false, false, true, "Battlefield V is running; the update was not applied.");

            VerifyStagedFiles(plan);
            ApplyFiles(plan, log);
            return new(true, false, true, $"Updated to {plan.TargetVersion}.");
        }
        catch (Exception ex)
        {
            log?.Invoke("Update apply failed: " + ex.Message);
            return new(false, false, true, ex.Message);
        }
    }

    private static bool WaitForParent(int processId, Action<string>? log)
    {
        try
        {
            using var parent = Process.GetProcessById(processId);
            if (parent.WaitForExit(ParentWaitMilliseconds))
                return true;
            log?.Invoke($"The previous launcher process {processId} is still running.");
            return false;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    private static void VerifyStagedFiles(LauncherUpdatePlan plan)
    {
        foreach (var file in plan.Files)
        {
            var staged = LauncherUpdatePackage.SafeTargetPath(plan.StagingDirectory, file.Path);
            if (!File.Exists(staged))
                throw new FileNotFoundException("A staged update file is missing.", staged);
            var info = new FileInfo(staged);
            if (info.Length != file.Size ||
                !string.Equals(LauncherUpdatePackage.ComputeSha256(staged), file.Sha256,
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"A staged update file failed verification: {file.Path}");
            }
        }
    }

    private static void ApplyFiles(LauncherUpdatePlan plan, Action<string>? log)
    {
        var installRoot = Path.GetFullPath(plan.InstallDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var token = Guid.NewGuid().ToString("N");
        var backupRoot = Path.Combine(installRoot, ".TongaPilot-update-backup-" + token);
        var applied = new List<AppliedFile>();
        try
        {
            var ordered = plan.Files
                .OrderBy(file => string.Equals(file.Path, plan.ExecutableName, StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                .ThenBy(file => file.Path, StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var file in ordered)
            {
                var source = LauncherUpdatePackage.SafeTargetPath(plan.StagingDirectory, file.Path);
                var target = LauncherUpdatePackage.SafeTargetPath(installRoot, file.Path);
                var parent = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(parent))
                    Directory.CreateDirectory(parent);

                var temp = target + ".update-" + token;
                File.Copy(source, temp, overwrite: true);
                var backup = Path.Combine(backupRoot, file.Path.Replace('/', Path.DirectorySeparatorChar));
                var existed = File.Exists(target);
                try
                {
                    if (existed)
                    {
                        var backupDirectory = Path.GetDirectoryName(backup);
                        if (!string.IsNullOrEmpty(backupDirectory))
                            Directory.CreateDirectory(backupDirectory);
                        File.Replace(temp, target, backup, ignoreMetadataErrors: true);
                    }
                    else
                    {
                        File.Move(temp, target);
                    }
                }
                finally
                {
                    if (File.Exists(temp))
                    {
                        try { File.Delete(temp); } catch { }
                    }
                }

                applied.Add(new AppliedFile(target, existed ? backup : null));
                log?.Invoke($"Replaced {file.Path}");
            }

            try
            {
                if (Directory.Exists(backupRoot))
                    Directory.Delete(backupRoot, recursive: true);
            }
            catch (Exception ex)
            {
                log?.Invoke("Could not remove the update backup directory: " + ex.Message);
            }
        }
        catch (Exception ex)
        {
            log?.Invoke("Update file replacement failed; rolling back: " + ex.Message);
            var rollbackFailed = false;
            for (var i = applied.Count - 1; i >= 0; i--)
            {
                var item = applied[i];
                try
                {
                    if (item.BackupPath is not null)
                    {
                        File.Copy(item.BackupPath, item.TargetPath, overwrite: true);
                    }
                    else if (File.Exists(item.TargetPath))
                    {
                        File.Delete(item.TargetPath);
                    }
                }
                catch (Exception rollbackException)
                {
                    rollbackFailed = true;
                    log?.Invoke("Rollback failed for " + item.TargetPath + ": " + rollbackException.Message);
                }
            }

            try
            {
                if (Directory.Exists(backupRoot))
                    Directory.Delete(backupRoot, recursive: true);
            }
            catch
            {
                // The backup directory is left for manual recovery.
            }

            if (rollbackFailed)
                throw new IOException("Update replacement failed and rollback was incomplete.", ex);
            throw;
        }
    }

    private sealed record AppliedFile(string TargetPath, string? BackupPath);
}
