using System.Runtime.InteropServices;

namespace ZoneDefender.Core.WinDivert;

public enum WinDivertShutdownMode { Recv = 1, Send = 2, Both = 3 }

public enum WinDivertParam { QueueLength = 0, QueueTime = 1, QueueSize = 2 }

/// <summary>
/// P/Invoke declarations for WinDivert 2.2.
/// WinDivert.dll must be present in the process working directory or on PATH.
/// Requires administrator privileges to open a handle.
/// </summary>
public static class WinDivertNative
{
    private const string Dll = "WinDivert.dll";

    /// <summary>Sentinel value returned by WinDivertOpen on failure.</summary>
    public static readonly IntPtr InvalidHandle = new(-1);

    /// <summary>
    /// Opens a WinDivert handle for the given filter.
    /// Returns InvalidHandle on failure — check Marshal.GetLastWin32Error().
    /// </summary>
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, SetLastError = true)]
    public static extern IntPtr WinDivertOpen(
        [MarshalAs(UnmanagedType.LPStr)] string filter,
        WinDivertLayer layer,
        short priority,
        ulong flags);

    /// <summary>
    /// Receives a single packet. Blocks until a packet matching the filter arrives.
    /// Returns false on error — check Marshal.GetLastWin32Error().
    /// </summary>
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, SetLastError = true)]
    public static extern bool WinDivertRecv(
        IntPtr handle,
        byte[] packet,
        uint packetLen,
        out uint recvLen,
        ref WinDivertAddress addr);

    /// <summary>
    /// Reinjects a packet back into the network stack.
    /// Returns false on error — check Marshal.GetLastWin32Error().
    /// </summary>
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, SetLastError = true)]
    public static extern bool WinDivertSend(
        IntPtr handle,
        byte[] packet,
        uint packetLen,
        out uint sendLen,
        ref WinDivertAddress addr);

    /// <summary>Closes a WinDivert handle.</summary>
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, SetLastError = true)]
    public static extern bool WinDivertClose(IntPtr handle);

    /// <summary>
    /// Signals a WinDivert handle to stop receiving or sending (or both).
    /// Use WinDivertShutdownMode.Recv before WinDivertClose to unblock a blocked WinDivertRecv call.
    /// </summary>
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, SetLastError = true)]
    public static extern bool WinDivertShutdown(IntPtr handle, WinDivertShutdownMode how);

    /// <summary>
    /// Parses a raw packet buffer into its IP/TCP/UDP header components.
    /// Output pointers are IntPtr.Zero for headers not present in this packet.
    /// </summary>
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern bool WinDivertHelperParsePacket(
        byte[] packet,
        uint packetLen,
        out IntPtr ipHdr,
        out IntPtr ipv6Hdr,
        out byte protocol,
        out IntPtr icmpHdr,
        out IntPtr icmpv6Hdr,
        out IntPtr tcpHdr,
        out IntPtr udpHdr,
        out IntPtr data,
        out uint dataLen,
        out IntPtr ppNext,
        out uint nextLen);

    /// <summary>
    /// Recalculates IP/TCP/UDP checksums after modifying a packet.
    /// flags: use 0 for automatic detection.
    /// </summary>
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern bool WinDivertHelperCalcChecksums(
        byte[] packet,
        uint packetLen,
        ref WinDivertAddress addr,
        ulong flags);

    /// <summary>Sets a WinDivert tuning parameter (e.g. queue length, time, size).</summary>
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, SetLastError = true)]
    public static extern bool WinDivertSetParam(IntPtr handle, WinDivertParam param, ulong value);

    /// <summary>Gets the current value of a WinDivert tuning parameter.</summary>
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, SetLastError = true)]
    public static extern bool WinDivertGetParam(IntPtr handle, WinDivertParam param, out ulong value);
}
