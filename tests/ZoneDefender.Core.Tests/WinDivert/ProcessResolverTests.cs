using ZoneDefender.Core.Models;
using ZoneDefender.Core.WinDivert;

namespace ZoneDefender.Core.Tests.WinDivert;

public class ProcessResolverTests
{
    [Fact]
    public void GetProcessPath_ReturnsPath_ForCurrentProcess()
    {
        var path = ProcessResolver.GetProcessPath(Environment.ProcessId);
        Assert.NotNull(path);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void GetProcessPath_ReturnsNull_ForInvalidPid()
    {
        var path = ProcessResolver.GetProcessPath(999999999);
        Assert.Null(path);
    }

    [Fact]
    public void ExtractIpPort_ParsesTcpPacketBytes()
    {
        var packet = BuildMinimalTcpPacket(srcIp: "192.168.1.1", srcPort: 54321, dstIp: "1.2.3.4", dstPort: 443);
        var result = ProcessResolver.ExtractIpPort(packet);
        Assert.NotNull(result);
        Assert.Equal("1.2.3.4", result.RemoteAddress);
        Assert.Equal(443, result.RemotePort);
        Assert.Equal(ConnectionProtocol.TCP, result.Protocol);
    }

    [Fact]
    public void ExtractIpPort_ParsesUdpPacketBytes()
    {
        var packet = BuildMinimalUdpPacket(srcIp: "10.0.0.1", srcPort: 12345, dstIp: "8.8.8.8", dstPort: 53);
        var result = ProcessResolver.ExtractIpPort(packet);
        Assert.NotNull(result);
        Assert.Equal("8.8.8.8", result.RemoteAddress);
        Assert.Equal(53, result.RemotePort);
        Assert.Equal(ConnectionProtocol.UDP, result.Protocol);
    }

    [Fact]
    public void ExtractIpPort_ReturnsNull_ForShortPacket()
    {
        var result = ProcessResolver.ExtractIpPort(new byte[10]);
        Assert.Null(result);
    }

    [Fact]
    public void ExtractIpPort_ReturnsNull_ForUnknownProtocol()
    {
        var packet = new byte[40];
        packet[0] = 0x45; // IPv4, IHL=5
        packet[9] = 99;   // unknown protocol
        var result = ProcessResolver.ExtractIpPort(packet);
        Assert.Null(result);
    }

    // TCP packet with IP options (IHL=6, 24-byte IP header).
    [Fact]
    public void ExtractIpPort_ParsesTcpPacket_WithIpOptions()
    {
        // IHL = 6 → 24-byte IP header (with 4 bytes of options), ports at offset 26/27
        var packet = new byte[44]; // 24 IP + 20 TCP
        packet[0] = 0x46; // version=4, IHL=6
        packet[9] = 6;    // TCP
        Array.Copy(System.Net.IPAddress.Parse("5.6.7.8").GetAddressBytes(), 0, packet, 16, 4);
        packet[26] = 0x01; packet[27] = 0xBB; // destination port = 443
        var result = ProcessResolver.ExtractIpPort(packet);
        Assert.NotNull(result);
        Assert.Equal("5.6.7.8", result.RemoteAddress);
        Assert.Equal(443, result.RemotePort);
        Assert.Equal(ConnectionProtocol.TCP, result.Protocol);
    }

    // Transport header truncated.
    [Fact]
    public void ExtractIpPort_ReturnsNull_WhenTransportHeaderTruncated()
    {
        // 22 bytes: satisfies packet.Length >= 20 but too short for transport header (ihl=20, need 24)
        var packet = new byte[22];
        packet[0] = 0x45; // version=4, IHL=5 (20-byte header)
        packet[9] = 6;    // TCP
        var result = ProcessResolver.ExtractIpPort(packet);
        Assert.Null(result);
    }

    private static byte[] BuildMinimalTcpPacket(string srcIp, int srcPort, string dstIp, int dstPort)
    {
        var packet = new byte[40]; // 20 IP + 20 TCP
        packet[0] = 0x45; // version=4, IHL=5
        packet[9] = 6;    // TCP
        Array.Copy(System.Net.IPAddress.Parse(srcIp).GetAddressBytes(), 0, packet, 12, 4);
        Array.Copy(System.Net.IPAddress.Parse(dstIp).GetAddressBytes(), 0, packet, 16, 4);
        packet[20] = (byte)(srcPort >> 8); packet[21] = (byte)srcPort;
        packet[22] = (byte)(dstPort >> 8); packet[23] = (byte)dstPort;
        return packet;
    }

    private static byte[] BuildMinimalUdpPacket(string srcIp, int srcPort, string dstIp, int dstPort)
    {
        var packet = new byte[40]; // 20 IP + 8 UDP + 12 padding
        packet[0] = 0x45; // version=4, IHL=5
        packet[9] = 17;   // UDP
        Array.Copy(System.Net.IPAddress.Parse(srcIp).GetAddressBytes(), 0, packet, 12, 4);
        Array.Copy(System.Net.IPAddress.Parse(dstIp).GetAddressBytes(), 0, packet, 16, 4);
        packet[20] = (byte)(srcPort >> 8); packet[21] = (byte)srcPort;
        packet[22] = (byte)(dstPort >> 8); packet[23] = (byte)dstPort;
        return packet;
    }
}
