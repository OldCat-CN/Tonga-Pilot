using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TongaPilot;

/// <summary>Small HUD badge carrying a two-letter faction marker.</summary>
internal sealed class TeamBadge : Control
{
    private string _code = "1";
    private Color _badgeColor = UiTheme.AccentSoft;

    public TeamBadge()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.SupportsTransparentBackColor,
            true);
        BackColor = Color.Transparent;
        Size = new Size(42, 24);
        MinimumSize = new Size(42, 24);
        Margin = new Padding(0, 0, 8, 0);
        TabStop = false;
        AccessibleRole = AccessibleRole.Text;
    }

    public void SetFaction(TeamFaction faction)
    {
        _code = faction.Code;
        _badgeColor = faction.BadgeColor;
        AccessibleName = faction.Code;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var bounds = ClientRectangle;
        if (bounds.Width <= 2 || bounds.Height <= 2)
            return;

        var scale = DeviceDpi / 96f;
        var rect = new RectangleF(1f, 1f, bounds.Width - 3f, bounds.Height - 3f);
        using var path = HudGeometry.CutCornerPath(rect, Math.Max(4f, 6f * scale), topLeft: true, bottomRight: true);
        using (var fill = new SolidBrush(_badgeColor))
            e.Graphics.FillPath(fill, path);
        using (var border = new Pen(Color.FromArgb(190, UiTheme.AccentBorder), 1f))
            e.Graphics.DrawPath(border, path);
        TextRenderer.DrawText(
            e.Graphics,
            _code,
            UiTheme.TechBoldFont,
            bounds,
            Color.White,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
    }
}
