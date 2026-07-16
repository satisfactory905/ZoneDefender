namespace ZoneDefender.Core.Models;

/// <summary>
/// Controls how ZoneDefender responds to blocked outbound TCP connections.
/// </summary>
public enum BlockMode
{
    /// <summary>
    /// Silently drop the packet. The process waits ~20 seconds for TCP timeout.
    /// </summary>
    Drop,

    /// <summary>
    /// Send a TCP RST+ACK back to the process. The connection fails immediately
    /// with WSAECONNREFUSED, matching the experience of having no network route.
    /// </summary>
    Reject
}
