using System.Text.Json;
using ZoneDefender.Core.IPC;
using ZoneDefender.Core.Models;

namespace ZoneDefender.Core.Tests.IPC;

public class MessageSerializationTests
{
    private static readonly JsonSerializerOptions Options = PipeMessage.JsonOptions;

    [Fact]
    public void ConnectionRequest_RoundTrips()
    {
        var msg = new ConnectionRequest
        {
            AttemptId = 42, Pid = 1234,
            ProcessName = "wget.exe",
            ProcessPath = @"C:\Windows\wget.exe",
            ProcessIcon = "base64data==",
            RemoteAddress = "1.2.3.4",
            RemotePort = 443,
            Protocol = ConnectionProtocol.TCP
        };
        var json = JsonSerializer.Serialize<PipeMessage>(msg, Options);
        var result = JsonSerializer.Deserialize<PipeMessage>(json, Options);
        var req = Assert.IsType<ConnectionRequest>(result);
        Assert.Equal(42, req.AttemptId);
        Assert.Equal(1234, req.Pid);
        Assert.Equal("wget.exe", req.ProcessName);
        Assert.Equal(ConnectionProtocol.TCP, req.Protocol);
    }

    [Fact]
    public void DecisionResponse_RoundTrips()
    {
        var msg = new DecisionResponse { AttemptId = 42, Action = RuleAction.Allow, Remember = true };
        var json = JsonSerializer.Serialize<PipeMessage>(msg, Options);
        var result = JsonSerializer.Deserialize<PipeMessage>(json, Options);
        var resp = Assert.IsType<DecisionResponse>(result);
        Assert.Equal(RuleAction.Allow, resp.Action);
        Assert.True(resp.Remember);
    }

    [Fact]
    public void GetRulesRequest_RoundTrips()
    {
        var msg = new GetRulesRequest();
        var json = JsonSerializer.Serialize<PipeMessage>(msg, Options);
        var result = JsonSerializer.Deserialize<PipeMessage>(json, Options);
        Assert.IsType<GetRulesRequest>(result);
    }

    [Fact]
    public void RulesSnapshot_RoundTrips()
    {
        var msg = new RulesSnapshot
        {
            Rules = [new RuleDto(1, @"C:\app.exe", RuleAction.Allow, DateTime.UtcNow, DateTime.UtcNow)],
            UnansweredAttempts = [new AttemptDto(2, @"C:\b.exe", "b.exe", "1.2.3.4", 80, ConnectionProtocol.TCP, DateTime.UtcNow)]
        };
        var json = JsonSerializer.Serialize<PipeMessage>(msg, Options);
        var result = JsonSerializer.Deserialize<PipeMessage>(json, Options);
        var snap = Assert.IsType<RulesSnapshot>(result);
        Assert.Single(snap.Rules);
        Assert.Equal(RuleAction.Allow, snap.Rules[0].Action);
        Assert.Single(snap.UnansweredAttempts);
        Assert.Equal(ConnectionProtocol.TCP, snap.UnansweredAttempts[0].Protocol);
    }

    [Fact]
    public void StatusUpdate_RoundTrips()
    {
        var msg = new StatusUpdate { State = ServiceState.Active };
        var json = JsonSerializer.Serialize<PipeMessage>(msg, Options);
        var result = JsonSerializer.Deserialize<PipeMessage>(json, Options);
        var su = Assert.IsType<StatusUpdate>(result);
        Assert.Equal(ServiceState.Active, su.State);
    }

    [Fact]
    public void AllMutationMessages_RoundTrip()
    {
        PipeMessage[] messages =
        [
            new AddRuleRequest { ProcessPath = @"C:\app.exe", Action = RuleAction.Block },
            new UpdateRuleRequest { RuleId = 5, Action = RuleAction.Allow },
            new DeleteRuleRequest { RuleId = 5 },
            new ResolveAttemptRequest { AttemptId = 3, Action = RuleAction.Allow, Remember = true }
        ];
        foreach (var msg in messages)
        {
            var json = JsonSerializer.Serialize<PipeMessage>(msg, Options);
            var result = JsonSerializer.Deserialize<PipeMessage>(json, Options);
            Assert.Equal(msg.GetType(), result!.GetType());
        }
    }

