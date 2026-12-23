using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TongaPilot;

/// <summary>
/// Borderless loading window hosted on its own STA UI thread. The main window
/// stays transparent and is used only as the taskbar entry while this window
/// drives the loading animation independently of the shell construction work.
/// </summary>
internal sealed class LauncherLoadingWindow : Form
{
    private const int WsExNoActivate = 0x08000000;
    private const int WsExToolWindow = 0x00000080;
    private const int GwlpHwndParent = -8;

    private readonly IntPtr _ownerHandle;

    public LauncherLoadingWindow(IntPtr ownerHandle, Rectangle bounds, float uiScale)
    {
        _ownerHandle = ownerHandle;

        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Location = bounds.Location;
        ClientSize = bounds.Size;
        MinimumSize = Size.Empty;
        BackColor = UiTheme.WindowFallback;
        TabStop = false;
        ControlBox = false;
        MinimizeBox = false;
        MaximizeBox = false;
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.Opaque,
            true);

        var view = new LauncherLoadingView(uiScale) { Dock = DockStyle.Fill };
        Controls.Add(view);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= WsExNoActivate | WsExToolWindow;
            return parameters;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyOwner();
    }

    protected override void OnShown(EventArgs e)
    {
        // WinForms assigns a thread's parking window as native owner while the
        // form is being shown. Re-assert the main window owner before raising
        // Shown so the loader follows the main window's minimize/restore
        // lifecycle as soon as the main thread learns the loader is ready.
        ApplyOwner();
        base.OnShown(e);
    }

    private void ApplyOwner()
    {
        if (_ownerHandle != IntPtr.Zero)
            SetWindowLongPtr(Handle, GwlpHwndParent, _ownerHandle);
    }

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
}
