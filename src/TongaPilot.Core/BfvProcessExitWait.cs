namespace TongaPilot.Core;

/// <summary>
/// Polls an injected "is BFV still running" probe until no process remains after
/// an explicit close. The probe keeps real process access in the caller so this
/// timing logic can be exercised without game processes during offline tests.
/// </summary>
public static class BfvProcessExitWait
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan DefaultPollInterval = TimeSpan.FromMilliseconds(200);

    public static async Task<bool> WaitAsync(
        Func<bool> isGameRunning,
        TimeSpan? timeout = null,
        TimeSpan? pollInterval = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(isGameRunning);
        var wait = timeout ?? DefaultTimeout;
        if (wait < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(timeout));
        var interval = pollInterval ?? DefaultPollInterval;
        if (interval <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(pollInterval));

        var deadline = DateTime.UtcNow + wait;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!isGameRunning())
                return true;
            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero)
                return false;
            await Task.Delay(interval < remaining ? interval : remaining, cancellationToken).ConfigureAwait(false);
        }
    }
}
