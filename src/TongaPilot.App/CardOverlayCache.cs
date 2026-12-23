using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace TongaPilot;

internal readonly record struct CardOverlayKey(
    int Width,
    int Height,
    int Dpi,
    Color CardColor,
    Color BorderColor,
    bool ShowDecorations);

/// <summary>
/// Shared cache for the translucent card appearance. Every card renders its
/// fill, outline, brackets and ticks once per size/DPI instead of re-creating
/// GraphicsPath, SolidBrush and Pen objects for every transparent child paint.
/// Entries are bounded so resizing the window cannot grow the cache forever.
/// </summary>
internal static class CardOverlayCache
{
    private const int MaxEntries = 48;
    private const long MaxBytes = 32L * 1024 * 1024;
    private static readonly object Sync = new();
    private static readonly Dictionary<CardOverlayKey, CacheEntry> Entries = new();
    private static readonly LinkedList<CardOverlayKey> Lru = new();
    private static long _bytes;

    internal static Bitmap? Get(CardOverlayKey key)
    {
        if (key.Width <= 2 || key.Height <= 2)
            return null;

        lock (Sync)
        {
            if (Entries.TryGetValue(key, out var cached))
            {
                Lru.Remove(cached.Node);
                Lru.AddFirst(cached.Node);
                return cached.Bitmap;
            }
        }

        // Painting is single-threaded on the UI thread; rendering outside the
        // lock keeps the cache simple and avoids holding it during GDI+ work.
        var bitmap = Render(key);
        lock (Sync)
        {
            if (Entries.TryGetValue(key, out var existing))
            {
                bitmap.Dispose();
                Lru.Remove(existing.Node);
                Lru.AddFirst(existing.Node);
                return existing.Bitmap;
            }

            var node = Lru.AddFirst(key);
            Entries[key] = new CacheEntry(bitmap, node);
            _bytes += BitmapBytes(bitmap);

            while (Entries.Count > MaxEntries || _bytes > MaxBytes)
            {
                var last = Lru.Last;
                if (last is null)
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

    private sealed record CacheEntry(Bitmap Bitmap, LinkedListNode<CardOverlayKey> Node);
}
