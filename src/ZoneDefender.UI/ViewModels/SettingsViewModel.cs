using CommunityToolkit.Mvvm.ComponentModel;
using Serilog.Core;
using Serilog.Events;
using ZoneDefender.Core.IPC;
using ZoneDefender.Core.Models;
using ZoneDefender.UI.Pipe;
using ZoneDefender.UI.Services;

namespace ZoneDefender.UI.ViewModels;

public enum AppTheme { Light, Dark }
public enum VpnPreset { None, IKEv2, WireGuard, OpenVPN, Custom }

public partial class SettingsViewModel : ObservableObject
{
    private readonly PipeClient _pipe;
    private readonly LoggingLevelSwitch _levelSwitch;
    private bool _applyingSnapshot;

    public AppLogLevel[] LogLevelOptions { get; } =
        [AppLogLevel.Error, AppLogLevel.Info, AppLogLevel.Debug, AppLogLevel.Verbose];

    public BlockMode[] BlockModeOptions { get; } = [BlockMode.Reject, BlockMode.Drop];

    [ObservableProperty]
    private AppTheme _theme = AppTheme.Light;

    [ObservableProperty]
    private AppLogLevel _logLevel = AppLogLevel.Error;

    [ObservableProperty]
    private BlockMode _blockMode = BlockMode.Reject;

    [ObservableProperty]
    private bool _blockIcmpOutbound = false;

    [ObservableProperty]
    private bool _blockLoopbackTraffic = false;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomVpn))]
    private VpnPreset _vpnPreset = VpnPreset.None;

    [ObservableProperty]
    private string _customPorts = "";

    public bool IsCustomVpn => VpnPreset == VpnPreset.Custom;

    public SettingsViewModel(PipeClient pipe, LoggingLevelSwitch levelSwitch)
    {
        _pipe = pipe;
        _levelSwitch = levelSwitch;
        _theme = UiPreferences.Load().Theme; // init backing field directly — no side effects
    }

    /// <summary>Populate from a SettingsSnapshot received from the service. Does not send an update.</summary>
    public void ApplySnapshot(SettingsSnapshot snap)
    {
        _applyingSnapshot = true;
        try
        {
            LogLevel = snap.LogLevel;
            _levelSwitch.MinimumLevel = MapLevel(snap.LogLevel);
            BlockMode = snap.BlockMode;
            BlockIcmpOutbound = snap.BlockIcmpOutbound;
        BlockLoopbackTraffic = snap.BlockLoopbackTraffic;
            VpnPreset = snap.VpnExcludedPorts switch
            {
                ""        => VpnPreset.None,
                "500,4500" => VpnPreset.IKEv2,
                "51820"   => VpnPreset.WireGuard,
                "1194"    => VpnPreset.OpenVPN,
                _         => VpnPreset.Custom
            };
            if (VpnPreset == VpnPreset.Custom)
                CustomPorts = snap.VpnExcludedPorts;
        }
        finally
        {
            _applyingSnapshot = false;
        }
    }

    partial void OnThemeChanged(AppTheme value)
    {
        ThemeManager.Apply(value);
        UiPreferences.Save(new UiPrefs(value));
    }

    partial void OnLogLevelChanged(AppLogLevel value)
    {
        if (_applyingSnapshot) return;
        _pipe.Send(new UpdateLogLevelRequest { LogLevel = value });
        _levelSwitch.MinimumLevel = MapLevel(value);
    }

    partial void OnBlockModeChanged(BlockMode value)
    {
        if (_applyingSnapshot) return;
        _pipe.Send(new UpdateBlockModeRequest { BlockMode = value });
    }

    partial void OnBlockIcmpOutboundChanged(bool value)
    {
        if (_applyingSnapshot) return;
        _pipe.Send(new UpdateIcmpBlockRequest { BlockIcmpOutbound = value });
    }

    partial void OnBlockLoopbackTrafficChanged(bool value)
    {
        if (_applyingSnapshot) return;
        _pipe.Send(new UpdateLoopbackBlockRequest { BlockLoopbackTraffic = value });
    }

    partial void OnVpnPresetChanged(VpnPreset value)
    {
        if (_applyingSnapshot) return;
        var ports = ResolvePresetPorts(value);
        if (ports != null)
            _pipe.Send(new UpdateVpnPortsRequest { VpnExcludedPorts = ports });
        // Custom: wait for valid CustomPorts before sending
    }

    partial void OnCustomPortsChanged(string value)
    {
        if (_applyingSnapshot || VpnPreset != VpnPreset.Custom) return;
        if (IsValidPorts(value))
            _pipe.Send(new UpdateVpnPortsRequest { VpnExcludedPorts = value });
    }

    private string? ResolvePresetPorts(VpnPreset preset) => preset switch
    {
        VpnPreset.None      => "",
        VpnPreset.IKEv2     => "500,4500",
        VpnPreset.WireGuard => "51820",
        VpnPreset.OpenVPN   => "1194",
        VpnPreset.Custom    => null, // sent via OnCustomPortsChanged instead
        _                   => ""
    };

    public static bool IsValidPorts(string ports)
    {
        if (string.IsNullOrWhiteSpace(ports)) return false;
        foreach (var part in ports.Split(','))
            if (!int.TryParse(part.Trim(), out var p) || p is < 1 or > 65535)
                return false;
        return true;
    }

    private static LogEventLevel MapLevel(AppLogLevel level) => level switch
    {
        AppLogLevel.Info    => LogEventLevel.Information,
        AppLogLevel.Debug   => LogEventLevel.Debug,
        AppLogLevel.Verbose => LogEventLevel.Verbose,
        _                   => LogEventLevel.Error
    };
}
