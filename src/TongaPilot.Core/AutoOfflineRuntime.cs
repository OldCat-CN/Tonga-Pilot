using System;
using System.IO;
using System.Text;

namespace TongaPilot.Core;

/// <summary>
/// Coordinates the launcher with the auto-offline hook in Tonga.dll. The
/// launcher requires this hook before launch/attach and requests the one-shot
/// trigger through the existing keepalive command; the runtime only enters
/// offline mode when that marker is present.
/// </summary>
public static class AutoOfflineRuntime
{
    public const string RuntimeMarker = "TongaPilot-AutoOffline-v1";

    /// <summary>BFV reports the main menu as a front-end level.</summary>
    public static bool IsFrontendLevel(string? level) =>
        !string.IsNullOrWhiteSpace(level) &&
        level.Contains("frontend", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Checks for the marker embedded in the auto-offline runtime build. This
    /// is feature detection, not a security verification.
    /// </summary>
    public static bool RuntimeSupports(string? runtimeDllPath)
    {
        if (string.IsNullOrWhiteSpace(runtimeDllPath) || !File.Exists(runtimeDllPath))
            return false;

        try
        {
            var bytes = File.ReadAllBytes(runtimeDllPath);
            return bytes.AsSpan().IndexOf(Encoding.ASCII.GetBytes(RuntimeMarker)) >= 0;
        }
        catch
        {
            return false;
        }
    }
}
