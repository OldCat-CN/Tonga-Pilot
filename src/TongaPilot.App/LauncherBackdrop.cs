using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace TongaPilot;

/// <summary>
/// 启动器全局背景：背景图以内嵌资源随程序发布，按“铺满并居中裁剪”绘制到整个窗口，
/// 再叠加 HUD 网格、扫描线、角标、刻度与蓝黑暗角遮罩。所有 HUD 叠加层与背景图
/// 一起按窗口尺寸缓存，既保持整窗背景可见，也避免透明控件重绘时重复缩放图片。
/// 实时拉伸窗口时先复用上一张缓存做快速预览，停止后由主窗口在后台按最终尺寸重建，
/// 避免每个 WM_SIZE 都同步执行高开销的整窗渲染。
/// </summary>
internal static class LauncherBackdrop
{
    private const string BackgroundResourceName = "TongaPilot.LauncherBackground.png";
    private static readonly object Sync = new();

    private static bool _imageLoadAttempted;
    private static Image? _sourceImage;
    private static Bitmap? _cache;
    private static Size _cacheSize;
    private static Bitmap? _preview;
    private static Size _previewSize;

    internal static Color FallbackColor => UiTheme.WindowFallback;

    /// <summary>
    /// 判断当前缓存是否已经匹配指定客户区尺寸。
    /// </summary>
    internal static bool IsCurrent(Size size)
    {
        if (size.Width <= 0 || size.Height <= 0)
            return false;

        lock (Sync)
        {
            return _cache is not null && _cacheSize == size;
        }
    }

    /// <summary>
    /// 预热：在窗口显示前解码图片并生成当前窗口大小的缓存，避免首次绘制时卡顿、闪烁。
    /// </summary>
    internal static void WarmUp(Size size)
    {
        if (size.Width <= 0 || size.Height <= 0)
            return;

        var rendered = Render(size);
        lock (Sync)
        {
            if (_cache is not null && _cacheSize == size)
            {
                rendered.Dispose();
                return;
            }

            ReplaceCacheLocked(rendered, size);
        }
    }

    /// <summary>
    /// 按指定尺寸生成背景缓存。该方法只读取不可变的源图并在独立位图上绘制，
    /// 不接触当前缓存，可安全地交给后台线程执行。
    /// </summary>
    internal static Bitmap Render(Size size)
    {
        if (size.Width <= 0 || size.Height <= 0)
            throw new ArgumentOutOfRangeException(nameof(size));

        Image? image;
        lock (Sync)
        {
            image = EnsureImageLocked();
        }

        return RenderCore(size, image);
    }

    /// <summary>
    /// 发布后台生成的新背景缓存，并在下一次重绘时替换旧缓存。
    /// </summary>
    internal static void Publish(Bitmap bitmap, Size size)
    {
        if (bitmap is null)
            throw new ArgumentNullException(nameof(bitmap));

        lock (Sync)
        {
            ReplaceCacheLocked(bitmap, size);
        }
    }

    /// <summary>
    /// 把窗口背景的可见脏区绘制到目标 Graphics（原点为客户区左上角）。
    /// 透明子控件会通过父级背景绘制回到这里；只复制当前可见区域，避免
    /// 每次小范围重绘都提交整张高 DPI 位图。若拉伸期间缓存尺寸尚未更新，
    /// 则从旧缓存做低开销的居中裁剪缩放，保证拖动过程持续有画面。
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
            var cache = _cache;
            if (cache is null)
            {
                graphics.Clear(FallbackColor);
                return;
            }

            var source = _cacheSize == clientSize
                ? cache
                : EnsurePreviewLocked(cache, clientSize);
            if (source is null)
            {
                graphics.Clear(FallbackColor);
                return;
            }

