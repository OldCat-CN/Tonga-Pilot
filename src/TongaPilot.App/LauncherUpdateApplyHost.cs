using System.Diagnostics;
using System.IO;
using TongaPilot.Core;
using TongaPilot.Platform;

namespace TongaPilot;

/// <summary>
/// Headless helper mode dispatched before WinUI/WinRT initialization. The
/// staged launcher executable runs this path so replacing the installed UI
/// payload can never depend on creating a WinUI window.
/// </summary>
internal static class LauncherUpdateApplyHost
{
    private const string ApplyArgument = "--apply-update";

    public static bool TryGetPlanPath(string[] args, out string planPath)
    {
        planPath = string.Empty;
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (!string.Equals(args[i], ApplyArgument, StringComparison.OrdinalIgnoreCase))
                continue;
            var value = args[i + 1]?.Trim();
            if (string.IsNullOrWhiteSpace(value))
                return false;
            planPath = value;
            return true;
        }
        return false;
    }

    public static void Run(string planPath)
    {
        var paths = AppPaths.Default;
        var log = new LauncherLog(paths.LauncherLogPath);
        LauncherUpdatePlan? plan = null;
        try
        {
            var fullPlanPath = Path.GetFullPath(planPath);
            if (!IsUnderDirectory(fullPlanPath, paths.LauncherUpdatesDirectory))
                throw new InvalidDataException("The update plan is outside the launcher update directory.");

            plan = LauncherUpdatePlan.Load(fullPlanPath);
            log.Info($"Applying launcher update {plan.SourceVersion} -> {plan.TargetVersion} " +
                     $"({plan.Flavor}, {plan.RepositoryUrl}).");
            var outcome = LauncherUpdateApplier.Apply(
                plan,
                log.Info,
                () => BfvLocator.FindAllRunning().Count > 0);
            if (outcome.Success)
                log.Info($"Launcher update applied: {plan.TargetVersion}.");
            else
                log.Warn($"Launcher update failed: {outcome.Message}");

            if (!outcome.ShouldRelaunch)
                return;

            var result = new LauncherUpdateResult
            {
                Status = outcome.Success ? "succeeded" : "failed",
                FromVersion = plan.SourceVersion,
                ToVersion = plan.TargetVersion,
                Message = outcome.Message,
                CompletedAtUtc = DateTimeOffset.UtcNow
            };
            try
            {
                result.Save(plan.ResultPath);
            }
            catch (Exception ex)
            {
                log.Warn("Could not write the launcher update result: " + ex.Message);
            }

            LaunchInstalledLauncher(plan, log);
        }
        catch (Exception ex)
        {
            log.Error("Launcher update helper failed: " + ex.Message);
            if (plan is not null)
            {
                try
                {
                    new LauncherUpdateResult
                    {
                        Status = "failed",
                        FromVersion = plan.SourceVersion,
                        ToVersion = plan.TargetVersion,
                        Message = ex.Message,
                        CompletedAtUtc = DateTimeOffset.UtcNow
                    }.Save(plan.ResultPath);
                }
                catch
                {
                    // The original version is still present; the log keeps the details.
                }
                LaunchInstalledLauncher(plan, log);
            }
        }
    }

    private static void LaunchInstalledLauncher(LauncherUpdatePlan plan, LauncherLog log)
    {
        var executable = Path.Combine(plan.InstallDirectory, plan.ExecutableName);
        try
        {
            if (!File.Exists(executable))
                throw new FileNotFoundException("The installed launcher was not found after update.", executable);
            Process.Start(new ProcessStartInfo(executable)
            {
                WorkingDirectory = plan.InstallDirectory,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            log.Error("Could not restart the installed launcher: " + ex.Message);
            try
            {
                NativeMessageBox.ShowWarning(
                    LauncherLocalization.T("Tonga-Pilot 更新"),
                    LauncherLocalization.T("更新已处理，但无法自动重新启动启动器。请手动运行 TongaPilotLauncher.exe。"));
            }
            catch
            {
                // Nothing else can be done from the helper process.
            }
        }
    }

    private static bool IsUnderDirectory(string path, string directory)
    {
        var root = Path.GetFullPath(directory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var prefix = root + Path.DirectorySeparatorChar;
        return string.Equals(path, root, StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }
}
