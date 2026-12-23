using System;
using System.Reflection;

namespace TongaPilot;

/// <summary>
/// Resolves the launcher version shown in the UI from the assembly metadata so
/// the start page and status bar always match the built application version.
/// </summary>
internal static class LauncherVersion
{
    private static readonly string VersionNumber = ResolveVersionNumber();
    private static readonly string? UpdateFlavorValue = ResolveUpdateFlavor();

    /// <summary>Version without the display prefix, for User-Agent and log text.</summary>
    public static string Number => VersionNumber;

    public static string Display => "v" + VersionNumber;

    /// <summary>Publish flavor written by the build, used to select a release archive.</summary>
    public static string? UpdateFlavor => UpdateFlavorValue;

    private static string ResolveVersionNumber()
    {
        var assembly = typeof(LauncherVersion).Assembly;
        var informational = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            var metadataIndex = informational.IndexOf('+');
            if (metadataIndex >= 0)
                informational = informational[..metadataIndex];
            informational = informational.Trim();
            if (informational.StartsWith("v", StringComparison.OrdinalIgnoreCase))
                informational = informational[1..];
            if (informational.Length > 0)
                return informational;
        }

        var numeric = assembly.GetName().Version;
        return numeric is null ? "0.0.0" : numeric.ToString(3);
    }

    private static string? ResolveUpdateFlavor()
    {
        foreach (var attribute in typeof(LauncherVersion).Assembly
                     .GetCustomAttributes<AssemblyMetadataAttribute>())
        {
            if (string.Equals(attribute.Key, "LauncherUpdateFlavor", StringComparison.Ordinal))
            {
                var value = attribute.Value?.Trim();
                if (string.Equals(value, "self-contained", StringComparison.OrdinalIgnoreCase))
                    return "self-contained";
                if (string.Equals(value, "framework-dependent", StringComparison.OrdinalIgnoreCase))
                    return "framework-dependent";
            }
        }

        return null;
    }
}
