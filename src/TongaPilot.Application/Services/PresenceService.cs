using TongaPilot.Core;

namespace TongaPilot.Application.Services;

/// <summary>
/// Timing policy for the anonymous launcher-presence heartbeat. The normal
/// cadence is one tiny POST per minute; failures back off exponentially up to
/// a capped interval so a dead server can never turn into a retry loop.
/// </summary>
public sealed record PresenceOptions
{
    public TimeSpan InitialDelay { get; init; } = TimeSpan.FromSeconds(4);
    public TimeSpan NormalInterval { get; init; } = TimeSpan.FromSeconds(60);
    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(5);
    public TimeSpan BackoffBase { get; init; } = TimeSpan.FromSeconds(60);
    public TimeSpan BackoffMax { get; init; } = TimeSpan.FromMinutes(30);
    public TimeSpan RetryAfterMax { get; init; } = TimeSpan.FromHours(1);
    public double Jitter { get; init; } = 0.2;
}

/// <summary>
/// Owns the single sequential heartbeat loop, the per-launch anonymous session
/// id and the UI-visible online count. All failures are silent by design: the
/// service never logs, shows dialogs or throws from its background loop.
/// </summary>
public sealed class PresenceService : IAsyncDisposable
{
    private readonly IPresenceClient _client;
    private readonly IUiDispatcher _dispatcher;
    private readonly PresenceOptions _options;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly Func<double> _random;
    private readonly CancellationTokenSource _stop;
    private readonly object _gate = new();
    private readonly string _sessionId = Guid.NewGuid().ToString("N");
    private Task? _loop;
    private int _onlineCount = -1;
    private bool _started;
    private bool _disposed;

    public PresenceService(
        IPresenceClient client,
        IUiDispatcher dispatcher,
        CancellationToken lifetime,
        PresenceOptions? options = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        Func<double>? random = null)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _options = options ?? new PresenceOptions();
        ValidateOptions(_options);
        _delay = delay ?? Task.Delay;
        _random = random ?? Random.Shared.NextDouble;
        _stop = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
    }

    /// <summary>The last successfully reported number of active launcher sessions, or null while unavailable.</summary>
    public int? OnlineCount
    {
        get
        {
            var value = Volatile.Read(ref _onlineCount);
            return value >= 0 ? value : null;
        }
    }

    /// <summary>Raised through the UI dispatcher whenever the available count changes.</summary>
    public event Action? Changed;

    public void Start()
    {
        lock (_gate)
        {
            if (_started || _disposed)
                return;
            _started = true;
            if (_stop.IsCancellationRequested)
                return;
            _loop = Task.Run(() => RunAsync(_stop.Token));
        }
    }

    private async Task RunAsync(CancellationToken token)
    {
        try
        {
            if (_options.InitialDelay > TimeSpan.Zero)
                await _delay(_options.InitialDelay, token).ConfigureAwait(false);

            var consecutiveFailures = 0;
            while (!token.IsCancellationRequested)
            {
                var result = await TryHeartbeatAsync(token).ConfigureAwait(false);
                if (token.IsCancellationRequested)
                    return;

                TimeSpan nextDelay;
                if (result.Status == PresenceHeartbeatStatus.Success && result.Online is int online)
                {
                    consecutiveFailures = 0;
                    Publish(online);
                    nextDelay = _options.NormalInterval;
                }
                else
                {
                    consecutiveFailures++;
                    Publish(null);
                    nextDelay = ComputeFailureDelay(consecutiveFailures, result);
                }

                await _delay(nextDelay, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            // Presence is best-effort. A background failure must never reach
            // the UI, launcher.log or the unobserved-task handler.
        }
    }

    private async Task<PresenceHeartbeatResult> TryHeartbeatAsync(CancellationToken token)
    {
        try
        {
            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(token);
            attempt.CancelAfter(_options.RequestTimeout);
            return await _client.SendHeartbeatAsync(_sessionId, attempt.Token).ConfigureAwait(false);
        }
        catch
        {
            return PresenceHeartbeatResult.Transient();
        }
    }

    private TimeSpan ComputeFailureDelay(int consecutiveFailures, PresenceHeartbeatResult result)
    {
        var exponent = Math.Min(Math.Max(consecutiveFailures - 1, 0), 10);
        var backoffSeconds = Math.Min(
            _options.BackoffBase.TotalSeconds * Math.Pow(2, exponent),
            _options.BackoffMax.TotalSeconds);
        var delay = TimeSpan.FromSeconds(backoffSeconds);

        if (result.Status == PresenceHeartbeatStatus.RateLimited && result.RetryAfter is { } retryAfter)
        {
            var capped = retryAfter > _options.RetryAfterMax ? _options.RetryAfterMax : retryAfter;
            if (capped > delay)
                delay = capped;
        }
        else if (result.Status == PresenceHeartbeatStatus.PermanentFailure)
        {
            // A misconfigured endpoint or rejected payload will not heal by
            // retrying quickly. Probe no more than once per maximum interval.
            delay = _options.BackoffMax;
        }

        var jittered = ApplyJitter(delay);
        return jittered > _options.RetryAfterMax ? _options.RetryAfterMax : jittered;
    }

    private TimeSpan ApplyJitter(TimeSpan delay)
    {
        if (_options.Jitter <= 0)
            return delay;
        var factor = 1 + (_random() * 2 - 1) * _options.Jitter;
        return TimeSpan.FromTicks(Math.Max(0, (long)Math.Round(delay.Ticks * factor)));
    }

    private void Publish(int? online)
    {
        _dispatcher.Post(() =>
        {
            var value = online ?? -1;
            if (Interlocked.Exchange(ref _onlineCount, value) == value)
                return;
            Changed?.Invoke();
        });
    }

    private static void ValidateOptions(PresenceOptions options)
    {
        if (options.InitialDelay < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(options), "InitialDelay must not be negative.");
        if (options.NormalInterval <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(options), "NormalInterval must be positive.");
        if (options.RequestTimeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(options), "RequestTimeout must be positive.");
        if (options.BackoffBase <= TimeSpan.Zero || options.BackoffMax < options.BackoffBase)
            throw new ArgumentOutOfRangeException(nameof(options), "The backoff bounds are invalid.");
        if (options.RetryAfterMax < options.BackoffMax || options.RetryAfterMax <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(options), "RetryAfterMax must cover the backoff ceiling.");
        if (double.IsNaN(options.Jitter) || options.Jitter < 0 || options.Jitter > 0.9)
            throw new ArgumentOutOfRangeException(nameof(options), "Jitter must be between 0 and 0.9.");
    }

    public async ValueTask DisposeAsync()
    {
        Task? loop;
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            loop = _loop;
            try { _stop.Cancel(); } catch { }
        }

        if (loop is not null)
        {
            try { await Task.WhenAny(loop, Task.Delay(TimeSpan.FromMilliseconds(500))).ConfigureAwait(false); }
            catch { }
        }
        _stop.Dispose();
    }
}
