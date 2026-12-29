using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace TongaPilot.Core;

/// <summary>
/// Discovers LL1 LAN directory rooms on one selected IPv4 adapter. The
/// browser sends periodic queries, performs the offer/ack/confirm handshake
/// and exposes only confirmed rooms; stale entries expire automatically.
/// </summary>
public sealed class LanDirectoryBrowser : IDisposable
{
    private sealed class Contact
    {
        public Contact(IPEndPoint peer, LanRoom room, string query, string challenge, long now)
        {
            Peer = peer;
            Room = room;
            Query = query;
            Challenge = challenge;
            Time = now;
            FirstSeenUtc = DateTimeOffset.UtcNow;
        }

        public IPEndPoint Peer { get; }
        public LanRoom Room { get; }
        public string Query { get; }
        public string Challenge { get; }
        public long Time { get; set; }
        public DateTimeOffset FirstSeenUtc { get; set; }
        public int? InitialLatencyMs { get; set; }

        public bool Matches(LanPacket packet) =>
            packet.Query == Query && packet.Challenge == Challenge && packet.RoomId == Room.Id;
    }

    private const int RefreshMs = 4000;
    private const int PendingLifetimeMs = 4000;
    private const int ActiveLifetimeMs = 14000;

    private readonly LanNetworkAdapter _adapter;
    private readonly IPEndPoint _destination;
    private readonly IPAddress? _manualTarget;
    private readonly string _filterRoomId;
    private readonly Socket _socket;
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _stop = new(false);
    private readonly object _sync = new();
    private readonly Dictionary<IPEndPoint, Contact> _pending = new();
    private readonly Dictionary<IPEndPoint, Contact> _active = new();
    private string _query = string.Empty;
    private long _revision;
    private long _nextQueryAt;
    private long _querySentTimestamp;
    private volatile string _lastError = string.Empty;
    private volatile bool _disposed;

    public string LastError => _lastError;
    public LanNetworkAdapter Adapter => _adapter;
    public IPAddress? ManualTarget => _manualTarget;

    /// <summary>
    /// Monotonic version of the visible room data. It advances only when a room
    /// first appears, its displayed payload changes, or it is withdrawn/expires.
    /// Identical lease renewals do not advance it.
    /// </summary>
    public long Revision
    {
        get
        {
            lock (_sync)
                return _revision;
        }
    }

