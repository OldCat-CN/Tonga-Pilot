using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace TongaPilot.Core;

/// <summary>
/// Publishes one room on the LL1 LAN directory (UDP 42618). The directory is
/// intentionally unauthenticated and only usable inside a trusted IPv4 LAN;
/// the room label, id and game port are visible to peers on that subnet.
/// </summary>
public sealed class LanDirectoryHost : IDisposable
{
    private sealed class Contact
    {
        public Contact(IPEndPoint peer, string query, string challenge, long now)
        {
            Peer = peer;
            Query = query;
            Challenge = challenge;
            Time = now;
        }

        public IPEndPoint Peer { get; }
        public string Query { get; }
        public string Challenge { get; }
        public long Time { get; set; }

        public bool Matches(LanPacket packet, string roomId) =>
            packet.Query == Query && packet.Challenge == Challenge && packet.RoomId == roomId;
    }

    private const int MaxGuests = 128;
    private const int RequestBudgetPerSecond = 60;
    private const int PendingLifetimeMs = 750;

    private readonly LanNetworkAdapter _adapter;
    private readonly LanRoom _room;
    private readonly Func<LanRoomPresence>? _presenceProvider;
    private readonly Func<ModManifest?>? _modManifestProvider;
    private readonly bool _acceptRoutedQueries;
    private readonly Socket _socket;
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _stop = new(false);
    private readonly object _sync = new();
    private readonly Dictionary<IPEndPoint, Contact> _pending = new();
    private readonly Dictionary<IPEndPoint, Contact> _active = new();
    private readonly string _roomId;
    private long _budgetResetAt;
    private int _requestBudget = RequestBudgetPerSecond;
    private long _modBudgetResetAt;
    private int _modRequestBudget = RequestBudgetPerSecond;
    private volatile string _lastError = string.Empty;
    private volatile bool _disposed;

    public LanRoom Room => _room;
    public int ActiveGuestCount
    {
        get
        {
            lock (_sync)
                return _active.Count;
        }
    }

    public string LastError => _lastError;

