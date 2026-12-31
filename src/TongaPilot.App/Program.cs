using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using TongaPilot.Application.Launcher;
using TongaPilot.Core;
using TongaPilot.Platform;

namespace TongaPilot;

internal static class Program
{
    internal static readonly Stopwatch StartupWatch = Stopwatch.StartNew();

    [STAThread]
    private static int Main(string[] args)
    {
        StartupWatch.Restart();

        // Headless update helper must run before any WinUI/WinRT initialization.
        if (LauncherUpdateApplyHost.TryGetPlanPath(args, out var updatePlanPath))
        {
            LauncherUpdateApplyHost.Run(updatePlanPath);
            return 0;
        }

        // The elevated LAN firewall rule helper is also headless and only ever
        // writes the fixed Battlefield V inbound UDP 25200 rule.
        if (LanFirewallApplyHost.TryGetEncodedPath(args, out var firewallRulePath))
            return LanFirewallApplyHost.Run(firewallRulePath);

        var smoke = SmokeOptions.Parse(args);
        var smokeRoot = smoke.IsSmokeTest
            ? Path.Combine(Path.GetTempPath(), "TongaPilot.UiSmoke." + Environment.ProcessId)
            : null;
        AppPaths paths;
        if (smokeRoot is not null)
        {
            // Isolate every launcher path before config, profiles or migration are
            // touched. Smoke tests never read the real user's data or game paths.
            Directory.CreateDirectory(smokeRoot);
            paths = new AppPaths(
                roamingBase: Path.Combine(smokeRoot, "Roaming"),
                localBase: Path.Combine(smokeRoot, "Local"),
                launcherDataDirectory: Path.Combine(smokeRoot, "Data"));
        }
        else
        {
            paths = AppPaths.Default;
            LauncherDataMigration.ImportLegacyIfNeeded(paths);
        }

        var settings = LauncherSettings.Load(paths.LauncherSettingsPath);
        settings.Language = LauncherLocalization.NormalizeLanguage(settings.Language);
        settings.Theme = LauncherSettings.NormalizeTheme(settings.Theme);
        LauncherLocalization.SetLanguage(settings.Language);

        SingleInstanceGuard? guard = null;
        if (!smoke.IsSmokeTest)
        {
            try
            {
                guard = SingleInstanceGuard.TryCreatePrimary(args);
            }
            catch
            {
                NativeMessageBox.ShowWarning("Tonga-Pilot",
                    LauncherLocalization.T("另一个启动器实例正在运行，但未能接受此请求。"));
                return 1;
            }
            if (guard is null)
                return 0;
        }

        var state = new AppLaunchState
        {
            Arguments = args,
            IsSmokeTest = smoke.IsSmokeTest,
            SmokePageIds = smoke.PageIds,
            SmokeDpiTransition = smoke.DpiTransition,
            SmokeProfile = smoke.Profile,
            SmokeInvalidProfile = smoke.InvalidProfile,
            SmokeDetailGroups = smoke.DetailGroups,
            SmokeReviewDirectory = smoke.ReviewDirectory,
            SmokeDataRoot = smokeRoot,
            SingleInstance = guard
        };

        try
        {
            WinRT.ComWrappersSupport.InitializeComWrappers();
            Microsoft.UI.Xaml.Application.Start(_ =>
            {
                var queue = DispatcherQueue.GetForCurrentThread();
                SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(queue));
                var dispatcher = new WinUiDispatcher(queue);
                var dialogs = new WinUiDialogService(queue);
                state.Dialogs = dialogs;
                state.Context = new LauncherContext(
                    paths, settings, LauncherVersion.Current, dispatcher, dialogs,
                    startRuntimeMonitoring: !smoke.IsSmokeTest);
                new App(state);
            });
        }
        catch (Exception ex)
        {
            try { state.Context?.Log.Error("Fatal startup failure: " + ex.Message); } catch { }
            NativeMessageBox.ShowError(LauncherLocalization.T("Tonga-Pilot - 错误"),
                LauncherLocalization.T("启动器遇到错误，请重启后重试。"));
            Environment.ExitCode = 1;
        }
        finally
        {
            if (state.Context is not null)
            {
                try { state.Context.DisposeAsync().AsTask().Wait(4000); } catch { }
            }
            if (guard is not null)
            {
                try { guard.DisposeAsync().AsTask().Wait(2000); } catch { }
            }
            if (smokeRoot is not null)
            {
                if (Environment.ExitCode == 0)
                {
                    try { Directory.Delete(smokeRoot, recursive: true); } catch { }
                }
                else
                {
                    try
                    {
                        File.WriteAllText(
                            Path.Combine(Path.GetTempPath(), "TongaPilot.UiSmoke.last.txt"), smokeRoot);
                    }
                    catch { }
                }
            }
        }

        return Environment.ExitCode;
    }
}
