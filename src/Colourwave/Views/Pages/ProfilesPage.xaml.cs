using System.Windows;
using System.Windows.Controls;

namespace Colourwave.Views.Pages;

public partial class ProfilesPage : UserControl
{
    public ProfilesPage() => InitializeComponent();
    void More_Click(object sender, RoutedEventArgs e) => PresetsPage.OpenMenu(sender);
}
