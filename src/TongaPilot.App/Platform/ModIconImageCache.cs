using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using TongaPilot.Core;

namespace TongaPilot.Platform;

/// <summary>Decodes extracted MOD icons on demand and caches the image sources.</summary>
internal static class ModIconImageCache
{
    private static readonly Dictionary<string, Task<ImageSource?>> Cache =
        new(StringComparer.OrdinalIgnoreCase);

    public static Task<ImageSource?> GetAsync(string iconsDirectory, string? iconHash)
    {
        var path = ModIconCache.ResolvePath(iconsDirectory, iconHash);
        if (path is null)
            return Task.FromResult<ImageSource?>(null);

        lock (Cache)
        {
            if (Cache.TryGetValue(path, out var cached))
                return cached;
            var task = LoadAsync(path);
            Cache[path] = task;
            return task;
        }
    }

    private static async Task<ImageSource?> LoadAsync(string path)
    {
        try
        {
            var bytes = await File.ReadAllBytesAsync(path);
            using var stream = new MemoryStream(bytes, writable: false);
            using var randomAccess = stream.AsRandomAccessStream();
            var bitmap = new BitmapImage { DecodePixelWidth = 96 };
            await bitmap.SetSourceAsync(randomAccess);
            return bitmap;
        }
        catch
        {
            return null;
        }
    }
}
