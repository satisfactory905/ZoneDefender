using Serilog.Core;
using Serilog.Events;
using ZoneDefender.Core.Models;
using ZoneDefender.Service.Settings;

namespace ZoneDefender.Service.Tests.Settings;

public class SettingsServiceTests : IDisposable
{
    private readonly string _path;
    private readonly LoggingLevelSwitch _switch;

    public SettingsServiceTests()
    {
        _path = Path.Combine(Path.GetTempPath(), $"zd-test-settings-{Guid.NewGuid()}.json");
        _switch = new LoggingLevelSwitch();
    }

    public void Dispose()
    {
        if (File.Exists(_path)) File.Delete(_path);
    }

    private SettingsService Make() => new(_switch, _path);

    [Fact]
    public void Constructor_CreatesDefaultFile_WhenMissing()
    {
        Make();
        Assert.True(File.Exists(_path));
        var json = File.ReadAllText(_path);
        Assert.Contains("\"LogLevel\"", json);
    }

    [Fact]
    public void Constructor_DefaultLogLevel_IsError()
    {
        var svc = Make();
        Assert.Equal(AppLogLevel.Error, svc.LogLevel);
        Assert.Equal(LogEventLevel.Error, _switch.MinimumLevel);
    }

    [Fact]
    public void Constructor_DefaultBlockMode_IsReject()
    {
        var svc = Make();
        Assert.Equal(BlockMode.Reject, svc.BlockMode);
    }

    [Fact]
    public void Constructor_DefaultVpnPorts_IsEmpty()
    {
        var svc = Make();
        Assert.Equal("", svc.VpnExcludedPorts);
    }

    [Fact]
    public void ApplyLogLevel_UpdatesPropertyAndSwitch()
    {
        var svc = Make();
        svc.ApplyLogLevel(AppLogLevel.Debug);
        Assert.Equal(AppLogLevel.Debug, svc.LogLevel);
        Assert.Equal(LogEventLevel.Debug, _switch.MinimumLevel);
    }

    [Fact]
    public void ApplyLogLevel_Verbose_MapsToVerbose()
    {
        var svc = Make();
        svc.ApplyLogLevel(AppLogLevel.Verbose);
        Assert.Equal(LogEventLevel.Verbose, _switch.MinimumLevel);
    }

    [Fact]
    public void ApplyLogLevel_Info_MapsToInformation()
    {
        var svc = Make();
        svc.ApplyLogLevel(AppLogLevel.Info);
        Assert.Equal(LogEventLevel.Information, _switch.MinimumLevel);
    }

    [Fact]
    public void ApplyLogLevel_PersistsToFile()
    {
        var svc = Make();
        svc.ApplyLogLevel(AppLogLevel.Verbose);
        var svc2 = new SettingsService(_switch, _path);
        Assert.Equal(AppLogLevel.Verbose, svc2.LogLevel);
    }

    [Fact]
    public void GetSnapshot_ReturnsCurrentValues()
    {
        var svc = Make();
        svc.ApplyLogLevel(AppLogLevel.Info);
        var snap = svc.GetSnapshot();
        Assert.Equal(AppLogLevel.Info, snap.LogLevel);
        Assert.Equal(BlockMode.Reject, snap.BlockMode);
        Assert.Equal("", snap.VpnExcludedPorts);
    }

    [Fact]
    public void Constructor_BadJson_UsesDefaults_AndOverwrites()
    {
        File.WriteAllText(_path, "{ not valid json }}}");
        var svc = Make();
        Assert.Equal(AppLogLevel.Error, svc.LogLevel);
        var json = File.ReadAllText(_path);
        Assert.Contains("\"LogLevel\"", json);
    }
}
