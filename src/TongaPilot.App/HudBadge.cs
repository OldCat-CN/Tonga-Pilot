using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TongaPilot;

/// <summary>
/// Small read-only HUD status badge used by detail views. It paints a
/// cut-corner plate and never takes focus or behaves like an input control.
/// </summary>
internal sealed class HudBadge : Control
{
    private string _badgeText = string.Empty;
    private Color _accent = UiTheme.Accent;

    public HudBadge(string text, Color accent)
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.SupportsTransparentBackColor,
            true);
        BackColor = Color.Transparent;
        Font = UiTheme.BodyFont;
        TabStop = false;
        AccessibleRole = AccessibleRole.Text;
        SetContent(text, accent);
    }

    public void SetContent(string text, Color accent)
    {
        _badgeText = text ?? string.Empty;
        _accent = accent;
        AccessibleName = _badgeText;
        UpdateSize();
        Invalidate();
    }

    private void UpdateSize()
    {
        var measured = TextRenderer.MeasureText(_badgeText, Font);
        Size = new Size(measured.Width + 18, Math.Max(22, measured.Height + 4));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var bounds = new RectangleF(1f, 1f, Math.Max(0, ClientSize.Width - 3f), Math.Max(0, ClientSize.Height - 3f));
        if (bounds.Width <= 2f || bounds.Height <= 2f)
            return;

        var graphics = e.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = HudGeometry.CutCornerPath(bounds, 4f, topLeft: true, bottomRight: true);
        using (var fill = new SolidBrush(Color.FromArgb(24, _accent)))
            graphics.FillPath(fill, path);
        using (var border = new Pen(Color.FromArgb(95, _accent), 1f))
            graphics.DrawPath(border, path);
        TextRenderer.DrawText(
            graphics,
            _badgeText,
            Font,
            ClientRectangle,
            _accent,
            TextFormatFlags.HorizontalCenter |
            TextFormatFlags.VerticalCenter |
            TextFormatFlags.NoPrefix |
            TextFormatFlags.SingleLine);
    }
}
