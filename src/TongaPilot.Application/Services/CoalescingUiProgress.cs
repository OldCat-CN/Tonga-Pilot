using System.Threading;

namespace TongaPilot.Application.Services;

/// <summary>
/// Coalesces high-frequency worker progress into at most one pending UI
/// callback and delivers only the newest value. The pending flag is cleared
/// before the latest value is consumed, so a report arriving during dispatch
/// schedules another callback instead of being lost.
/// </summary>
public sealed class CoalescingUiProgress<T> : IProgress<T>
{
    private readonly IUiDispatcher _dispatcher;
    private readonly Action<T> _apply;
    private readonly object _gate = new();
    private T _latest = default!;
    private bool _hasLatest;
    private int _pending;

    public CoalescingUiProgress(IUiDispatcher dispatcher, Action<T> apply)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _apply = apply ?? throw new ArgumentNullException(nameof(apply));
    }

    public void Report(T value)
    {
        lock (_gate)
        {
            _latest = value;
            _hasLatest = true;
        }

        if (Interlocked.Exchange(ref _pending, 1) != 0)
            return;
        _dispatcher.Post(Drain);
    }

    private void Drain()
    {
        Interlocked.Exchange(ref _pending, 0);
        T latest;
        lock (_gate)
        {
            if (!_hasLatest)
                return;
            latest = _latest;
            _hasLatest = false;
        }

        _apply(latest);
    }
}

/// <summary>
/// Names shared by the launcher-update and bot-plugin services for progress
/// feedback that must not trigger a full page or command-state refresh.
/// </summary>
public static class UpdateProgressProperties
{
    public const string ProgressPercent = nameof(LauncherUpdateService.ProgressPercent);
    public const string ProgressText = nameof(LauncherUpdateService.ProgressText);
    public const string IsProgressActive = nameof(LauncherUpdateService.IsProgressActive);
    public const string IsProgressIndeterminate = nameof(LauncherUpdateService.IsProgressIndeterminate);
    public const string DetailText = nameof(LauncherUpdateService.DetailText);
    public const string HasDetail = nameof(LauncherUpdateService.HasDetail);
    public const string StatusText = nameof(LauncherUpdateService.StatusText);
    public const string StatusSeverity = nameof(LauncherUpdateService.StatusSeverity);

    public static bool IsProgressFeedback(string? propertyName) =>
        propertyName is ProgressPercent or ProgressText or IsProgressActive or
            IsProgressIndeterminate or DetailText or HasDetail or StatusText or StatusSeverity;
}
