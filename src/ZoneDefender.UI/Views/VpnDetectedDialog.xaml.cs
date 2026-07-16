using System.Windows;
using System.Windows.Shell;
using ZoneDefender.UI.Properties;
using ZoneDefender.UI.Services;

namespace ZoneDefender.UI.Views;

public partial class VpnDetectedDialog : Window
{
    public bool Accepted { get; private set; }

    public VpnDetectedDialog(DetectedVpn vpn)
    {
        InitializeComponent();

        // Split the localised format string around {0} (VPN name) so the name can be bolded.
        var formatted = string.Format(Strings.VpnDetectedBody, vpn.DisplayName, vpn.ProtocolNote);
        int first = formatted.IndexOf(vpn.DisplayName, StringComparison.Ordinal);
        if (first >= 0)
        {
            BodyPart1.Text   = formatted[..first];
            BodyVpnName1.Text = vpn.DisplayName;
            var rest = formatted[(first + vpn.DisplayName.Length)..];
            int second = rest.IndexOf(vpn.DisplayName, StringComparison.Ordinal);
            if (second >= 0)
            {
                BodyPart2.Text    = rest[..second];
                BodyVpnName2.Text = vpn.DisplayName;
                BodyPart3.Text    = rest[(second + vpn.DisplayName.Length)..];
            }
            else
            {
                BodyPart2.Text = rest;
            }
        }
        else
        {
            BodyPart1.Text = formatted;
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

    private void Yes_Click(object sender, RoutedEventArgs e)
    {
        Accepted = true;
        Close();
    }

    private void No_Click(object sender, RoutedEventArgs e)
    {
        Accepted = false;
        Close();
    }

    private void TitleBar_CloseClick(object sender, RoutedEventArgs e) => Close();
}
