using System.Runtime.InteropServices;

namespace ZoneDefender.Core.WinDivert;

public enum WinDivertLayer : int
{
    Network = 0,
    NetworkForward = 1,
    Flow = 2,
    Socket = 3,
    Reflect = 4
}

/// <summary>
/// Maps to the WINDIVERT_ADDRESS structure from WinDivert 2.2.
/// Total size is 80 bytes. The union field covers adapter/flow/socket/reflect data (64 bytes, 8 ulongs).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct WinDivertAddress
{
    public long Timestamp;

    // Packed flags: Layer (bits 0-7) | Event (bits 8-15) | Sniff (16) | Outbound (17) | Loopback (18) | Impostor (19) | IPv6 (20) | IPChecksum (21) | TCPChecksum (22) | UDPChecksum (23)
    private uint _flags;

    public uint Reserved1;

    // Union covering adapter/flow/socket/reflect-specific data (64 bytes = 8 × ulong).
    // Stored as blittable fields so the struct can be passed by ref across the P/Invoke boundary.
    private ulong _u0, _u1, _u2, _u3, _u4, _u5, _u6, _u7;

    /// <summary>True if the packet is outbound (sent by a local process).</summary>
    public bool Outbound => (_flags & 0x00020000u) != 0;

    /// <summary>True if the packet is IPv6.</summary>
    public bool IPv6 => (_flags & 0x00100000u) != 0;

    /// <summary>Sets the Outbound flag. Used when reinjecting packets.</summary>
    public void SetOutbound(bool value)
    {
        if (value) _flags |= 0x00020000u;
        else _flags &= ~0x00020000u;
    }
}
