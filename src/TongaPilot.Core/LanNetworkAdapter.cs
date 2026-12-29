using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace TongaPilot.Core;

/// <summary>
/// An IPv4 network interface selected for LAN room discovery. Physical
/// interfaces must use an RFC1918 private address. Virtual interfaces reported
/// by Windows (Wintun, TAP, virtual switches and similar) may also use their
/// own non-RFC1918 address range. A virtual /32 adapter is a point-to-point
/// host route (Tailscale uses 100.x/32 by default); it has no subnet broadcast,
/// so it is selectable for targeted lookup only. The address calculations are
/// kept in Core so both host and guest code validate peers against the same
/// subnet.
/// </summary>
public sealed class LanNetworkAdapter
{
    public const int AutomaticDiscoveryMinimumPrefixLength = 24;

    // Fallback only: used when Windows cannot report the interface's hardware
    // classification, as well as by callers that construct adapters in tests.
    private static readonly Regex VirtualNameFallbackPattern = new(
        "VMware|Virtual|Wintun|vEthernet|Tailscale|Hyper-V|VPN|Radmin|Hamachi|ZeroTier|NetBird|WireGuard|EasyTier|OpenVPN|TAP-Windows",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private readonly uint _address;
    private readonly uint _mask;
    private readonly uint _network;

    public string Name { get; }
    public string Description { get; }
    public string InterfaceId { get; }
    public IPAddress Address { get; }
    public int PrefixLength { get; }
    public IPAddress NetworkAddress { get; }
    public IPAddress BroadcastAddress { get; }
    public int InterfaceIndex { get; }
    public bool IsVirtual { get; }
    /// <summary>
    /// Whether the adapter has a subnet broadcast address usable for LL1
    /// automatic discovery. Single-address /32 host routes do not.
    /// </summary>
    public bool SupportsBroadcastDiscovery => PrefixLength is > 0 and <= 30;
    /// <summary>
    /// A virtual/non-hardware adapter that uses a non-RFC1918 address range.
    /// It is eligible only when explicitly selected by the user.
    /// </summary>
    public bool IsOverlay { get; }
    public bool IsPrivate { get; }
    /// <summary>
    /// Whether the adapter can carry the LL1 directory and LAN runtime
    /// target: RFC1918/loopback adapters, or virtual/non-hardware adapters,
    /// including a virtual /32 host route for targeted lookup.
    /// </summary>
    public bool IsLanEligible => IsPrivate || IsOverlay;
    public bool IsLoopback { get; }
    /// <summary>
    /// A single-address overlay adapter (for example Tailscale's 100.x/32)
    /// cannot use subnet broadcast discovery and requires a typed host address.
    /// </summary>
    public bool RequiresTargetedLookup => !SupportsBroadcastDiscovery;

    public string DisplayName => $"{Name}  ({Address}/{PrefixLength})";
    public string DiscoveryPreferenceKey => !string.IsNullOrWhiteSpace(InterfaceId)
        ? InterfaceId
        : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Name}|{Address}|{PrefixLength}");
    /// <summary>
    /// Virtual/overlay LANs and small physical LANs default to automatic
    /// discovery when the adapter has a broadcast address. Large physical IPv4
    /// subnets and point-to-point /32 adapters default to targeted manual
    /// lookup.
    /// </summary>
    public bool PrefersAutomaticDiscovery =>
        IsLanEligible && !IsLoopback && SupportsBroadcastDiscovery &&
        (IsVirtual || PrefixLength >= AutomaticDiscoveryMinimumPrefixLength);

    private LanNetworkAdapter(
        string name,
        string description,
        string interfaceId,
        IPAddress address,
        IPAddress networkAddress,
        IPAddress broadcastAddress,
        int prefixLength,
        int interfaceIndex,
        bool isVirtual,
        bool isOverlay,
        bool isPrivate,
        bool isLoopback)
    {
        Name = name;
        Description = description;
        InterfaceId = interfaceId;
        Address = address;
        PrefixLength = prefixLength;
        InterfaceIndex = interfaceIndex;
        IsVirtual = isVirtual;
        IsOverlay = isOverlay;
        IsPrivate = isPrivate;
        IsLoopback = isLoopback;
        NetworkAddress = networkAddress;
        BroadcastAddress = broadcastAddress;
        _address = ToUInt(address);
        _mask = prefixLength == 0 ? 0u : uint.MaxValue << (32 - prefixLength);
        _network = ToUInt(networkAddress);
    }

