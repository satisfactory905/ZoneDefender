using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Serilog.Core;
using System.Windows.Shell;
using ZoneDefender.UI.Properties;
using ZoneDefender.UI.Services;
using ZoneDefender.Core.Models;
using ZoneDefender.UI.Pipe;
using ZoneDefender.UI.ViewModels;

namespace ZoneDefender.UI.Views;

public partial class RulesManagerWindow : Window
{
    private readonly RulesManagerViewModel _vm;

    public RulesManagerWindow(PipeClient pipe, LoggingLevelSwitch levelSwitch)
    {
        InitializeComponent();
        _vm = new RulesManagerViewModel(pipe, levelSwitch);
        DataContext = _vm;
    }

    private const int SnapZone = 16;    // px either side of the snap point that triggers the snap
    private const double SnapBias = 1.0; // nudge snap point just past the scrollbar threshold

    private const int WmSizing = 0x0214;
    // WMSZ edge constants for WM_SIZING wParam
    private const int WmszLeft       = 1;
    private const int WmszTopLeft    = 4;
    private const int WmszBottomLeft = 7;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        FlowDirection = App.CultureFlowDirection;
        HwndSource.FromHwnd(new WindowInteropHelper(this).Handle).AddHook(SnapHook);

        if (ExperimentFlags.UseCustomTitleBar)
        {
            WindowStyle = WindowStyle.None;
            WindowChrome.SetWindowChrome(this, new WindowChrome
            {
                CaptionHeight            = 32,
                ResizeBorderThickness    = new Thickness(5),
                GlassFrameThickness      = new Thickness(0),
                CornerRadius             = new CornerRadius(0),
                UseAeroCaptionButtons    = false
            });
            CustomTitleBar.Visibility = Visibility.Visible;
        }
        else
        {
            ThemeManager.ApplyTitleBar(this);
        }
    }

    // Custom title bar button handlers
    private void TitleBar_MinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void TitleBar_MaximizeClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void TitleBar_CloseClick(object sender, RoutedEventArgs e) => Close();

    private IntPtr SnapHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmSizing)
        {
            var rect = Marshal.PtrToStructure<Rect>(lParam);
            int width = rect.Right - rect.Left;

            // Compute snap point in logical (WPF) pixels: columns + row-header gutter
            // + vertical scrollbar + window chrome (ActualWidth - RulesGrid.ActualWidth).
            double logicalSnap = RulesGrid.Columns.Sum(c => c.ActualWidth)
                                 + RulesGrid.RowHeaderActualWidth
                                 + SystemParameters.VerticalScrollBarWidth
                                 + (ActualWidth - RulesGrid.ActualWidth)
                                 + SnapBias;

            // WM_SIZING rect is in physical pixels; WPF ActualWidth values are logical (DIP).
            // Scale by the DPI ratio so the comparison is in the same unit.
            double dpiScale = HwndSource.FromHwnd(hwnd)?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
            int snapWidth = (int)(logicalSnap * dpiScale);

            if (Math.Abs(width - snapWidth) <= (int)(SnapZone * dpiScale))
            {
                int edge = wParam.ToInt32();
                if (edge == WmszLeft || edge == WmszTopLeft || edge == WmszBottomLeft)
                    rect.Left = rect.Right - snapWidth;
                else
                    rect.Right = rect.Left + snapWidth;
                Marshal.StructureToPtr(rect, lParam, false);
            }
        }
        return IntPtr.Zero;
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.ChangedButton == MouseButton.XButton1 && _vm.IsSettingsOpen)
            _vm.CloseSettingsCommand.Execute(null);
    }

    private void DataGrid_Sorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true; // suppress default sort so we control SortDescriptions
        if (e.Column.SortMemberPath is not { Length: > 0 } prop) return;

        var direction = _vm.ApplySort(prop);

        foreach (var col in ((DataGrid)sender).Columns)
            col.SortDirection = null;
        e.Column.SortDirection = direction;
    }

    private void ActionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if ((sender as ComboBox)?.DataContext is not RuleRow row) return;

        // Guard 1: snapshot repopulation in progress — suppress all events.
        if (_vm.IsUpdating) return;

        // Guard 2: no valid action selected (covers null initial bind of attempt rows
        //          and any WPF internal binding fire where AddedItems contains a non-RuleAction value).
        if (e.AddedItems.Count == 0 || e.AddedItems[0] is not RuleAction selectedAction) return;

        // Guard 3: first-bind for rule rows only.
        // Attempt rows intentionally skip this guard: WPF fires SelectionChanged with
        // RemovedItems.Count==0 on a genuine first pick when the prior SelectedItem was null.
        if (!row.IsAttempt && e.RemovedItems.Count == 0) return;

        // Guard 4: value unchanged.
        if (e.RemovedItems.Count > 0 && e.RemovedItems[0]?.Equals(selectedAction) == true) return;

        // Guard 5: resolution already in-flight for this attempt row.
        if (row.IsAttempt && row.IsPendingResolution) return;

        if (row.IsAttempt)
            _vm.ResolveAttempt(row, selectedAction);
        else
            _vm.UpdateRuleAction(row);
    }

    private void WhatIsThis_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as MenuItem)?.DataContext is not RuleRow rule) return;
        var url = "https://html.duckduckgo.com/html?q=" + Uri.EscapeDataString(Strings.SearchQueryPrefix + rule.ProcessName + Strings.SearchQuerySuffix);
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    private void CopyPath_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as MenuItem)?.DataContext is RuleRow rule)
            Clipboard.SetText(rule.ProcessPath);
    }

    private void OpenContainingFolder_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as MenuItem)?.DataContext is not RuleRow rule) return;

        if (File.Exists(rule.ProcessPath))
        {
            Process.Start("explorer.exe", $"/select,\"{rule.ProcessPath}\"");
            return;
        }

        // For attempt rows, no delete option makes sense — just inform the user.
        if (rule.IsAttempt)
        {
            MessageBox.Show(Strings.MsgFileNotFoundBody, Strings.TitleFileNotFound,
                            MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // WPF MessageBox doesn't support custom button labels, so build a small dialog.
        var dialog = new Window
        {
            Title = Strings.TitleFileNotFound,
            Width = 420,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            ShowInTaskbar = false
        };

        bool deleteClicked = false;
        var message = new TextBlock
        {
            Text = string.Format(Strings.MsgFileNotFoundDeleteBody, rule.ProcessPath),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(16, 16, 16, 12)
        };
        var cancelBtn = new Button { Content = Strings.ButtonCancel, Width = 80, IsCancel = true };
        cancelBtn.Click += (_, _) => dialog.Close();
        var deleteBtn = new Button { Content = Strings.ButtonDelete, Width = 80, Margin = new Thickness(8, 0, 0, 0) };
        deleteBtn.Click += (_, _) => { deleteClicked = true; dialog.Close(); };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(16, 0, 16, 16)
        };
        buttons.Children.Add(cancelBtn);
        buttons.Children.Add(deleteBtn);
        var root = new StackPanel();
        root.Children.Add(message);
        root.Children.Add(buttons);
        dialog.Content = root;
        dialog.ShowDialog();

        if (deleteClicked)
            _vm.DeleteRule(rule);
    }
}
