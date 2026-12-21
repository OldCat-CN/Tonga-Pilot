using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;

namespace TongaPilot;

/// <summary>
/// 启动器全局背景：背景图以内嵌资源随程序发布，按“铺满并居中裁剪”绘制到整个窗口，
/// 再叠加 HUD 网格、扫描线、角标、刻度与蓝黑暗角遮罩。所有 HUD 叠加层与背景图
/// 一起按窗口尺寸缓存，既保持整窗背景可见，也避免透明控件重绘时重复缩放图片。
/// </summary>
internal static class LauncherBackdrop
{
    private const string BackgroundResourceName = "TongaPilot.LauncherBackground.png";
    private static readonly object Sync = new();

    private static bool _imageLoadAttempted;
    private static Image? _sourceImage;
    private static Bitmap? _cache;
    private static Size _cacheSize;

    internal static Color FallbackColor => UiTheme.WindowFallback;

    /// <summary>
    /// 预热：在窗口显示前解码图片并生成当前窗口大小的缓存，避免首次绘制时卡顿、闪烁。
    /// </summary>
    internal static void WarmUp(Size size)
    {
        if (size.Width <= 0 || size.Height <= 0)
            return;

        lock (Sync)
        {
            EnsureCacheLocked(size);
        }
    }

    /// <summary>
    /// 把窗口背景的可见脏区绘制到目标 Graphics（原点为窗口客户区左上角）。
    /// 透明子控件会通过父级背景绘制回到这里；只复制当前可见区域，避免
    /// 每次小范围重绘都提交整张高 DPI 位图。
    /// </summary>
    internal static void Paint(Graphics graphics, Size clientSize, Rectangle visibleClip)
    {
        if (clientSize.Width <= 0 || clientSize.Height <= 0)
            return;

        var bounds = new Rectangle(0, 0, clientSize.Width, clientSize.Height);
        visibleClip.Intersect(bounds);
        if (visibleClip.Width <= 0 || visibleClip.Height <= 0)
            return;

        lock (Sync)
        {
            var cache = EnsureCacheLocked(clientSize);
            if (cache is null)
            {
                graphics.Clear(FallbackColor);
                return;
            }

            var state = graphics.Save();
            try
            {
                // 缓存已按目标窗口尺寸排版；这里只做 1:1 的脏区复制。
                graphics.CompositingMode = CompositingMode.SourceCopy;
                graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
                graphics.PixelOffsetMode = PixelOffsetMode.None;
                graphics.DrawImage(cache, visibleClip, visibleClip, GraphicsUnit.Pixel);
            }
            finally
            {
                graphics.Restore(state);
            }
        }
    }

    private static Bitmap? EnsureCacheLocked(Size size)
    {
        if (_cache is not null && _cacheSize == size)
            return _cache;

        var image = EnsureImageLocked();
        _cache?.Dispose();
        _cache = Render(size, image);
        _cacheSize = size;
        return _cache;
    }

    private static Image? EnsureImageLocked()
    {
        if (_imageLoadAttempted)
            return _sourceImage;

        _imageLoadAttempted = true;
        try
        {
            using var stream = typeof(LauncherBackdrop).Assembly
                .GetManifestResourceStream(BackgroundResourceName);
            if (stream is null)
                return _sourceImage;

            // 复制到独立内存流，避免嵌入资源流被 GDI+ 长期占用。
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            buffer.Position = 0;
            using var decoded = Image.FromStream(buffer);
            _sourceImage = new Bitmap(decoded);
        }
        catch
        {
            _sourceImage = null;
        }

        return _sourceImage;
    }

    private static Bitmap Render(Size size, Image? image)
    {
        var bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(FallbackColor);

        var bounds = new Rectangle(0, 0, size.Width, size.Height);
        if (image is not null)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;

            // 按比例铺满整个窗口并居中裁剪，保持画面比例。
            var imageScale = Math.Max((float)bounds.Width / image.Width, (float)bounds.Height / image.Height);
            var width = image.Width * imageScale;
            var height = image.Height * imageScale;
            var rect = new RectangleF(
                (bounds.Width - width) / 2f,
                (bounds.Height - height) / 2f,
                width,
                height);
            g.DrawImage(
                image,
                rect,
                new RectangleF(0, 0, image.Width, image.Height),
                GraphicsUnit.Pixel);
        }

        using (var scrim = new LinearGradientBrush(
            bounds,
            Color.FromArgb(226, 1, 6, 11),
            Color.FromArgb(126, 1, 9, 15),
            LinearGradientMode.Horizontal))
        {
            g.FillRectangle(scrim, bounds);
        }

        using (var bottomShade = new LinearGradientBrush(
            bounds,
            Color.FromArgb(10, 1, 6, 11),
            Color.FromArgb(168, 1, 6, 11),
            LinearGradientMode.Vertical))
        {
            g.FillRectangle(bottomShade, bounds);
        }

