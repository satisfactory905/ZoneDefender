using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using ZoneDefender.Core.IPC;
using ZoneDefender.Core.Models;
using ZoneDefender.UI.Properties;
using ZoneDefender.UI.Services;
using ZoneDefender.UI.ViewModels;

namespace ZoneDefender.UI.Views;

public partial class ConnectionPopup : Window
{
    private readonly ConnectionRequest _request;
    private readonly MainViewModel _vm;
    public ConnectionRequest Request => _request;

    public ConnectionPopup(ConnectionRequest request, MainViewModel vm)
    {
        InitializeComponent();
        _request = request;
        _vm = vm;

        ProcessNameText.Text = request.ProcessName;
        ProcessPathText.Text = request.ProcessPath;
        ConnectionText.Text = string.Format(Strings.PopupConnectionText, request.RemoteAddress, request.RemotePort, request.Protocol);

        if (request.ProcessIcon is not null)
        {
            try
            {
                var bytes = Convert.FromBase64String(request.ProcessIcon);
                using var ms = new System.IO.MemoryStream(bytes);
                var img = new BitmapImage();
                img.BeginInit(); img.StreamSource = ms; img.CacheOption = BitmapCacheOption.OnLoad; img.EndInit();
                AppIcon.Source = img;
            }
            catch { /* icon failed to load, leave blank */ }
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        FlowDirection = App.CultureFlowDirection;

        if (ExperimentFlags.UseCustomTitleBar)
        {
            WindowStyle = WindowStyle.None;
            WindowChrome.SetWindowChrome(this, new WindowChrome
            {
                CaptionHeight         = 32,
                ResizeBorderThickness = new Thickness(0),
                GlassFrameThickness   = new Thickness(0),
                CornerRadius          = new CornerRadius(0),
                UseAeroCaptionButtons = false
            });
            CustomTitleBar.Visibility = Visibility.Visible;
        }
        else
        {
            ThemeManager.ApplyTitleBar(this);
        }
    }

    private void TitleBar_CloseClick(object sender, RoutedEventArgs e) => Close();

    private bool _decided;

    private void Allow_Click(object sender, RoutedEventArgs e) => Decide(RuleAction.Allow);
    private void Block_Click(object sender, RoutedEventArgs e) => Decide(RuleAction.Block);

    private void WhatIsThisLink_Click(object sender, RoutedEventArgs e)
    {
        var url = "https://html.duckduckgo.com/html?q=" + Uri.EscapeDataString(Strings.SearchQueryPrefix + _request.ProcessName + Strings.SearchQuerySuffix);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
    }

    private void Decide(RuleAction action)
    {
        _decided = true;
        var remember = RememberCheckBox.IsChecked == true;
        _vm.Send(new DecisionResponse
        {
            AttemptId = _request.AttemptId,
            Action = action,
            Remember = remember
        });
        if (remember)
            _vm.Send(new GetRulesRequest());
        Close();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!_decided)
            _vm.Send(new DismissPopupRequest { AttemptId = _request.AttemptId });
        base.OnClosing(e);
    }
}
