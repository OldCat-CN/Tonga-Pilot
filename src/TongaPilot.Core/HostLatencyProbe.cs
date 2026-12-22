using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace TongaPilot.Core;

/// <summary>
/// Measures an approximate host round trip with an ICMP echo. This is not a
/// game-port probe and does not prove that the room can be joined.
/// </summary>
public sealed class HostLatencyProbe
{
    public const int DefaultTimeoutMs = 1000;

    public static bool TryParseHost(string? host, out string key, out IPAddress? address)
    {
        key = string.Empty;
        address = null;
        if (string.IsNullOrWhiteSpace(host))
            return false;
        if (!IPAddress.TryParse(host.Trim(), out var parsed))
            return false;

        key = parsed.ToString();
        address = parsed;
        return true;
    }

    public async Task<int?> MeasureAsync(
        IPAddress address,
        int timeoutMs = DefaultTimeoutMs,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(timeoutMs);

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(address, timeoutMs).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (reply.Status != IPStatus.Success)
                return null;

            return (int)Math.Min(int.MaxValue, Math.Max(0, reply.RoundtripTime));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is PingException or SocketException or
                                      InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }
}
