using Microsoft.UI.Xaml;
using TongaPilot.Application.Launcher;
using TongaPilot.Core;
using TongaPilot.Platform;

namespace TongaPilot;

public partial class App : Microsoft.UI.Xaml.Application
{
    private readonly AppLaunchState _launch;
    private MainWindow? _window;

    internal App(AppLaunchState launch)
    {
        _launch = launch ?? throw new ArgumentNullException(nameof(launch));
        InitializeComponent();
        UnhandledException += OnUnhandledException;
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var context = _launch.Context ?? throw new InvalidOperationException("Application state is unavailable.");
        _window = new MainWindow(context, _launch);
        _launch.Window = _window;
        _launch.Dialogs?.Attach(_window);
        _window.Activate();
    }

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        try
        {
            _launch.Context?.Log.Error("Unhandled UI exception: " +
                (_launch.IsSmokeTest ? e.Exception.ToString() : e.Exception.Message));
        }
        catch { }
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
