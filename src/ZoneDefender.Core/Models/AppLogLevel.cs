namespace ZoneDefender.Core.Models;

/// <summary>User-facing log verbosity setting. Maps to Serilog.Events.LogEventLevel in service/UI.</summary>
public enum AppLogLevel { Error, Info, Debug, Verbose }
