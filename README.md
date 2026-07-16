# ZoneDefender

ZoneDefender is a personal outbound firewall for Windows. When a program tries to make a network connection, ZoneDefender checks it against your saved rules. If no rule exists for that program, the connection is held and you are asked whether to allow or block it. Your decision can be saved as a permanent per-program rule. The default policy is to block programs that have no rule until you decide.

## Status

This is a personal project. It is provided as is, without warranty. See the license for details.

## Features

- Per-program allow and block rules, stored locally.
- A prompt for any program that has no rule yet, showing the program name, full path, remote address, and protocol.
- Coverage of TCP, UDP, and ICMP over both IPv4 and IPv6.
- Evaluation of both outbound and inbound connections.
- Optional settings: block outbound ICMP, apply rules to loopback traffic, and choose whether blocked connections are dropped or actively rejected.
- VPN compatibility presets for IKEv2, WireGuard, and OpenVPN, plus custom UDP ports, so a VPN tunnel keeps working while ZoneDefender is active.
- Detection of installed VPN software on first run, with an offer to apply a matching preset.
- Import and export of rules and settings as a single JSON file.
- Light and dark themes.
- Localization into many languages, including right-to-left layouts.
- Keyboard navigation with screen reader support.

## Architecture

ZoneDefender has three parts:

- Core: a shared library with the data models, the local database layer, the IPC message contracts, and the packet-capture interop.
- Service: a Windows service that runs in the background, inspects network traffic, evaluates rules, and owns the local database.
- UI: a WPF tray application that runs as the logged-in user and provides the prompts and the rules manager.

The service and the UI communicate over a local named pipe. The service starts at boot, and the UI connects to it when you log in. Packet capture uses the WinDivert driver, which is included in the repository under the service project.

## Data locations

All data stays on the local machine. There are no accounts, no telemetry, and no cloud services.

| Data | Path |
|------|------|
| Rules database | `C:\ProgramData\ZoneDefender\rules.db` |
| Settings | `C:\ProgramData\ZoneDefender\settings.json` |
| Service logs | `C:\ProgramData\ZoneDefender\logs\` |
| UI logs | `%AppData%\ZoneDefender\logs\` |

## Requirements

- Windows 10 or Windows 11, 64-bit.
- .NET 10 Desktop Runtime to run the application.
- .NET 10 SDK and Inno Setup 6 to build from source.

## Installation

Download `ZoneDefenderSetup.exe` from the [Releases](../../releases) page and run it, or build it from source (see below). The installer requires administrator rights. It registers the background service, sets the tray application to start at login, and creates a Start Menu shortcut.

## Building from source

Publish the service and the UI, then compile the installer:

```
dotnet publish src/ZoneDefender.Service/ZoneDefender.Service.csproj -c Release -r win-x64 --self-contained false -o installer/publish/service
dotnet publish src/ZoneDefender.UI/ZoneDefender.UI.csproj -c Release -r win-x64 --self-contained false -o installer/publish/ui
"C:\Program Files (x86)\Inno Setup 6\ISCC.exe" installer/setup.iss
```

The installer is written to `installer/output/ZoneDefenderSetup.exe`.

## Running the tests

```
dotnet test
```

## License

ZoneDefender is licensed under the GNU General Public License v3.0. See the [LICENSE](LICENSE) file for the full text.
