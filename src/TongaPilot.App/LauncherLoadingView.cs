using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

/// <summary>
/// Compact startup splash shown while the visible HUD shell is being built.
/// It paints the launcher icon, the derived compact BFV backdrop and an
/// elapsed-time-driven spinner/progress animation. The control is intentionally
/// self-contained so it does not depend on the page backdrop cache or on any
/// shell controls that do not exist yet.
/// </summary>
internal sealed class LauncherLoadingView : Control
{
    internal static readonly Size DesignSize = new(560, 300);

    private const string BackgroundResourceName = "TongaPilot.LauncherLoadingBackground.png";
    private const int AnimationCycleMs = 1500;

    // All layout constants below are in 96-DPI design units. OnPaint multiplies
    // them by the current DPI scale so text, strokes and the icon stay crisp at
    // 125%/150%/200% scaling.
    private const float TitleX = 149f;
    private const float TitleY = 51f;
    private const float IconX = 40f;
    private const float IconY = 52f;
    private const float IconSize = 92f;
    private const float DividerY = 135f;
    private const float StatusX = 180f;
    private const float StatusY = 149f;
    private const float SpinnerX = 159f;
    private const float SpinnerY = 161f;
    private const float SpinnerRadius = 10.5f;
    private const float ProgressY = 238f;
    private const float ProgressLeft = 38f;
    private const float ProgressRight = 522f;
    private const float ProgressSegment = 98f;

    private readonly System.Windows.Forms.Timer _animationTimer = new() { Interval = 40 };
    private readonly string _loadingText;
    private readonly string _subtitle;
    private readonly string _version;
    private readonly Bitmap? _icon;
    private Image? _backgroundSource;
    private Bitmap? _backgroundCache;
    private Size _backgroundCacheSize;
    private long _animationStart;
    private bool _active;

    public LauncherLoadingView()
    {
        _loadingText = Loc.T("正在加载启动器...");
        _subtitle = Loc.T("Battlefield V 私有服务器启动器");
        _version = LauncherVersion.Display;
        _icon = AppIcon.TryCreateBitmap(256);
        _backgroundSource = TryLoadBackground();

        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.SupportsTransparentBackColor,
            true);
        BackColor = UiTheme.WindowFallback;
        DoubleBuffered = true;
        ResizeRedraw = true;
        TabStop = false;
        Dock = DockStyle.Fill;
        AccessibleRole = AccessibleRole.StaticText;
        AccessibleName = _loadingText;