            PaintCachedRegion(graphics, source, visibleClip, visibleClip);
        }
    }

    /// <summary>
    /// Paints the cached window backdrop into a control's own client
    /// coordinates. The destination rectangle is shifted by the control's
    /// offset inside the window to find the matching window region, so
    /// transparent children no longer have to walk up their parent chain to
    /// reach <see cref="Paint"/>.
    /// </summary>
    internal static void PaintRegion(Graphics graphics, Size windowSize, Rectangle destRect, Point windowOffset)
    {
        if (windowSize.Width <= 0 || windowSize.Height <= 0 ||
            destRect.Width <= 0 || destRect.Height <= 0)
        {
            return;
        }

        var sourceRect = destRect;
        sourceRect.Offset(windowOffset);
        var windowBounds = new Rectangle(0, 0, windowSize.Width, windowSize.Height);
        var visible = Rectangle.Intersect(sourceRect, windowBounds);
        if (visible.Width <= 0 || visible.Height <= 0)
            return;

        var destination = new Rectangle(
            destRect.X + visible.X - sourceRect.X,
            destRect.Y + visible.Y - sourceRect.Y,
            visible.Width,
            visible.Height);

        lock (Sync)
        {
            var cache = _cache;
            if (cache is null)
            {
                graphics.Clear(FallbackColor);
                return;
            }

            var source = _cacheSize == windowSize
                ? cache
                : EnsurePreviewLocked(cache, windowSize);
            if (source is null)
            {
                graphics.Clear(FallbackColor);
                return;
            }

            PaintCachedRegion(graphics, source, destination, visible);
        }
    }

    private static void ReplaceCacheLocked(Bitmap bitmap, Size size)
    {
        var previous = _cache;
        _cache = bitmap;
        _cacheSize = size;
        previous?.Dispose();
        // 保留预览缓冲区，避免连续拉伸时反复分配大块位图；只标记内容失效，
        // 下一次尺寸变化时按新缓存重新绘制。
        _previewSize = Size.Empty;
    }

    private static void PaintCachedRegion(
        Graphics graphics, Bitmap cache, Rectangle destination, Rectangle source)
    {
        var state = graphics.Save();
        try
        {
            // 缓存已按目标窗口尺寸排版；这里只做 1:1 的脏区复制。
            graphics.CompositingMode = CompositingMode.SourceCopy;
            graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
            graphics.PixelOffsetMode = PixelOffsetMode.None;
            graphics.DrawImage(cache, destination, source, GraphicsUnit.Pixel);
        }
        finally
        {
            graphics.Restore(state);
        }
    }

    private static Bitmap EnsurePreviewLocked(Bitmap cache, Size clientSize)
    {
        if (_preview is not null && _previewSize == clientSize)
            return _preview;

        // 旧缓存是按旧窗口比例裁剪过的。预览时先按新窗口比例从旧缓存中央
        // 裁出对应区域，再缩放到新窗口，尽量贴近停止拖动后生成的最终画面。
        // 只在首次绘制某个新尺寸时生成一次，后续透明控件只做 1:1 复制。
        var cacheAspect = (double)cache.Width / cache.Height;
        var targetAspect = (double)clientSize.Width / clientSize.Height;
        RectangleF crop;
        if (cacheAspect > targetAspect)
        {
            var width = (float)(cache.Height * targetAspect);
            crop = new RectangleF((cache.Width - width) / 2f, 0f, width, cache.Height);
        }
        else
        {
            var height = (float)(cache.Width / targetAspect);
            crop = new RectangleF(0f, (cache.Height - height) / 2f, cache.Width, height);
        }

        if (_preview is null ||
            _preview.Width < clientSize.Width ||
            _preview.Height < clientSize.Height)
        {
            var capacityWidth = Math.Max(
                _preview?.Width ?? 0,
                RoundUp(clientSize.Width, 256));
            var capacityHeight = Math.Max(
                _preview?.Height ?? 0,
                RoundUp(clientSize.Height, 256));
            _preview?.Dispose();
            _preview = new Bitmap(
                capacityWidth,
                capacityHeight,
                PixelFormat.Format32bppPArgb);
        }

        var bounds = new Rectangle(0, 0, clientSize.Width, clientSize.Height);
        using (var g = Graphics.FromImage(_preview))
        {
            g.SetClip(bounds);
            g.CompositingMode = CompositingMode.SourceCopy;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.None;
            g.DrawImage(cache, bounds, crop, GraphicsUnit.Pixel);
        }

        _previewSize = clientSize;
        return _preview;
    }

    private static int RoundUp(int value, int multiple) =>
        ((value + multiple - 1) / multiple) * multiple;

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

    private static Bitmap RenderCore(Size size, Image? image)
    {
        var bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(FallbackColor);

        var bounds = new Rectangle(0, 0, size.Width, size.Height);
        if (image is not null)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            // 默认合成已足够呈现半透明渐变；HighQuality 会让三层整窗渐变
            // 在每次重建时耗时数百毫秒，是拉伸卡顿的主要来源之一。
            g.CompositingQuality = CompositingQuality.Default;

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
