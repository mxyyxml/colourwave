using System.Windows;
using System.Windows.Controls;

namespace Colourwave.Views.Pages;

public partial class HotkeysPage : UserControl
{
    public HotkeysPage() => InitializeComponent();
    void Changed(object sender, RoutedPropertyChangedEventArgs<double> e) { if (IsLoaded) Dispatcher.BeginInvoke(() => App.Vm?.OnPreferencesChanged()); }
}
