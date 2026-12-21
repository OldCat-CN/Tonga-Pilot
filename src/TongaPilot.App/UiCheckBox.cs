using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TongaPilot;

/// <summary>
/// A checkbox drawn with the launcher palette instead of the bright native
/// glyph. It keeps normal CheckBox keyboard and mouse behavior.
/// </summary>
internal sealed class UiCheckBox : CheckBox
{
    public UiCheckBox()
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
        AutoSize = true;
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        var textSize = TextRenderer.MeasureText(Text ?? string.Empty, Font);
        var glyph = GlyphSize;
        return new Size(
            glyph + 8 + textSize.Width + 2,
            Math.Max(glyph, textSize.Height) + 4);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaintBackground(e);

        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var glyph = GlyphSize;
        var textSize = TextRenderer.MeasureText(Text ?? string.Empty, Font);
        var rowHeight = Math.Max(glyph, textSize.Height);
        var box = new Rectangle(0, Math.Max(0, (ClientSize.Height - rowHeight) / 2), glyph, glyph);

        using (var path = HudGeometry.CutCornerPath(box, 4f, topLeft: true, bottomRight: true))
        using (var fill = new SolidBrush(Checked ? UiTheme.SelectionBack : UiTheme.InputSurface))
        {
            g.FillPath(fill, path);
            using var border = new Pen(Checked ? UiTheme.Accent : UiTheme.InputBorder, 1f);
            g.DrawPath(border, path);
        }

        if (Checked)
        {
            using var check = new Pen(UiTheme.AccentBorder, Math.Max(1.4f, glyph / 9f))
            {
                StartCap = LineCap.Square,
                EndCap = LineCap.Square,
                LineJoin = LineJoin.Miter
            };
            var x = box.Left + glyph * 0.22f;
            var y = box.Top + glyph * 0.52f;
            var midX = box.Left + glyph * 0.43f;
            var midY = box.Top + glyph * 0.74f;
            var endX = box.Left + glyph * 0.79f;
            var endY = box.Top + glyph * 0.28f;
            g.DrawLines(check, new[]
            {
                new PointF(x, y),
                new PointF(midX, midY),
                new PointF(endX, endY)
            });
        }

        var textRect = new Rectangle(
            glyph + 8,
            0,
            Math.Max(0, ClientSize.Width - glyph - 8),
            ClientSize.Height);
        TextRenderer.DrawText(
            g,
            Text ?? string.Empty,
            Font,
            textRect,
            Enabled ? ForeColor : UiTheme.DisabledText,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        if (Focused)
        {
            var focus = new Rectangle(
                textRect.Left - 1,
                1,
                Math.Max(0, textRect.Width),
                Math.Max(0, ClientSize.Height - 2));
            ControlPaint.DrawFocusRectangle(g, focus, ForeColor, Color.Transparent);
        }
    }

    protected override void OnCheckedChanged(EventArgs e)
    {
        base.OnCheckedChanged(e);
        Invalidate();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Invalidate();
    }

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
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

    private int GlyphSize => Math.Max(14, (int)Math.Round(16f * DeviceDpi / 96f));

    private static GraphicsPath RoundRect(Rectangle rect, int radius)
    {
        var path = new GraphicsPath();
        var diameter = radius * 2;
        path.AddArc(rect.Left, rect.Top, diameter, diameter, 180, 90);
        path.AddArc(rect.Right - diameter, rect.Top, diameter, diameter, 270, 90);
        path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rect.Left, rect.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
}
