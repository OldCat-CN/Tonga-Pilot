using System;
using System.IO;
using System.Security.Cryptography;

namespace TongaPilot.Core;

/// <summary>
/// Records the game-directory layout owned by MOD launches. A pre-existing
/// Frosty loader is reused and never removed; a loader copied by the launcher
/// is removed again, and an original game bcrypt.dll is restored from backup.
/// </summary>
public sealed class GameLoaderLayoutState
{
    public int Version { get; set; } = ModGameLoader.LayoutStateVersion;
    public string GameDirectory { get; set; } = string.Empty;
    public string LoaderSha256 { get; set; } = string.Empty;
    public bool LoaderCreatedByLauncher { get; set; }
    public bool BcryptWasPresent { get; set; }
    public string BcryptOriginalSha256 { get; set; } = string.Empty;
    public string BcryptBackupPath { get; set; } = string.Empty;
}

/// <summary>
/// Pure file-layout operations shared by the net8 launcher and the net472
/// modifier installer. JSON persistence stays in each host so this file only
/// depends on BCL APIs available on both target frameworks.
/// </summary>
public static class ModGameLoader
{
    public const int LayoutStateVersion = 1;
    public const string LoaderFileName = "CryptBase.dll";
    public const string BcryptFileName = "bcrypt.dll";
    public const string LoaderSha256 =
        "3E87682118E593F334BA665826E2A6AB85BA460F2E1FE95B173A7199863AD454";

    private const string GameExecutableName = "bfv.exe";
    private const string StateMissingMessage =
        "MOD 启动组件状态记录缺失或损坏，请前往 MOD 管理页点击“保存修改”修复。";
    private const string LoaderMissingMessage =
        "MOD 启动组件缺失或已被修改，请前往 MOD 管理页点击“保存修改”修复。";
    private const string LayoutChangedMessage =
        "MOD 启动环境已发生变化，请前往 MOD 管理页点击“保存修改”修复。";
    private const string BackupMissingMessage =
        "MOD 启动组件恢复文件缺失或损坏，请前往 MOD 管理页点击“保存修改”修复。";
    private const string SourceInvalidMessage =
        "启动器内置的 MOD 启动组件缺失或已损坏，请重新解压完整启动器目录。";
    private const string UnknownLoaderMessage =
        "BFV 游戏目录中存在未识别的 CryptBase.dll，无法安全替换。请先备份并移走该文件后重试。";
    private const string BcryptInvalidMessage =
        "BFV 游戏目录中的 bcrypt.dll 无法安全处理。请先备份并移走该文件后重试。";
    private const string BcryptBackupFailedMessage =
        "无法安全备份 BFV 游戏目录中的 bcrypt.dll，已停止安装。";
    private const string BcryptRestoreMismatchMessage =
        "BFV 游戏目录中的 bcrypt.dll 与原始备份不一致，无法自动恢复。请先备份并移走该文件后重试。";
    private const string LoaderChangedMessage =
        "BFV 游戏目录中的 CryptBase.dll 已被修改，无法自动移除。请先备份并移走该文件后重试。";
    private const string BcryptRestoreFailedMessage =
        "无法恢复 BFV 游戏目录中的 bcrypt.dll，请关闭占用游戏文件的程序后重试。";

    public static string GetLoaderSourcePath(string runtimeDirectory) =>
        Path.Combine(runtimeDirectory, "ThirdParty", LoaderFileName);

    public static string GetLoaderTargetPath(string gameDirectory) =>
        Path.Combine(gameDirectory, LoaderFileName);

    public static string GetBcryptTargetPath(string gameDirectory) =>
        Path.Combine(gameDirectory, BcryptFileName);

    public static string GetStatePath(string launcherDataDirectory) =>
        Path.Combine(launcherDataDirectory, "profiles", "game-loader.json");

    public static string GetBackupDirectory(string launcherDataDirectory) =>
        Path.Combine(launcherDataDirectory, "game-loader-backup");

    public static string ComputeSha256(string path)
    {
        using var sha = SHA256.Create();
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var hash = sha.ComputeHash(stream);
        return BitConverter.ToString(hash).Replace("-", string.Empty);
    }

