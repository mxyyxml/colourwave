using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Colourwave.Views.Pages;

public partial class SettingsPage : UserControl
{
    public SettingsPage()
    {
        InitializeComponent();
        // Any switch on this page is a bound preference: persist and apply after the binding has updated.
        AddHandler(ToggleButton.ClickEvent, new RoutedEventHandler((_, e) => { if (e.OriginalSource is CheckBox) Changed(this, e); }));
    }

    void Changed(object sender, RoutedEventArgs e) => Dispatcher.BeginInvoke(() => App.Vm?.OnPreferencesChanged());
    void SelectionChanged(object sender, SelectionChangedEventArgs e) { if (IsLoaded) Changed(sender, e); }
    void SliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e) { if (IsLoaded) Changed(sender, e); }
}
