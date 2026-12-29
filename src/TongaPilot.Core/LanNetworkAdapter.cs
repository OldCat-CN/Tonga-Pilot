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
/// interfaces must use an RFC1918 private address. Recognized virtual LAN
/// adapters (Radmin VPN, Hamachi, ZeroTier, Tailscale and similar) may also
/// use their own non-RFC1918 address range. The address calculations are kept
/// in Core so both host and guest code validate peers against the same subnet.
/// </summary>
public sealed class LanNetworkAdapter
{
    private static readonly Regex VirtualNamePattern = new(
        "VMware|Virtual|Wintun|vEthernet|Tailscale|Hyper-V|VPN|Radmin|Hamachi|ZeroTier|NetBird|WireGuard|EasyTier|OpenVPN|TAP-Windows",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private readonly uint _address;
    private readonly uint _mask;
    private readonly uint _network;

    public string Name { get; }
    public string Description { get; }
    public IPAddress Address { get; }
    public int PrefixLength { get; }
    public IPAddress NetworkAddress { get; }
    public IPAddress BroadcastAddress { get; }
    public int InterfaceIndex { get; }
    public bool IsVirtual { get; }
    /// <summary>
    /// A recognized virtual LAN adapter that uses a non-RFC1918 address range.
    /// It is eligible only when explicitly selected by the user.
    /// </summary>
    public bool IsOverlay { get; }
    public bool IsPrivate { get; }
    /// <summary>
    /// Whether the adapter can carry the LL1 directory and LAN runtime
    /// target: RFC1918/loopback adapters, or recognized virtual LAN adapters.
    /// </summary>
    public bool IsLanEligible => IsPrivate || IsOverlay;
    public bool IsLoopback { get; }

    public string DisplayName => $"{Name}  ({Address}/{PrefixLength})";

    private LanNetworkAdapter(
        string name,
        string description,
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
        out LanNetworkAdapter? adapter)
    {
        adapter = null;
        if (address is null || address.AddressFamily != AddressFamily.InterNetwork ||
            subnetMask is null || subnetMask.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }

        if (!TryPrefixLength(subnetMask, out var prefixLength) || prefixLength is <= 0 or > 30)
            return false;

        var addressValue = ToUInt(address);
        var mask = prefixLength == 0 ? 0u : uint.MaxValue << (32 - prefixLength);
        var network = addressValue & mask;
        var broadcastValue = network | ~mask;
        var networkAddress = FromUInt(network);
        var broadcastAddress = FromUInt(broadcastValue);
        var loopback = IPAddress.IsLoopback(address);
        var validHostAddress = !address.Equals(networkAddress) &&
                               !address.Equals(broadcastAddress);
        var isPrivate = IsPrivateAddress(addressValue, prefixLength) && validHostAddress;
        var isVirtual = VirtualNamePattern.IsMatch(name + " " + description);
        var isOverlay = isVirtual && !loopback && !isPrivate && validHostAddress &&
                        IsOverlayHostAddress(addressValue);

        adapter = new LanNetworkAdapter(
            name,
            description,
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
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel &&
                    !VirtualNamePattern.IsMatch(nic.Name + " " + nic.Description))
                {
                    continue;
                }

                try
                {
                    var properties = nic.GetIPProperties();
                    var index = properties.GetIPv4Properties()?.Index ?? 0;
                    if (index <= 0)
                        continue;

                    foreach (var unicast in properties.UnicastAddresses)
                    {
                        if (unicast.Address.AddressFamily != AddressFamily.InterNetwork ||
                            unicast.IPv4Mask is null)
                        {
                            continue;
                        }

                        if (TryCreate(nic.Name, nic.Description, unicast.Address, unicast.IPv4Mask, index, out var adapter) &&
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
