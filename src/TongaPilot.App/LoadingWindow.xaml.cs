using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;
using WinRT.Interop;

namespace TongaPilot;

/// <summary>
/// Compact 560x300 (logical) borderless HUD splash shown while the main
/// launcher shell is being constructed. It mirrors the old loading window's
/// artwork, icon, text, spinner and scanner-line animation.
/// </summary>
public sealed partial class LoadingWindow : Window
{
    private const double DesignWidth = 560;
    private const double DesignHeight = 300;

    public LoadingWindow()
    {
        InitializeComponent();
        ConfigureWindow();
        Closed += (_, _) => LoadingRoot.StopAnimation();
    }

    private void ConfigureWindow()
    {
        Title = "Tonga-Pilot";
        try
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            var dpi = hwnd != 0 ? GetDpiForWindow(hwnd) : 96;
            var scale = Math.Max(1.0, dpi / 96.0);
            var display = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
            var work = display.WorkArea;
            var fit = Math.Min(work.Width / DesignWidth, work.Height / DesignHeight);
            if (fit > 0 && fit < scale)
                scale = Math.Max(0.1, fit);
            var width = Math.Max(1, (int)Math.Round(DesignWidth * scale));
            var height = Math.Max(1, (int)Math.Round(DesignHeight * scale));
            var x = work.X + Math.Max(0, (work.Width - width) / 2);
            var y = work.Y + Math.Max(0, (work.Height - height) / 2);
            AppWindow.MoveAndResize(new RectInt32(x, y, width, height));
            if (AppWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.SetBorderAndTitleBar(false, false);
                presenter.IsResizable = false;
                presenter.IsMinimizable = false;
                presenter.IsMaximizable = false;
                presenter.IsAlwaysOnTop = true;
            }
            try { AppWindow.IsShownInSwitchers = false; } catch { }
            try { AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "launcher-icon.ico")); } catch { }
        }
        catch
        {
            // A cosmetic splash positioning failure must not prevent startup.
        }
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hWnd);
}
