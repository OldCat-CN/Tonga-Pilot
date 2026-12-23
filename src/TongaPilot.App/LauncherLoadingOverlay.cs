using System;
using System.Drawing;
using System.Windows.Forms;

namespace TongaPilot;

/// <summary>
/// A short-lived, non-activating window that holds the last loading frame
/// while the real main window changes size and finalizes its shell behind it.
/// Keeping the loader in its own top-level window prevents Windows/DWM from
/// stretching the old main-window surface into the final window's top-left.
/// </summary>
internal sealed class LauncherLoadingOverlay : Form
{
    private const int WsExNoActivate = 0x08000000;
    private const int WsExToolWindow = 0x00000080;

    private Bitmap? _snapshot;

    public LauncherLoadingOverlay(Bitmap snapshot)
    {
        _snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = UiTheme.WindowFallback;
        DoubleBuffered = true;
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
        ClientSize = snapshot.Size;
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

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        // The snapshot covers the whole client area.
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (_snapshot is not null)
            e.Graphics.DrawImageUnscaled(_snapshot, 0, 0);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _snapshot?.Dispose();
            _snapshot = null;
        }

        base.Dispose(disposing);
    }
}
