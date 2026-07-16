using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Serilog.Core;
using ZoneDefender.Core.IPC;
using ZoneDefender.Core.Models;
using ZoneDefender.UI.Pipe;
using ZoneDefender.UI.Properties;

namespace ZoneDefender.UI.ViewModels;

public partial class RuleRow : ObservableObject
{
    public int Id { get; init; }
    public string ProcessPath { get; init; } = string.Empty;
    public string ProcessName => Path.GetFileName(ProcessPath);
    public bool IsAttempt { get; init; }
    public int? AttemptId { get; init; }

    // Note: changed from RuleAction to RuleAction? to allow null for pending attempt rows.
    [ObservableProperty] private RuleAction? _action;
    [ObservableProperty] private bool _isPendingResolution;

    // "Unanswered" for pending attempts; path-based for resolved rules.
    public string Category => IsAttempt ? Strings.CategoryUnanswered
        : ProcessPath.StartsWith(@"C:\Windows\", StringComparison.OrdinalIgnoreCase)
            ? Strings.CategorySystem : Strings.CategoryApplications;

    public int CategoryOrder => IsAttempt ? -1 : Category switch
    {
        var s when s == Strings.CategorySystem => int.MaxValue,
        _                                      => 0
    };
}

public partial class RulesManagerViewModel : ObservableObject
{
    private readonly PipeClient _pipe;
    public ObservableCollection<RuleRow> Rules { get; } = [];
    public RuleAction[] ActionOptions { get; } = [RuleAction.Allow, RuleAction.Block];
    public ListCollectionView RulesView { get; }
    public SettingsViewModel Settings { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRulesViewVisible))]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    private bool _isSettingsOpen;

    public bool IsRulesViewVisible => !IsSettingsOpen;

    public string WindowTitle => IsSettingsOpen
        ? Strings.TitleSettings
        : Strings.TitleRulesManager;

    [RelayCommand]
    private async Task OpenSettings()
    {
        IsSettingsOpen = true; // open immediately; values refresh below

        var tcs = new TaskCompletionSource<SettingsSnapshot>();

        void Handler(PipeMessage msg)
        {
            if (msg is SettingsSnapshot snap) tcs.TrySetResult(snap);
        }

        _pipe.OnMessageReceived += Handler;
        _pipe.Send(new GetSettingsRequest());

        try
        {
            var snap = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(2));
            App.Current.Dispatcher.Invoke(() => Settings.ApplySnapshot(snap));
        }
        catch (TimeoutException)
        {
            // Service didn't respond — settings remain at last-known values
        }
        finally
        {
            _pipe.OnMessageReceived -= Handler;
        }
    }

    [RelayCommand]
    private void CloseSettings() => IsSettingsOpen = false;

    private string _sortProperty = nameof(RuleRow.ProcessName);
    private ListSortDirection _sortDirection = ListSortDirection.Ascending;

    /// <summary>
    /// Applies a column sort, toggling direction if the same column is clicked again.
    /// Returns the direction applied so the view can update the column's sort glyph.
    /// </summary>
    public ListSortDirection ApplySort(string propertyName)
    {
        if (_sortProperty == propertyName)
            _sortDirection = _sortDirection == ListSortDirection.Ascending
                ? ListSortDirection.Descending
                : ListSortDirection.Ascending;
        else
        {
            _sortProperty = propertyName;
            _sortDirection = ListSortDirection.Ascending;
        }

        RulesView.SortDescriptions.Clear();
        RulesView.SortDescriptions.Add(new SortDescription(nameof(RuleRow.CategoryOrder), ListSortDirection.Ascending));
        RulesView.SortDescriptions.Add(new SortDescription(_sortProperty, _sortDirection));
        if (_sortProperty != nameof(RuleRow.ProcessName))
            RulesView.SortDescriptions.Add(new SortDescription(nameof(RuleRow.ProcessName), ListSortDirection.Ascending));

        return _sortDirection;
    }

    public RulesManagerViewModel(PipeClient pipe, LoggingLevelSwitch levelSwitch)
    {
        _pipe = pipe;
        Settings = new SettingsViewModel(pipe, levelSwitch);
        _pipe.OnMessageReceived += HandleMessage;
        _pipe.Send(new GetRulesRequest());
        RulesView = new ListCollectionView(Rules);
        RulesView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(RuleRow.Category)));
        RulesView.SortDescriptions.Add(new SortDescription(nameof(RuleRow.CategoryOrder), ListSortDirection.Ascending));
        RulesView.SortDescriptions.Add(new SortDescription(nameof(RuleRow.ProcessName), ListSortDirection.Ascending));
    }

    public bool IsUpdating { get; private set; }

    // Internal for unit testing — called by HandleMessage via Dispatcher.Invoke.
    internal void ApplySnapshot(RulesSnapshot snap)
    {
        IsUpdating = true;
        try
        {
            Rules.Clear();
            foreach (var r in snap.Rules)
                Rules.Add(new RuleRow { Id = r.Id, ProcessPath = r.ProcessPath, Action = r.Action });
            foreach (var a in snap.UnansweredAttempts)
                Rules.Add(new RuleRow
                {
                    IsAttempt   = true,
                    AttemptId   = a.Id,
                    ProcessPath = a.ProcessPath,
                    Action      = null
                });
        }
        finally
        {
            IsUpdating = false;
        }
    }

    private void HandleMessage(PipeMessage msg)
    {
        if (msg is StatusUpdate { State: ServiceState.Active })
        {
            _pipe.Send(new GetRulesRequest());
            return;
        }

        if (msg is not RulesSnapshot snap) return;
        App.Current.Dispatcher.Invoke(() => ApplySnapshot(snap));
    }

    [RelayCommand]
    public void DeleteRule(RuleRow rule)
    {
        if (rule.IsAttempt) return; // attempt rows cannot be deleted; Delete button is hidden in XAML
        _pipe.Send(new DeleteRuleRequest { RuleId = rule.Id });
        Rules.Remove(rule);
    }

    public void UpdateRuleAction(RuleRow rule)
    {
        _pipe.Send(new UpdateRuleRequest { RuleId = rule.Id, Action = rule.Action!.Value });
    }

    // Called from code-behind when the user picks Allow/Block on an attempt row.
    internal void ResolveAttempt(RuleRow row, RuleAction action)
    {
        row.IsPendingResolution = true;
        _pipe.Send(new ResolveAttemptRequest
        {
            AttemptId = row.AttemptId!.Value,
            Action    = action,
            Remember  = true
        });
        // Row stays in Rules until the service responds with a new RulesSnapshot.
    }

    [RelayCommand]
    public void AddRule()
    {
        var dlg = new OpenFileDialog { Filter = Strings.FilterExecutables, Title = Strings.DialogSelectProcess };
        if (dlg.ShowDialog() != true) return;
        var picker = new Views.AddRuleDialog(dlg.FileName);
        if (picker.ShowDialog() != true) return;
        _pipe.Send(new AddRuleRequest { ProcessPath = dlg.FileName, Action = picker.ChosenAction });
        _pipe.Send(new GetRulesRequest()); // refresh
    }

    [RelayCommand]
    public void ExportRules()
    {
        var dlg = new SaveFileDialog { Filter = Strings.FilterJson, FileName = Strings.DefaultExportFilename };
        if (dlg.ShowDialog() != true) return;

        var vpnPorts = Settings.VpnPreset switch
        {
            VpnPreset.None      => "",
            VpnPreset.IKEv2     => "500,4500",
            VpnPreset.WireGuard => "51820",
            VpnPreset.OpenVPN   => "1194",
            VpnPreset.Custom    => Settings.CustomPorts,
            _                   => ""
        };

        var export = new
        {
            version  = 1,
            rules    = Rules.Where(r => !r.IsAttempt)
                            .Select(r => new { r.ProcessPath, Action = r.Action!.ToString() })
                            .ToList(),
            settings = new
            {
                theme                = Settings.Theme.ToString(),
                logLevel             = Settings.LogLevel.ToString(),
                blockMode            = Settings.BlockMode.ToString(),
                blockIcmpOutbound    = Settings.BlockIcmpOutbound,
                blockLoopbackTraffic = Settings.BlockLoopbackTraffic,
                vpnExcludedPorts     = vpnPorts
            }
        };

        File.WriteAllText(dlg.FileName,
            JsonSerializer.Serialize(export, new JsonSerializerOptions { WriteIndented = true }));
    }

    [RelayCommand]
    public void ImportRules()
    {
        var dlg = new OpenFileDialog { Filter = Strings.FilterJson };
        if (dlg.ShowDialog() != true) return;
        var json = File.ReadAllText(dlg.FileName);

        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("version", out var versionEl) || versionEl.GetInt32() != 1)
        {
            MessageBox.Show("This file is not a valid ZoneDefender export (expected version 1).",
                "Import Failed", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var ruleList = doc.RootElement.TryGetProperty("rules", out var rulesEl)
            ? JsonSerializer.Deserialize<List<ImportedRule>>(rulesEl.GetRawText()) ?? []
            : [];
        ImportedSettings? importedSettings = null;
        if (doc.RootElement.TryGetProperty("settings", out var settingsEl))
            importedSettings = JsonSerializer.Deserialize<ImportedSettings>(
                settingsEl.GetRawText(),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        // Apply rules
        var decisions = new Dictionary<string, RuleAction>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in ruleList)
        {
            if (!Enum.TryParse<RuleAction>(r.Action, out var action)) continue;
            decisions[r.ProcessPath] = action;
            var existing = Rules.FirstOrDefault(x =>
                !x.IsAttempt &&
                x.ProcessPath.Equals(r.ProcessPath, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
                _pipe.Send(new UpdateRuleRequest { RuleId = existing.Id, Action = action });
            else
                _pipe.Send(new AddRuleRequest { ProcessPath = r.ProcessPath, Action = action });
        }
        (Application.Current as App)?.DismissMatchingPopups(decisions);
        _pipe.Send(new GetRulesRequest());

        // Apply settings (each setter triggers the existing change handler → pipe message)
        if (importedSettings is not null)
        {
            if (Enum.TryParse<AppTheme>(importedSettings.Theme, out var theme))
                Settings.Theme = theme;
            if (Enum.TryParse<AppLogLevel>(importedSettings.LogLevel, out var logLevel))
                Settings.LogLevel = logLevel;
            if (Enum.TryParse<BlockMode>(importedSettings.BlockMode, out var blockMode))
                Settings.BlockMode = blockMode;
            Settings.BlockIcmpOutbound = importedSettings.BlockIcmpOutbound;
            Settings.BlockLoopbackTraffic = importedSettings.BlockLoopbackTraffic;
            var vpnPreset = importedSettings.VpnExcludedPorts switch
            {
                ""         => (VpnPreset?)VpnPreset.None,
                "500,4500" => VpnPreset.IKEv2,
                "51820"    => VpnPreset.WireGuard,
                "1194"     => VpnPreset.OpenVPN,
                null       => null,
                _          => VpnPreset.Custom
            };
            if (vpnPreset is VpnPreset preset)
            {
                Settings.VpnPreset = preset;
                if (preset == VpnPreset.Custom)
                    Settings.CustomPorts = importedSettings.VpnExcludedPorts!;
                if (preset != VpnPreset.None)
                    (Application.Current as App)?.DismissVpnDialogIfActive();
            }
        }
    }

    private record ImportedRule(string ProcessPath, string Action);

    private record ImportedSettings(
        string? Theme,
        string? LogLevel,
        string? BlockMode,
        bool    BlockIcmpOutbound,
        bool    BlockLoopbackTraffic,
        string? VpnExcludedPorts);
}