    public static bool IsRegularFile(string path)
    {
        try
        {
            if (!File.Exists(path))
                return false;
            var attributes = File.GetAttributes(path);
            return (attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static bool IsExpectedLoader(string path, string? expectedSha256 = null)
    {
        var expected = expectedSha256 ?? LoaderSha256;
        if (!IsRegularFile(path))
            return false;
        try
        {
            return string.Equals(ComputeSha256(path), expected, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static void ValidateInstalledLayout(
        string gameDirectory,
        string launcherDataDirectory,
        GameLoaderLayoutState? state,
        string? expectedSha256 = null)
    {
        var expected = expectedSha256 ?? LoaderSha256;
        var fullGameDirectory = NormalizeDirectory(gameDirectory);
        var fullLauncherDataDirectory = NormalizeDirectory(launcherDataDirectory);
        if (state is null ||
            state.Version != LayoutStateVersion ||
            string.IsNullOrWhiteSpace(state.GameDirectory) ||
            !DirectoryEquals(state.GameDirectory, fullGameDirectory) ||
            !string.Equals(state.LoaderSha256, expected, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(StateMissingMessage);
        }

        var loaderTarget = GetLoaderTargetPath(fullGameDirectory);
        if (!IsRegularFile(loaderTarget) ||
            !string.Equals(ComputeSha256(loaderTarget), expected, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(LoaderMissingMessage);
        }

        if (ExistsAsFileOrDirectory(GetBcryptTargetPath(fullGameDirectory)))
            throw new InvalidDataException(LayoutChangedMessage);

        if (state.BcryptWasPresent)
        {
            var backupRoot = GetBackupDirectory(fullLauncherDataDirectory);
            if (string.IsNullOrWhiteSpace(state.BcryptOriginalSha256) ||
                !IsBackupUnderRoot(state.BcryptBackupPath, backupRoot) ||
                !IsRegularFile(state.BcryptBackupPath) ||
                !string.Equals(ComputeSha256(state.BcryptBackupPath), state.BcryptOriginalSha256,
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(BackupMissingMessage);
            }
        }
        else if (!string.IsNullOrWhiteSpace(state.BcryptOriginalSha256) ||
                 !string.IsNullOrWhiteSpace(state.BcryptBackupPath))
        {
            throw new InvalidDataException(StateMissingMessage);
        }
    }

    /// <summary>
    /// Launch-time validation only needs the actual files used by BFV. The
    /// ownership record is for installation and uninstall restoration, so a
    /// missing or damaged record must not block an otherwise compatible layout.
    /// </summary>
    public static void ValidateLaunchLayout(string gameDirectory, string? expectedSha256 = null)
    {
        var expected = expectedSha256 ?? LoaderSha256;
        var fullGameDirectory = NormalizeDirectory(gameDirectory);
        var loaderTarget = GetLoaderTargetPath(fullGameDirectory);
        if (!IsExpectedLoader(loaderTarget, expected))
        {
            throw new InvalidDataException(LoaderMissingMessage);
        }

        if (ExistsAsFileOrDirectory(GetBcryptTargetPath(fullGameDirectory)))
            throw new InvalidDataException(LayoutChangedMessage);
    }

    /// <summary>
    /// Makes the game directory ready for a MOD launch. The operation is
    /// idempotent and rolls back its own file changes if any step throws. The
    /// caller persists the returned state atomically; if saving the state
    /// fails, RestoreOriginalLayout with the returned state rolls this layout
    /// back to the original one.
    /// </summary>
    public static GameLoaderLayoutState EnsureInstalledLayout(
        string gameDirectory,
        string runtimeDirectory,
        string launcherDataDirectory,
        GameLoaderLayoutState? existingState,
        string? expectedSha256 = null)
    {
        var expected = expectedSha256 ?? LoaderSha256;
        var fullGameDirectory = NormalizeDirectory(gameDirectory);
        var fullRuntimeDirectory = NormalizeDirectory(runtimeDirectory);
        var fullLauncherDataDirectory = NormalizeDirectory(launcherDataDirectory);

        if (!Directory.Exists(fullGameDirectory) ||
            !File.Exists(Path.Combine(fullGameDirectory, GameExecutableName)))
        {
            throw new FileNotFoundException("找不到 BFV 游戏程序。");
        }

        var loaderSource = GetLoaderSourcePath(fullRuntimeDirectory);
        if (!IsExpectedLoader(loaderSource, expected))
            throw new InvalidDataException(SourceInvalidMessage);

        if (existingState is not null)
        {
            if (existingState.Version != LayoutStateVersion ||
                string.IsNullOrWhiteSpace(existingState.GameDirectory) ||
                !string.Equals(existingState.LoaderSha256, expected, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(StateMissingMessage);
            }

            if (!DirectoryEquals(existingState.GameDirectory, fullGameDirectory))
            {
                RestoreOriginalLayout(existingState.GameDirectory, fullLauncherDataDirectory, existingState);
                existingState = null;
            }
        }

        var loaderTarget = GetLoaderTargetPath(fullGameDirectory);
        var loaderExisted = ExistsAsFileOrDirectory(loaderTarget);
        if (loaderExisted && !IsExpectedLoader(loaderTarget, expected))
            throw new InvalidDataException(UnknownLoaderMessage);

        var loaderCreatedByLauncher = existingState?.LoaderCreatedByLauncher == true || !loaderExisted;

        var bcryptWasPresent = existingState?.BcryptWasPresent == true;
        var bcryptOriginalSha256 = existingState?.BcryptOriginalSha256 ?? string.Empty;
        var bcryptBackupPath = existingState?.BcryptBackupPath ?? string.Empty;
        var backupRoot = GetBackupDirectory(fullLauncherDataDirectory);
        if (bcryptWasPresent)
        {
            if (!IsRegularFile(bcryptBackupPath) ||
                !IsBackupUnderRoot(bcryptBackupPath, backupRoot) ||
                !string.Equals(ComputeSha256(bcryptBackupPath), bcryptOriginalSha256,
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(BackupMissingMessage);
            }
        }
        else if (!string.IsNullOrWhiteSpace(bcryptOriginalSha256) ||
                 !string.IsNullOrWhiteSpace(bcryptBackupPath))
        {
            throw new InvalidDataException(StateMissingMessage);
        }

        var copiedLoaderNow = false;
        var removedBcryptNow = false;
        string? newBackupPath = null;
        string? rollbackBcryptSource = null;
        try
        {
            if (!loaderExisted)
            {
                File.Copy(loaderSource, loaderTarget, overwrite: false);
                copiedLoaderNow = true;
                if (!IsExpectedLoader(loaderTarget, expected))
                    throw new IOException(SourceInvalidMessage);
            }

            var bcryptTarget = GetBcryptTargetPath(fullGameDirectory);
            if (ExistsAsFileOrDirectory(bcryptTarget))
            {
                if (!IsRegularFile(bcryptTarget))
                    throw new InvalidDataException(BcryptInvalidMessage);

                var currentBcryptSha256 = ComputeSha256(bcryptTarget);
                string backupSource;
                if (bcryptWasPresent &&
                    string.Equals(currentBcryptSha256, bcryptOriginalSha256, StringComparison.OrdinalIgnoreCase) &&
                    IsRegularFile(bcryptBackupPath))
                {
                    backupSource = bcryptBackupPath;
                }
                else
                {
                    Directory.CreateDirectory(backupRoot);
                    var backupCandidate = Path.Combine(
                        backupRoot, "bcrypt-" + Guid.NewGuid().ToString("N") + ".bak");
                    File.Copy(bcryptTarget, backupCandidate, overwrite: false);
                    newBackupPath = backupCandidate;
                    if (!IsRegularFile(backupCandidate) ||
                        !string.Equals(ComputeSha256(backupCandidate), currentBcryptSha256,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        throw new IOException(BcryptBackupFailedMessage);
                    }

                    backupSource = backupCandidate;
                }

                rollbackBcryptSource = backupSource;
                File.Delete(bcryptTarget);
                removedBcryptNow = true;
                bcryptWasPresent = true;
                bcryptOriginalSha256 = currentBcryptSha256;
                bcryptBackupPath = backupSource;
            }

            return new GameLoaderLayoutState
            {
                Version = LayoutStateVersion,
                GameDirectory = fullGameDirectory,
                LoaderSha256 = expected,
                LoaderCreatedByLauncher = loaderCreatedByLauncher,
                BcryptWasPresent = bcryptWasPresent,
                BcryptOriginalSha256 = bcryptWasPresent ? bcryptOriginalSha256 : string.Empty,
                BcryptBackupPath = bcryptWasPresent ? bcryptBackupPath : string.Empty
            };
        }
        catch
        {
            var bcryptTarget = GetBcryptTargetPath(fullGameDirectory);
            if (removedBcryptNow && rollbackBcryptSource is not null)
            {
                try
                {
                    if (!ExistsAsFileOrDirectory(bcryptTarget))
                        File.Copy(rollbackBcryptSource, bcryptTarget, overwrite: false);
                }
                catch
                {
                    // Keep the backup file for recovery on the next attempt.
                }
            }

            if (newBackupPath is not null && IsRegularFile(newBackupPath) && IsRegularFile(bcryptTarget))
            {
                try
                {
                    if (string.Equals(
                            ComputeSha256(newBackupPath), ComputeSha256(bcryptTarget),
                            StringComparison.OrdinalIgnoreCase))
                    {
                        File.Delete(newBackupPath);
                    }
                }
                catch
                {
                    // An orphaned backup is harmless and can be cleaned later.
                }
            }

            if (copiedLoaderNow && IsExpectedLoader(loaderTarget, expected))
            {
                try { File.Delete(loaderTarget); } catch { }
            }

            throw;
        }
    }

    /// <summary>
    /// Restores the original game-directory layout. A pre-existing loader is
    /// never removed. An original bcrypt.dll is restored and its backup is only
    /// deleted after the whole restore succeeds, so retrying is safe.
    /// </summary>
    public static void RestoreOriginalLayout(
        string gameDirectory,
        string launcherDataDirectory,
        GameLoaderLayoutState state)
    {
        var fullGameDirectory = NormalizeDirectory(gameDirectory);
        var fullLauncherDataDirectory = NormalizeDirectory(launcherDataDirectory);
        if (state.Version != LayoutStateVersion ||
            string.IsNullOrWhiteSpace(state.GameDirectory) ||
            !DirectoryEquals(state.GameDirectory, fullGameDirectory) ||
            string.IsNullOrWhiteSpace(state.LoaderSha256))
        {
            throw new InvalidDataException(StateMissingMessage);
        }

        var backupRoot = GetBackupDirectory(fullLauncherDataDirectory);
        var bcryptTarget = GetBcryptTargetPath(fullGameDirectory);
        var backupValid = false;
        var bcryptTargetMatchesOriginal = false;
        if (state.BcryptWasPresent)
        {
            bcryptTargetMatchesOriginal =
                IsRegularFile(bcryptTarget) &&
                string.Equals(ComputeSha256(bcryptTarget), state.BcryptOriginalSha256,
                    StringComparison.OrdinalIgnoreCase);
            backupValid =
                IsBackupUnderRoot(state.BcryptBackupPath, backupRoot) &&
                IsRegularFile(state.BcryptBackupPath) &&
                string.Equals(ComputeSha256(state.BcryptBackupPath), state.BcryptOriginalSha256,
                    StringComparison.OrdinalIgnoreCase);
            if (!backupValid && !bcryptTargetMatchesOriginal)
                throw new InvalidDataException(BackupMissingMessage);
            if (ExistsAsFileOrDirectory(bcryptTarget) && !bcryptTargetMatchesOriginal)
                throw new InvalidDataException(BcryptRestoreMismatchMessage);
        }
        else if (!string.IsNullOrWhiteSpace(state.BcryptOriginalSha256) ||
                 !string.IsNullOrWhiteSpace(state.BcryptBackupPath))
        {
            throw new InvalidDataException(StateMissingMessage);
        }

        var loaderTarget = GetLoaderTargetPath(fullGameDirectory);
        if (state.LoaderCreatedByLauncher && ExistsAsFileOrDirectory(loaderTarget) &&
            !IsExpectedLoader(loaderTarget, state.LoaderSha256))
        {
            throw new InvalidDataException(LoaderChangedMessage);
        }

        var copiedBcrypt = false;
        if (state.BcryptWasPresent && !bcryptTargetMatchesOriginal)
        {
            File.Copy(state.BcryptBackupPath, bcryptTarget, overwrite: false);
            copiedBcrypt = true;
            if (!IsRegularFile(bcryptTarget) ||
                !string.Equals(ComputeSha256(bcryptTarget), state.BcryptOriginalSha256,
                    StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(bcryptTarget); } catch { }
                throw new InvalidDataException(BcryptRestoreFailedMessage);
            }
        }

        try
        {
            if (state.LoaderCreatedByLauncher && IsRegularFile(loaderTarget))
            {
                if (!IsExpectedLoader(loaderTarget, state.LoaderSha256))
                    throw new InvalidDataException(LoaderChangedMessage);
                File.Delete(loaderTarget);
            }
        }
        catch
        {
            if (copiedBcrypt)
            {
                try { if (IsRegularFile(bcryptTarget)) File.Delete(bcryptTarget); } catch { }
            }
            throw;
        }

        if (state.BcryptWasPresent && backupValid && IsRegularFile(state.BcryptBackupPath))
        {
            try { File.Delete(state.BcryptBackupPath); } catch { }
        }
    }

    private static bool ExistsAsFileOrDirectory(string path) =>
        File.Exists(path) || Directory.Exists(path);

    private static bool IsBackupUnderRoot(string backupPath, string backupRoot)
    {
        if (string.IsNullOrWhiteSpace(backupPath))
            return false;
        try
        {
            var fullBackup = Path.GetFullPath(backupPath);
            var fullRoot = NormalizeDirectory(backupRoot) + Path.DirectorySeparatorChar;
            return fullBackup.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private static string NormalizeDirectory(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full) ?? string.Empty;
        return full.Length > root.Length
            ? full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            : full;
    }

    private static bool DirectoryEquals(string left, string right) =>
        string.Equals(NormalizeDirectory(left), NormalizeDirectory(right), StringComparison.OrdinalIgnoreCase);
}
