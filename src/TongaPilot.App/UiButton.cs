using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TongaPilot;

internal enum UiButtonVariant
{
    Primary,
    Secondary,
    Danger
}

/// <summary>
/// Owner-drawn HUD button with chamfered corners, a 1px neon outline, a
/// restrained hover glow and consistent keyboard focus/pressed states.
/// </summary>
internal sealed class UiButton : Button
{
    private bool _hovered;
    private bool _pressed;

    public UiButton()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.SupportsTransparentBackColor,
            true);
        BackColor = Color.Transparent;
        ForeColor = UiTheme.TextPrimary;
        UseVisualStyleBackColor = false;
        FlatStyle = FlatStyle.Flat;
        Cursor = Cursors.Hand;
    }

    public UiButtonVariant Variant { get; set; } = UiButtonVariant.Secondary;

    public void NotifyThemeChanged() => Invalidate();

    /// <summary>
    /// Raises the normal click path for a button whose visual is rendered by
    /// the start-page canvas while the button itself remains a hidden state
    /// holder. Keyboard/accessibility handling for visible buttons is unchanged.
    /// </summary>
    internal void PerformCanvasAction()
    {
        if (Enabled)
            OnClick(EventArgs.Empty);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaintBackground(e);

        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        var bounds = new RectangleF(1f, 1f, Math.Max(0, ClientSize.Width - 3f), Math.Max(0, ClientSize.Height - 3f));
        if (bounds.Width <= 1f || bounds.Height <= 1f)
            return;

        var scale = DeviceDpi / 96f;
        using var path = HudGeometry.CutCornerPath(bounds, Math.Max(7f, 9f * scale), topLeft: true, bottomRight: true);

        var (fill, border, textColor, glow) = ResolveColors();
        if (glow.A > 0)
        {
            using var glowPen = new Pen(glow, Math.Max(4f, 5f * scale));
            g.DrawPath(glowPen, path);
        }

        using (var brush = new SolidBrush(fill))
            g.FillPath(brush, path);
        using (var pen = new Pen(border, 1f))
            g.DrawPath(pen, path);

        if (Enabled)
        {
            using var accent = new Pen(
                Variant == UiButtonVariant.Danger
                    ? UiTheme.DangerBorder
                    : UiTheme.Accent,
                1f);
            var accentTop = bounds.Top + Math.Max(7f, 9f * scale) + 4f;
            var accentBottom = bounds.Bottom - 4f;
            if (accentBottom > accentTop)
                g.DrawLine(accent, bounds.Left + 2f, accentTop, bounds.Left + 2f, Math.Min(accentBottom, accentTop + 22f * scale));
        }

        var flags = TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                    TextFormatFlags.SingleLine;
        flags |= HorizontalFlags(TextAlign);
        flags |= VerticalFlags(TextAlign);

        var textRect = new Rectangle(
            Padding.Left,
            Padding.Top,
            Math.Max(0, ClientSize.Width - Padding.Horizontal),
            Math.Max(0, ClientSize.Height - Padding.Vertical));
        TextRenderer.DrawText(g, Text ?? string.Empty, Font, textRect, textColor, flags);

        if (Focused && ShowFocusCues)
        {
            var focusBounds = RectangleF.Inflate(bounds, -3f, -3f);
            if (focusBounds.Width > 0f && focusBounds.Height > 0f)
            {
                using var focusPen = new Pen(UiTheme.FocusRing, 1f) { DashStyle = DashStyle.Dot };
                using var focusPath = HudGeometry.CutCornerPath(focusBounds, Math.Max(5f, 7f * scale), topLeft: true, bottomRight: true);
                g.DrawPath(focusPen, focusPath);
            }
        }
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        if (!Enabled)
            return;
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
        if (!Enabled || mevent.Button != MouseButtons.Left)
            return;
        _pressed = true;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs mevent)
    {
        base.OnMouseUp(mevent);
        _pressed = false;
        Invalidate();
    }

    protected override void OnKeyDown(KeyEventArgs kevent)
    {
        base.OnKeyDown(kevent);
        if (kevent.KeyCode == Keys.Space)
        {
            _pressed = true;
            Invalidate();
        }
    }

    protected override void OnKeyUp(KeyEventArgs kevent)
    {
        base.OnKeyUp(kevent);
        if (kevent.KeyCode == Keys.Space)
        {
            _pressed = false;
            Invalidate();
        }
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        if (!Enabled)
        {
            _hovered = false;
            _pressed = false;
        }
        Invalidate();
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        Invalidate();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        Invalidate();
    }

    private (Color Fill, Color Border, Color Text, Color Glow) ResolveColors()
    {
        if (!Enabled)
            return (UiTheme.DisabledSurface, Color.FromArgb(80, UiTheme.DisabledText), UiTheme.DisabledText, Color.Transparent);

        if (_pressed)
        {
            return Variant switch
            {
                UiButtonVariant.Primary =>
                    (UiTheme.PrimaryPressed, UiTheme.Accent, UiTheme.TextPrimary, Color.FromArgb(42, UiTheme.Accent)),
                UiButtonVariant.Danger =>
                    (UiTheme.DangerPressed, UiTheme.DangerBorder, UiTheme.TextPrimary, Color.FromArgb(40, UiTheme.Error)),
                _ => (UiTheme.SecondaryPressed, UiTheme.SecondaryBorder, UiTheme.TextPrimary, Color.Transparent)
            };
        }

        if (_hovered)
        {
            return Variant switch
            {
                UiButtonVariant.Primary =>
                    (UiTheme.PrimaryHover, UiTheme.AccentHover, UiTheme.TextPrimary, Color.FromArgb(78, UiTheme.Accent)),
                UiButtonVariant.Danger =>
                    (UiTheme.DangerHover, UiTheme.DangerBorder, UiTheme.TextPrimary, Color.FromArgb(55, UiTheme.Error)),
                _ => (UiTheme.SecondaryHover, UiTheme.AccentBorder, UiTheme.TextPrimary, Color.FromArgb(32, UiTheme.Accent))
            };
        }

        return Variant switch
        {
            UiButtonVariant.Primary =>
                (UiTheme.PrimarySurface, UiTheme.AccentBorder, UiTheme.TextPrimary, Color.FromArgb(30, UiTheme.Accent)),
            UiButtonVariant.Danger =>
                (UiTheme.DangerSurface, UiTheme.DangerBorder, UiTheme.TextPrimary, Color.Transparent),
            _ => (UiTheme.SecondarySurface, UiTheme.SecondaryBorder, UiTheme.TextPrimary, Color.Transparent)
        };
    }

    private static TextFormatFlags HorizontalFlags(ContentAlignment alignment)
    {
        return alignment switch
        {
            ContentAlignment.TopLeft or ContentAlignment.MiddleLeft or ContentAlignment.BottomLeft =>
                TextFormatFlags.Left,
            ContentAlignment.TopRight or ContentAlignment.MiddleRight or ContentAlignment.BottomRight =>
                TextFormatFlags.Right,
            _ => TextFormatFlags.HorizontalCenter
        };
    }

    private static TextFormatFlags VerticalFlags(ContentAlignment alignment)
    {
        return alignment switch
        {
            ContentAlignment.TopLeft or ContentAlignment.TopCenter or ContentAlignment.TopRight =>
                TextFormatFlags.Top,
            ContentAlignment.BottomLeft or ContentAlignment.BottomCenter or ContentAlignment.BottomRight =>
                TextFormatFlags.Bottom,
            _ => TextFormatFlags.VerticalCenter
        };
    }
}