    [Fact]
    public void TypeDiscriminator_IsPresent_InJson()
    {
        var msg = new ConnectionRequest { AttemptId = 1, Pid = 1, ProcessName = "a.exe", ProcessPath = @"C:\a.exe", RemoteAddress = "1.2.3.4", RemotePort = 80, Protocol = ConnectionProtocol.TCP };
        var json = JsonSerializer.Serialize<PipeMessage>(msg, Options);
        Assert.Contains("\"type\"", json);
        Assert.Contains("\"ConnectionRequest\"", json);
    }

    [Fact]
    public void ConnectionRequest_WithNullIcon_RoundTrips()
    {
        var msg = new ConnectionRequest
        {
            AttemptId = 1, Pid = 1, ProcessName = "a.exe", ProcessPath = @"C:\a.exe",
            ProcessIcon = null, RemoteAddress = "1.2.3.4", RemotePort = 80, Protocol = ConnectionProtocol.TCP
        };
        var json = JsonSerializer.Serialize<PipeMessage>(msg, Options);
        var result = JsonSerializer.Deserialize<PipeMessage>(json, Options);
        var req = Assert.IsType<ConnectionRequest>(result);
        Assert.Null(req.ProcessIcon);
    }

    [Fact]
    public void RulesSnapshot_EmptyLists_RoundTrip()
    {
        var msg = new RulesSnapshot();
        var json = JsonSerializer.Serialize<PipeMessage>(msg, Options);
        var result = JsonSerializer.Deserialize<PipeMessage>(json, Options);
        var snap = Assert.IsType<RulesSnapshot>(result);
        Assert.Empty(snap.Rules);
        Assert.Empty(snap.UnansweredAttempts);
    }

    [Fact]
    public void StatusUpdate_AllStates_RoundTrip()
    {
        foreach (var state in Enum.GetValues<ServiceState>())
        {
            var msg = new StatusUpdate { State = state };
            var json = JsonSerializer.Serialize<PipeMessage>(msg, Options);
            var result = JsonSerializer.Deserialize<PipeMessage>(json, Options);
            Assert.Equal(state, Assert.IsType<StatusUpdate>(result).State);
        }
    }

    [Fact]
    public void MutationMessages_PreserveFieldValues()
    {
        var add = new AddRuleRequest { ProcessPath = @"C:\app.exe", Action = RuleAction.Block };
        var addJson = JsonSerializer.Serialize<PipeMessage>(add, Options);
        var addResult = Assert.IsType<AddRuleRequest>(JsonSerializer.Deserialize<PipeMessage>(addJson, Options)!);
        Assert.Equal(@"C:\app.exe", addResult.ProcessPath);
        Assert.Equal(RuleAction.Block, addResult.Action);

        var update = new UpdateRuleRequest { RuleId = 7, Action = RuleAction.Allow };
        var updateJson = JsonSerializer.Serialize<PipeMessage>(update, Options);
        var updateResult = Assert.IsType<UpdateRuleRequest>(JsonSerializer.Deserialize<PipeMessage>(updateJson, Options)!);
        Assert.Equal(7, updateResult.RuleId);
        Assert.Equal(RuleAction.Allow, updateResult.Action);

        var resolve = new ResolveAttemptRequest { AttemptId = 3, Action = RuleAction.Allow, Remember = false };
        var resolveJson = JsonSerializer.Serialize<PipeMessage>(resolve, Options);
        var resolveResult = Assert.IsType<ResolveAttemptRequest>(JsonSerializer.Deserialize<PipeMessage>(resolveJson, Options)!);
        Assert.Equal(3, resolveResult.AttemptId);
        Assert.False(resolveResult.Remember);
    }