    public LanDirectoryBrowser(
        LanNetworkAdapter adapter,
        IPAddress? manualTarget = null,
        string? filterRoomId = null,
        int directoryPort = LanWire.DirectoryPort)
    {
        _adapter = adapter ?? throw new ArgumentNullException(nameof(adapter));
        if (!adapter.IsLanEligible)
            throw new ArgumentException("A private IPv4 or virtual/non-hardware network adapter is required.", nameof(adapter));
        if (directoryPort is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(directoryPort));
        if (manualTarget is null && !adapter.SupportsBroadcastDiscovery)
            throw new ArgumentException(
                "This adapter has no subnet broadcast address; a targeted lookup address is required.",
                nameof(manualTarget));

        if (!string.IsNullOrEmpty(filterRoomId))
        {
            if (!LanWire.IsHex(filterRoomId, LanWire.RoomIdLength))
                throw new ArgumentException("A 12-character room id is required.", nameof(filterRoomId));
            _filterRoomId = filterRoomId.ToUpperInvariant();
        }
        else
        {
            _filterRoomId = string.Empty;
        }

        if (manualTarget is not null)
        {
            if (manualTarget.AddressFamily != AddressFamily.InterNetwork ||
                (!adapter.Contains(manualTarget) &&
                 (manualTarget.Equals(adapter.Address) ||
                  !LanNetworkAdapter.IsPrivateOrOverlayHostAddress(manualTarget))))
            {
                throw new ArgumentException("The lookup target must be a valid private or virtual LAN host address.",
                    nameof(manualTarget));
            }
            _manualTarget = manualTarget;
            _destination = new IPEndPoint(manualTarget, directoryPort);
        }
        else
        {
            _manualTarget = null;
            _destination = new IPEndPoint(adapter.BroadcastAddress, directoryPort);
        }

        _socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        try
        {
            _socket.ExclusiveAddressUse = true;
            _socket.Ttl = manualTarget is null ? (short)1 : (short)64;
            if (manualTarget is null)
                _socket.EnableBroadcast = true;
            _socket.Bind(new IPEndPoint(adapter.Address, 0));
            _socket.Blocking = false;
            _thread = new Thread(Run)
            {
                IsBackground = true,
                Name = "TongaPilotLanDirectoryBrowser"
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
            throw new ObjectDisposedException(nameof(LanDirectoryBrowser));
        if (!_thread.IsAlive)
            _thread.Start();
    }

    public IReadOnlyList<LanDiscoveredRoom> GetRooms()
    {
        lock (_sync)
        {
            return _active.Values
                .Select(contact => new LanDiscoveredRoom(contact.Room, contact.FirstSeenUtc)
                {
                    LatencyMs = contact.InitialLatencyMs
                })
                .OrderBy(item => item.Room.Label, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(item => item.Room.Host.ToString(), StringComparer.Ordinal)
                .ToList();
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        List<(IPEndPoint Peer, string Message)> leaves;
        lock (_sync)
        {
            _disposed = true;
            leaves = new List<(IPEndPoint, string)>();
            foreach (var contact in _active.Values)
            {
                leaves.Add((contact.Peer, LanWire.Message(
                    LanPacketType.Leave, contact.Query, contact.Challenge, contact.Room.Id)));
            }
            foreach (var contact in _pending.Values)
            {
                leaves.Add((contact.Peer, LanWire.Message(
                    LanPacketType.Leave, contact.Query, contact.Challenge, contact.Room.Id)));
            }
            _active.Clear();
            _pending.Clear();
        }

        _stop.Set();
        foreach (var (peer, message) in leaves)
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
        var buffer = new byte[512];
        while (!_stop.IsSet)
        {
            try
            {
                var now = Environment.TickCount64;
                lock (_sync)
                {
                    if (_disposed)
                        return;

                    if (now >= _nextQueryAt)
                    {
                        _query = LanWire.NewNonce();
                        _pending.Clear();
                        _nextQueryAt = now + RefreshMs;
                        _querySentTimestamp = Stopwatch.GetTimestamp();
                        Send(_destination, LanWire.Request(_query));
                    }

                    if (Sweep(now))
                        _revision++;
                }

                if (_socket.Poll(100_000, SelectMode.SelectRead))
                {
                    EndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                    var count = _socket.ReceiveFrom(buffer, ref remote);
                    if (remote is not IPEndPoint peer ||
                        peer.Port != _destination.Port)
                    {
                        continue;
                    }

                    if (_manualTarget is not null)
                    {
                        if (!peer.Address.Equals(_manualTarget))
                            continue;
                    }
                    else if (!_adapter.Contains(peer.Address))
                    {
                        continue;
                    }

                    if (!LanWire.TryParse(buffer, count, out var packet) || packet is null)
                        continue;

                    HandlePacket(peer, packet, now);
                }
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

                _lastError = "LAN discovery failed: " + ex.Message;
                Thread.Sleep(200);
            }
            catch (Exception ex)
            {
                if (_stop.IsSet)
                    return;
                _lastError = "LAN discovery failed: " + ex.Message;
                Thread.Sleep(200);
            }
        }
    }

    private bool Sweep(long now)
    {
        var activeChanged = false;
        var expiredPending = _pending
            .Where(pair => now - pair.Value.Time >= PendingLifetimeMs)
            .Select(pair => pair.Key)
            .ToArray();
        foreach (var key in expiredPending)
            _pending.Remove(key);

        var expiredActive = _active
            .Where(pair => now - pair.Value.Time >= ActiveLifetimeMs)
            .Select(pair => pair.Key)
            .ToArray();
        foreach (var key in expiredActive)
        {
            _active.Remove(key);
            activeChanged = true;
        }

        return activeChanged;
    }

    private void HandlePacket(IPEndPoint peer, LanPacket packet, long now)
    {
        string? reply = null;
        lock (_sync)
        {
            if (_disposed)
                return;

            switch (packet.Type)
            {
                case LanPacketType.Offer:
                {
                    if (packet.Query != _query)
                        return;
                    if (_pending.ContainsKey(peer))
                        return;
                    if (_active.TryGetValue(peer, out var existing) && existing.Query == packet.Query)
                        return;
                    if (!LanWire.TryDecodeOffer(peer.Address, packet, out var room) || room is null)
                        return;
                    if (!string.IsNullOrEmpty(_filterRoomId) &&
                        !string.Equals(room.Id, _filterRoomId, StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }

                    var contact = new Contact(peer, room, packet.Query, packet.Challenge, now)
                    {
                        InitialLatencyMs = QueryOfferLatencyMs()
                    };
                    _pending[peer] = contact;
                    reply = LanWire.Message(LanPacketType.Ack, packet.Query, packet.Challenge, room.Id);
                    _lastError = string.Empty;
                    break;
                }
                case LanPacketType.Confirm:
                {
                    if (!_pending.TryGetValue(peer, out var pending) || !pending.Matches(packet))
                        return;
                    _pending.Remove(peer);
                    pending.Time = now;

                    _active.TryGetValue(peer, out var previous);
                    if (previous is not null && IsSameRoom(previous.Room, pending.Room))
                    {
                        pending.FirstSeenUtc = previous.FirstSeenUtc;
                        pending.InitialLatencyMs = previous.InitialLatencyMs;
                    }

                    var visibleChanged = previous is null ||
                                         !HasSameVisibleData(previous.Room, pending.Room);
                    _active[peer] = pending;
                    if (visibleChanged)
                        _revision++;
                    _lastError = string.Empty;
                    break;
                }
                case LanPacketType.Withdraw:
                {
                    if (_active.TryGetValue(peer, out var active) && active.Matches(packet))
                    {
                        _active.Remove(peer);
                        _revision++;
                    }
                    if (_pending.TryGetValue(peer, out var pending) && pending.Matches(packet))
                        _pending.Remove(peer);
                    break;
                }
            }
        }

        if (reply is not null)
            Send(peer, reply);
    }

    private int? QueryOfferLatencyMs()
    {
        if (_querySentTimestamp == 0)
            return null;

        var milliseconds = Stopwatch.GetElapsedTime(_querySentTimestamp).TotalMilliseconds;
        if (milliseconds < 0)
            return null;
        return milliseconds >= int.MaxValue ? int.MaxValue : (int)Math.Round(milliseconds);
    }

    private static bool IsSameRoom(LanRoom left, LanRoom right) =>
        left.Host.Equals(right.Host) &&
        string.Equals(left.Id, right.Id, StringComparison.OrdinalIgnoreCase);

    private static bool HasSameVisibleData(LanRoom left, LanRoom right) =>
        IsSameRoom(left, right) &&
        string.Equals(left.Label, right.Label, StringComparison.Ordinal) &&
        left.GamePort == right.GamePort &&
        Equals(left.Presence, right.Presence);

    private void Send(IPEndPoint peer, string message)
    {
        var bytes = Encoding.ASCII.GetBytes(message);
        try
        {
            _socket.SendTo(bytes, peer);
        }
        catch (SocketException ex) when (ex.SocketErrorCode is SocketError.WouldBlock or
                                             SocketError.ConnectionReset or
                                             SocketError.NoBufferSpaceAvailable)
        {
        }
    }
}
