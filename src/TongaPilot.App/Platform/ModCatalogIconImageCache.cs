using System.Net.Http;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using TongaPilot.Core;

namespace TongaPilot.Platform;

/// <summary>
/// Loads and decodes catalog thumbnails on demand. The source task is shared
/// per thumbnail/source pair so repeated visibility does not refetch or decode
/// the same image, and a failed load is kept as a null placeholder for the
/// session instead of being retried automatically.
/// </summary>
internal static class ModCatalogIconImageCache
{
    private const int DecodePixelWidth = 96;
    private static readonly Dictionary<string, Task<ImageSource?>> Cache =
        new(StringComparer.OrdinalIgnoreCase);

    public static Task<ImageSource?> GetAsync(
        HttpClient http,
        string? catalogSourceUrl,
        ModCatalogIcon? icon,
        string cacheDirectory,
        CancellationToken cancellationToken)
    {
        if (icon is null || string.IsNullOrWhiteSpace(catalogSourceUrl))
            return Task.FromResult<ImageSource?>(null);

        Uri url;
        try
        {
            url = ModCatalogIconCache.ResolveUrl(catalogSourceUrl, icon.Path);
        }
        catch (ArgumentException)
        {
            return Task.FromResult<ImageSource?>(null);
        }

        var key = icon.Sha256 + "|" + url.AbsoluteUri;
        lock (Cache)
        {
            if (Cache.TryGetValue(key, out var cached))
                return cached;
            var task = LoadAsync(http, url, icon, cacheDirectory, cancellationToken);
            Cache[key] = task;
            return task;
        }
    }

    private static async Task<ImageSource?> LoadAsync(
        HttpClient http,
        Uri url,
        ModCatalogIcon icon,
        string cacheDirectory,
        CancellationToken cancellationToken)
    {
        try
        {
            var bytes = await ModCatalogIconCache.GetAsync(
                http, url, icon.Sha256, icon.Size, cacheDirectory, cancellationToken)
                .ConfigureAwait(true);
            using var stream = new MemoryStream(bytes, writable: false);
            using var randomAccess = stream.AsRandomAccessStream();
            var bitmap = new BitmapImage { DecodePixelWidth = DecodePixelWidth };
            await bitmap.SetSourceAsync(randomAccess);
            return bitmap;
        }
        catch
        {
            return null;
        }
    }
}
