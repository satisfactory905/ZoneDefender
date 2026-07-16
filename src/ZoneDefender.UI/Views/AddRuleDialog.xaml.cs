using System.Windows;
using System.Windows.Controls;
using System.Windows.Shell;
using ZoneDefender.Core.Models;
using ZoneDefender.UI.Services;

namespace ZoneDefender.UI.Views;

public partial class AddRuleDialog : Window
{
    public RuleAction ChosenAction { get; private set; } = RuleAction.Allow;

    public AddRuleDialog(string processPath)
    {
        InitializeComponent();
        PathText.Text = processPath;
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

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var tag = ((ComboBoxItem)ActionCombo.SelectedItem).Tag.ToString()!;
        ChosenAction = Enum.Parse<RuleAction>(tag);
        DialogResult = true;
    }
}
