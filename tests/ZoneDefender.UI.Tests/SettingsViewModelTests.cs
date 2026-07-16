using Serilog.Core;
using Serilog.Events;
using ZoneDefender.Core.IPC;
using ZoneDefender.Core.Models;
using ZoneDefender.UI.Pipe;
using ZoneDefender.UI.ViewModels;

namespace ZoneDefender.UI.Tests;

public class SettingsViewModelTests
{
    private static SettingsViewModel MakeVm()
        => new(new PipeClient(), new LoggingLevelSwitch());

    [Fact]
    public void DefaultLogLevel_IsError()
    {
        var vm = MakeVm();
        Assert.Equal(AppLogLevel.Error, vm.LogLevel);
    }

    [Fact]
    public void LogLevelOptions_ContainsAllFourLevels()
    {
        var vm = MakeVm();
        Assert.Contains(AppLogLevel.Error, vm.LogLevelOptions);
        Assert.Contains(AppLogLevel.Info, vm.LogLevelOptions);
        Assert.Contains(AppLogLevel.Debug, vm.LogLevelOptions);
        Assert.Contains(AppLogLevel.Verbose, vm.LogLevelOptions);
        Assert.Equal(4, vm.LogLevelOptions.Length);
    }

    [Fact]
    public void ApplySnapshot_SetsLogLevel()
    {
        var vm = MakeVm();
        vm.ApplySnapshot(new SettingsSnapshot { LogLevel = AppLogLevel.Debug });
        Assert.Equal(AppLogLevel.Debug, vm.LogLevel);
    }

    [Fact]
    public void ApplySnapshot_UpdatesLevelSwitch_WithoutSendingMessage()
    {
        var pipe = new PipeClient();
        var sw = new LoggingLevelSwitch(LogEventLevel.Error);
        var vm = new SettingsViewModel(pipe, sw);
        vm.ApplySnapshot(new SettingsSnapshot { LogLevel = AppLogLevel.Info });
        Assert.Equal(LogEventLevel.Information, sw.MinimumLevel);
    }

    [Fact]
    public void SettingLogLevel_UpdatesLevelSwitch()
    {
        var pipe = new PipeClient();
        var sw = new LoggingLevelSwitch(LogEventLevel.Error);
        var vm = new SettingsViewModel(pipe, sw);
        vm.LogLevel = AppLogLevel.Verbose;
        Assert.Equal(LogEventLevel.Verbose, sw.MinimumLevel);
    }

    [Fact]
    public void SettingLogLevel_MapsInfo_ToInformation()
    {
        var pipe = new PipeClient();
        var sw = new LoggingLevelSwitch();
        var vm = new SettingsViewModel(pipe, sw);
        vm.LogLevel = AppLogLevel.Info;
        Assert.Equal(LogEventLevel.Information, sw.MinimumLevel);
    }

    [Fact]
    public void ApplySnapshot_SetsBlockMode()
    {
        var vm = MakeVm();
        vm.ApplySnapshot(new SettingsSnapshot { BlockMode = BlockMode.Drop });
        Assert.Equal(BlockMode.Drop, vm.BlockMode);
    }

    [Fact]
    public void BlockModeOptions_ContainsBothValues()
    {
        var vm = MakeVm();
        Assert.Contains(BlockMode.Reject, vm.BlockModeOptions);
        Assert.Contains(BlockMode.Drop, vm.BlockModeOptions);
        Assert.Equal(2, vm.BlockModeOptions.Length);
    }

    [Fact]
    public void ApplySnapshot_EmptyPorts_SetsPresetNone()
    {
        var vm = MakeVm();
        vm.ApplySnapshot(new SettingsSnapshot { VpnExcludedPorts = "" });
        Assert.Equal(VpnPreset.None, vm.VpnPreset);
    }

    [Fact]
    public void ApplySnapshot_IKEv2Ports_SetsPresetIKEv2()
    {
        var vm = MakeVm();
        vm.ApplySnapshot(new SettingsSnapshot { VpnExcludedPorts = "500,4500" });
        Assert.Equal(VpnPreset.IKEv2, vm.VpnPreset);
    }

    [Fact]
    public void ApplySnapshot_WireGuardPort_SetsPresetWireGuard()
    {
        var vm = MakeVm();
        vm.ApplySnapshot(new SettingsSnapshot { VpnExcludedPorts = "51820" });
        Assert.Equal(VpnPreset.WireGuard, vm.VpnPreset);
    }

    [Fact]
    public void ApplySnapshot_OpenVpnPort_SetsPresetOpenVpn()
    {
        var vm = MakeVm();
        vm.ApplySnapshot(new SettingsSnapshot { VpnExcludedPorts = "1194" });
        Assert.Equal(VpnPreset.OpenVPN, vm.VpnPreset);
    }

    [Fact]
    public void ApplySnapshot_UnknownPorts_SetsPresetCustom()
    {
        var vm = MakeVm();
        vm.ApplySnapshot(new SettingsSnapshot { VpnExcludedPorts = "443,1194" });
        Assert.Equal(VpnPreset.Custom, vm.VpnPreset);
        Assert.Equal("443,1194", vm.CustomPorts);
    }

    [Fact]
    public void IsCustomVpn_TrueOnlyForCustomPreset()
    {
        var vm = MakeVm();
        Assert.False(vm.IsCustomVpn);
        vm.ApplySnapshot(new SettingsSnapshot { VpnExcludedPorts = "443" });
        Assert.True(vm.IsCustomVpn);
    }

    [Fact]
    public void IsValidPorts_AcceptsValidInput()
    {
        Assert.True(SettingsViewModel.IsValidPorts("443"));
        Assert.True(SettingsViewModel.IsValidPorts("443,1194"));
        Assert.True(SettingsViewModel.IsValidPorts(" 443 , 1194 "));
    }

    [Fact]
    public void IsValidPorts_RejectsInvalidInput()
    {
        Assert.False(SettingsViewModel.IsValidPorts(""));
        Assert.False(SettingsViewModel.IsValidPorts("abc"));
        Assert.False(SettingsViewModel.IsValidPorts("443,abc"));
        Assert.False(SettingsViewModel.IsValidPorts("0"));
        Assert.False(SettingsViewModel.IsValidPorts("65536"));
    }
}
