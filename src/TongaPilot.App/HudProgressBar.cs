using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TongaPilot;

/// <summary>
/// Thin HUD progress rail. It paints only while an operation is active, so the
/// owning card can reserve a stable row without adding idle decoration.
/// </summary>
internal sealed class HudProgressBar : Control
{
    private readonly System.Windows.Forms.Timer _marqueeTimer = new() { Interval = 55 };
    private int? _percent;
    private int _marqueeOffset;
    private bool _active;

    public HudProgressBar()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.SupportsTransparentBackColor,
            true);
        BackColor = Color.Transparent;
        Height = 9;
        Margin = new Padding(0, 5, 0, 0);
        TabStop = false;
        AccessibleRole = AccessibleRole.ProgressBar;
        AccessibleName = Loc.T("下载进度");
        _marqueeTimer.Tick += (_, _) =>
        {
            _marqueeOffset = (_marqueeOffset + 7) % Math.Max(1, ClientSize.Width + 48);
            Invalidate();
        };
    }

    public bool IsActive => _active;

    public void SetProgress(int? percent, bool active)
    {
        _active = active;
        _percent = active && percent is not null
            ? Math.Clamp(percent.Value, 0, 100)
            : null;
        UpdateAnimation();
        Invalidate();
    }

    public void Stop()
    {
        _active = false;
        _percent = null;
        UpdateAnimation();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (!_active || ClientSize.Width <= 2 || ClientSize.Height <= 2)
            return;

        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new RectangleF(0.5f, 0.5f, ClientSize.Width - 1f, ClientSize.Height - 1f);
        using var track = HudGeometry.CutCornerPath(rect, 2f, topLeft: true, bottomRight: true, topRight: true, bottomLeft: true);
        using (var brush = new SolidBrush(UiTheme.InputSurface))
            g.FillPath(brush, track);
        using (var pen = new Pen(UiTheme.Separator, 1f))
            g.DrawPath(pen, track);

        using var clip = new Region(track);
        using var originalClip = g.Clip;
        g.SetClip(clip, CombineMode.Intersect);
        try
        {
            var fill = _percent is { } percent
                ? new RectangleF(0f, 0f, Math.Max(2f, ClientSize.Width * percent / 100f), ClientSize.Height)
                : MarqueeSegment();
            using var brush = new SolidBrush(UiTheme.Accent);
            g.FillRectangle(brush, fill);
        }
        finally
        {
            g.Clip = originalClip;
        }

        for (var i = 1; i < 4; i++)
        {
            var x = ClientSize.Width * i / 4f;
            using var tick = new Pen(Color.FromArgb(95, UiTheme.WindowFallback), 1f);
            g.DrawLine(tick, x, 1f, x, ClientSize.Height - 1f);
        }
    }

    private RectangleF MarqueeSegment()
    {
        var width = Math.Max(24f, ClientSize.Width * 0.28f);
        var span = ClientSize.Width + width + 16f;
        var x = (_marqueeOffset / (float)Math.Max(1, ClientSize.Width + 48)) * span - width;
        return new RectangleF(x, 0f, width, ClientSize.Height);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        UpdateAnimation();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _marqueeTimer.Dispose();
        base.Dispose(disposing);
    }

    private void UpdateAnimation()
    {
        var shouldRun = _active && _percent is null && Visible && IsHandleCreated;
        if (_marqueeTimer.Enabled != shouldRun)
            _marqueeTimer.Enabled = shouldRun;
    }
}
