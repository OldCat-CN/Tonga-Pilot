using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TongaPilot;

/// <summary>
/// Translucent HUD content plate. It uses two chamfered corners, a 1px neon
/// outline, edge ticks and bright corner brackets so the background image is
/// still visible between pages and cards.
/// </summary>
internal sealed class LauncherCardPanel : Panel
{
    /// <summary>
    /// Kept for source compatibility with older callers; HUD panels no longer
    /// use rounded corners.
    /// </summary>
    public int CornerRadius { get; set; }

    public Color CardColor { get; set; } = UiTheme.CardFill;

    public Color BorderColor { get; set; } = UiTheme.CardBorder;

    public bool ShowDecorations { get; set; } = true;

    public LauncherCardPanel()
    {
        SetStyle(
            ControlStyles.SupportsTransparentBackColor |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.ResizeRedraw,
            true);
        BackColor = Color.Transparent;
        DoubleBuffered = true;
        ResizeRedraw = true;
        HandleCreated += (_, _) =>
        {
            if (AutoScroll)
                UiTheme.ApplyDarkScrollBarTheme(this);
        };
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        base.OnPaintBackground(e);

        var bounds = ClientRectangle;
        if (bounds.Width <= 2 || bounds.Height <= 2)
            return;

        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        var scale = DeviceDpi / 96f;
        var rect = new RectangleF(1f, 1f, bounds.Width - 3f, bounds.Height - 3f);
        var cut = Math.Max(10f, 16f * scale);

        using var path = HudGeometry.CutCornerPath(rect, cut, topLeft: true, bottomRight: true);
        using (var fill = new SolidBrush(CardColor))
            g.FillPath(fill, path);

        // A faint inner hairline gives the plate depth without hiding the
        // window background behind its translucent fill.
        var inner = RectangleF.Inflate(rect, -4f, -4f);
        if (inner.Width > 10f && inner.Height > 10f)
        {
            using var innerPen = new Pen(Color.FromArgb(30, UiTheme.Accent), 1f);
            g.DrawRectangle(innerPen, inner.X, inner.Y, inner.Width, inner.Height);
        }

        using (var border = new Pen(BorderColor, 1f))
            g.DrawPath(border, path);

        if (!ShowDecorations)
            return;

        using (var bracket = new Pen(Color.FromArgb(210, UiTheme.AccentBorder), 1f))
        {
            var bracketLength = Math.Max(12f, 20f * scale);
            g.DrawLine(bracket, rect.Right - bracketLength, rect.Top, rect.Right, rect.Top);
            g.DrawLine(bracket, rect.Right, rect.Top, rect.Right, rect.Top + bracketLength);
            g.DrawLine(bracket, rect.Left, rect.Bottom - bracketLength, rect.Left, rect.Bottom);
            g.DrawLine(bracket, rect.Left, rect.Bottom, rect.Left + bracketLength, rect.Bottom);
        }

        HudGeometry.DrawEdgeTicks(g, rect, Color.FromArgb(110, UiTheme.Accent), 3, Math.Max(3f, 5f * scale));

        using (var accent = new Pen(Color.FromArgb(130, UiTheme.Accent), 1f))
        {
            var railTop = rect.Top + rect.Height * 0.18f;
            var railBottom = rect.Top + rect.Height * 0.38f;
            g.DrawLine(accent, rect.Left, railTop, rect.Left, railBottom);
            g.DrawLine(accent, rect.Right, rect.Bottom - rect.Height * 0.38f, rect.Right, rect.Bottom - rect.Height * 0.18f);
        }
    }
}
