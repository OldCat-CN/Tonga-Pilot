using System;

namespace TongaPilot.Core;

/// <summary>
/// In-memory record of the last Steam/EA launch request. A short retry after
/// cancelling the wait reuses this request instead of issuing another launch
/// request; launcher restarts intentionally start without pending state.
/// </summary>
public sealed class PendingLaunchRequest
{
    public DateTime? RequestedAtUtc { get; private set; }

    public BfvLaunchMethod? Method { get; private set; }

    public string? LaunchArguments { get; private set; }

    public bool HasPending => RequestedAtUtc is not null;

    public void RecordRequested(DateTime utcNow, BfvLaunchMethod method, string? launchArguments = null)
    {
        RequestedAtUtc = utcNow.ToUniversalTime();
        Method = method;
        LaunchArguments = launchArguments;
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

    /// <summary>
    /// Same as <see cref="TryBeginReuse(DateTime, TimeSpan, out TimeSpan)"/> but
    /// also requires the pending request to use the selected launch method.
    /// A Steam request cannot satisfy an EA retry (or the reverse).
    /// </summary>
    public bool TryBeginReuse(DateTime utcNow, TimeSpan reuseWindow, BfvLaunchMethod method, out TimeSpan age)
    {
        return TryBeginReuse(utcNow, reuseWindow, method, null, out age);
    }

    public bool TryBeginReuse(
        DateTime utcNow,
        TimeSpan reuseWindow,
        BfvLaunchMethod method,
        string? launchArguments,
        out TimeSpan age)
    {
        if (!TryBeginReuse(utcNow, reuseWindow, out age))
            return false;

        return Method == method &&
               string.Equals(LaunchArguments, launchArguments, StringComparison.Ordinal);
    }

    public void Clear()
    {
        RequestedAtUtc = null;
        Method = null;
        LaunchArguments = null;
    }
}
