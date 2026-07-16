using ZoneDefender.Core.Models;

namespace ZoneDefender.Core.IPC;

public enum ServiceState { Active, WinDivertFailed, DatabaseError, Disabled }

public class ConnectionRequest : PipeMessage
{
    public int AttemptId { get; set; }
    public int Pid { get; set; }
    public string ProcessName { get; set; } = string.Empty;
    public string ProcessPath { get; set; } = string.Empty;
    public string? ProcessIcon { get; set; }
    public string RemoteAddress { get; set; } = string.Empty;
    public int RemotePort { get; set; }
    public ConnectionProtocol Protocol { get; set; }
}

public class DecisionResponse : PipeMessage
{
    public int AttemptId { get; set; }
    public RuleAction Action { get; set; }
    public bool Remember { get; set; }
}

public class GetRulesRequest : PipeMessage { }

public class ShutdownRequest : PipeMessage { }

public class RulesSnapshot : PipeMessage
{
    public List<RuleDto> Rules { get; set; } = [];
    public List<AttemptDto> UnansweredAttempts { get; set; } = [];
}

public class StatusUpdate : PipeMessage
{
    public ServiceState State { get; set; }
}

public class AddRuleRequest : PipeMessage
{
    public string ProcessPath { get; set; } = string.Empty;
    public RuleAction Action { get; set; }
}

public class UpdateRuleRequest : PipeMessage
{
    public int RuleId { get; set; }
    public RuleAction Action { get; set; }
}

public class DeleteRuleRequest : PipeMessage
{
    public int RuleId { get; set; }
}

public class ResolveAttemptRequest : PipeMessage
{
    public int AttemptId { get; set; }
    public RuleAction Action { get; set; }
    public bool Remember { get; set; }
}

/// <summary>UI → Service: user closed the popup without making a decision.</summary>
public class DismissPopupRequest : PipeMessage
{
    public int AttemptId { get; set; }
}

public record RuleDto(int Id, string ProcessPath, RuleAction Action, DateTime CreatedAt, DateTime UpdatedAt);

// ProcessIcon is intentionally omitted — icons are only shown in the live connection popup,
// not in the Rules Manager unanswered attempts list. The domain model does not store icons.
public record AttemptDto(int Id, string ProcessPath, string ProcessName, string RemoteAddress, int RemotePort, ConnectionProtocol Protocol, DateTime Timestamp);

// ── Settings messages ────────────────────────────────────────────────────────

public class GetSettingsRequest : PipeMessage { }

public class SettingsSnapshot : PipeMessage
{
    public AppLogLevel LogLevel { get; init; } = AppLogLevel.Error;
    public BlockMode BlockMode { get; init; } = BlockMode.Reject;
    public string VpnExcludedPorts { get; init; } = "";
    public bool BlockIcmpOutbound { get; init; } = false;
    public bool BlockLoopbackTraffic { get; init; } = false;
}

/// <summary>UI → Service: change the active log level for both service and UI loggers.</summary>
public class UpdateLogLevelRequest : PipeMessage
{
    public AppLogLevel LogLevel { get; init; } = AppLogLevel.Error;
}

/// <summary>UI → Service: change whether blocked connections are dropped or rejected with RST/ICMP.</summary>
public class UpdateBlockModeRequest : PipeMessage
{
    public BlockMode BlockMode { get; init; } = BlockMode.Reject;
}

/// <summary>UI → Service: update the set of UDP ports excluded from WinDivert capture (VPN compatibility).</summary>
public class UpdateVpnPortsRequest : PipeMessage
{
    /// <summary>Comma-separated UDP port numbers, or empty string for no exclusion.</summary>
    public string VpnExcludedPorts { get; init; } = "";
}

/// <summary>UI → Service: toggle whether outbound ICMP traffic (ping, tracert) is blocked.</summary>
public class UpdateIcmpBlockRequest : PipeMessage
{
    public bool BlockIcmpOutbound { get; init; } = false;
}

/// <summary>UI → Service: toggle whether loopback traffic is captured and subject to process rules.</summary>
public class UpdateLoopbackBlockRequest : PipeMessage
{
    public bool BlockLoopbackTraffic { get; init; } = false;
}
