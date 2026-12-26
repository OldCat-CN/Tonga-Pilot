using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Threading;

namespace TongaPilot;

internal readonly record struct CardOverlayKey(
    int Width,
    int Height,
    int Dpi,
    Color CardColor,
    Color BorderColor,
    bool ShowDecorations);

/// <summary>
/// A detached card bitmap produced on a worker thread. It is not visible to
/// painters until the UI thread calls <see cref="CardOverlayCache.PublishRendered"/>.
/// </summary>
internal sealed class RenderedCardOverlay : IDisposable
{
    internal RenderedCardOverlay(CardOverlayKey key, Bitmap bitmap)
    {
        Key = key;
        Bitmap = bitmap;
    }

    internal CardOverlayKey Key { get; }
    internal Bitmap Bitmap { get; }

    public void Dispose() => Bitmap.Dispose();
}

/// <summary>
/// Shared cache for the translucent card appearance. Every card renders its
/// fill, outline, brackets and ticks once per size/DPI instead of re-creating
/// GraphicsPath, SolidBrush and Pen objects for every transparent child paint.
/// Entries are bounded so resizing the window cannot grow the cache forever.
/// During an interactive resize a scaled preview of an existing card style is
/// returned for new sizes; the exact bitmap is rebuilt after the drag ends.
/// </summary>
internal static class CardOverlayCache
{
    private const int MaxEntries = 48;
    private const long MaxBytes = 32L * 1024 * 1024;
    private static readonly object Sync = new();
    private static readonly Dictionary<CardOverlayKey, CacheEntry> Entries = new();
    private static readonly LinkedList<CardOverlayKey> Lru = new();
    private static long _bytes;

    internal static Bitmap? Get(CardOverlayKey key, bool allowPreview = false)
    {
        if (key.Width <= 2 || key.Height <= 2)
            return null;

        lock (Sync)
        {
            if (Entries.TryGetValue(key, out var cached))
            {
                if (!cached.Preview || allowPreview)
                {
                    TouchLocked(cached);
                    return cached.Bitmap;
                }

                RemoveEntryLocked(key, cached);
            }

            if (allowPreview && TryRenderPreviewLocked(key, out var preview))
                return preview;
        }

        // Painting is single-threaded on the UI thread; rendering outside the
        // lock keeps the cache simple and avoids holding it during GDI+ work.
        var bitmap = Render(key);
        lock (Sync)
        {
            if (Entries.TryGetValue(key, out var existing))
            {
                if (!existing.Preview || allowPreview)
                {
                    bitmap.Dispose();
                    TouchLocked(existing);
                    return existing.Bitmap;
                }

                RemoveEntryLocked(key, existing);
            }

            return InsertLocked(key, bitmap, preview: false);
        }
    }

    /// <summary>
    /// Drops temporary stretched previews once the interactive resize ends so
    /// they do not compete with exact per-size entries in the bounded cache.
    /// </summary>
    internal static void ClearPreviews()
    {
        lock (Sync)
        {
            var node = Lru.First;
            while (node is not null)
            {
                var next = node.Next;
                if (Entries.TryGetValue(node.Value, out var entry) && entry.Preview)
                {
                    Entries.Remove(node.Value);
                    Lru.Remove(node);
                    _bytes -= BitmapBytes(entry.Bitmap);
                    entry.Bitmap.Dispose();
                }

                node = next;
            }
        }
    }

    /// <summary>
    /// Renders missing card overlays without touching the live cache. The
    /// returned bitmaps are owned by the caller and must either be published
    /// on the UI thread or disposed. Reading the existing keys is locked; GDI+
    /// rendering itself is deliberately outside the lock so a UI paint never
    /// waits for a background card rebuild.
    /// </summary>
    internal static List<RenderedCardOverlay> RenderMissing(
        IReadOnlyList<CardOverlayKey> keys,
        CancellationToken cancellationToken)
    {
        var rendered = new List<RenderedCardOverlay>(keys.Count);
        var seen = new HashSet<CardOverlayKey>();
        try
        {
            foreach (var key in keys)
            {
                if (!seen.Add(key))
                    continue;

                cancellationToken.ThrowIfCancellationRequested();
                lock (Sync)
                {
                    if (Entries.TryGetValue(key, out var existing) && !existing.Preview)
                        continue;
                }

                rendered.Add(new RenderedCardOverlay(key, Render(key)));
            }

            return rendered;
        }
        catch
        {
            DiscardRendered(rendered);
            throw;
        }
    }

