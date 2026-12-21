using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace TongaPilot.Core;

/// <summary>
/// Small IPv4 listener lookup so the launcher can find the runtime's control
/// port without shelling out to netstat or PowerShell.
/// </summary>
public static class TcpListenerTable
{
    private const int AfInet = 2;
    private const int TcpTableOwnerPidListener = 3;
    private const uint NoError = 0;
    private const uint InsufficientBuffer = 122;

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(
        IntPtr tcpTable,
        ref int size,
        bool order,
        int addressFamily,
        int tableClass,
        uint reserved);

    public static IReadOnlyList<int> GetListeningPorts(int pid)
    {
        var result = new List<int>();
        int size = 0;
        var buffer = IntPtr.Zero;
        try
        {
            var status = GetExtendedTcpTable(IntPtr.Zero, ref size, false, AfInet, TcpTableOwnerPidListener, 0);
            if (status != InsufficientBuffer && status != NoError)
                return result;

            size = Math.Max(size, 4);
            buffer = Marshal.AllocHGlobal(size);
            status = GetExtendedTcpTable(buffer, ref size, false, AfInet, TcpTableOwnerPidListener, 0);
            if (status == InsufficientBuffer)
            {
                Marshal.FreeHGlobal(buffer);
                buffer = Marshal.AllocHGlobal(size);
                status = GetExtendedTcpTable(buffer, ref size, false, AfInet, TcpTableOwnerPidListener, 0);
            }

            if (status != NoError)
                return result;

            var count = Marshal.ReadInt32(buffer);
            var offset = 4;
            for (var i = 0; i < count && offset + 24 <= size; i++, offset += 24)
            {
                var owner = Marshal.ReadInt32(buffer, offset + 20);
                if (owner != pid)
                    continue;

                var rawPort = Marshal.ReadInt32(buffer, offset + 8);
                var port = ((rawPort & 0xff) << 8) | ((rawPort >> 8) & 0xff);
                if (port is > 0 and <= 65535 && !result.Contains(port))
                    result.Add(port);
            }
        }
        finally
        {
            if (buffer != IntPtr.Zero)
                Marshal.FreeHGlobal(buffer);
        }

        return result;
    }
}
