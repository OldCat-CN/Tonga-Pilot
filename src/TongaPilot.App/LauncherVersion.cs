using System;
using System.Reflection;

namespace TongaPilot;

/// <summary>
/// Resolves the launcher version shown in the UI from the assembly metadata so
/// the start page and status bar always match the built application version.
/// </summary>
internal static class LauncherVersion
{
    public static string Display { get; } = "v" + ResolveVersionNumber();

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
}
