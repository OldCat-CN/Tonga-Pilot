using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TongaPilot;

/// <summary>
/// Animated HUD placeholder shown while a page performs lazy directory or
/// adapter work. It fills the same cell as the content it replaces, so the
/// page can paint immediately and swap in the real list when loading finishes.
/// </summary>
internal sealed class HudLoadingView : Control
{
    private readonly System.Windows.Forms.Timer _animationTimer = new() { Interval = 70 };
    private string _caption = string.Empty;
    private int _phase;
    private bool _active;

    public HudLoadingView()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.SupportsTransparentBackColor,
            true);
        BackColor = Color.Transparent;
        DoubleBuffered = true;
        ResizeRedraw = true;
        TabStop = false;
        AccessibleRole = AccessibleRole.StaticText;
        _animationTimer.Tick += (_, _) =>
        {
            _phase = (_phase + 1) % 40;
            Invalidate();
        };
    }

    public string Caption
    {
        get => _caption;
        set
        {
            var next = value ?? string.Empty;
            if (string.Equals(next, _caption, StringComparison.Ordinal))
                return;
            _caption = next;
            AccessibleName = _caption;
            Invalidate();
        }
    }

    public bool IsActive => _active;

    public void SetActive(bool active)
    {
        if (_active == active)
        {
            UpdateAnimation();
            return;
        }

        _active = active;
        if (active)
            _phase = 0;
        UpdateAnimation();
        Invalidate();
    }

    public void Stop() => SetActive(false);

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var clip = Rectangle.Intersect(e.ClipRectangle, ClientRectangle);
        if (clip.Width <= 0 || clip.Height <= 0)
            return;

        // Match the cached transparent surfaces used by the surrounding page
        // instead of walking the transparent parent chain to the main window.
        CachedSurfacePainter.PaintBackdrop(this, e.Graphics, clip);
        CachedSurfacePainter.PaintAncestorCardOverlays(this, e.Graphics, clip);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (ClientSize.Width <= 8 || ClientSize.Height <= 8)
            return;

        var graphics = e.Graphics;
        var scale = Math.Max(1f, DeviceDpi / 96f);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;

        var bounds = new RectangleF(1f, 1f, ClientSize.Width - 3f, ClientSize.Height - 3f);
        using (var panel = HudGeometry.CutCornerPath(bounds, Math.Max(6f, 10f * scale), topLeft: true, bottomRight: true))
        {
            using (var fill = new SolidBrush(UiTheme.PanelSurface))
                graphics.FillPath(fill, panel);
            using (var border = new Pen(Color.FromArgb(120, UiTheme.CardBorder), 1f))
                graphics.DrawPath(border, panel);
        }

        var diameter = 40f * scale;
        var gap = 16f * scale;
        var captionWidth = Math.Max(0f, Math.Min(ClientSize.Width - 32f * scale, 620f * scale));
        var captionFlags = TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;
        var captionSize = string.IsNullOrEmpty(_caption)
            ? Size.Empty
            : TextRenderer.MeasureText(
                _caption,
                UiTheme.SubtitleFont,
                new Size(Math.Max(1, (int)captionWidth), int.MaxValue),
                captionFlags);
        var blockHeight = diameter + (captionSize.Height > 0 ? gap + captionSize.Height : 0f);
        var top = Math.Max(12f * scale, (ClientSize.Height - blockHeight) / 2f);
        var centerX = ClientSize.Width / 2f;
        var spinner = new RectangleF(centerX - diameter / 2f, top, diameter, diameter);

        using (var track = new Pen(Color.FromArgb(64, UiTheme.Accent), Math.Max(2f, 3f * scale)))
            graphics.DrawEllipse(track, spinner);

        var startAngle = -90f + _phase * 9f;
        using (var arc = new Pen(UiTheme.Accent, Math.Max(2.4f, 3.6f * scale))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        })
        {
            graphics.DrawArc(arc, spinner, startAngle, 260f);
        }

        if (captionSize.Height <= 0)
            return;

        var captionRect = new Rectangle(
            (int)Math.Round(centerX - captionWidth / 2f),
            (int)Math.Round(top + diameter + gap),
            Math.Max(1, (int)captionWidth),
            captionSize.Height);
        TextRenderer.DrawText(
            graphics,
            _caption,
            UiTheme.SubtitleFont,
            captionRect,
            UiTheme.TextSecondary,
            captionFlags);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        UpdateAnimation();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UpdateAnimation();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        _animationTimer.Stop();
        base.OnHandleDestroyed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _active = false;
            _animationTimer.Stop();
            _animationTimer.Dispose();
        }

        base.Dispose(disposing);
    }

    private void UpdateAnimation()
    {
        var shouldRun = _active && Visible && IsHandleCreated && !IsDisposed;
        if (_animationTimer.Enabled != shouldRun)
            _animationTimer.Enabled = shouldRun;
    }
}