    [Fact]
    public void GetSettingsRequest_RoundTrips()
    {
        var msg = new GetSettingsRequest();
        var json = JsonSerializer.Serialize<PipeMessage>(msg, Options);
        var result = JsonSerializer.Deserialize<PipeMessage>(json, Options);
        Assert.IsType<GetSettingsRequest>(result);
        Assert.Contains("\"GetSettingsRequest\"", json);
    }

    [Fact]
    public void SettingsSnapshot_RoundTrips_WithDefaults()
    {
        var msg = new SettingsSnapshot();
        var json = JsonSerializer.Serialize<PipeMessage>(msg, Options);
        var result = JsonSerializer.Deserialize<PipeMessage>(json, Options);
        var snap = Assert.IsType<SettingsSnapshot>(result);
        Assert.Equal(AppLogLevel.Error, snap.LogLevel);
        Assert.Equal(BlockMode.Reject, snap.BlockMode);
        Assert.Equal("", snap.VpnExcludedPorts);
    }

    [Fact]
    public void SettingsSnapshot_RoundTrips_WithValues()
    {
        var msg = new SettingsSnapshot
        {
            LogLevel = AppLogLevel.Debug,
            BlockMode = BlockMode.Drop,
            VpnExcludedPorts = "500,4500"
        };
        var json = JsonSerializer.Serialize<PipeMessage>(msg, Options);
        var result = JsonSerializer.Deserialize<PipeMessage>(json, Options);
        var snap = Assert.IsType<SettingsSnapshot>(result);
        Assert.Equal(AppLogLevel.Debug, snap.LogLevel);
        Assert.Equal(BlockMode.Drop, snap.BlockMode);
        Assert.Equal("500,4500", snap.VpnExcludedPorts);
    }

    [Fact]
    public void UpdateLogLevelRequest_RoundTrips()
    {
        var msg = new UpdateLogLevelRequest { LogLevel = AppLogLevel.Verbose };
        var json = JsonSerializer.Serialize<PipeMessage>(msg, Options);
        var result = JsonSerializer.Deserialize<PipeMessage>(json, Options);
        var req = Assert.IsType<UpdateLogLevelRequest>(result);
        Assert.Equal(AppLogLevel.Verbose, req.LogLevel);
    }

    [Fact]
    public void UpdateBlockModeRequest_RoundTrips()
    {
        var msg = new UpdateBlockModeRequest { BlockMode = BlockMode.Drop };
        var json = JsonSerializer.Serialize<PipeMessage>(msg, Options);
        var result = JsonSerializer.Deserialize<PipeMessage>(json, Options);
        var req = Assert.IsType<UpdateBlockModeRequest>(result);
        Assert.Equal(BlockMode.Drop, req.BlockMode);
    }

    [Fact]
    public void UpdateVpnPortsRequest_RoundTrips()
    {
        var msg = new UpdateVpnPortsRequest { VpnExcludedPorts = "51820" };
        var json = JsonSerializer.Serialize<PipeMessage>(msg, Options);
        var result = JsonSerializer.Deserialize<PipeMessage>(json, Options);
        var req = Assert.IsType<UpdateVpnPortsRequest>(result);
        Assert.Equal("51820", req.VpnExcludedPorts);
    }

    [Fact]
    public void DismissPopupRequest_RoundTrips()
    {
        var msg = new DismissPopupRequest { AttemptId = 7 };
        var json = JsonSerializer.Serialize<PipeMessage>(msg, Options);
        Assert.Contains("\"type\":\"DismissPopupRequest\"", json);
        var result = JsonSerializer.Deserialize<PipeMessage>(json, Options);
        var req = Assert.IsType<DismissPopupRequest>(result);
        Assert.Equal(7, req.AttemptId);
    }
}
