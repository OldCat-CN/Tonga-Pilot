using System.Runtime.InteropServices;

namespace TongaPilot.Platform;

/// <summary>
/// Last-resort message box for failures that occur before WinUI is ready
/// (for example a second instance that cannot reach the primary pipe, or a
/// headless update helper that cannot relaunch). It uses only user32, never
/// WinForms/WPF.
/// </summary>
internal static class NativeMessageBox
{
    private const uint MbOk = 0x0;
    private const uint MbIconWarning = 0x30;
    private const uint MbIconError = 0x10;
    private const uint MbSetForeground = 0x10000;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int MessageBoxW(nint hWnd, string text, string caption, uint type);

    public static void ShowError(string caption, string message) =>
        MessageBoxW(0, message, caption, MbOk | MbIconError | MbSetForeground);

    public static void ShowWarning(string caption, string message) =>
        MessageBoxW(0, message, caption, MbOk | MbIconWarning | MbSetForeground);
}
