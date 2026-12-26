using System.Reflection;
using TongaPilot.Application.Presentation;

namespace TongaPilot;

internal static class LauncherVersion
{
    public static LauncherVersionInfo Current { get; } = Resolve();

    private static LauncherVersionInfo Resolve()
    {
        var assembly = typeof(LauncherVersion).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var number = string.IsNullOrWhiteSpace(informational)
            ? assembly.GetName().Version?.ToString(3) ?? "0.0.0"
            : informational.Split('+', 2)[0].Trim().TrimStart('v', 'V');
        if (number.Length == 0)
            number = assembly.GetName().Version?.ToString(3) ?? "0.0.0";

        string? flavor = null;
        foreach (var attribute in assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
        {
            if (!string.Equals(attribute.Key, "LauncherUpdateFlavor", StringComparison.Ordinal))
                continue;
            var value = attribute.Value?.Trim();
            if (string.Equals(value, "self-contained", StringComparison.OrdinalIgnoreCase))
                flavor = "self-contained";
            else if (string.Equals(value, "framework-dependent", StringComparison.OrdinalIgnoreCase))
                flavor = "framework-dependent";
        }
        return new LauncherVersionInfo(number, flavor);
    }
}
