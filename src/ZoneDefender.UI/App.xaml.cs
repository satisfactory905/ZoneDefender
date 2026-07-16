using System.Globalization;
using System.ServiceProcess;
using System.Windows;
using Hardcodet.Wpf.TaskbarNotification;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using ZoneDefender.Core.IPC;
using ZoneDefender.Core.Models;
using ZoneDefender.UI.Pipe;
using ZoneDefender.UI.Services;
using ZoneDefender.UI.ViewModels;
using ZoneDefender.UI.Views;

namespace ZoneDefender.UI;

public partial class App : Application
{
    internal static FlowDirection CultureFlowDirection =>
        CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft
            ? FlowDirection.RightToLeft
            : FlowDirection.LeftToRight;

    private static Mutex? _instanceMutex;

    private TaskbarIcon? _tray;
    private PipeClient? _pipe;
    private MainViewModel? _vm;
    private CancellationTokenSource _cts = new();
    private LoggingLevelSwitch? _levelSwitch;

    private readonly DismissedStore _dismissedStore = new();
    private bool _vpnDetectionDone;

    protected override void OnStartup(StartupEventArgs e)
    {
        _instanceMutex = new Mutex(true, @"Global\ZoneDefenderUI", out bool createdNew);
        if (!createdNew)
        {
            _instanceMutex.Dispose();
            Shutdown();
            return;
        }

        _levelSwitch = new LoggingLevelSwitch(LogEventLevel.Error);
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.ControlledBy(_levelSwitch)
            .WriteTo.File(@"C:\ProgramData\ZoneDefender\logs\ui-.log",
                rollingInterval: Serilog.RollingInterval.Day)
            .CreateLogger();

        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        ThemeManager.Apply(UiPreferences.Load().Theme);

        _pipe = new PipeClient();
        _vm = new MainViewModel(_pipe, _levelSwitch);
        _vm.ConnectionRequestReceived += ShowPopup;
        _vm.SnapshotReceived += OnFirstSnapshot;
        _vm.SettingsSnapshotReceived += OnSettingsSnapshot;

        _tray = (TaskbarIcon)FindResource("TrayIcon");
        _tray.DataContext = _vm;

        StartServiceIfNeeded();
        Task.Run(() => _pipe.ConnectAsync(_cts.Token));

        if (Environment.GetCommandLineArgs().Contains("--open-rules-manager"))
            _vm.OpenRulesManager();
    }

    // --- Popup queue (connection popups + VPN detection dialogs) ---

    private readonly Queue<ConnectionRequest> _popupQueue = new();
    private readonly Queue<DetectedVpn> _vpnDialogQueue = new();
    private Window? _currentPopup;

    private void ShowPopup(ConnectionRequest request)
    {
        Dispatcher.Invoke(() =>
        {
            _popupQueue.Enqueue(request);
            if (_currentPopup is null) ShowNextPopup();
        });
    }

    private void ShowNextPopup()
    {
        // Connection popups take priority
        if (_popupQueue.TryDequeue(out var request))
        {
            var popup = new ConnectionPopup(request, _vm!);
            _currentPopup = popup;
            popup.Closed += (_, _) => ShowNextPopup();
            popup.Show();
            return;
        }

        // VPN detection dialogs show after all connection popups are done
        if (_vpnDialogQueue.TryDequeue(out var vpn))
        {
            var dialog = new VpnDetectedDialog(vpn);
            _currentPopup = dialog;
            dialog.Closed += (_, _) =>
            {
                if (dialog.Accepted)
                {
                    _vm!.Send(new UpdateVpnPortsRequest
                    {
                        VpnExcludedPorts = ResolvePresetPorts(vpn.SuggestedPreset)
                    });
                    Log.Information("VPN detection: applied {Preset} preset for {Vpn}",
                        vpn.SuggestedPreset, vpn.DisplayName);
                }
                _dismissedStore.Dismiss($"vpn-prompt:{vpn.Key}");
                ShowNextPopup();
            };
            dialog.Show();
            return;
        }

        _currentPopup = null;
    }

    public void DismissVpnDialogIfActive()
    {
        Dispatcher.Invoke(() =>
        {
            _vpnDialogQueue.Clear();
            if (_currentPopup is VpnDetectedDialog)
                _currentPopup.Close();
        });
    }

    public void DismissMatchingPopups(IReadOnlyDictionary<string, RuleAction> imported)
    {
        Dispatcher.Invoke(() =>
        {
            var remaining = new Queue<ConnectionRequest>();
            foreach (var req in _popupQueue)
            {
                if (imported.TryGetValue(req.ProcessPath, out var action))
                    _vm!.Send(new DecisionResponse { AttemptId = req.AttemptId, Action = action, Remember = false });
                else
                    remaining.Enqueue(req);
            }
            _popupQueue.Clear();
            foreach (var r in remaining) _popupQueue.Enqueue(r);

            if (_currentPopup is ConnectionPopup currentConn &&
                imported.TryGetValue(currentConn.Request.ProcessPath, out var currentAction))
            {
                _vm!.Send(new DecisionResponse { AttemptId = currentConn.Request.AttemptId, Action = currentAction, Remember = false });
                _currentPopup.Close();
            }
        });
    }

    // --- VPN detection ---

    private void OnFirstSnapshot(RulesSnapshot _)
    {
        // Only trigger detection once per launch, on the first snapshot (= service connected)
        if (_vpnDetectionDone) return;
        _pipe!.Send(new GetSettingsRequest());
    }

    private void OnSettingsSnapshot(SettingsSnapshot snap)
    {
        if (_vpnDetectionDone) return;
        _vpnDetectionDone = true;

        // Only prompt if VPN compat is not already configured
        if (snap.VpnExcludedPorts != "") return;

        Task.Run(() =>
        {
            var detected = VpnDetector.Detect();
            Dispatcher.Invoke(() =>
            {
                foreach (var vpn in detected)
                {
                    if (!_dismissedStore.HasDismissed($"vpn-prompt:{vpn.Key}"))
                        _vpnDialogQueue.Enqueue(vpn);
                }

                if (_vpnDialogQueue.Count > 0 && _currentPopup is null)
                    ShowNextPopup();
            });
        });
    }

    private static string ResolvePresetPorts(VpnPreset preset) => preset switch
    {
        VpnPreset.IKEv2     => "500,4500",
        VpnPreset.WireGuard => "51820",
        VpnPreset.OpenVPN   => "1194",
        _                   => ""
    };

    // --- Service management ---

    private static void StartServiceIfNeeded()
    {
        try
        {
            using var svc = new ServiceController("ZoneDefender");
            var status = svc.Status;
            if (status != ServiceControllerStatus.Running && status != ServiceControllerStatus.StartPending)
            {
                svc.Start();
                Log.Information("Started ZoneDefender service");
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not start ZoneDefender service");
        }
    }

    private void Exit_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        _pipe?.Send(new ShutdownRequest());
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _cts.Cancel();
        _tray?.Dispose();
        if (_instanceMutex is not null)
        {
            _instanceMutex.ReleaseMutex();
            _instanceMutex.Dispose();
        }
        base.OnExit(e);
    }
}
