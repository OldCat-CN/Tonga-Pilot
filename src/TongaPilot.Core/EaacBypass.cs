using System;
using System.IO;

namespace TongaPilot.Core;

/// <summary>
/// Mirrors the original TONGA launcher's EA AntiCheat handling: temporarily
/// rename EAAntiCheat.GameServiceLauncher.exe to its .bak name before BFV is
/// launched, then move it back after Tonga.dll has been injected (or when the
/// user leaves the start flow or closes the launcher).
/// </summary>
public enum EaacBypassOutcome
{
    Disabled,
    AlreadyDisabled,
    Restored,
    AlreadyRestored,
    NotInstalled,
    Conflict,
    Failed
}

public sealed record EaacBypassResult(
    EaacBypassOutcome Outcome,
    string Message,
    string ActivePath,
    string BackupPath)
{
    public bool UsableForLaunch => Outcome is
        EaacBypassOutcome.Disabled or
        EaacBypassOutcome.AlreadyDisabled or
        EaacBypassOutcome.NotInstalled;

    public bool RestoreSucceeded => Outcome is
        EaacBypassOutcome.Restored or
        EaacBypassOutcome.AlreadyRestored or
        EaacBypassOutcome.NotInstalled;
}

public static class EaacBypass
{
    public const string ActiveFileName = "EAAntiCheat.GameServiceLauncher.exe";
    public const string BackupFileName = ActiveFileName + ".bak";

    public static (string ActivePath, string BackupPath) GetPaths(string gameExecutablePath)
    {
        if (string.IsNullOrWhiteSpace(gameExecutablePath))
            throw new ArgumentException("The BFV executable path is required.", nameof(gameExecutablePath));

        var normalized = Path.GetFullPath(gameExecutablePath);
        var directory = Path.GetDirectoryName(normalized);
        if (string.IsNullOrWhiteSpace(directory))
            throw new ArgumentException("The BFV executable must be a file inside an installation directory.", nameof(gameExecutablePath));

        return (
            Path.Combine(directory, ActiveFileName),
            Path.Combine(directory, BackupFileName));
    }

    /// <summary>
    /// Renames the active EAAC launcher to its .bak name. This overwrites an
    /// existing .bak file, matching the original launcher's MoveFile behavior.
    /// </summary>
    public static EaacBypassResult Disable(string gameExecutablePath)
    {
        string activePath;
        string backupPath;
        try
        {
            (activePath, backupPath) = GetPaths(gameExecutablePath);
        }
        catch (Exception ex)
        {
            return new EaacBypassResult(EaacBypassOutcome.Failed,
                "Could not resolve the EAAC path: " + ex.Message, string.Empty, string.Empty);
        }

        try
        {
            var activeExists = File.Exists(activePath);
            var backupExists = File.Exists(backupPath);

            if (!activeExists)
            {
                return backupExists
                    ? new EaacBypassResult(EaacBypassOutcome.AlreadyDisabled,
                        "EAAC is already temporarily disabled (" + backupPath + " exists).", activePath, backupPath)
                    : new EaacBypassResult(EaacBypassOutcome.NotInstalled,
                        "EAAntiCheat.GameServiceLauncher.exe was not found next to bfv.exe.", activePath, backupPath);
            }

            File.Move(activePath, backupPath, overwrite: true);
            return new EaacBypassResult(EaacBypassOutcome.Disabled,
                "EAAC was temporarily disabled by renaming " + Path.GetFileName(activePath) +
                " to " + Path.GetFileName(backupPath) + ".", activePath, backupPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new EaacBypassResult(EaacBypassOutcome.Failed,
                "Could not disable EAAC: " + ex.Message, activePath, backupPath);
        }
    }

    /// <summary>
    /// Restores EAAntiCheat.GameServiceLauncher.exe from .bak. Like the
    /// original launcher's rename(), this does not overwrite an existing active
    /// file; if both files exist the result is a conflict and both are kept.
    /// </summary>
    public static EaacBypassResult Restore(string gameExecutablePath)
    {
        string activePath;
        string backupPath;
        try
        {
            (activePath, backupPath) = GetPaths(gameExecutablePath);
        }
        catch (Exception ex)
        {
            return new EaacBypassResult(EaacBypassOutcome.Failed,
                "Could not resolve the EAAC path: " + ex.Message, string.Empty, string.Empty);
        }

        try
        {
            var activeExists = File.Exists(activePath);
            var backupExists = File.Exists(backupPath);

            if (!backupExists)
            {
                return activeExists
                    ? new EaacBypassResult(EaacBypassOutcome.AlreadyRestored,
                        "EAAC is already in its normal state.", activePath, backupPath)
                    : new EaacBypassResult(EaacBypassOutcome.NotInstalled,
                        "EAAntiCheat.GameServiceLauncher.exe and its .bak file were not found next to bfv.exe.",
                        activePath, backupPath);
            }

            if (activeExists)
            {
                return new EaacBypassResult(EaacBypassOutcome.Conflict,
                    "Both EAAntiCheat.GameServiceLauncher.exe and its .bak file exist; leaving them unchanged.",
                    activePath, backupPath);
            }

            File.Move(backupPath, activePath);
            return new EaacBypassResult(EaacBypassOutcome.Restored,
                "EAAC was restored by renaming " + Path.GetFileName(backupPath) +
                " to " + Path.GetFileName(activePath) + ".", activePath, backupPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new EaacBypassResult(EaacBypassOutcome.Failed,
                "Could not restore EAAC: " + ex.Message, activePath, backupPath);
        }
    }

    public static bool IsTemporarilyDisabled(string gameExecutablePath)
    {
        try
        {
            var (active, backup) = GetPaths(gameExecutablePath);
            return !File.Exists(active) && File.Exists(backup);
        }
        catch
        {
            return false;
        }
    }
}
