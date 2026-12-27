using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using TongaPilot.Application.Presentation;

namespace TongaPilot.Platform;

/// <summary>Loads embedded map thumbnails on demand and caches decoded images.</summary>
internal static class MapImageCache
{
    private static readonly Dictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static async Task<ImageSource?> GetAsync(string? levelPath, int decodePixelWidth = 160)
    {
        var asset = MapCatalog.ThumbnailAssetName(levelPath);
        if (string.IsNullOrEmpty(asset))
            return null;
        decodePixelWidth = Math.Clamp(decodePixelWidth, 80, 640);
        var cacheKey = asset + "@" + decodePixelWidth;
        if (Cache.TryGetValue(cacheKey, out var cached))
            return cached;
        var resourceName = "TongaPilot.MapThumbnails." + asset;
        var assembly = typeof(MapImageCache).Assembly;
        using var stream = assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            Cache[cacheKey] = null;
            return null;
        }
        try
        {
            var bitmap = new BitmapImage { DecodePixelWidth = decodePixelWidth };
            using var randomAccess = stream.AsRandomAccessStream();
            await bitmap.SetSourceAsync(randomAccess);
            Cache[cacheKey] = bitmap;
            return bitmap;
        }
        catch
        {
            Cache[cacheKey] = null;
            return null;
        }
    }
}
