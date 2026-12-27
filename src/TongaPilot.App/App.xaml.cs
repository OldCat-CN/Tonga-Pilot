using Microsoft.UI.Xaml;
using TongaPilot.Application.Launcher;
using TongaPilot.Core;
using TongaPilot.Platform;

namespace TongaPilot;

public partial class App : Microsoft.UI.Xaml.Application
{
    private static readonly TimeSpan MainWindowFirstFrameTimeout = TimeSpan.FromSeconds(5);
    private readonly AppLaunchState _launch;
    private MainWindow? _window;
    private LoadingWindow? _loadingWindow;

    internal App(AppLaunchState launch)
    {
        _launch = launch ?? throw new ArgumentNullException(nameof(launch));
        InitializeComponent();
        UnhandledException += OnUnhandledException;
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        var context = _launch.Context ?? throw new InvalidOperationException("Application state is unavailable.");
        try
        {
            _loadingWindow = new LoadingWindow();
            _loadingWindow.Activate();
            // The original launcher kept its compact HUD splash visible
            // while the main shell was built; keep it on screen long enough
            // for the spinner/scanner animation to be seen before handing
            // over to the main window.
            await Task.Delay(650);
        }
        catch (Exception ex)
        {
            try { context.Log.Warn("Loading window could not be shown: " + ex.Message); } catch { }
            _loadingWindow = null;
        }
        try
        {
            _window = new MainWindow(context, _launch);
            _launch.Window = _window;
            _launch.Dialogs?.Attach(_window);
            _window.Activate();
            // The main window is DWM-cloaked until its first XAML frame is
            // ready; keep the topmost loading window until that handoff has
            // revealed the fully rendered main window.
            var firstFrameTimeout = _launch.IsSmokeTest
                ? MainWindow.SmokeFirstFrameTimeout
                : MainWindowFirstFrameTimeout;
            var presented = await _window.WaitForFirstPresentedFrameAsync(firstFrameTimeout);
            if (!presented)
            {
                try
                {
                    context.Log.Warn(
                        "Main window did not present its first frame before the startup handoff timed out.");
                }
                catch { }
            }
        }
        finally
        {
            try { _loadingWindow?.Close(); } catch { }
            _loadingWindow = null;
        }
    }

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        try
        {
            _launch.Context?.Log.Error("Unhandled UI exception: " +
                (_launch.IsSmokeTest ? e.Exception.ToString() : e.Exception.Message));
        }
        catch { }
        try { _window?.ReleaseStartupCloak(); } catch { }
        try { _loadingWindow?.Close(); } catch { }
        e.Handled = true;
        if (_launch.IsSmokeTest)
        {
            Environment.ExitCode = 1;
            try { _window?.Close(); } catch { }
            return;
        }
        NativeMessageBox.ShowError(LauncherLocalization.T("Tonga-Pilot - 错误"),
            LauncherLocalization.T("启动器遇到错误，请重启后重试。"));
    }
}
