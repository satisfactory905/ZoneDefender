using System.ServiceProcess;
using Microsoft.Win32;
using ZoneDefender.UI.ViewModels;

namespace ZoneDefender.UI.Services;

public record DetectedVpn(
    string Key,             // unique key for DismissedStore, e.g. "wireguard"
    string DisplayName,     // shown in dialog, e.g. "WireGuard"
    VpnPreset SuggestedPreset,
    string ProtocolNote);   // e.g. "WireGuard — UDP 51820"

public static class VpnDetector
{
    private static readonly (string ServiceName, DetectedVpn Vpn)[] ServiceMap =
    [
        ("WireGuard",      new("wireguard",  "WireGuard",   VpnPreset.WireGuard, "WireGuard — UDP 51820")),
        ("mullvad-daemon", new("mullvad",    "Mullvad VPN", VpnPreset.WireGuard, "WireGuard — UDP 51820")),
        ("OpenVPNService", new("openvpn",    "OpenVPN",     VpnPreset.OpenVPN,   "OpenVPN — UDP 1194")),
        ("NordVPN",        new("nordvpn",    "NordVPN",     VpnPreset.WireGuard, "WireGuard (NordLynx) — UDP 51820")),
        ("ProtonVPN",      new("protonvpn",  "ProtonVPN",   VpnPreset.WireGuard, "WireGuard — UDP 51820")),
        ("ExpressVpn",     new("expressvpn", "ExpressVPN",  VpnPreset.IKEv2,     "IKEv2 / IPSec — UDP 500, 4500")),
    ];

    private static readonly (string NameContains, DetectedVpn Vpn)[] RegistryMap =
    [
        ("WireGuard",  new("wireguard",  "WireGuard",   VpnPreset.WireGuard, "WireGuard — UDP 51820")),
        ("Mullvad",    new("mullvad",    "Mullvad VPN", VpnPreset.WireGuard, "WireGuard — UDP 51820")),
        ("OpenVPN",    new("openvpn",    "OpenVPN",     VpnPreset.OpenVPN,   "OpenVPN — UDP 1194")),
        ("NordVPN",    new("nordvpn",    "NordVPN",     VpnPreset.WireGuard, "WireGuard (NordLynx) — UDP 51820")),
        ("ProtonVPN",  new("protonvpn",  "ProtonVPN",   VpnPreset.WireGuard, "WireGuard — UDP 51820")),
        ("ExpressVPN", new("expressvpn", "ExpressVPN",  VpnPreset.IKEv2,     "IKEv2 / IPSec — UDP 500, 4500")),
    ];

    /// <summary>
    /// Returns deduplicated list of detected VPN software, checking services first then registry.
    /// Safe to call on a background thread. All exceptions are caught internally.
    /// </summary>
    public static IReadOnlyList<DetectedVpn> Detect()
    {
        var found = new Dictionary<string, DetectedVpn>(StringComparer.OrdinalIgnoreCase);
        DetectFromServices(found);
        DetectFromRegistry(found);
        return [.. found.Values];
    }

    private static void DetectFromServices(Dictionary<string, DetectedVpn> found)
    {
        try
        {
            var services = ServiceController.GetServices()
                .Select(s => s.ServiceName)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var (serviceName, vpn) in ServiceMap)
            {
                if (services.Any(s => s.StartsWith(serviceName, StringComparison.OrdinalIgnoreCase))
                    && !found.ContainsKey(vpn.Key))
                    found[vpn.Key] = vpn;
            }
        }
        catch { }
    }

    private static void DetectFromRegistry(Dictionary<string, DetectedVpn> found)
    {
        string[] roots =
        [
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
            @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",
        ];

        foreach (var root in roots)
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(root);
                if (key == null) continue;

                foreach (var subKeyName in key.GetSubKeyNames())
                {
                    try
                    {
                        using var sub = key.OpenSubKey(subKeyName);
                        var name = sub?.GetValue("DisplayName") as string;
                        if (name == null) continue;

                        foreach (var (contains, vpn) in RegistryMap)
                        {
                            if (name.Contains(contains, StringComparison.OrdinalIgnoreCase)
                                && !found.ContainsKey(vpn.Key))
                                found[vpn.Key] = vpn;
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }
    }
}
