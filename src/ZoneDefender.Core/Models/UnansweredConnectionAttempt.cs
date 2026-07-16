namespace ZoneDefender.Core.Models;

public class UnansweredConnectionAttempt
{
    public int Id { get; set; }
    public string ProcessPath { get; set; } = string.Empty;
    public string ProcessName { get; set; } = string.Empty;
    public string RemoteAddress { get; set; } = string.Empty;
    public int RemotePort { get; set; }
    public ConnectionProtocol Protocol { get; set; }
    public DateTime Timestamp { get; set; }
}
