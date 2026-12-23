using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TongaPilot;

/// <summary>
/// A radio button drawn with the launcher palette instead of the bright native
/// glyph. It keeps normal radio-button keyboard and group behavior.
/// </summary>
internal sealed class UiRadioButton : RadioButton
{
    public UiRadioButton()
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
        UseVisualStyleBackColor = false;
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
        var circle = new Rectangle(0, Math.Max(0, (ClientSize.Height - rowHeight) / 2), glyph, glyph);

        using (var fill = new SolidBrush(Checked ? UiTheme.SelectionBack : UiTheme.InputSurface))
        using (var border = new Pen(Checked ? UiTheme.Accent : UiTheme.InputBorder, 1f))
        {
            g.FillEllipse(fill, circle);
            g.DrawEllipse(border, circle);
        }

        if (Checked)
        {
            var inset = Math.Max(3f, glyph * 0.28f);
            var dot = new RectangleF(
                circle.Left + inset,
                circle.Top + inset,
                Math.Max(0f, circle.Width - inset * 2f),
                Math.Max(0f, circle.Height - inset * 2f));
            using var dotBrush = new SolidBrush(Enabled ? UiTheme.Accent : UiTheme.DisabledText);
            g.FillEllipse(dotBrush, dot);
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
}
