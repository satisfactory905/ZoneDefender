using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog.Core;
using ZoneDefender.Core.IPC;
using ZoneDefender.UI.Pipe;
using ZoneDefender.UI.Properties;

namespace ZoneDefender.UI.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly PipeClient _pipe;
    private readonly LoggingLevelSwitch _levelSwitch;
    [ObservableProperty] private string _serviceStatus = Strings.StatusConnecting;
    [ObservableProperty] private string _trayIconPath = "Assets/tray.ico";

    public event Action<ConnectionRequest>? ConnectionRequestReceived;
    public event Action<RulesSnapshot>? SnapshotReceived;
    public event Action<SettingsSnapshot>? SettingsSnapshotReceived;

    public MainViewModel(PipeClient pipe, LoggingLevelSwitch levelSwitch)
    {
        _pipe = pipe;
        _levelSwitch = levelSwitch;
        _pipe.OnMessageReceived += HandleMessage;
    }

    private void HandleMessage(PipeMessage msg)
    {
        App.Current.Dispatcher.Invoke(() =>
        {
            switch (msg)
            {
                case StatusUpdate s:
                    ServiceStatus = s.State.ToString();
                    TrayIconPath = "Assets/tray.ico";
                    break;
                case ConnectionRequest r:
                    ConnectionRequestReceived?.Invoke(r);
                    break;
                case RulesSnapshot snap:
                    SnapshotReceived?.Invoke(snap);
                    break;
                case SettingsSnapshot s:
                    SettingsSnapshotReceived?.Invoke(s);
                    break;
            }
        });
    }

    private Views.RulesManagerWindow? _rulesManager;

    [RelayCommand]
    public void OpenRulesManager()
    {
        if (_rulesManager is not null)
        {
            _rulesManager.Activate();
            return;
        }
        _rulesManager = new Views.RulesManagerWindow(_pipe, _levelSwitch);
        _rulesManager.Closed += (_, _) => _rulesManager = null;
        _rulesManager.Show();
    }

    [RelayCommand]
    public void Disable() => _pipe.Send(new StatusUpdate { State = ServiceState.Disabled });

    public void Send(PipeMessage msg) => _pipe.Send(msg);
}
