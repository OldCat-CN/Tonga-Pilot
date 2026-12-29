using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace TongaPilot.Core;

/// <summary>
/// Reads Windows' own hardware-interface classification for a network adapter.
/// Product names are not reliable: virtual adapters may use a vendor-specific
/// alias or description and can report Ethernet, IP or Tunnel interface types.
/// </summary>
internal static class WindowsNetworkInterfaceProbe
{
    private const uint NoError = 0;
    private const byte HardwareInterfaceFlag = 0x01;

    [DllImport("iphlpapi.dll", ExactSpelling = true, SetLastError = true)]
    private static extern uint GetIfEntry2(ref MibIfRow2 row);

    /// <summary>
    /// Returns whether Windows reports the interface as non-hardware, or null
    /// when the native classification is unavailable so callers can fall back
    /// to the legacy name heuristic.
    /// </summary>
    public static bool? TryIsVirtual(int interfaceIndex)
    {
        if (interfaceIndex <= 0)
            return null;

        try
        {
            var row = new MibIfRow2 { InterfaceIndex = (uint)interfaceIndex };
            if (GetIfEntry2(ref row) != NoError)
                return null;

            return (row.InterfaceAndOperStatusFlags & HardwareInterfaceFlag) == 0;
        }
        catch (DllNotFoundException)
        {
            return null;
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }
        catch (BadImageFormatException)
        {
            return null;
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    private struct MibIfRow2
    {
        public ulong InterfaceLuid;
        public uint InterfaceIndex;
        public Guid InterfaceGuid;
        public InterfaceNameBuffer Alias;
        public InterfaceNameBuffer Description;
        public uint PhysicalAddressLength;
        public PhysicalAddressBuffer PhysicalAddress;
        public PhysicalAddressBuffer PermanentPhysicalAddress;
        public uint Mtu;
        public uint Type;
        public uint TunnelType;
        public uint MediaType;
        public uint PhysicalMediumType;
        public uint AccessType;
        public uint DirectionType;
        public byte InterfaceAndOperStatusFlags;
        public uint OperStatus;
        public uint AdminStatus;
        public uint MediaConnectState;
        public Guid NetworkGuid;
        public uint ConnectionType;
        public ulong TransmitLinkSpeed;
        public ulong ReceiveLinkSpeed;
        public ulong InOctets;
        public ulong InUcastPkts;
        public ulong InNUcastPkts;
        public ulong InDiscards;
        public ulong InErrors;
        public ulong InUnknownProtos;
        public ulong InUcastOctets;
        public ulong InMulticastOctets;
        public ulong InBroadcastOctets;
        public ulong OutOctets;
        public ulong OutUcastPkts;
        public ulong OutNUcastPkts;
        public ulong OutDiscards;
        public ulong OutErrors;
        public ulong OutUcastOctets;
        public ulong OutMulticastOctets;
        public ulong OutBroadcastOctets;
        public ulong OutQLen;
    }

    [InlineArray(257)]
    private struct InterfaceNameBuffer
    {
        private ushort _element0;
    }

    [InlineArray(32)]
    private struct PhysicalAddressBuffer
    {
        private byte _element0;
    }
}
