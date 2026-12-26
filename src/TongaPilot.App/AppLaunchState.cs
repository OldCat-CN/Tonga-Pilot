using TongaPilot.Application.Launcher;
using TongaPilot.Core;
using TongaPilot.Platform;

namespace TongaPilot;

internal sealed class AppLaunchState
{
    public required string[] Arguments { get; init; }
    public required bool IsSmokeTest { get; init; }
    public required IReadOnlyList<string> SmokePageIds { get; init; }
    public required bool SmokeDpiTransition { get; init; }
    public string? SmokeDataRoot { get; init; }
    public SingleInstanceGuard? SingleInstance { get; init; }
    public LauncherContext? Context { get; set; }
    public WinUiDialogService? Dialogs { get; set; }
    public MainWindow? Window { get; set; }
    public bool MainWindowFirstFramePresented { get; set; }
}

internal sealed class SmokeOptions
{
    public bool IsSmokeTest { get; private init; }
    public IReadOnlyList<string> PageIds { get; private init; } = Array.Empty<string>();
    public bool DpiTransition { get; private init; }

    public static SmokeOptions Parse(string[] args)
    {
        var isSmoke = args.Any(a => string.Equals(a, "--ui-smoke-test", StringComparison.OrdinalIgnoreCase));
        var pages = new List<string>();
        var dpi = false;
        foreach (var argument in args)
        {
            if (argument.StartsWith("--ui-smoke-page=", StringComparison.OrdinalIgnoreCase))
            {
                pages.AddRange(argument["--ui-smoke-page=".Length..].Split(
                    ',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            }
            if (string.Equals(argument, "--ui-smoke-dpi-transition", StringComparison.OrdinalIgnoreCase))
                dpi = true;
        }
        return new SmokeOptions { IsSmokeTest = isSmoke, PageIds = pages, DpiTransition = dpi };
    }
}
