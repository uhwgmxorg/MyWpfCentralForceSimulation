using System.Windows;

namespace MyWpfCentralForceSimulation;

/// <summary>
/// HelpWindow
/// Short user guide. The text is defined in HelpWindow.xaml.
/// </summary>
public partial class HelpWindow : Window
{
    public HelpWindow()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Button_Close_Click
    /// Also reached with Esc (IsCancel). The window is not modal, so it must close itself.
    /// </summary>
    private void Button_Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
