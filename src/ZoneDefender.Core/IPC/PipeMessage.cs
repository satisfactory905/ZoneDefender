using System.Text.Json;
using System.Text.Json.Serialization;

namespace ZoneDefender.Core.IPC;

// Discriminator values must match the class name exactly. Do not abbreviate.
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(ConnectionRequest), "ConnectionRequest")]
[JsonDerivedType(typeof(DecisionResponse), "DecisionResponse")]
[JsonDerivedType(typeof(GetRulesRequest), "GetRulesRequest")]
[JsonDerivedType(typeof(ShutdownRequest), "ShutdownRequest")]
[JsonDerivedType(typeof(RulesSnapshot), "RulesSnapshot")]
[JsonDerivedType(typeof(StatusUpdate), "StatusUpdate")]
[JsonDerivedType(typeof(AddRuleRequest),        "AddRuleRequest")]
[JsonDerivedType(typeof(UpdateRuleRequest),      "UpdateRuleRequest")]
[JsonDerivedType(typeof(DeleteRuleRequest),      "DeleteRuleRequest")]
[JsonDerivedType(typeof(ResolveAttemptRequest),  "ResolveAttemptRequest")]
[JsonDerivedType(typeof(DismissPopupRequest),    "DismissPopupRequest")]
[JsonDerivedType(typeof(GetSettingsRequest),    "GetSettingsRequest")]
[JsonDerivedType(typeof(SettingsSnapshot),      "SettingsSnapshot")]
[JsonDerivedType(typeof(UpdateLogLevelRequest), "UpdateLogLevelRequest")]
[JsonDerivedType(typeof(UpdateBlockModeRequest),"UpdateBlockModeRequest")]
[JsonDerivedType(typeof(UpdateVpnPortsRequest), "UpdateVpnPortsRequest")]
[JsonDerivedType(typeof(UpdateIcmpBlockRequest),     "UpdateIcmpBlockRequest")]
[JsonDerivedType(typeof(UpdateLoopbackBlockRequest),"UpdateLoopbackBlockRequest")]
public abstract class PipeMessage
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };
}
