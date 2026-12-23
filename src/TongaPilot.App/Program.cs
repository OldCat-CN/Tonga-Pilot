using System;
using System.Linq;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

internal static class Program
{
    // Measured from the process entry point so startup logs can show how long
    // the launcher takes to reach the message loop and the real shell.
    internal static readonly System.Diagnostics.Stopwatch StartupWatch =
        System.Diagnostics.Stopwatch.StartNew();

    [STAThread]
    private static void Main(string[] args)
    {
        StartupWatch.Restart();
        if (LauncherUpdateApplyHost.TryGetPlanPath(args, out var updatePlanPath))
        {
            LauncherUpdateApplyHost.Run(updatePlanPath);
            return;
        }

        ApplicationConfiguration.Initialize();

        var paths = AppPaths.Default;
        LauncherDataMigration.ImportLegacyIfNeeded(paths);
        var settings = LauncherSettings.Load(paths.LauncherSettingsPath);
        LauncherLocalization.SetLanguage(settings.Language);

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
        {
            UiMessageBox.Show(Loc.T("启动器遇到错误，请重启后重试。"), Loc.T("Tonga-Pilot - 错误"),
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        };

        SingleInstanceGuard? guard;
        try
        {
            guard = SingleInstanceGuard.TryCreatePrimary(args);
        }
        catch
        {
            UiMessageBox.Show(
                Loc.T("另一个启动器实例正在运行，但未能接受此请求。"),
                "Tonga-Pilot", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (guard is null)
            return;

        try
        {
            var smokeTest = args.Any(a => string.Equals(a, "--ui-smoke-test", StringComparison.OrdinalIgnoreCase));
            using var form = new MainForm(guard, args);
            if (smokeTest)
                form.EnableUiSmokeTest(args);

            Application.Run(form);
        }
        finally
        {
            try { guard.DisposeAsync().AsTask().Wait(2000); } catch { }
        }
    }
}
