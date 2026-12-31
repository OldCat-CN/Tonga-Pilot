using System;
using System.IO;
using System.Security.Cryptography;

namespace TongaPilot.Core;

/// <summary>
/// Content-addressed storage for extracted .fbmod icons. Only the hash is
/// persisted with the MOD profile; the image bytes stay outside the profile
/// and are loaded by the UI on demand.
/// </summary>
public static class ModIconCache
{
    public const int MaximumIconBytes = 8 * 1024 * 1024;

    public static string? TryStore(string iconsDirectory, byte[]? iconData)
    {
        if (string.IsNullOrWhiteSpace(iconsDirectory) ||
            iconData is null ||
            iconData.Length is <= 0 or > MaximumIconBytes)
        {
            return null;
        }

        var hash = Convert.ToHexString(SHA256.HashData(iconData)).ToLowerInvariant();
        var directory = Path.GetFullPath(iconsDirectory);
        Directory.CreateDirectory(directory);
        var destination = Path.Combine(directory, hash + ".img");
        if (File.Exists(destination))
            return hash;

        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, iconData);
            File.Move(temporary, destination, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }

        return hash;
    }

    public static string? ResolvePath(string iconsDirectory, string? iconHash)
    {
        if (string.IsNullOrWhiteSpace(iconsDirectory) || !IsValidHash(iconHash))
            return null;
        var path = Path.Combine(Path.GetFullPath(iconsDirectory), iconHash + ".img");
        return File.Exists(path) ? path : null;
    }

    public static bool IsValidHash(string? iconHash) =>
        iconHash is { Length: 64 } && iconHash.All(Uri.IsHexDigit);
}
