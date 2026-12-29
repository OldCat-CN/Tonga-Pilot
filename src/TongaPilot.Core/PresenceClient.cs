using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TongaPilot.Core;

public enum PresenceHeartbeatStatus
{
    Success,
    TransientFailure,
    RateLimited,
    PermanentFailure
}

/// <summary>
/// One anonymous presence heartbeat attempt. Failures are normal results:
/// the caller decides how long to wait before the next attempt.
/// </summary>
public sealed record PresenceHeartbeatResult(
    PresenceHeartbeatStatus Status,
    int? Online = null,
    TimeSpan? RetryAfter = null)
{
    public static PresenceHeartbeatResult Success(int online) => new(PresenceHeartbeatStatus.Success, online);
    public static PresenceHeartbeatResult Transient() => new(PresenceHeartbeatStatus.TransientFailure);
    public static PresenceHeartbeatResult Permanent() => new(PresenceHeartbeatStatus.PermanentFailure);
    public static PresenceHeartbeatResult RateLimited(TimeSpan? retryAfter) =>
        new(PresenceHeartbeatStatus.RateLimited, null, retryAfter);
}

public interface IPresenceClient
{
    Task<PresenceHeartbeatResult> SendHeartbeatAsync(string sessionId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Minimal client for the anonymous launcher-presence heartbeat. It sends a
/// random per-launch session id and the launcher version; it never sends
/// account, machine or game data and never writes logs.
/// </summary>
public sealed class PresenceClient : IPresenceClient
{
    public const string DefaultBaseUrl = "https://presence.tp.jiayuzhushui.cn/";
    public const string HeartbeatPath = "api/presence/heartbeat";

    private readonly HttpClient _http;
    private readonly string _version;
    private readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public PresenceClient(HttpClient http, string version, Uri? baseUri = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _version = string.IsNullOrWhiteSpace(version) ? "unknown" : version;
        BaseUri = baseUri ?? new Uri(DefaultBaseUrl);
        if (!BaseUri.AbsoluteUri.EndsWith('/'))
            BaseUri = new Uri(BaseUri.AbsoluteUri + "/");
    }

    public Uri BaseUri { get; }

    public async Task<PresenceHeartbeatResult> SendHeartbeatAsync(
        string sessionId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(BaseUri, HeartbeatPath))
            {
                Content = new StringContent(
                    JsonSerializer.Serialize(new HeartbeatRequest { Id = sessionId, Version = _version }),
                    Encoding.UTF8, "application/json")
            };
            using var response = await _http
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (response.IsSuccessStatusCode)
            {
                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                var payload = await JsonSerializer
                    .DeserializeAsync<HeartbeatResponse>(stream, _jsonOptions, cancellationToken)
                    .ConfigureAwait(false);
                return payload?.Online is >= 0
                    ? PresenceHeartbeatResult.Success(payload.Online.Value)
                    : PresenceHeartbeatResult.Transient();
            }

            if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
                return PresenceHeartbeatResult.RateLimited(GetRetryAfter(response));
            if (response.StatusCode == HttpStatusCode.RequestTimeout || (int)response.StatusCode >= 500)
                return PresenceHeartbeatResult.Transient();
            return PresenceHeartbeatResult.Permanent();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The attempt timeout fired; the server may simply be slow.
            return PresenceHeartbeatResult.Transient();
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or NotSupportedException or OperationCanceledException)
        {
            return PresenceHeartbeatResult.Transient();
        }
    }

    private static TimeSpan? GetRetryAfter(HttpResponseMessage response)
    {
        var retryAfter = response.Headers.RetryAfter;
        if (retryAfter?.Delta is { } delta)
            return delta > TimeSpan.Zero ? delta : TimeSpan.Zero;
        if (retryAfter?.Date is { } date)
        {
            var wait = date - DateTimeOffset.UtcNow;
            return wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
        }
        return null;
    }

    private sealed class HeartbeatRequest
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;

        [JsonPropertyName("v")]
        public string Version { get; set; } = string.Empty;
    }

    private sealed class HeartbeatResponse
    {
        [JsonPropertyName("online")]
        public int? Online { get; set; }
    }
}