    public override string ToString() => DisplayName;

    public bool Contains(IPAddress other)
    {
        return IsSameSubnet(other) &&
               !Address.Equals(other) &&
               !other.Equals(NetworkAddress) &&
               !other.Equals(BroadcastAddress);
    }

    /// <summary>
    /// Whether the host may answer a directed LL1 query from the given peer.
    /// Subnet peers are accepted directly. Point-to-point overlay adapters have
    /// no subnet peers, so their directed queries are treated like the explicit
    /// cross-subnet allowance; only recognized private/overlay sources qualify.
    /// </summary>
    public bool AcceptsLookupFrom(IPAddress peer, bool allowCrossSubnetQueries)
    {
        return Contains(peer) ||
               ((allowCrossSubnetQueries || RequiresTargetedLookup) &&
                IsPrivateOrOverlayHostAddress(peer));
    }

    public bool IsSameSubnet(IPAddress other)
    {
        if (other is null || other.AddressFamily != AddressFamily.InterNetwork)
            return false;
        return (ToUInt(other) & _mask) == _network;
    }

    public bool IsDestination(int interfaceIndex, IPAddress destination)
    {
        return interfaceIndex == InterfaceIndex &&
               (Address.Equals(destination) || BroadcastAddress.Equals(destination));
    }

    /// <summary>Creates an adapter description for tests and manual input validation.</summary>
    public static bool TryCreate(
        string name,
        string description,
        IPAddress address,
        IPAddress subnetMask,
        int interfaceIndex,
        out LanNetworkAdapter? adapter) =>
        TryCreate(name, description, address, subnetMask, interfaceIndex, string.Empty, null, out adapter);

    public static bool TryCreate(
        string name,
        string description,
        IPAddress address,
        IPAddress subnetMask,
        int interfaceIndex,
        string? interfaceId,
        out LanNetworkAdapter? adapter) =>
        TryCreate(name, description, address, subnetMask, interfaceIndex, interfaceId, null, out adapter);

    /// <summary>
    /// Creates an adapter using Windows' virtual-interface classification when
    /// supplied; a null value falls back to the legacy name heuristic.
    /// </summary>
    public static bool TryCreate(
        string name,
        string description,
        IPAddress address,
        IPAddress subnetMask,
        int interfaceIndex,
        string? interfaceId,
        bool? windowsVirtualInterface,
        out LanNetworkAdapter? adapter)
    {
        adapter = null;
        if (address is null || address.AddressFamily != AddressFamily.InterNetwork ||
            subnetMask is null || subnetMask.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }

        if (!TryPrefixLength(subnetMask, out var prefixLength) || prefixLength is <= 0 or > 32)
            return false;

        var isVirtual = windowsVirtualInterface ??
                        VirtualNameFallbackPattern.IsMatch(name + " " + description);
        // Only a virtual point-to-point host route may use /32. /31 and physical
        // /32 adapters remain unsupported.
        if (prefixLength > 30 && !(isVirtual && prefixLength == 32))
            return false;

        var addressValue = ToUInt(address);
        var mask = prefixLength == 0 ? 0u : uint.MaxValue << (32 - prefixLength);
        var network = addressValue & mask;
        var broadcastValue = network | ~mask;
        var networkAddress = FromUInt(network);
        var broadcastAddress = FromUInt(broadcastValue);
        var loopback = IPAddress.IsLoopback(address);
        var validHostAddress = prefixLength == 32 ||
                               (!address.Equals(networkAddress) &&
                                !address.Equals(broadcastAddress));
        var isPrivate = IsPrivateAddress(addressValue, prefixLength) && validHostAddress;
        var isOverlay = isVirtual && !loopback && !isPrivate && validHostAddress &&
                        IsOverlayHostAddress(addressValue);

        adapter = new LanNetworkAdapter(
            name,
            description,
            interfaceId ?? string.Empty,
            address,
            networkAddress,
            broadcastAddress,
            prefixLength,
            interfaceIndex,
            isVirtual,
            isOverlay,
            isPrivate || loopback,
            loopback);
        return true;
    }

