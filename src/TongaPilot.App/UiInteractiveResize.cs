using System;

namespace TongaPilot;

/// <summary>
/// Tracks an interactive window resize/move loop. Native child controls and
/// per-size card bitmaps are expensive to rebuild on every mouse tick, so they
/// defer their own work until the loop ends and the final size is known.
/// </summary>
internal static class UiInteractiveResize
{
    private static bool _active;

    internal static bool IsActive => _active;

    internal static event EventHandler? Ended;

    internal static void Begin()
    {
        _active = true;
    }

    internal static void End()
    {
        if (!_active)
            return;

        _active = false;
        Ended?.Invoke(null, EventArgs.Empty);
    }
}