        _animationTimer.Tick += (_, _) =>
        {
            if (_active && Visible && IsHandleCreated && !IsDisposed)
                Invalidate();
        };
    }

    internal static Size GetWindowSize(int deviceDpi)
    {
        var scale = Math.Max(1f, deviceDpi / 96f);
        return new Size(
            Math.Max(1, (int)Math.Round(DesignSize.Width * scale)),
            Math.Max(1, (int)Math.Round(DesignSize.Height * scale)));
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        // The view always paints the full compact background itself; skipping
        // the default erase avoids a flash between frames.
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Render(e.Graphics, ClientSize);
    }

    /// <summary>
    /// Captures the currently displayed loading frame. The temporary handoff
    /// window uses this snapshot while the real main window is resized behind
    /// it, so the loading surface never changes size or position on screen.
    /// </summary>
    internal Bitmap CreateSnapshot()
    {
        var size = ClientSize;
        var bitmap = new Bitmap(Math.Max(1, size.Width), Math.Max(1, size.Height), PixelFormat.Format32bppPArgb);
        using var graphics = Graphics.FromImage(bitmap);
        Render(graphics, size);
        return bitmap;
    }

    private void Render(Graphics graphics, Size clientSize)
    {
        if (clientSize.Width <= 0 || clientSize.Height <= 0)
            return;

        graphics.Clear(UiTheme.WindowFallback);
        EnsureBackgroundCache(clientSize);
        if (_backgroundCache is not null && _backgroundCacheSize == clientSize)
            graphics.DrawImageUnscaled(_backgroundCache, 0, 0);
        else if (_backgroundSource is not null)
            graphics.DrawImage(_backgroundSource, new Rectangle(0, 0, clientSize.Width, clientSize.Height));

        var scale = Math.Max(1f, DeviceDpi / 96f);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        DrawFrame(graphics, scale);
        DrawIcon(graphics, scale);
        DrawText(graphics, scale);
        DrawAnimation(graphics, scale);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _active = true;
        _animationStart = Environment.TickCount64;
        UpdateAnimation();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        _active = false;
        UpdateAnimation();
        base.OnHandleDestroyed(e);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        UpdateAnimation();
    }

    protected override void OnResize(EventArgs e)
    {
        InvalidateBackgroundCache();
        base.OnResize(e);
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        InvalidateBackgroundCache();
        base.OnDpiChangedAfterParent(e);
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _active = false;
            _animationTimer.Stop();
            _animationTimer.Dispose();
            DisposeBackground();
            _icon?.Dispose();
        }

        base.Dispose(disposing);
    }

    private void UpdateAnimation()
    {
        var shouldRun = _active && Visible && IsHandleCreated && !IsDisposed;
        if (_animationTimer.Enabled != shouldRun)
            _animationTimer.Enabled = shouldRun;
    }

    private static Image? TryLoadBackground()
    {
        try
        {
            using var stream = typeof(LauncherLoadingView).Assembly
                .GetManifestResourceStream(BackgroundResourceName);
            if (stream is null)
                return null;

            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            buffer.Position = 0;
            using var decoded = Image.FromStream(buffer);
            return new Bitmap(decoded);
        }
        catch
        {
            // A missing background must not prevent the launcher from opening.
            return null;
        }
    }

    private void EnsureBackgroundCache(Size clientSize)
    {
        if (_backgroundSource is null || (_backgroundCache is not null && _backgroundCacheSize == clientSize))
            return;

        InvalidateBackgroundCache();
        var cache = new Bitmap(clientSize.Width, clientSize.Height, PixelFormat.Format32bppPArgb);
        using (var graphics = Graphics.FromImage(cache))
        {
            graphics.Clear(UiTheme.WindowFallback);
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.CompositingQuality = CompositingQuality.Default;
            graphics.DrawImage(
                _backgroundSource,
                new Rectangle(0, 0, clientSize.Width, clientSize.Height),
                new Rectangle(0, 0, _backgroundSource.Width, _backgroundSource.Height),
                GraphicsUnit.Pixel);
        }

        _backgroundCache = cache;
        _backgroundCacheSize = clientSize;
    }

    private void InvalidateBackgroundCache()
    {
        _backgroundCache?.Dispose();
        _backgroundCache = null;
        _backgroundCacheSize = Size.Empty;
    }

    private void DisposeBackground()
    {
        InvalidateBackgroundCache();
        _backgroundSource?.Dispose();
        _backgroundSource = null;
    }

    private static StringFormat Typographic()
    {
        var format = (StringFormat)StringFormat.GenericTypographic.Clone();
        format.FormatFlags = StringFormatFlags.NoClip | StringFormatFlags.NoWrap;
        return format;
    }

    private static void DrawFrame(Graphics graphics, float scale)
    {
        float S(float value) => value * scale;

        var borderWidth = Math.Max(1f, S(1f));
        using var border = new Pen(Color.FromArgb(100, UiTheme.AccentBorder), borderWidth);
        graphics.DrawRectangle(border, S(1f), S(1f), S(DesignSize.Width - 2f), S(DesignSize.Height - 2f));

        using var accent = new Pen(Color.FromArgb(210, UiTheme.Accent), Math.Max(1f, S(1.5f)));
        var corner = S(28f);
        graphics.DrawLine(accent, S(1f), S(1f), S(1f) + corner, S(1f));
        graphics.DrawLine(accent, S(1f), S(1f), S(1f), S(1f) + corner);
        graphics.DrawLine(accent, S(DesignSize.Width - 1f), S(DesignSize.Height - 1f),
            S(DesignSize.Width - 1f) - corner, S(DesignSize.Height - 1f));
        graphics.DrawLine(accent, S(DesignSize.Width - 1f), S(DesignSize.Height - 1f),
            S(DesignSize.Width - 1f), S(DesignSize.Height - 1f) - corner);
    }

    private void DrawIcon(Graphics graphics, float scale)
    {
        if (_icon is null)
            return;

        graphics.DrawImage(_icon, new RectangleF(IconX * scale, IconY * scale, IconSize * scale, IconSize * scale));
    }

    private void DrawText(Graphics graphics, float scale)
    {
        float S(float value) => value * scale;

        using var format = Typographic();
        using var primary = new SolidBrush(UiTheme.TextPrimary);
        using var secondary = new SolidBrush(UiTheme.TextSecondary);
        using var accent = new SolidBrush(UiTheme.Accent);
        using var muted = new SolidBrush(Color.FromArgb(125, UiTheme.TextMuted));

        graphics.DrawString(
            "// TONGA-PILOT  //  LAUNCH TERMINAL",
            UiTheme.TechBoldFont,
            accent,
            new PointF(S(39f), S(27f)),
            format);

        graphics.DrawString("TONGA-PILOT", UiTheme.LoadingTitleFont, primary, new PointF(S(TitleX), S(TitleY)), format);
        var titleSize = graphics.MeasureString("TONGA-PILOT", UiTheme.LoadingTitleFont, new PointF(), format);
        var versionSize = graphics.MeasureString(_version, UiTheme.DisplaySmallFont, new PointF(), format);
        graphics.DrawString(
            _version,
            UiTheme.DisplaySmallFont,
            accent,
            new PointF(
                S(TitleX) + titleSize.Width + S(10f),
                S(TitleY) + Math.Max(0f, titleSize.Height - versionSize.Height - S(2f))),
            format);

        graphics.DrawString(_subtitle, UiTheme.SubtitleFont, secondary, new PointF(S(150f), S(93f)), format);

        using var divider = new Pen(Color.FromArgb(65, 0, 206, 232), Math.Max(1f, S(1f)));
        graphics.DrawLine(divider, S(148f), S(DividerY), S(520f), S(DividerY));
        using var dividerAccent = new Pen(Color.FromArgb(190, UiTheme.Accent), Math.Max(1f, S(1f)));
        graphics.DrawLine(dividerAccent, S(148f), S(DividerY), S(186f), S(DividerY));
        graphics.DrawLine(dividerAccent, S(520f), S(DividerY - 4f), S(520f), S(DividerY + 4f));

        graphics.DrawString(_loadingText, UiTheme.SubtitleFont, secondary, new PointF(S(StatusX), S(StatusY)), format);

        graphics.DrawString("TONGA // LAUNCH TERMINAL", UiTheme.TechFont, muted, new PointF(S(38f), S(256f)), format);
        var runtimeText = "RUNTIME // TONGA.DLL";
        var runtimeSize = graphics.MeasureString(runtimeText, UiTheme.TechFont, new PointF(), format);
        graphics.DrawString(runtimeText, UiTheme.TechFont, muted,
            new PointF(S(DesignSize.Width - 38f) - runtimeSize.Width, S(256f)), format);
    }

    private void DrawAnimation(Graphics graphics, float scale)
    {
        float S(float value) => value * scale;

        var elapsed = _active
            ? Math.Max(0L, Environment.TickCount64 - _animationStart)
            : 0L;
        var phase = (elapsed % AnimationCycleMs) / (double)AnimationCycleMs;

        var spinnerX = S(SpinnerX);
        var spinnerY = S(SpinnerY);
        var spinnerRadius = S(SpinnerRadius);
        using (var track = new Pen(Color.FromArgb(62, UiTheme.Accent), Math.Max(1f, S(2.1f))))
        {
            graphics.DrawEllipse(track, spinnerX - spinnerRadius, spinnerY - spinnerRadius,
                spinnerRadius * 2f, spinnerRadius * 2f);
        }

        using (var arc = new Pen(UiTheme.Accent, Math.Max(1f, S(2.8f)))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        })
        {
            graphics.DrawArc(arc, spinnerX - spinnerRadius, spinnerY - spinnerRadius,
                spinnerRadius * 2f, spinnerRadius * 2f, (float)(-90d + phase * 360d), 262f);
        }

        var progressY = S(ProgressY);
        var progressLeft = S(ProgressLeft);
        var progressRight = S(ProgressRight);
        using (var track = new Pen(Color.FromArgb(46, UiTheme.Accent), Math.Max(1f, S(1.4f)))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        })
        {
            graphics.DrawLine(track, progressLeft, progressY, progressRight, progressY);
        }

        using (var endTick = new Pen(Color.FromArgb(110, 0, 206, 232), Math.Max(1f, S(1f))))
        {
            graphics.DrawLine(endTick, progressLeft, progressY - S(4f), progressLeft, progressY + S(4f));
            graphics.DrawLine(endTick, progressRight, progressY - S(4f), progressRight, progressY + S(4f));
        }

        var scanner = 0.5 - 0.5 * Math.Cos(phase * Math.PI * 2d);
        var segmentLeft = progressLeft + (progressRight - progressLeft - S(ProgressSegment)) * (float)scanner;
        var segmentRight = segmentLeft + S(ProgressSegment);

        using var glow = new Pen(Color.FromArgb(20, UiTheme.Accent), Math.Max(1f, S(6f)))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        graphics.DrawLine(glow, segmentLeft, progressY, segmentRight, progressY);

        using var mid = new Pen(Color.FromArgb(75, UiTheme.Accent), Math.Max(1f, S(3f)))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        graphics.DrawLine(mid, segmentLeft, progressY, segmentRight, progressY);

        using var core = new Pen(Color.FromArgb(255, UiTheme.AccentHover), Math.Max(1f, S(1.3f)))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        graphics.DrawLine(core, segmentLeft, progressY, segmentRight, progressY);
    }
}
