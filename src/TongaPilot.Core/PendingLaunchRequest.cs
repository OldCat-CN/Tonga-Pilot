using System;

namespace TongaPilot.Core;

/// <summary>
/// In-memory record of the last Steam/EA launch request. A short retry after
/// cancelling the wait reuses this request instead of invoking ShellExecuteA
/// again; launcher restarts intentionally start without pending state.
/// </summary>
public sealed class PendingLaunchRequest
{
    public DateTime? RequestedAtUtc { get; private set; }

    public bool HasPending => RequestedAtUtc is not null;

    public void RecordRequested(DateTime utcNow)
    {
        RequestedAtUtc = utcNow.ToUniversalTime();
    }

    /// <summary>
    /// Returns true when a previous request is still inside the reuse window.
    /// The window only controls whether a retry issues a new launch request; it
    /// is not a timeout for the wait itself.
    /// </summary>
    public bool TryBeginReuse(DateTime utcNow, TimeSpan reuseWindow, out TimeSpan age)
    {
        age = TimeSpan.Zero;
        if (RequestedAtUtc is not { } requested || reuseWindow <= TimeSpan.Zero)
            return false;

        age = utcNow.ToUniversalTime() - requested;
        if (age < TimeSpan.Zero)
            age = TimeSpan.Zero;

        return age <= reuseWindow;
    }

    public void Clear()
    {
        RequestedAtUtc = null;
    }
}
