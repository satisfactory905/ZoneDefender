using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using ZoneDefender.Core.Models;

namespace ZoneDefender.Core.WinDivert;

public static class ProcessResolver
{
    public record PacketInfo(string LocalAddress, int LocalPort, string RemoteAddress, int RemotePort, ConnectionProtocol Protocol, bool IsIPv6);

    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    // Table class and address-family constants for GetExtendedTcpTable / GetExtendedUdpTable.
    private const int AF_INET  = 2;
    private const int AF_INET6 = 23;
    private const int TCP_TABLE_OWNER_PID_ALL = 5;
    private const int UDP_TABLE_OWNER_PID = 1;

    /// <summary>
    /// Returns the full exe path for the given PID, or null if the process cannot be queried
    /// (e.g. it has already exited or access is denied).
    /// </summary>
    public static string? GetProcessPath(int pid)
    {
        try
        {
            var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
            if (handle == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024);
                uint size = 1024;
                return QueryFullProcessImageName(handle, 0, sb, ref size) ? sb.ToString() : null;
            }
            finally { CloseHandle(handle); }
        }
        catch { return null; }
    }

    /// <summary>
    /// Parses a raw IPv4 or IPv6 packet and extracts source/destination addresses, ports, and protocol.
    /// Returns null for non-TCP/UDP, unsupported IP versions, or malformed packets.
    /// </summary>
    public static PacketInfo? ExtractIpPort(byte[] packet)
    {
        if (packet.Length < 1) return null;
        byte version = (byte)(packet[0] >> 4);

        if (version == 4)
        {
            if (packet.Length < 20) return null;
            int ihl = (packet[0] & 0x0F) * 4;
            if (packet.Length < ihl + 4) return null;
            byte proto  = packet[9];
            string src  = new IPAddress(packet[12..16]).ToString();
            string dst  = new IPAddress(packet[16..20]).ToString();
            int srcPort = (packet[ihl]     << 8) | packet[ihl + 1];
            int dstPort = (packet[ihl + 2] << 8) | packet[ihl + 3];
            if (proto == 6)  return new PacketInfo(src, srcPort, dst, dstPort, ConnectionProtocol.TCP,  false);
            if (proto == 17) return new PacketInfo(src, srcPort, dst, dstPort, ConnectionProtocol.UDP,  false);
            if (proto == 1)  return new PacketInfo(src, 0,       dst, 0,       ConnectionProtocol.ICMP, false);
            return null;
        }

        if (version == 6)
        {
            if (packet.Length < 44) return null; // 40-byte IPv6 header + 4 bytes of transport header
            byte nextHeader = packet[6];
            string src  = new IPAddress(packet[8..24]).ToString();
            string dst  = new IPAddress(packet[24..40]).ToString();
            int srcPort = (packet[40] << 8) | packet[41];
            int dstPort = (packet[42] << 8) | packet[43];
            if (nextHeader == 6)  return new PacketInfo(src, srcPort, dst, dstPort, ConnectionProtocol.TCP,  true);
            if (nextHeader == 17) return new PacketInfo(src, srcPort, dst, dstPort, ConnectionProtocol.UDP,  true);
            if (nextHeader == 58) return new PacketInfo(src, 0,       dst, 0,       ConnectionProtocol.ICMP, true);
            return null;
        }

        return null;
    }

    /// <summary>
    /// Returns the PID of the process that owns the TCP connection with the given local address and port.
    /// Uses GetExtendedTcpTable (iphlpapi.dll). Returns null if no matching entry is found.
    /// </summary>
    public static int? FindTcpOwnerPid(string localAddress, int localPort)
    {
        int size = 0;
        const uint ERROR_INSUFFICIENT_BUFFER = 122;
        uint probe = GetExtendedTcpTable(IntPtr.Zero, ref size, false, AF_INET, TCP_TABLE_OWNER_PID_ALL, 0);
        if (probe != ERROR_INSUFFICIENT_BUFFER || size <= 0) return null;
        var buf = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedTcpTable(buf, ref size, false, AF_INET, TCP_TABLE_OWNER_PID_ALL, 0) != 0)
                return null;

            int count = Marshal.ReadInt32(buf);
            for (int i = 0; i < count; i++)
            {
                // MIB_TCPROW_OWNER_PID layout (24 bytes per row):
                // +0  dwState       (DWORD)
                // +4  dwLocalAddr   (DWORD, network byte order)
                // +8  dwLocalPort   (DWORD, port in network byte order in low 16 bits)
                // +12 dwRemoteAddr  (DWORD)
                // +16 dwRemotePort  (DWORD)
                // +20 dwOwningPid   (DWORD)
                int rowOffset = 4 + i * 24; // 4 bytes for the leading count field

                var addrBytes = new byte[4];
                Marshal.Copy(IntPtr.Add(buf, rowOffset + 4), addrBytes, 0, 4);
                var rowLocalIp = new IPAddress(addrBytes);

                int portDword = Marshal.ReadInt32(buf, rowOffset + 8);
                int rowLocalPort = IPAddress.NetworkToHostOrder((short)(portDword & 0xFFFF)) & 0xFFFF;

                if (rowLocalPort == localPort &&
                    string.Equals(rowLocalIp.ToString(), localAddress, StringComparison.Ordinal))
                {
                    return Marshal.ReadInt32(buf, rowOffset + 20);
                }
            }
            return null;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    /// <summary>
    /// Returns the PID of the process that owns the UDP socket with the given local address and port.
    /// Uses GetExtendedUdpTable (iphlpapi.dll). Returns null if no matching entry is found.
    /// </summary>
    public static int? FindUdpOwnerPid(string localAddress, int localPort)
    {
        int size = 0;
        const uint ERROR_INSUFFICIENT_BUFFER = 122;
        uint probe = GetExtendedUdpTable(IntPtr.Zero, ref size, false, AF_INET, UDP_TABLE_OWNER_PID, 0);
        if (probe != ERROR_INSUFFICIENT_BUFFER || size <= 0) return null;
        var buf = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedUdpTable(buf, ref size, false, AF_INET, UDP_TABLE_OWNER_PID, 0) != 0)
                return null;

            int count = Marshal.ReadInt32(buf);
            for (int i = 0; i < count; i++)
            {
                // MIB_UDPROW_OWNER_PID layout (12 bytes per row):
                // +0  dwLocalAddr  (DWORD, network byte order)
                // +4  dwLocalPort  (DWORD, port in network byte order in low 16 bits)
                // +8  dwOwningPid  (DWORD)
                int rowOffset = 4 + i * 12;

                var addrBytes = new byte[4];
                Marshal.Copy(IntPtr.Add(buf, rowOffset), addrBytes, 0, 4);
                var rowLocalIp = new IPAddress(addrBytes);

                int portDword = Marshal.ReadInt32(buf, rowOffset + 4);
                int rowLocalPort = IPAddress.NetworkToHostOrder((short)(portDword & 0xFFFF)) & 0xFFFF;

                if (rowLocalPort == localPort &&
                    string.Equals(rowLocalIp.ToString(), localAddress, StringComparison.Ordinal))
                {
                    return Marshal.ReadInt32(buf, rowOffset + 8);
                }
            }
            return null;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    /// <summary>
    /// Returns the PID of the process that owns the IPv6 TCP connection with the given local address and port.
    /// </summary>
    public static int? FindTcpOwnerPidV6(string localAddress, int localPort)
    {
        int size = 0;
        const uint ERROR_INSUFFICIENT_BUFFER = 122;
        uint probe = GetExtendedTcpTable(IntPtr.Zero, ref size, false, AF_INET6, TCP_TABLE_OWNER_PID_ALL, 0);
        if (probe != ERROR_INSUFFICIENT_BUFFER || size <= 0) return null;
        var buf = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedTcpTable(buf, ref size, false, AF_INET6, TCP_TABLE_OWNER_PID_ALL, 0) != 0)
                return null;

            int count = Marshal.ReadInt32(buf);
            for (int i = 0; i < count; i++)
            {
                // MIB_TCP6ROW_OWNER_PID layout (56 bytes per row):
                // +0  ucLocalAddr[16]   (16 bytes)
                // +16 dwLocalScopeId    (DWORD)
                // +20 dwLocalPort       (DWORD, port in network byte order in low 16 bits)
                // +24 ucRemoteAddr[16]  (16 bytes)
                // +40 dwRemoteScopeId   (DWORD)
                // +44 dwRemotePort      (DWORD)
                // +48 dwState           (DWORD)
                // +52 dwOwningPid       (DWORD)
                int rowOffset = 4 + i * 56;

                var addrBytes = new byte[16];
                Marshal.Copy(IntPtr.Add(buf, rowOffset), addrBytes, 0, 16);
                var rowLocalIp = new IPAddress(addrBytes);

                int portDword = Marshal.ReadInt32(buf, rowOffset + 20);
                int rowLocalPort = IPAddress.NetworkToHostOrder((short)(portDword & 0xFFFF)) & 0xFFFF;

                if (rowLocalPort == localPort &&
                    string.Equals(rowLocalIp.ToString(), localAddress, StringComparison.Ordinal))
                {
                    return Marshal.ReadInt32(buf, rowOffset + 52);
                }
            }
            return null;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    /// <summary>
    /// Returns the PID of the process that owns the IPv6 UDP socket with the given local address and port.
    /// </summary>
    public static int? FindUdpOwnerPidV6(string localAddress, int localPort)
    {
        int size = 0;
        const uint ERROR_INSUFFICIENT_BUFFER = 122;
        uint probe = GetExtendedUdpTable(IntPtr.Zero, ref size, false, AF_INET6, UDP_TABLE_OWNER_PID, 0);
        if (probe != ERROR_INSUFFICIENT_BUFFER || size <= 0) return null;
        var buf = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedUdpTable(buf, ref size, false, AF_INET6, UDP_TABLE_OWNER_PID, 0) != 0)
                return null;

            int count = Marshal.ReadInt32(buf);
            for (int i = 0; i < count; i++)
            {
                // MIB_UDP6ROW_OWNER_PID layout (28 bytes per row):
                // +0  ucLocalAddr[16]  (16 bytes)
                // +16 dwLocalScopeId  (DWORD)
                // +20 dwLocalPort     (DWORD, port in network byte order in low 16 bits)
                // +24 dwOwningPid     (DWORD)
                int rowOffset = 4 + i * 28;

                var addrBytes = new byte[16];
                Marshal.Copy(IntPtr.Add(buf, rowOffset), addrBytes, 0, 16);
                var rowLocalIp = new IPAddress(addrBytes);

                int portDword = Marshal.ReadInt32(buf, rowOffset + 20);
                int rowLocalPort = IPAddress.NetworkToHostOrder((short)(portDword & 0xFFFF)) & 0xFFFF;

                if (rowLocalPort == localPort &&
                    string.Equals(rowLocalIp.ToString(), localAddress, StringComparison.Ordinal))
                {
                    return Marshal.ReadInt32(buf, rowOffset + 24);
                }
            }
            return null;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool QueryFullProcessImageName(IntPtr hProcess, int flags, StringBuilder lpExeName, ref uint lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool order, int af, int tableClass, uint reserved);

    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedUdpTable(IntPtr table, ref int size, bool order, int af, int tableClass, uint reserved);
}
