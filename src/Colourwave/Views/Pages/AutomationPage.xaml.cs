using System.Windows;
using System.Windows.Controls;

namespace Colourwave.Views.Pages;

public partial class AutomationPage : UserControl
{
    public AutomationPage() => InitializeComponent();
    void Changed(object sender, RoutedEventArgs e) => Dispatcher.BeginInvoke(() => App.Vm?.OnPreferencesChanged());
}
