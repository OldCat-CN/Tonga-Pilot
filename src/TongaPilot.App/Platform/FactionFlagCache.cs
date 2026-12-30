using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using TongaPilot.Application.Presentation;

namespace TongaPilot.Platform;

/// <summary>Loads and caches the small embedded faction flags for the host roster.</summary>
internal static class FactionFlagCache
{
    private static readonly Dictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static async Task<ImageSource?> GetAsync(int? factionId)
    {
        var asset = MapFactions.FactionFlagAssetName(factionId);
        if (string.IsNullOrEmpty(asset))
            return null;
        if (Cache.TryGetValue(asset, out var cached))
            return cached;
        var resourceName = "TongaPilot.FactionFlags." + asset;
        var assembly = typeof(FactionFlagCache).Assembly;
        using var stream = assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            Cache[asset] = null;
            return null;
        }
        try
        {
            var bitmap = new BitmapImage { DecodePixelWidth = 66 };
            using var randomAccess = stream.AsRandomAccessStream();
            await bitmap.SetSourceAsync(randomAccess);
            Cache[asset] = bitmap;
            return bitmap;
        }
        catch
        {
            Cache[asset] = null;
            return null;
        }
    }
}
