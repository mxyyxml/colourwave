using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Colourwave.Views.Pages;

public partial class PresetsPage : UserControl
{
    public PresetsPage() => InitializeComponent();

    internal static void OpenMenu(object sender)
    {
        if (sender is Button { ContextMenu: { } menu } b)
        {
            menu.PlacementTarget = b;
            menu.Placement = PlacementMode.Bottom;
            menu.DataContext = b.DataContext;
            menu.IsOpen = true;
        }
    }

    void More_Click(object sender, RoutedEventArgs e) => OpenMenu(sender);
}