    public static IReadOnlyList<LanNetworkAdapter> Discover()
    {
        var found = new List<LanNetworkAdapter>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up ||
                    nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                {
                    continue;
                }
                try
                {
                    var properties = nic.GetIPProperties();
                    var index = properties.GetIPv4Properties()?.Index ?? 0;
                    if (index <= 0)
                        continue;
                    var windowsVirtualInterface = WindowsNetworkInterfaceProbe.TryIsVirtual(index);

                    foreach (var unicast in properties.UnicastAddresses)
                    {
                        if (unicast.Address.AddressFamily != AddressFamily.InterNetwork ||
                            unicast.IPv4Mask is null)
                        {
                            continue;
                        }

                        if (TryCreate(nic.Name, nic.Description, unicast.Address, unicast.IPv4Mask, index, nic.Id,
                                windowsVirtualInterface, out var adapter) &&
                            adapter is { IsLanEligible: true, IsLoopback: false })
                        {
                            found.Add(adapter);
                        }
                    }
                }
                catch (NetworkInformationException)
                {
                }
                catch (ArgumentException)
                {
                }
            }
        }
        catch (NetworkInformationException)
        {
        }

        return found
            .OrderBy(adapter => adapter.IsVirtual)
            .ThenBy(adapter => adapter.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(adapter => adapter.Address.ToString(), StringComparer.Ordinal)
            .ToList();
    }

    private static bool IsPrivateAddress(uint address, int prefixLength)
    {
        return (prefixLength >= 8 && (address >> 24) == 10) ||
               (prefixLength >= 12 && (address >> 20) == 0xAC1) ||
               (prefixLength >= 16 && (address >> 16) == 0xC0A8);
    }

    /// <summary>
    /// Validates a single private or recognized overlay IPv4 host address for
    /// targeted LL1 queries and NAT-ed cross-subnet replies. Public addresses,
    /// loopback, APIPA, multicast and broadcast are rejected.
    /// </summary>
    public static bool IsPrivateOrOverlayHostAddress(IPAddress? address)
    {
        if (address is null || address.AddressFamily != AddressFamily.InterNetwork)
            return false;
        var value = ToUInt(address);
        var firstOctet = value >> 24;
        if (firstOctet is 0 or 127 || firstOctet >= 224)
            return false;
        if ((value & 0xFFFF0000) == 0xA9FE0000)
            return false;
        return firstOctet is 10 or 25 or 26 ||
               (value & 0xFFF00000) == 0xAC100000 ||
               (value & 0xFFFF0000) == 0xC0A80000 ||
               (value & 0xFFC00000) == 0x64400000;
    }

    private static bool IsOverlayHostAddress(uint address)
    {
        var firstOctet = address >> 24;
        return firstOctet != 0 &&
               firstOctet != 127 &&
               firstOctet < 224 &&
               (address >> 16) != 0xA9FE;
    }

    private static bool TryPrefixLength(IPAddress subnetMask, out int prefixLength)
    {
        prefixLength = 0;
        var bytes = subnetMask.GetAddressBytes();
        var mask = ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) |
                   ((uint)bytes[2] << 8) | bytes[3];
        var seenZero = false;
        for (var bit = 31; bit >= 0; bit--)
        {
            var one = ((mask >> bit) & 1) != 0;
            if (one)
            {
                if (seenZero)
                    return false;
                prefixLength++;
            }
            else
            {
                seenZero = true;
            }
        }

        return true;
    }

    private static uint ToUInt(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) |
               ((uint)bytes[2] << 8) | bytes[3];
    }

    private static IPAddress FromUInt(uint value)
    {
        return new IPAddress(new[]
        {
            (byte)(value >> 24),
            (byte)(value >> 16),
            (byte)(value >> 8),
            (byte)value
        });
    }
}
