using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TongaPilot;

internal enum UiWindowButtonKind
{
    Minimize,
    Maximize,
    Restore,
    Close
}

/// <summary>
/// Compact owner-drawn window control placed in the transparent HUD command
/// rail of the borderless launcher. Keyboard access to the main app controls
/// is unaffected; the OS still supplies Alt+F4 and the standard window menu
/// shortcuts.
/// </summary>
internal sealed class UiWindowButton : Button
{
    private bool _hovered;
    private bool _pressed;

    public UiWindowButton(UiWindowButtonKind kind)
    {
        Kind = kind;
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.SupportsTransparentBackColor,
            true);
        BackColor = Color.Transparent;
        ForeColor = UiTheme.TextSecondary;
        UseVisualStyleBackColor = false;
        FlatStyle = FlatStyle.Flat;
        Cursor = Cursors.Hand;
        TabStop = false;
        AutoSize = false;
        Size = new Size(44, 32);
        Margin = new Padding(0);
    }

    public UiWindowButtonKind Kind { get; set; }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaintBackground(e);

        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var bounds = ClientRectangle;

        Color? hoverFill = null;
        if (_hovered || _pressed)
        {
            if (Kind == UiWindowButtonKind.Close)
            {
                hoverFill = _pressed
                    ? Color.FromArgb(150, 71, 15, 26)
                    : Color.FromArgb(188, 91, 18, 32);
            }
            else
            {
                hoverFill = _pressed
                    ? Color.FromArgb(68, 0, 181, 205)
                    : Color.FromArgb(42, 0, 181, 205);
            }
        }

        if (hoverFill is Color fill)
        {
            using var brush = new SolidBrush(fill);
            g.FillRectangle(brush, bounds);
        }

        var glyphColor = !Enabled ? UiTheme.DisabledText
            : (Kind == UiWindowButtonKind.Close && hoverFill is not null) ? Color.White
            : (_hovered || _pressed) ? UiTheme.AccentBorder
            : UiTheme.TextSecondary;
        using var pen = new Pen(glyphColor, Math.Max(1.1f, DeviceDpi / 96f))
        {
            StartCap = LineCap.Square,
            EndCap = LineCap.Square
        };

        var scale = DeviceDpi / 96f;
        var size = 11f * scale;
        var cx = bounds.Width / 2f;
        var cy = bounds.Height / 2f;
        var half = size / 2f;

        switch (Kind)
        {
            case UiWindowButtonKind.Minimize:
                g.DrawLine(pen, cx - half, cy + 0.5f, cx + half, cy + 0.5f);
                break;
            case UiWindowButtonKind.Maximize:
                g.DrawRectangle(pen, cx - half, cy - half, size, size);
                break;
            case UiWindowButtonKind.Restore:
                var offset = 2f * scale;
                g.DrawRectangle(pen, cx - half + offset, cy - half, size - offset, size - offset);
                g.DrawLines(pen, new[]
                {
                    new PointF(cx - half, cy - half + offset),
                    new PointF(cx - half, cy + half),
                    new PointF(cx + half - offset, cy + half)
                });
                break;
            case UiWindowButtonKind.Close:
                g.DrawLine(pen, cx - half, cy - half, cx + half, cy + half);
                g.DrawLine(pen, cx + half, cy - half, cx - half, cy + half);
                break;
        }
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        _hovered = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hovered = false;
        _pressed = false;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs mevent)
    {
        base.OnMouseDown(mevent);
        if (mevent.Button == MouseButtons.Left)
        {
            _pressed = true;
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs mevent)
    {
        base.OnMouseUp(mevent);
        _pressed = false;
        Invalidate();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        _hovered = false;
        _pressed = false;
        Invalidate();
    }
}
