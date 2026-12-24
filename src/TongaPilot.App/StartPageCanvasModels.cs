using System.Drawing;

namespace TongaPilot;

internal enum StartPageAction
{
    None,
    StartPrimary,
    StartDropdown,
    Settings,
    UpdateBots,
    CancelWait,
    CleanupProcesses,
    BotCheck,
    BotUninstall,
    UpdateCheck,
    UpdateRelease,
    UpdateNow,
    UpdateCancel
}

internal readonly record struct StartPageButton(
    StartPageAction Action,
    RectangleF Bounds,
    bool Enabled);
