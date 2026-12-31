using TongaPilot.Application.Launcher;
using TongaPilot.Core;
using TongaPilot.Platform;

namespace TongaPilot;

internal enum SmokeProfile
{
    Core,
    Full
}

internal sealed class AppLaunchState
{
    public required string[] Arguments { get; init; }
    public required bool IsSmokeTest { get; init; }
    public required IReadOnlyList<string> SmokePageIds { get; init; }
    public required bool SmokeDpiTransition { get; init; }
    public required SmokeProfile SmokeProfile { get; init; }
    public string? SmokeInvalidProfile { get; init; }
    public required IReadOnlyList<string> SmokeDetailGroups { get; init; }
    public string? SmokeReviewDirectory { get; init; }
    public string? SmokeDataRoot { get; init; }
    public SingleInstanceGuard? SingleInstance { get; init; }
    public LauncherContext? Context { get; set; }
    public WinUiDialogService? Dialogs { get; set; }
    public MainWindow? Window { get; set; }
    public bool MainWindowFirstFramePresented { get; set; }
}

internal sealed class SmokeOptions
{
    public static readonly string[] AllDetailGroups =
    {
        "popup",
        "styles",
        "settings-layout",
        "release-notes",
        "main-menu",
        "lan-mode",
        "bot-layout",
        "server-rules"
    };

    public bool IsSmokeTest { get; private init; }
    public IReadOnlyList<string> PageIds { get; private init; } = Array.Empty<string>();
    public bool DpiTransition { get; private init; }
    public SmokeProfile Profile { get; private init; }
    public string? InvalidProfile { get; private init; }
    public IReadOnlyList<string> DetailGroups { get; private init; } = Array.Empty<string>();
    public string? ReviewDirectory { get; private init; }

    public static SmokeOptions Parse(string[] args)
    {
        var isSmoke = args.Any(a => string.Equals(a, "--ui-smoke-test", StringComparison.OrdinalIgnoreCase));
        var pages = new List<string>();
        var dpi = false;
        var profile = SmokeProfile.Core;
        string? invalidProfile = null;
        var detailGroups = new List<string>();
        string? reviewDirectory = null;
        foreach (var argument in args)
        {
            if (argument.StartsWith("--ui-smoke-page=", StringComparison.OrdinalIgnoreCase))
            {
                pages.AddRange(argument["--ui-smoke-page=".Length..].Split(
                    ',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            }
            if (string.Equals(argument, "--ui-smoke-dpi-transition", StringComparison.OrdinalIgnoreCase))
                dpi = true;
            if (argument.StartsWith("--ui-smoke-profile=", StringComparison.OrdinalIgnoreCase))
            {
                var value = argument["--ui-smoke-profile=".Length..].Trim().ToLowerInvariant();
                if (value == "core")
                    profile = SmokeProfile.Core;
                else if (value == "full")
                    profile = SmokeProfile.Full;
                else
                    invalidProfile = value;
            }
            if (argument.StartsWith("--ui-smoke-detail=", StringComparison.OrdinalIgnoreCase))
            {
                detailGroups.AddRange(argument["--ui-smoke-detail=".Length..].Split(
                    ',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            }
            if (argument.StartsWith("--ui-smoke-review-dir=", StringComparison.OrdinalIgnoreCase))
                reviewDirectory = argument["--ui-smoke-review-dir=".Length..].Trim();
        }
        return new SmokeOptions
        {
            IsSmokeTest = isSmoke,
            PageIds = pages,
            DpiTransition = dpi,
            Profile = profile,
            InvalidProfile = invalidProfile,
            DetailGroups = detailGroups,
            ReviewDirectory = string.IsNullOrWhiteSpace(reviewDirectory) ? null : reviewDirectory
        };
    }
}
