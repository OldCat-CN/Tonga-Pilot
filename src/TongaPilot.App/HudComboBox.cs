using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TongaPilot;

/// <summary>
/// HUD-styled drop-down list. The native ComboBox paints the drop-down button
/// with the system/visual-style colors, which shows up as a bright strip even
/// when the field itself is dark. This control keeps the native drop-down list
/// and keyboard behavior but paints the closed field, border and chevron with
/// the launcher palette. It is intended for <see cref="ComboBoxStyle.DropDownList"/>.
/// </summary>
internal sealed class HudComboBox : ComboBox
{
    private const int WmPaint = 0x000F;
    private const int WmEraseBkgnd = 0x0014;

    private bool _hovered;

    [DllImport("user32.dll")]
    private static extern bool ValidateRect(IntPtr hWnd, IntPtr lpRect);

    public HudComboBox()
    {
        DropDownStyle = ComboBoxStyle.DropDownList;
        FlatStyle = FlatStyle.Flat;
        DrawMode = DrawMode.OwnerDrawFixed;
        ItemHeight = 22;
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

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmEraseBkgnd)
        {
            m.Result = (IntPtr)1;
            return;
        }

        if (m.Msg == WmPaint)
        {
            PaintClosedField();
            ValidateRect(Handle, IntPtr.Zero);
            m.Result = IntPtr.Zero;
            return;
        }

        base.WndProc(ref m);
    }

    private void PaintClosedField()
    {
        var bounds = ClientRectangle;
        if (bounds.Width <= 2 || bounds.Height <= 2)
            return;

        using var graphics = Graphics.FromHwnd(Handle);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;

        var scale = DeviceDpi / 96f;
        using (var background = new SolidBrush(UiTheme.InputSurface))
            graphics.FillRectangle(background, bounds);

        var rect = new RectangleF(0.5f, 0.5f, Math.Max(0, bounds.Width - 1f), Math.Max(0, bounds.Height - 1f));
        var cut = Math.Max(6f, 8f * scale);
        using var path = HudGeometry.CutCornerPath(rect, cut, topLeft: true, bottomRight: true);
        var borderColor = !Enabled ? UiTheme.DisabledText
            : Focused || _hovered ? UiTheme.AccentBorder
            : UiTheme.InputBorder;
        using (var border = new Pen(borderColor, 1f))
            graphics.DrawPath(border, path);

        var padding = (int)Math.Round(12f * scale);
        var chevronSpace = (int)Math.Round(22f * scale);
        var textRect = new Rectangle(
            padding,
            0,
            Math.Max(0, bounds.Width - padding - chevronSpace),
            bounds.Height);
        TextRenderer.DrawText(
            graphics,
            Text ?? string.Empty,
            Font,
            textRect,
            Enabled ? UiTheme.TextPrimary : UiTheme.DisabledText,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
            TextFormatFlags.SingleLine);

        var centerX = bounds.Width - 13f * scale;
        var centerY = bounds.Height / 2f;
        var halfWidth = 4.5f * scale;
        var halfHeight = 2.5f * scale;
        using var chevron = new Pen(
            Enabled ? UiTheme.Accent : UiTheme.DisabledText,
            Math.Max(1.4f, 1.6f * scale));
        graphics.DrawLines(
            chevron,
            new[]
            {
                new PointF(centerX - halfWidth, centerY - halfHeight),
                new PointF(centerX, centerY + halfHeight),
                new PointF(centerX + halfWidth, centerY - halfHeight)
            });
    }
}
