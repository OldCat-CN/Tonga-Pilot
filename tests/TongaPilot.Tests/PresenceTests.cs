using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using TongaPilot.Application.Services;
using TongaPilot.Core;

namespace TongaPilot.Tests;

internal static partial class Program
{
    private static async Task PresenceHeartbeatClient()
    {
        Check(new Uri(PresenceClient.DefaultBaseUrl).Scheme == Uri.UriSchemeHttps,
            "the presence endpoint must use HTTPS");
        Check(PresenceClient.DefaultBaseUrl == "https://presence.tp.jiayuzhushui.cn/" &&
              PresenceClient.HeartbeatPath == "api/presence/heartbeat",
            "the presence endpoint contract changed");
        Check(LauncherLocalization.EnglishTranslations.TryGetValue("当前在线", out var onlineLabel) &&
              onlineLabel == "Online now",
            "the English online label was not translated");

        Uri? requestUri = null;
        HttpMethod? requestMethod = null;
        string? mediaType = null;
        string? body = null;
        var successHandler = new StubHandler(request =>
        {
            requestUri = request.RequestUri;
            requestMethod = request.Method;
            mediaType = request.Content?.Headers.ContentType?.MediaType;
            body = request.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
            return JsonResponse("{\"online\":186}");
        });
        using var successHttp = new HttpClient(successHandler);
        var client = new PresenceClient(successHttp, "1.5.2", new Uri("https://presence.test/"));
        var success = await client.SendHeartbeatAsync("0123456789abcdef0123456789abcdef");
        Check(success.Status == PresenceHeartbeatStatus.Success && success.Online == 186,
            "a valid heartbeat response was not accepted");
        Check(requestMethod == HttpMethod.Post && requestUri == new Uri("https://presence.test/api/presence/heartbeat"),
            "the heartbeat request target is wrong");
        Check(mediaType == "application/json", "the heartbeat content type is wrong");
        using (var document = JsonDocument.Parse(body!))
        {
            Check(document.RootElement.GetProperty("id").GetString() == "0123456789abcdef0123456789abcdef" &&
                  document.RootElement.GetProperty("v").GetString() == "1.5.2",
                "the heartbeat body must carry the session id and launcher version");
        }

        using var notFoundHttp = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));
        var notFound = await new PresenceClient(notFoundHttp, "1.5.2", new Uri("https://presence.test/"))
            .SendHeartbeatAsync("0123456789abcdef0123456789abcdef");
        Check(notFound.Status == PresenceHeartbeatStatus.PermanentFailure,
            "a 4xx response must be reported as a permanent failure");

        using var serverErrorHttp = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)));
        var serverError = await new PresenceClient(serverErrorHttp, "1.5.2", new Uri("https://presence.test/"))
            .SendHeartbeatAsync("0123456789abcdef0123456789abcdef");
        Check(serverError.Status == PresenceHeartbeatStatus.TransientFailure,
            "a 5xx response must be reported as transient");

        using var malformedHttp = new HttpClient(new StubHandler(_ => JsonResponse("{\"online\":\"oops\"}")));
        var malformed = await new PresenceClient(malformedHttp, "1.5.2", new Uri("https://presence.test/"))
            .SendHeartbeatAsync("0123456789abcdef0123456789abcdef");
        Check(malformed.Status == PresenceHeartbeatStatus.TransientFailure,
            "a malformed heartbeat response must not throw");

        using var rateLimitHandler = new StubHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(120));
            return response;
        });
        using var rateLimitHttp = new HttpClient(rateLimitHandler);
        var limited = await new PresenceClient(rateLimitHttp, "1.5.2", new Uri("https://presence.test/"))
            .SendHeartbeatAsync("0123456789abcdef0123456789abcdef");
        Check(limited.Status == PresenceHeartbeatStatus.RateLimited && limited.RetryAfter == TimeSpan.FromSeconds(120),
            "Retry-After was not preserved from a 429 response");

        using var hangingHttp = new HttpClient(new HangingHandler());
        using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        var timedOut = await new PresenceClient(hangingHttp, "1.5.2", new Uri("https://presence.test/"))
            .SendHeartbeatAsync("0123456789abcdef0123456789abcdef", timeout.Token);
        Check(timedOut.Status == PresenceHeartbeatStatus.TransientFailure,
            "a timed-out heartbeat must be reported as transient");
    }

    private static async Task ApplicationPresenceBackoffAndAvailability()
    {
        // Availability transitions and recovery: success, two failures, success,
        // one failure, success. The sequence also proves failure counters reset.
        {
            var client = new ScriptedPresenceClient(new[]
            {
                PresenceHeartbeatResult.Transient(),
                PresenceHeartbeatResult.Transient(),
                PresenceHeartbeatResult.Success(321),
                PresenceHeartbeatResult.Transient(),
                PresenceHeartbeatResult.Success(654)
            });
            using var lifetime = new CancellationTokenSource();
            var delays = new List<TimeSpan>();
            var observed = new List<int?>();
            var gate = new object();
            Task RecordAndCancelAsync(TimeSpan delay, CancellationToken token)
            {
                lock (gate)
                {
                    delays.Add(delay);
                    if (delays.Count >= 6)
                        lifetime.Cancel();
                }
                return Task.CompletedTask;
            }

            var service = new PresenceService(client, new ImmediateUiDispatcher(), lifetime.Token,
                PresenceTestOptions(), RecordAndCancelAsync);
            try
            {
                service.Changed += () => observed.Add(service.OnlineCount);
                service.Start();
                await WaitForPresenceAsync(() =>
                {
                    lock (gate) return delays.Count >= 6;
                }, "the presence loop did not reach the expected delay count");

                Check(delays.Select(delay => delay.TotalSeconds).SequenceEqual(new double[] { 4, 60, 120, 60, 60, 60 }),
                    "presence backoff did not reset after a successful heartbeat");
                Check(observed.SequenceEqual(new int?[] { 321, null, 654 }),
                    "presence availability transitions were not reported correctly");
                var ids = client.SessionIds.ToArray();
                Check(ids.Length == 5 && ids.Distinct().Count() == 1 && Guid.TryParseExact(ids[0], "N", out _),
                    "the presence service must keep one random per-launch session id");
                Check(service.OnlineCount == 654, "the last successful online count was not retained");
            }
            finally
            {
                await service.DisposeAsync();
            }
        }

        // Permanent failures jump straight to the capped interval; Retry-After is
        // honored and capped; a success returns to the normal cadence.
        {
            var client = new ScriptedPresenceClient(new[]
            {
                PresenceHeartbeatResult.Permanent(),
                PresenceHeartbeatResult.RateLimited(TimeSpan.FromMinutes(10)),
                PresenceHeartbeatResult.RateLimited(TimeSpan.FromHours(2)),
                PresenceHeartbeatResult.Success(100)
            });
            using var lifetime = new CancellationTokenSource();
            var delays = new List<TimeSpan>();
            var gate = new object();
            Task RecordAndCancelAsync(TimeSpan delay, CancellationToken token)
            {
                lock (gate)
                {
                    delays.Add(delay);
                    if (delays.Count >= 5)
                        lifetime.Cancel();
                }
                return Task.CompletedTask;
            }

            var service = new PresenceService(client, new ImmediateUiDispatcher(), lifetime.Token,
                PresenceTestOptions(), RecordAndCancelAsync);
            try
            {
                service.Start();
                await WaitForPresenceAsync(() =>
                {
                    lock (gate) return delays.Count >= 5;
                }, "the presence loop did not reach the expected Retry-After delays");

                Check(delays.Select(delay => delay.TotalSeconds).SequenceEqual(new double[] { 4, 1800, 600, 3600, 60 }),
                    "permanent, Retry-After or capped presence delays are wrong");
            }
            finally
            {
                await service.DisposeAsync();
            }
        }

        // Exponential growth is capped at BackoffMax even after many failures.
        {
            var results = Enumerable.Repeat(PresenceHeartbeatResult.Transient(), 7).ToArray();
            var client = new ScriptedPresenceClient(results);
            using var lifetime = new CancellationTokenSource();
            var delays = new List<TimeSpan>();
            var gate = new object();
            Task RecordAndCancelAsync(TimeSpan delay, CancellationToken token)
            {
                lock (gate)
                {
                    delays.Add(delay);
                    if (delays.Count >= 8)
                        lifetime.Cancel();
                }
                return Task.CompletedTask;
            }

            var service = new PresenceService(client, new ImmediateUiDispatcher(), lifetime.Token,
                PresenceTestOptions(), RecordAndCancelAsync);
            try
            {
                service.Start();
                await WaitForPresenceAsync(() =>
                {
                    lock (gate) return delays.Count >= 8;
                }, "the presence loop did not reach the capped backoff");
                Check(delays.Select(delay => delay.TotalSeconds).SequenceEqual(
                        new double[] { 4, 60, 120, 240, 480, 960, 1800, 1800 }),
                    "presence backoff must grow exponentially and then stay capped; actual=" +
                    string.Join(",", delays.Select(delay => delay.TotalSeconds)));
            }
            finally
            {
                await service.DisposeAsync();
            }
        }

        // A hung request is cut off by RequestTimeout and still follows the
        // backoff path without throwing or logging.
        {
            using var lifetime = new CancellationTokenSource();
            var delays = new List<TimeSpan>();
            var gate = new object();
            Task RecordAndCancelAsync(TimeSpan delay, CancellationToken token)
            {
                lock (gate)
                {
                    delays.Add(delay);
                    lifetime.Cancel();
                }
                return Task.CompletedTask;
            }

            var options = PresenceTestOptions() with { InitialDelay = TimeSpan.Zero, RequestTimeout = TimeSpan.FromMilliseconds(30) };
            var service = new PresenceService(new HangingPresenceClient(), new ImmediateUiDispatcher(), lifetime.Token,
                options, RecordAndCancelAsync);
            var watch = Stopwatch.StartNew();
            try
            {
                service.Start();
                await WaitForPresenceAsync(() =>
                {
                    lock (gate) return delays.Count >= 1;
                }, "a timed-out heartbeat did not enter the failure backoff");
                Check(delays.SequenceEqual(new[] { TimeSpan.FromSeconds(60) }) && service.OnlineCount is null,
                    "a timed-out heartbeat must report unavailable and back off");
                Check(watch.Elapsed < TimeSpan.FromSeconds(3), "the heartbeat timeout did not cut off the hung request");
            }
            finally
            {
                await service.DisposeAsync();
            }
        }
    }

    private static PresenceOptions PresenceTestOptions() => new()
    {
        InitialDelay = TimeSpan.FromSeconds(4),
        NormalInterval = TimeSpan.FromSeconds(60),
        RequestTimeout = TimeSpan.FromSeconds(2),
        BackoffBase = TimeSpan.FromSeconds(60),
        BackoffMax = TimeSpan.FromSeconds(1800),
        RetryAfterMax = TimeSpan.FromSeconds(3600),
        Jitter = 0
    };

    private static async Task WaitForPresenceAsync(Func<bool> condition, string message)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new InvalidOperationException(message);
            await Task.Delay(5).ConfigureAwait(false);
        }
    }

    private sealed class ScriptedPresenceClient : IPresenceClient
    {
        private readonly ConcurrentQueue<PresenceHeartbeatResult> _results;

        public ScriptedPresenceClient(IEnumerable<PresenceHeartbeatResult> results)
        {
            _results = new ConcurrentQueue<PresenceHeartbeatResult>(results);
        }

        public ConcurrentQueue<string> SessionIds { get; } = new();

        public Task<PresenceHeartbeatResult> SendHeartbeatAsync(
            string sessionId,
            CancellationToken cancellationToken = default)
        {
            SessionIds.Enqueue(sessionId);
            return Task.FromResult(_results.TryDequeue(out var result)
                ? result
                : PresenceHeartbeatResult.Transient());
        }
    }

    private sealed class HangingPresenceClient : IPresenceClient
    {
        public async Task<PresenceHeartbeatResult> SendHeartbeatAsync(
            string sessionId,
            CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            return PresenceHeartbeatResult.Transient();
        }
    }
}