    public LanDirectoryHost(
        LanNetworkAdapter adapter,
        string label,
        int gamePort = LanWire.GamePort,
        int directoryPort = LanWire.DirectoryPort,
        Func<LanRoomPresence>? presenceProvider = null,
        bool allowCrossSubnetQueries = false,
        Func<ModManifest?>? modManifestProvider = null)
    {
        _adapter = adapter ?? throw new ArgumentNullException(nameof(adapter));
        _presenceProvider = presenceProvider;
        _modManifestProvider = modManifestProvider;
        // A /32 point-to-point adapter has no subnet peers, so every reachable
        // peer is a routed/overlay peer. Treat its queries like the explicit
        // cross-subnet case, including the routable reply TTL.
        _acceptRoutedQueries = allowCrossSubnetQueries || adapter.RequiresTargetedLookup;
        if (!adapter.IsLanEligible)
            throw new ArgumentException("A private IPv4 or virtual/non-hardware network adapter is required.", nameof(adapter));
        if (!LanWire.IsValidLabel(label))
            throw new ArgumentException("A valid room label is required.", nameof(label));
        if (gamePort is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(gamePort));
        if (directoryPort is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(directoryPort));

        _room = new LanRoom(adapter.Address, LanWire.NewRoomId(), label.Trim(), gamePort);
        _roomId = _room.Id;
        _socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        try
        {
            _socket.ExclusiveAddressUse = true;
            _socket.Ttl = _acceptRoutedQueries ? (short)64 : (short)1;
            _socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.PacketInformation, true);
            // A loopback-only host (used by the self-test) must not bind all
            // interfaces: that would unnecessarily trigger a firewall prompt.
            // Real LAN hosts bind all interfaces so directed broadcasts arrive.
            _socket.Bind(new IPEndPoint(adapter.IsLoopback ? adapter.Address : IPAddress.Any, directoryPort));
            _socket.Blocking = false;
            _thread = new Thread(Run)
            {
                IsBackground = true,
                Name = "TongaPilotLanDirectoryHost"
            };
        }
        catch
        {
            _socket.Dispose();
            throw;
        }
    }

    public void Start()
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(LanDirectoryHost));
        if (!_thread.IsAlive)
            _thread.Start();
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        List<(IPEndPoint Peer, string Message)> withdrawals;
        lock (_sync)
        {
            _disposed = true;
            withdrawals = new List<(IPEndPoint, string)>();
            foreach (var contact in _active.Values)
                withdrawals.Add((contact.Peer, LanWire.Message(LanPacketType.Withdraw, contact.Query, contact.Challenge, _roomId)));
            foreach (var contact in _pending.Values)
                withdrawals.Add((contact.Peer, LanWire.Message(LanPacketType.Withdraw, contact.Query, contact.Challenge, _roomId)));
            _active.Clear();
            _pending.Clear();
        }

        _stop.Set();
        foreach (var (peer, message) in withdrawals)
        {
            try { Send(peer, message); } catch (SocketException) { } catch (ObjectDisposedException) { }
        }

        try { _socket.Close(); } catch { }
        if (_thread.IsAlive)
            _thread.Join(1000);
        _stop.Dispose();
    }

    private void Run()
    {
        // LL1 packets remain bounded by LanWire.MaxPacketBytes. The larger
        // buffer is only used by the independent versioned MOD exchange.
        var buffer = new byte[LanModWire.MaxPacketBytes];
        while (!_stop.IsSet)
        {
            try
            {
                if (!_socket.Poll(150_000, SelectMode.SelectRead))
                    continue;

                EndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                SocketFlags flags = SocketFlags.None;
                var count = _socket.ReceiveMessageFrom(
                    buffer, 0, buffer.Length, ref flags, ref remote, out var info);
                if ((flags & SocketFlags.Truncated) != 0)
                    continue;
                if (!_adapter.IsDestination(info.Interface, info.Address))
                    continue;
                if (remote is not IPEndPoint peer || peer.Port == 0)
                    continue;
                if (!_adapter.AcceptsLookupFrom(peer.Address, _acceptRoutedQueries))
                    continue;
                if (LanModWire.LooksLikeMessage(buffer, count))
                {
                    if (LanModWire.TryParseRequest(buffer, count, out var modRequest) && modRequest is not null)
                        HandleModRequest(peer, modRequest);
                    continue;
                }
                if (!LanWire.TryParse(buffer, count, out var packet) || packet is null)
                    continue;

                HandlePacket(peer, packet);
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch (SocketException ex)
            {
                if (_stop.IsSet)
                    return;
                if (ex.SocketErrorCode is SocketError.WouldBlock or
                    SocketError.ConnectionReset or SocketError.MessageSize)
                {
                    continue;
                }

                _lastError = "LAN directory receive failed: " + ex.Message;
                Thread.Sleep(200);
            }
            catch (Exception ex)
            {
                if (_stop.IsSet)
                    return;
                _lastError = "LAN directory failed: " + ex.Message;
                Thread.Sleep(200);
            }
        }
    }

    private void HandlePacket(IPEndPoint peer, LanPacket packet)
    {
        var now = Environment.TickCount64;
        string? reply = null;
        var presence = packet.Type == LanPacketType.Query ? GetPresence() : LanRoomPresence.Unknown;
        lock (_sync)
        {
            if (_disposed)
                return;

            switch (packet.Type)
            {
                case LanPacketType.Query:
                {
                    if (now >= _budgetResetAt)
                    {
                        _budgetResetAt = now + 1000;
                        _requestBudget = RequestBudgetPerSecond;
                    }

                    if (_requestBudget <= 0 || _pending.Count >= MaxGuests ||
                        (_active.Count >= MaxGuests && !_active.ContainsKey(peer)))
                    {
                        return;
                    }

                    if (_pending.TryGetValue(peer, out var existing) && now - existing.Time < PendingLifetimeMs)
                        return;

                    _requestBudget--;
                    var contact = new Contact(peer, packet.Query, LanWire.NewNonce(), now);
                    _pending[peer] = contact;
                    reply = LanWire.Offer(packet.Query, contact.Challenge, _room, presence);
                    break;
                }
                case LanPacketType.Ack:
                {
                    if (!_pending.TryGetValue(peer, out var pending) || !pending.Matches(packet, _roomId))
                        return;
                    if (_active.Count >= MaxGuests && !_active.ContainsKey(peer))
                        return;
                    _pending.Remove(peer);
                    pending.Time = now;
                    _active[peer] = pending;
                    reply = LanWire.Message(LanPacketType.Confirm, packet.Query, packet.Challenge, _roomId);
                    break;
                }
                case LanPacketType.Leave:
                {
                    if (_active.TryGetValue(peer, out var active) && active.Matches(packet, _roomId))
                        _active.Remove(peer);
                    if (_pending.TryGetValue(peer, out var pending) && pending.Matches(packet, _roomId))
                        _pending.Remove(peer);
                    break;
                }
            }
        }

        if (reply is not null)
            Send(peer, reply);
    }

    private void HandleModRequest(IPEndPoint peer, LanModRequest request)
    {
        if (!string.Equals(request.RoomId, _roomId, StringComparison.OrdinalIgnoreCase))
            return;

        lock (_sync)
        {
            if (_disposed)
                return;
            var now = Environment.TickCount64;
            if (now >= _modBudgetResetAt)
            {
                _modBudgetResetAt = now + 1000;
                _modRequestBudget = RequestBudgetPerSecond;
            }

            if (_modRequestBudget <= 0)
                return;
            _modRequestBudget--;
        }

        var manifest = GetModManifest();
        var policy = LanModWire.DefaultPolicy;
        string? reply;
        if (manifest is null)
        {
            reply = LanModWire.UnavailableResponse(request.Nonce, _roomId);
        }
        else if (request.Kind == LanModRequestKind.Manifest)
        {
            reply = LanModWire.TryCreateManifestResponse(
                request.Nonce, _roomId, policy, manifest, out var response)
                ? response
                : LanModWire.UnavailableResponse(request.Nonce, _roomId);
        }
        else
        {
            var accepted = request.Manifest is not null &&
                           request.Policy == policy &&
                           ModManifestComparer.Compare(manifest, request.Manifest, policy).IsMatch;
            reply = accepted
                ? LanModWire.AcceptedResponse(request.Nonce, _roomId)
                : LanModWire.RejectedResponse(request.Nonce, _roomId);
        }

        if (reply is not null)
            Send(peer, reply);
    }

    private LanRoomPresence GetPresence()
    {
        try
        {
            return _presenceProvider?.Invoke() ?? LanRoomPresence.Unknown;
        }
        catch
        {
            return LanRoomPresence.Unknown;
        }
    }

    private ModManifest? GetModManifest()
    {
        try
        {
            return _modManifestProvider?.Invoke();
        }
        catch
        {
            return null;
        }
    }

    private void Send(IPEndPoint peer, string message)
    {
        var bytes = Encoding.ASCII.GetBytes(message);
        try
        {
            _socket.SendTo(bytes, peer);
        }
        catch (SocketException ex) when (ex.SocketErrorCode is SocketError.WouldBlock or
                                             SocketError.ConnectionReset or SocketError.NoBufferSpaceAvailable)
        {
        }
    }
}
