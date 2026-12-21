using TongaPilot.Core;

namespace TongaPilot;

/// <summary>
/// Short UI-side accessors for the launcher localization catalog.
/// </summary>
internal static class Loc
{
    public static string T(string source) => LauncherLocalization.T(source);

    public static string F(string sourceFormat, params object?[] args) =>
        LauncherLocalization.F(sourceFormat, args);
}
