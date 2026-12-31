using System.Net;
using System.Net.Sockets;
using System.Text;

namespace TongaPilot.Core;

public enum LanModManifestStatus
{
    Manifest,
    Unavailable,
    Unsupported,
    Failed,
    Canceled
}

public sealed record LanModManifestResult(
    LanModManifestStatus Status,
    ModManifest? Manifest,
    ModOrderPolicy Policy,
    string? Error = null);

public enum LanModJoinStatus
{
    Accepted,
    Rejected,
    Unavailable,
    Unsupported,
    Failed,
    Canceled
}

public sealed record LanModJoinResult(
    LanModJoinStatus Status,
    ModOrderPolicy Policy,
    string? Error = null);

/// <summary>
/// Small targeted UDP client for the launcher-owned LAN MOD exchange. It uses
/// the existing directory port and never authenticates or trusts a peer beyond
/// matching the requested room, address and nonce.
/// </summary>
public sealed class LanModExchangeClient : IDisposable
{
    private const int Attempts = 3;
    private const int AttemptTimeoutMs = 700;

    private readonly Socket _socket;
    private readonly IPEndPoint _target;
    private readonly string _roomId;
    private bool _disposed;

    public LanModExchangeClient(
        LanNetworkAdapter adapter,
        IPAddress host,
        string roomId,
        int directoryPort = LanWire.DirectoryPort)
    {
        ArgumentNullException.ThrowIfNull(adapter);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        if (!adapter.IsLanEligible)
            throw new ArgumentException("A private IPv4 or virtual/non-hardware network adapter is required.", nameof(adapter));
        if (host.AddressFamily != AddressFamily.InterNetwork)
            throw new ArgumentException("An IPv4 LAN host is required.", nameof(host));
        if (!LanWire.IsHex(roomId, LanWire.RoomIdLength))
            throw new ArgumentException("A 12-character room id is required.", nameof(roomId));
        if (directoryPort is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(directoryPort));
        if (!adapter.Contains(host) &&
            (host.Equals(adapter.Address) || !LanNetworkAdapter.IsPrivateOrOverlayHostAddress(host)))
        {
            throw new ArgumentException("The LAN MOD exchange target must be a private or virtual LAN host address.", nameof(host));
        }

        _roomId = roomId.ToUpperInvariant();
        _target = new IPEndPoint(host, directoryPort);
        _socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        try
        {
            _socket.ExclusiveAddressUse = true;
            _socket.Ttl = adapter.Contains(host) ? (short)1 : (short)64;
            _socket.Bind(new IPEndPoint(adapter.Address, 0));
            _socket.Blocking = false;
        }
        catch
        {
            _socket.Dispose();
            throw;
        }
    }

    public LanModManifestResult RequestManifest(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        var nonce = LanWire.NewNonce();
        if (!LanModWire.TryCreateManifestRequest(nonce, _roomId, out var request) || request is null)
            return new LanModManifestResult(LanModManifestStatus.Failed, null, LanModWire.DefaultPolicy, "无法创建 MOD 校验请求。");
        if (!TryExchange(request, nonce, cancellationToken, out var response) || response is null)
        {
            return cancellationToken.IsCancellationRequested
                ? new LanModManifestResult(LanModManifestStatus.Canceled, null, LanModWire.DefaultPolicy)
                : new LanModManifestResult(LanModManifestStatus.Unsupported, null, LanModWire.DefaultPolicy);
        }

        return response.Kind switch
        {
            LanModResponseKind.Manifest when response.Manifest is not null =>
                new LanModManifestResult(LanModManifestStatus.Manifest, response.Manifest, response.Policy),
            LanModResponseKind.Unavailable =>
                new LanModManifestResult(LanModManifestStatus.Unavailable, null, response.Policy),
            _ => new LanModManifestResult(LanModManifestStatus.Failed, null, response.Policy, "房主返回了无效的 MOD 清单。")
        };
    }

    public LanModJoinResult RequestJoin(
        ModManifest manifest,
        ModOrderPolicy policy,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(manifest);
        var nonce = LanWire.NewNonce();
        if (!LanModWire.TryCreateJoinRequest(nonce, _roomId, policy, manifest, out var request) || request is null)
        {
            return new LanModJoinResult(LanModJoinStatus.Failed, policy, "无法创建 MOD 加入核对请求。");
        }

        if (!TryExchange(request, nonce, cancellationToken, out var response) || response is null)
        {
            return cancellationToken.IsCancellationRequested
                ? new LanModJoinResult(LanModJoinStatus.Canceled, policy)
                : new LanModJoinResult(LanModJoinStatus.Unsupported, policy);
        }

        return response.Kind switch
        {
            LanModResponseKind.Accepted => new LanModJoinResult(LanModJoinStatus.Accepted, response.Policy),
            LanModResponseKind.Rejected => new LanModJoinResult(LanModJoinStatus.Rejected, response.Policy),
            LanModResponseKind.Unavailable => new LanModJoinResult(LanModJoinStatus.Unavailable, response.Policy),
            _ => new LanModJoinResult(LanModJoinStatus.Failed, response.Policy, "房主返回了无效的核对结果。")
        };
    }

    private bool TryExchange(
        string request,
        string nonce,
        CancellationToken cancellationToken,
        out LanModResponse? response)
    {
        response = null;
        var requestBytes = Encoding.ASCII.GetBytes(request);
        var buffer = new byte[LanModWire.MaxPacketBytes];
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                _socket.SendTo(requestBytes, _target);
            }
            catch (SocketException ex) when (ex.SocketErrorCode is SocketError.WouldBlock or
                                                    SocketError.ConnectionReset or SocketError.NoBufferSpaceAvailable)
            {
                continue;
            }

            var deadline = Environment.TickCount64 + AttemptTimeoutMs;
            while (Environment.TickCount64 < deadline)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var remainingMs = Math.Max(1, deadline - Environment.TickCount64);
                if (!_socket.Poll((int)Math.Min(remainingMs, 90) * 1000, SelectMode.SelectRead))
                    continue;

                EndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                int count;
                try
                {
                    count = _socket.ReceiveFrom(buffer, ref remote);
                }
                catch (SocketException ex) when (ex.SocketErrorCode is SocketError.WouldBlock or
                                                        SocketError.ConnectionReset or SocketError.MessageSize)
                {
                    continue;
                }

                if (remote is not IPEndPoint peer || peer.Port != _target.Port ||
                    !peer.Address.Equals(_target.Address))
                {
                    continue;
                }

                if (!LanModWire.TryParseResponse(buffer, count, out var parsed) || parsed is null ||
                    !string.Equals(parsed.Nonce, nonce, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(parsed.RoomId, _roomId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                response = parsed;
                return true;
            }
        }

        return false;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(LanModExchangeClient));
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        try { _socket.Close(); } catch { }
    }
}
