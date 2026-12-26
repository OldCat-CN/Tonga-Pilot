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
internal class LauncherCardPanel : Panel, ICachedCardOverlay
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
        UiInteractiveResize.Ended += OnInteractiveResizeEnded;
    }

    public Bitmap? GetCardOverlayBitmap() =>
        CardOverlayCache.Get(GetOverlayCacheKey(), UiInteractiveResize.IsActive);

    private void OnInteractiveResizeEnded(object? sender, EventArgs e)
    {
        if (!IsDisposed && IsHandleCreated)
            Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            UiInteractiveResize.Ended -= OnInteractiveResizeEnded;
        base.Dispose(disposing);
    }

    internal CardOverlayKey GetOverlayCacheKey()
    {
        var size = ClientSize;
        return new CardOverlayKey(
            size.Width,
            size.Height,
            DeviceDpi,
            CardColor,
            BorderColor,
            ShowDecorations);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var bounds = ClientRectangle;
        if (bounds.Width <= 2 || bounds.Height <= 2)
            return;

        var clip = Rectangle.Intersect(e.ClipRectangle, bounds);
        if (clip.Width <= 0 || clip.Height <= 0)
            return;

        var graphics = e.Graphics;

        // Paint the shared backdrop and the appearance of every outer card
        // directly instead of delegating to the transparent parent chain. That
        // chain used to reach the main window once per visible leaf control.
        CachedSurfacePainter.PaintBackdrop(this, graphics, clip);
        CachedSurfacePainter.PaintAncestorCardOverlays(this, graphics, clip);

        var overlay = GetCardOverlayBitmap();
        if (overlay is null)
            return;

        graphics.CompositingMode = CompositingMode.SourceOver;
        graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
        graphics.PixelOffsetMode = PixelOffsetMode.None;
        graphics.DrawImage(overlay, clip, clip, GraphicsUnit.Pixel);
    }

    /// <summary>
    /// Draws the card's own translucent appearance into a transparent bitmap
    /// (or the target graphics) using the supplied logical size and scale.
    /// </summary>
    internal static void DrawOverlay(
        Graphics graphics,
        Size size,
        float scale,
        Color cardColor,
        Color borderColor,
        bool showDecorations)
    {
        if (size.Width <= 2 || size.Height <= 2)
            return;

        var bounds = new Rectangle(Point.Empty, size);
        var rect = new RectangleF(1f, 1f, bounds.Width - 3f, bounds.Height - 3f);
        var cut = Math.Max(10f, 16f * scale);

        using var path = HudGeometry.CutCornerPath(rect, cut, topLeft: true, bottomRight: true);
        using (var fill = new SolidBrush(cardColor))
            graphics.FillPath(fill, path);

        // A faint inner hairline gives the plate depth without hiding the
        // window background behind its translucent fill.
        var inner = RectangleF.Inflate(rect, -4f, -4f);
        if (inner.Width > 10f && inner.Height > 10f)
        {
            using var innerPen = new Pen(Color.FromArgb(30, UiTheme.Accent), 1f);
            graphics.DrawRectangle(innerPen, inner.X, inner.Y, inner.Width, inner.Height);
        }

        using (var border = new Pen(borderColor, 1f))
            graphics.DrawPath(border, path);

        if (!showDecorations)
            return;

        using (var bracket = new Pen(Color.FromArgb(210, UiTheme.AccentBorder), 1f))
        {
            var bracketLength = Math.Max(12f, 20f * scale);
            graphics.DrawLine(bracket, rect.Right - bracketLength, rect.Top, rect.Right, rect.Top);
            graphics.DrawLine(bracket, rect.Right, rect.Top, rect.Right, rect.Top + bracketLength);
            graphics.DrawLine(bracket, rect.Left, rect.Bottom - bracketLength, rect.Left, rect.Bottom);
            graphics.DrawLine(bracket, rect.Left, rect.Bottom, rect.Left + bracketLength, rect.Bottom);
        }

        HudGeometry.DrawEdgeTicks(graphics, rect, Color.FromArgb(110, UiTheme.Accent), 3, Math.Max(3f, 5f * scale));

        using (var accent = new Pen(Color.FromArgb(130, UiTheme.Accent), 1f))
        {
            var railTop = rect.Top + rect.Height * 0.18f;
            var railBottom = rect.Top + rect.Height * 0.38f;
            graphics.DrawLine(accent, rect.Left, railTop, rect.Left, railBottom);
            graphics.DrawLine(accent, rect.Right, rect.Bottom - rect.Height * 0.38f, rect.Right, rect.Bottom - rect.Height * 0.18f);
        }
    }
}
