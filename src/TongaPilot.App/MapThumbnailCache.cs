using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Threading;

namespace TongaPilot;

/// <summary>
/// Loads the embedded BFV map thumbnails and caches a cut-corner tile at the
/// exact device-pixel size used by the server lists. Missing or custom maps
/// get a deterministic placeholder tile with a short map abbreviation.
/// </summary>
internal static class MapThumbnailCache
{
    internal readonly record struct TileRequest(string MapPath, int Width, int Height);

    private const string ResourcePrefix = "TongaPilot.MapThumbnails.";

    private static readonly object Sync = new();
    private static readonly Dictionary<(string Segment, int Width, int Height), Bitmap> Tiles = new();
    private static readonly Dictionary<string, Bitmap?> SourceImages = new(StringComparer.Ordinal);

    public static Bitmap GetTile(string mapPath, int width, int height)
    {
        width = Math.Max(2, width);
        height = Math.Max(2, height);
        var segment = MapCatalog.LastSegment(mapPath);
        var cacheKey = (segment, width, height);
        lock (Sync)
        {
            if (Tiles.TryGetValue(cacheKey, out var cached))
                return cached;

            var tile = CreateTile(segment, width, height);
            Tiles[cacheKey] = tile;
            return tile;
        }
    }

    /// <summary>
    /// Builds a batch of tiles off the UI thread. GetTile still serializes
    /// actual rendering and only briefly holds its lock per tile, so a repaint
    /// that needs one tile never waits for the whole batch. Repeated requests
    /// for the same map size are collapsed before they reach the cache.
    /// </summary>
    internal static void Prewarm(
        IReadOnlyList<TileRequest> requests,
        CancellationToken cancellationToken)
    {
        if (requests.Count == 0)
            return;

        var seen = new HashSet<(string Segment, int Width, int Height)>();
        foreach (var request in requests)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var width = Math.Max(2, request.Width);
            var height = Math.Max(2, request.Height);
            var segment = MapCatalog.LastSegment(request.MapPath);
            if (!seen.Add((segment, width, height)))
                continue;

            GetTile(request.MapPath, width, height);
            Thread.Yield();
        }
    }

    private static Bitmap CreateTile(string segment, int width, int height)
    {
        var bitmap = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.Clear(Color.Transparent);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        var bounds = new RectangleF(0, 0, width, height);
        var cut = Math.Max(2f, width * 0.06f);
        using var path = HudGeometry.CutCornerPath(
            bounds,
            cut,
            topLeft: true,
            topRight: false,
            bottomRight: true,
            bottomLeft: false);

        using var background = new SolidBrush(UiTheme.InputSurface);
        graphics.FillPath(background, path);

        var key = MapCatalog.ThumbnailKey(segment);
        // Decode each embedded JPEG once; every tile size reuses the bitmap.
        var image = string.IsNullOrEmpty(key) ? null : GetSourceImageLocked(key);
        graphics.SetClip(path);
        if (image is not null)
        {
            graphics.DrawImage(image, new Rectangle(0, 0, width, height));
        }
        else
        {
            DrawPlaceholder(graphics, segment, width, height);
        }
        graphics.ResetClip();

        using var border = new Pen(Color.FromArgb(160, UiTheme.AccentBorder), 1f)
        {
            Alignment = PenAlignment.Inset
        };
        graphics.DrawPath(border, path);
        return bitmap;
    }

    private static Bitmap? GetSourceImageLocked(string key)
    {
        if (SourceImages.TryGetValue(key, out var cached))
            return cached;

        var image = LoadImage(key);
        SourceImages[key] = image;
        return image;
    }

    private static Bitmap? LoadImage(string key)
    {
        using var stream = typeof(MapThumbnailCache).Assembly
            .GetManifestResourceStream(ResourcePrefix + key + ".jpg");
        if (stream is null)
            return null;

        using var image = Image.FromStream(stream, useEmbeddedColorManagement: false, validateImageData: true);
        return new Bitmap(image);
    }

    private static void DrawPlaceholder(Graphics graphics, string segment, int width, int height)
    {
        using var linePen = new Pen(Color.FromArgb(34, UiTheme.Accent), 1f);
        var spacing = Math.Max(10, height / 4);
        for (var x = -height; x < width + height; x += spacing)
        {
            graphics.DrawLine(linePen, x, height, x + height, 0);
        }

        var text = Abbreviate(segment);
        var fontSize = Math.Max(7f, height * 0.24f);
        using var font = new Font(
            UiTheme.DisplayFontFamilyName,
            fontSize,
            FontStyle.Bold,
            GraphicsUnit.Pixel);
        using var brush = new SolidBrush(UiTheme.TextPrimary);
        using var format = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter,
            FormatFlags = StringFormatFlags.NoWrap
        };
        graphics.DrawString(text, font, brush, new RectangleF(3, 0, width - 6, height), format);
    }

    private static string Abbreviate(string segment)
    {
        if (segment.StartsWith("MP_", StringComparison.OrdinalIgnoreCase))
            segment = segment[3..];
        else if (segment.StartsWith("CMP_", StringComparison.OrdinalIgnoreCase))
            segment = segment[4..];

        if (string.IsNullOrEmpty(segment))
            return "MAP";
        return segment.Length <= 5
            ? segment.ToUpperInvariant()
            : segment[..5].ToUpperInvariant();
    }
}
