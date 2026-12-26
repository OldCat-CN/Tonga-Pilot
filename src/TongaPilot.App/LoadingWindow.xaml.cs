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
            if (hwnd != 0)
                SuppressWindowFrame(hwnd);
            try { AppWindow.IsShownInSwitchers = false; } catch { }
            try { AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "launcher-icon.ico")); } catch { }
        }
        catch
        {
            // A cosmetic splash positioning failure must not prevent startup.
        }
    }

    private static void SuppressWindowFrame(nint hwnd)
    {
        // WinUI 3 1.6+ may leave a 1 px light non-client border on a
        // non-resizable borderless window (WS_DLGFRAME). Remove that frame
        // after AppWindow configures the presenter, then ask DWM not to paint
        // its own border or round the compact HUD splash.
        const int GwlStyle = -16;
        const long WsBorder = 0x00800000L;
        const long WsDlgFrame = 0x00400000L;
        const uint SwpNoSize = 0x0001;
        const uint SwpNoMove = 0x0002;
        const uint SwpNoZOrder = 0x0004;
        const uint SwpFrameChanged = 0x0020;
        try
        {
            var style = GetWindowLongPtr(hwnd, GwlStyle).ToInt64();
            var borderless = style & ~(WsBorder | WsDlgFrame);
            SetWindowLongPtr(hwnd, GwlStyle, (nint)borderless);
            SetWindowPos(hwnd, 0, 0, 0, 0, 0,
                SwpNoMove | SwpNoSize | SwpNoZOrder | SwpFrameChanged);
        }
        catch
        {
            // Older systems still fall back to the presenter's borderless mode.
        }
        try
        {
            const int DwmwaBorderColor = 34;
            const int DwmwaWindowCornerPreference = 33;
            const int DwmwcpDoNotRound = 1;
            var noBorder = unchecked((int)0xFFFFFFFE);
            _ = DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref noBorder, sizeof(int));
            var square = DwmwcpDoNotRound;
            _ = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref square, sizeof(int));
        }
        catch
        {
            // These DWM attributes are Windows 11-only; the style fix above
            // already removes the WinUI white frame on Windows 10.
        }
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hWnd);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtr(nint hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern nint SetWindowLongPtr(nint hWnd, int nIndex, nint dwNewLong);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        nint hWnd, nint hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
}
