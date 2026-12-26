using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace TongaPilot.Core;

/// <summary>
/// Applies an already verified staged update after the old launcher process
/// has exited. The launcher-owned installation tree is replaced as a whole so
/// files removed by a new release cannot survive an update. The user-managed
/// bundled Bot tree is copied into the candidate before the directory switch
/// and is never overwritten by launcher updater files.
/// </summary>
public static class LauncherUpdateApplier
{
    private const int ParentWaitMilliseconds = 60_000;
    private const string BotsDirectoryName = "bots";
    private static readonly TimeSpan MoveRetryDelay = TimeSpan.FromMilliseconds(150);
    private const int MoveAttempts = 20;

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
            ReplaceInstallDirectory(plan, log);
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

    private static void ReplaceInstallDirectory(LauncherUpdatePlan plan, Action<string>? log)
    {
        var installRoot = Path.GetFullPath(plan.InstallDirectory);
        var pathRoot = Path.GetPathRoot(installRoot);
        if (string.IsNullOrEmpty(pathRoot) ||
            string.Equals(
                Path.TrimEndingDirectorySeparator(installRoot),
                Path.TrimEndingDirectorySeparator(pathRoot),
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The launcher installation directory cannot be a drive root.");
        }
        if (!Directory.Exists(installRoot))
            throw new DirectoryNotFoundException("The launcher installation directory was not found.");

        installRoot = Path.TrimEndingDirectorySeparator(installRoot);
        var parent = Path.GetDirectoryName(installRoot);
        var installName = Path.GetFileName(installRoot);
        if (string.IsNullOrEmpty(parent) || string.IsNullOrEmpty(installName))
            throw new InvalidDataException("The launcher installation directory is invalid.");

        var token = Guid.NewGuid().ToString("N");
        var candidate = Path.Combine(parent, "." + installName + ".TongaPilot-next-" + token);
        var backup = Path.Combine(parent, "." + installName + ".TongaPilot-previous-" + token);
        var newMoved = false;
        try
        {
            CopyPayloadToCandidate(plan, candidate);
            CopyBotsToCandidate(installRoot, candidate, log);

            MoveDirectory(installRoot, backup);
            try
            {
                MoveDirectory(candidate, installRoot);
                newMoved = true;
            }
            catch (Exception installException)
            {
                try
                {
                    MoveDirectory(backup, installRoot);
                }
                catch (Exception restoreException)
                {
                    throw new IOException(
                        "The new installation could not be put in place and the previous installation could not be restored.",
                        new AggregateException(installException, restoreException));
                }
                throw;
            }

            log?.Invoke("Replaced the launcher installation directory; preserved the bundled Bot tree.");
            TryDelete(backup, log, "update backup");
        }
        finally
        {
            if (!newMoved)
                TryDelete(candidate, log, "candidate installation");
        }
    }

    private static void CopyPayloadToCandidate(LauncherUpdatePlan plan, string candidate)
    {
        Directory.CreateDirectory(candidate);
        foreach (var file in plan.Files)
        {
            var source = LauncherUpdatePackage.SafeTargetPath(plan.StagingDirectory, file.Path);
            var target = LauncherUpdatePackage.SafeTargetPath(candidate, file.Path);
            var parent = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(parent))
                Directory.CreateDirectory(parent);
            File.Copy(source, target, overwrite: false);
        }
    }

    private static void CopyBotsToCandidate(string installRoot, string candidate, Action<string>? log)
    {
        var botsSource = Path.Combine(installRoot, BotsDirectoryName);
        if (!Directory.Exists(botsSource))
        {
            if (File.Exists(botsSource))
                throw new InvalidDataException("The existing bots path is not a directory.");
            log?.Invoke("The existing installation has no bundled Bot directory; continuing without Bot data.");
            return;
        }

        CopyDirectoryTree(botsSource, Path.Combine(candidate, BotsDirectoryName));
        log?.Invoke("Copied the existing Bot tree into the update candidate.");
    }

    private static void CopyDirectoryTree(string source, string destination)
    {
        var sourceAttributes = File.GetAttributes(source);
        if ((sourceAttributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("The bundled Bot directory contains a reparse point.");

        Directory.CreateDirectory(destination);
        foreach (var entry in Directory.EnumerateFileSystemEntries(source))
        {
            var attributes = File.GetAttributes(entry);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("The bundled Bot tree contains a reparse point.");
            var target = Path.Combine(destination, Path.GetFileName(entry));
            if ((attributes & FileAttributes.Directory) != 0)
                CopyDirectoryTree(entry, target);
            else
                File.Copy(entry, target, overwrite: false);
        }
    }

    private static void MoveDirectory(string source, string destination)
    {
        for (var attempt = 0; attempt < MoveAttempts; attempt++)
        {
            try
            {
                Directory.Move(source, destination);
                return;
            }
            catch (Exception ex) when (
                (ex is IOException or UnauthorizedAccessException) && attempt + 1 < MoveAttempts)
            {
                Thread.Sleep(MoveRetryDelay);
            }
        }
    }

    private static void TryDelete(string path, Action<string>? log, string description)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (Exception ex)
        {
            log?.Invoke($"Could not remove the {description} directory: {ex.Message}");
        }
    }
}
