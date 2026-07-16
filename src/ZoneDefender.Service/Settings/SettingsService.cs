using System.Text.Json;
using System.Text.Json.Serialization;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using ZoneDefender.Core.IPC;
using ZoneDefender.Core.Models;

namespace ZoneDefender.Service.Settings;

public class SettingsService
{
    private static readonly string DefaultPath = @"C:\ProgramData\ZoneDefender\settings.json";
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _path;
    private readonly LoggingLevelSwitch _levelSwitch;

    public AppLogLevel LogLevel { get; private set; } = AppLogLevel.Error;
    public volatile BlockMode BlockMode = BlockMode.Reject;
    public string VpnExcludedPorts { get; private set; } = "";
    public volatile bool BlockIcmpOutbound = false;
    public volatile bool BlockLoopbackTraffic = false;

    public SettingsService(LoggingLevelSwitch levelSwitch, string? settingsPath = null)
    {
        _levelSwitch = levelSwitch;
        _path = settingsPath ?? DefaultPath;
        Load();
    }

    public SettingsSnapshot GetSnapshot() => new()
    {
        LogLevel = LogLevel,
        BlockMode = BlockMode,
        VpnExcludedPorts = VpnExcludedPorts,
        BlockIcmpOutbound = BlockIcmpOutbound,
        BlockLoopbackTraffic = BlockLoopbackTraffic
    };

    public void ApplyLogLevel(AppLogLevel level)
    {
        LogLevel = level;
        _levelSwitch.MinimumLevel = MapSerilogLevel(level);
        Save();
    }

    public void ApplyBlockMode(BlockMode mode)
    {
        BlockMode = mode;
        Save();
    }

    public void ApplyVpnPorts(string ports)
    {
        VpnExcludedPorts = ports;
        Save();
    }

    public void ApplyIcmpBlock(bool block)
    {
        BlockIcmpOutbound = block;
        Save();
    }

    public void ApplyLoopbackBlock(bool block)
    {
        BlockLoopbackTraffic = block;
        Save();
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_path)) { Save(); }
            else
            {
                var json = File.ReadAllText(_path);
                var data = JsonSerializer.Deserialize<SettingsData>(json, JsonOpts);
                if (data is null) { Save(); }
                else
                {
                    LogLevel = data.LogLevel;
                    BlockMode = data.BlockMode;
                    VpnExcludedPorts = data.VpnExcludedPorts;
                    BlockIcmpOutbound = data.BlockIcmpOutbound;
                    BlockLoopbackTraffic = data.BlockLoopbackTraffic;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to read settings — using defaults");
            Save();
        }
        _levelSwitch.MinimumLevel = MapSerilogLevel(LogLevel);
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var data = new SettingsData
            {
                LogLevel = LogLevel,
                BlockMode = BlockMode,
                VpnExcludedPorts = VpnExcludedPorts,
                BlockIcmpOutbound = BlockIcmpOutbound,
                BlockLoopbackTraffic = BlockLoopbackTraffic
            };
            File.WriteAllText(_path, JsonSerializer.Serialize(data, JsonOpts));
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to write settings");
        }
    }

    internal static LogEventLevel MapSerilogLevel(AppLogLevel level) => level switch
    {
        AppLogLevel.Info    => LogEventLevel.Information,
        AppLogLevel.Debug   => LogEventLevel.Debug,
        AppLogLevel.Verbose => LogEventLevel.Verbose,
        _                   => LogEventLevel.Error
    };

    private class SettingsData
    {
        public int Version { get; init; } = 1;
        public AppLogLevel LogLevel { get; init; } = AppLogLevel.Error;
        public BlockMode BlockMode { get; init; } = BlockMode.Reject;
        public string VpnExcludedPorts { get; init; } = "";
        public bool BlockIcmpOutbound { get; init; } = false;
        public bool BlockLoopbackTraffic { get; init; } = false;
    }
}