        using (var holoTint = new LinearGradientBrush(
            bounds,
            Color.FromArgb(24, 0, 116, 148),
            Color.FromArgb(0, 0, 68, 96),
            LinearGradientMode.ForwardDiagonal))
        {
            g.FillRectangle(holoTint, bounds);
        }

        var scale = Math.Max(1f, Math.Min(size.Width / 1280f, size.Height / 820f));
        DrawHudGrid(g, bounds, scale);
        DrawHudMarkers(g, bounds, scale);

        return bitmap;
    }

    private static void DrawHudGrid(Graphics g, Rectangle bounds, float scale)
    {
        using var fine = new Pen(Color.FromArgb(11, UiTheme.Accent), 1f);
        using var major = new Pen(Color.FromArgb(20, UiTheme.Accent), 1f);

        var step = Math.Max(48f, 64f * scale);
        var index = 0;
        for (float x = bounds.Left; x <= bounds.Right; x += step, index++)
        {
            g.DrawLine(index % 4 == 0 ? major : fine, x, bounds.Top, x, bounds.Bottom);
        }

        index = 0;
        for (float y = bounds.Top; y <= bounds.Bottom; y += step, index++)
        {
            g.DrawLine(index % 4 == 0 ? major : fine, bounds.Left, y, bounds.Right, y);
        }

        using var scanline = new Pen(Color.FromArgb(10, 0, 0, 0), 1f);
        var scanStep = Math.Max(4f, 5f * scale);
        for (float y = bounds.Top + scanStep; y < bounds.Bottom; y += scanStep)
            g.DrawLine(scanline, bounds.Left, y, bounds.Right, y);
    }

    private static void DrawHudMarkers(Graphics g, Rectangle bounds, float scale)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.Half;

        var inset = Math.Max(12f, 22f * scale);
        var frame = new RectangleF(
            inset,
            inset,
            Math.Max(0f, bounds.Width - inset * 2f),
            Math.Max(0f, bounds.Height - inset * 2f));
        if (frame.Width <= 8f || frame.Height <= 8f)
            return;

        using (var framePen = new Pen(Color.FromArgb(46, UiTheme.AccentBorder), 1f))
            g.DrawRectangle(framePen, frame.X, frame.Y, frame.Width, frame.Height);

        var bracket = Math.Max(20f, 44f * scale);
        using (var bracketPen = new Pen(Color.FromArgb(132, UiTheme.Accent), 1f))
        {
            g.DrawLine(bracketPen, frame.Left, frame.Top, frame.Left + bracket, frame.Top);
            g.DrawLine(bracketPen, frame.Left, frame.Top, frame.Left, frame.Top + bracket);
            g.DrawLine(bracketPen, frame.Right, frame.Bottom, frame.Right - bracket, frame.Bottom);
            g.DrawLine(bracketPen, frame.Right, frame.Bottom, frame.Right, frame.Bottom - bracket);
        }

        using (var markerPen = new Pen(Color.FromArgb(78, UiTheme.Accent), 1f))
        {
            var midX = frame.Left + frame.Width / 2f;
            var topNotch = Math.Max(8f, 15f * scale);
            g.DrawLine(markerPen, midX - topNotch, frame.Top, midX + topNotch, frame.Top);
            g.DrawLine(markerPen, midX, frame.Top, midX, frame.Top + topNotch * 0.6f);
            g.DrawLine(markerPen, midX - topNotch, frame.Bottom, midX + topNotch, frame.Bottom);
        }

        // Right-edge HUD ruler and the small centre reticle are pure
        // interface ornament; they stay outside the main content columns.
        using var rulerPen = new Pen(Color.FromArgb(72, UiTheme.Accent), 1f);
        var rulerX = frame.Right;
        var tickStep = Math.Max(20f, 34f * scale);
        var tickIndex = 0;
        for (var y = frame.Top + frame.Height * 0.18f; y < frame.Top + frame.Height * 0.82f; y += tickStep, tickIndex++)
        {
            var length = tickIndex % 4 == 0 ? 15f * scale : 7f * scale;
            g.DrawLine(rulerPen, rulerX, y, rulerX - length, y);
        }

        var reticleX = frame.Left + frame.Width * 0.72f;
        var reticleY = frame.Top + frame.Height * 0.30f;
        var reticle = Math.Max(8f, 14f * scale);
        using var reticlePen = new Pen(Color.FromArgb(54, UiTheme.Accent), 1f);
        g.DrawLine(reticlePen, reticleX - reticle, reticleY, reticleX - reticle * 0.3f, reticleY);
        g.DrawLine(reticlePen, reticleX + reticle * 0.3f, reticleY, reticleX + reticle, reticleY);
        g.DrawLine(reticlePen, reticleX, reticleY - reticle, reticleX, reticleY - reticle * 0.3f);
        g.DrawLine(reticlePen, reticleX, reticleY + reticle * 0.3f, reticleX, reticleY + reticle);
        g.DrawEllipse(reticlePen, reticleX - reticle * 0.3f, reticleY - reticle * 0.3f, reticle * 0.6f, reticle * 0.6f);
    }
}