    /// <summary>
    /// Publishes worker-rendered overlays. Only the UI thread may call this,
    /// because insertion can evict and dispose entries that a paint callback
    /// may currently be using.
    /// </summary>
    internal static void PublishRendered(IReadOnlyList<RenderedCardOverlay> rendered)
    {
        if (rendered.Count == 0)
            return;

        lock (Sync)
        {
            foreach (var item in rendered)
            {
                if (Entries.TryGetValue(item.Key, out var existing))
                {
                    if (!existing.Preview)
                    {
                        item.Dispose();
                        continue;
                    }

                    RemoveEntryLocked(item.Key, existing);
                }

                InsertLocked(item.Key, item.Bitmap, preview: false);
            }
        }
    }

    internal static void DiscardRendered(IReadOnlyList<RenderedCardOverlay> rendered)
    {
        foreach (var item in rendered)
            item.Dispose();
    }

    private static bool TryRenderPreviewLocked(CardOverlayKey key, out Bitmap? preview)
    {
        foreach (var sourceKey in Lru)
        {
            if (sourceKey.Dpi != key.Dpi ||
                sourceKey.CardColor != key.CardColor ||
                sourceKey.BorderColor != key.BorderColor ||
                sourceKey.ShowDecorations != key.ShowDecorations)
            {
                continue;
            }

            if (!Entries.TryGetValue(sourceKey, out var source) || source.Preview)
                continue;

            preview = RenderPreview(key, source.Bitmap);
            InsertLocked(key, preview, preview: true);
            return true;
        }

        preview = null;
        return false;
    }

    private static Bitmap RenderPreview(CardOverlayKey key, Bitmap source)
    {
        var bitmap = new Bitmap(key.Width, key.Height, PixelFormat.Format32bppPArgb);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.Clear(Color.Transparent);
        graphics.CompositingQuality = CompositingQuality.Default;
        graphics.InterpolationMode = InterpolationMode.Bilinear;
        graphics.PixelOffsetMode = PixelOffsetMode.Half;
        graphics.DrawImage(
            source,
            new Rectangle(0, 0, key.Width, key.Height),
            new Rectangle(0, 0, source.Width, source.Height),
            GraphicsUnit.Pixel);
        return bitmap;
    }

    private static void TouchLocked(CacheEntry entry)
    {
        Lru.Remove(entry.Node);
        Lru.AddFirst(entry.Node);
    }

    private static void RemoveEntryLocked(CardOverlayKey key, CacheEntry entry)
    {
        Entries.Remove(key);
        Lru.Remove(entry.Node);
        _bytes -= BitmapBytes(entry.Bitmap);
        entry.Bitmap.Dispose();
    }

    private static Bitmap InsertLocked(CardOverlayKey key, Bitmap bitmap, bool preview)
    {
        var node = Lru.AddFirst(key);
        Entries[key] = new CacheEntry(bitmap, node, preview);
        _bytes += BitmapBytes(bitmap);

        while (Entries.Count > MaxEntries || _bytes > MaxBytes)
        {
            var last = Lru.Last;
            if (last is null || ReferenceEquals(last, node))
                break;
            if (Entries.TryGetValue(last.Value, out var evicted))
            {
                Entries.Remove(last.Value);
                Lru.RemoveLast();
                _bytes -= BitmapBytes(evicted.Bitmap);
                evicted.Bitmap.Dispose();
            }
            else
            {
                Lru.RemoveLast();
            }
        }

        return bitmap;
    }

    private static long BitmapBytes(Bitmap bitmap) => (long)bitmap.Width * bitmap.Height * 4;

    private static Bitmap Render(CardOverlayKey key)
    {
        var bitmap = new Bitmap(key.Width, key.Height, PixelFormat.Format32bppPArgb);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.Clear(Color.Transparent);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        LauncherCardPanel.DrawOverlay(
            graphics,
            new Size(key.Width, key.Height),
            key.Dpi / 96f,
            key.CardColor,
            key.BorderColor,
            key.ShowDecorations);
        return bitmap;
    }

    private sealed record CacheEntry(Bitmap Bitmap, LinkedListNode<CardOverlayKey> Node, bool Preview);
}
