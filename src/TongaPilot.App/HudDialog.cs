using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TongaPilot;

/// <summary>
/// Shared dark HUD dialog frame for confirmations, notices and prompts. It
/// replaces the bright native title bar with a compact draggable header and
/// the same cut-corner/cyan-line language as the main window.
/// </summary>
internal sealed class HudDialog : Form
{
    private const int WmNcLButtonDown = 0x00A1;
    private const int HtCaption = 2;

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    private readonly Color _accent;
    private readonly Control? _ownerControl;
    private bool _initialDpiScaleApplied;

    public Panel Content { get; }

    public DialogResult DefaultCloseResult { get; set; } = DialogResult.Cancel;

    public bool AllowClose { get; set; } = true;

    public HudDialog(IWin32Window? owner, string title, Size clientSize, Color? accent = null)
    {
        // Dialogs are authored at 96 DPI and their callers add controls after
        // this constructor returns. Keep that construction phase at the 96-DPI
        // design scale, then explicitly scale the completed dialog once in
        // OnLoad for the monitor that will actually show it.
        UiFonts.SetActiveDpi(96);
        _ownerControl = owner as Control;
        _accent = accent ?? UiTheme.Accent;
        AppIcon.Apply(this);
        Text = title;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = owner is Form ? FormStartPosition.CenterParent : FormStartPosition.CenterScreen;
        ShowInTaskbar = false;
        MinimizeBox = false;
        MaximizeBox = false;
        ControlBox = false;
        KeyPreview = true;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.None;
        BackColor = UiTheme.WindowFallback;
        ForeColor = UiTheme.TextPrimary;
        Font = UiTheme.BodyFont;
        ClientSize = clientSize;
        Padding = new Padding(8);
        DoubleBuffered = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        DpiChanged += (_, _) =>
        {
            UiFonts.SetActiveDpi(DeviceDpi);
            UiFonts.ApplyToTree(this);
            if (IsHandleCreated && !IsDisposed)
            {
                try { BeginInvoke(new Action(RefreshUiFontsForCurrentDpi)); }
                catch (ObjectDisposedException) { }
                catch (InvalidOperationException) { }
            }
        };
        Activated += (_, _) =>
        {
            if (DeviceDpi == UiFonts.ActiveDpi)
                return;
            UiFonts.SetActiveDpi(DeviceDpi);
            UiFonts.ApplyToTree(this);
        };

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Height = 38,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var titleLabel = new Label
        {
            Text = title,
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = UiTheme.TextPrimary,
            Font = UiTheme.LargeButtonFont,
            Margin = new Padding(2, 8, 0, 0)
        };

        var closeButton = new UiWindowButton(UiWindowButtonKind.Close)
        {
            AccessibleName = Loc.T("关闭"),
            Size = new Size(36, 28),
            Margin = new Padding(0, 4, 0, 0),
            Anchor = AnchorStyles.Top | AnchorStyles.Right
        };
        closeButton.Click += (_, _) =>
        {
            if (AllowClose)
                Close();
        };

        header.Controls.Add(titleLabel, 0, 0);
        header.Controls.Add(closeButton, 1, 0);
        header.Paint += (_, e) =>
        {
            var y = header.ClientSize.Height - 1;
            using var line = new Pen(Color.FromArgb(86, UiTheme.CardBorder), 1f);
            using var accent = new Pen(Color.FromArgb(190, _accent), 1f);
            e.Graphics.DrawLine(line, 0, y, header.ClientSize.Width, y);
            e.Graphics.DrawLine(accent, 0, y, Math.Min(72, header.ClientSize.Width), y);
        };
        EnableDrag(header);
        EnableDrag(titleLabel);

        Content = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.Transparent,
            Padding = new Padding(4, 0, 4, 2),
            Margin = new Padding(0)
        };

        root.Controls.Add(header, 0, 0);
        root.Controls.Add(Content, 0, 1);
        Controls.Add(root);

        FormClosing += (_, e) =>
        {
            if (!AllowClose)
            {
                e.Cancel = true;
                return;
            }

            if (DialogResult == DialogResult.None)
                DialogResult = DefaultCloseResult;
        };
    }

    protected override void OnLoad(EventArgs e)
    {
        if (!_initialDpiScaleApplied)
        {
            _initialDpiScaleApplied = true;
            var targetDpi = _ownerControl is { IsDisposed: false } owner &&
                            owner.IsHandleCreated
                ? owner.DeviceDpi
                : DeviceDpi;
            var factor = targetDpi / 96f;
            if (Math.Abs(factor - 1f) > 0.001f)
            {
                SuspendLayout();
                try
                {
                    Scale(new SizeF(factor, factor));
                }
                finally
                {
                    ResumeLayout(false);
                }
            }

            UiFonts.SetActiveDpi(targetDpi);
            UiFonts.ApplyToTree(this);
            AutoScaleDimensions = new SizeF(targetDpi, targetDpi);
            AutoScaleMode = AutoScaleMode.Dpi;
            PerformLayout();
        }

        base.OnLoad(e);
    }

    private void RefreshUiFontsForCurrentDpi()
    {
        if (IsDisposed)
            return;
        UiFonts.SetActiveDpi(DeviceDpi);
        UiFonts.ApplyToTree(this);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UiFonts.SetActiveDpi(DeviceDpi);
        UiFonts.ApplyToTree(this);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var bounds = new RectangleF(1, 1, Math.Max(0, ClientSize.Width - 3), Math.Max(0, ClientSize.Height - 3));
        using (var border = new Pen(Color.FromArgb(130, UiTheme.CardBorder), 1f))
            g.DrawRectangle(border, bounds.X, bounds.Y, bounds.Width, bounds.Height);
        using (var accent = new Pen(_accent, 1f))
        {
            g.DrawLine(accent, 12, 5, 112, 5);
            g.DrawLine(accent, 12, 5, 12, 26);
            g.DrawLine(accent, bounds.Right - 24, bounds.Bottom, bounds.Right, bounds.Bottom);
            g.DrawLine(accent, bounds.Right, bounds.Bottom - 24, bounds.Right, bounds.Bottom);
        }
    }

    private void EnableDrag(Control control)
    {
        control.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left)
                return;
            ReleaseCapture();
            SendMessage(Handle, WmNcLButtonDown, (IntPtr)HtCaption, IntPtr.Zero);
        };
    }
}
