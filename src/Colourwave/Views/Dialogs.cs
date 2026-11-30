using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Colourwave.Controls;
using Colourwave.Core;
using Colourwave.ViewModels;

namespace Colourwave.Views;

/// <summary>Themed modal dialogs and file pickers.</summary>
public static class Dialogs
{
    sealed class DialogWindow : Window
    {
        public readonly StackPanel Body = new();
        public readonly StackPanel Buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };

        public DialogWindow(string title, string? subtitle, double width = 440)
        {
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.Height; Width = width + 40; ShowInTaskbar = false;
            FontFamily = (FontFamily)Application.Current.FindResource("UiFont");
            var owner = Application.Current.Windows.OfType<MainWindow>().FirstOrDefault(w => w.IsVisible);
            if (owner != null) { Owner = owner; WindowStartupLocation = WindowStartupLocation.CenterOwner; }
            else WindowStartupLocation = WindowStartupLocation.CenterScreen;

            var stack = new StackPanel();
            stack.Children.Add(new TextBlock { Text = title, Style = S<Style>("H2"), FontSize = 17 });
            if (subtitle != null) stack.Children.Add(new TextBlock { Text = subtitle, Style = S<Style>("Body"), Margin = new Thickness(0, 6, 0, 0) });
            Body.Margin = new Thickness(0, 14, 0, 0);
            stack.Children.Add(Body);
            stack.Children.Add(Buttons);
            Content = new Border
            {
                Margin = new Thickness(20), Padding = new Thickness(24, 22, 24, 20), CornerRadius = new CornerRadius(16),
                Background = S<Brush>("Surface"), BorderBrush = S<Brush>("StrokeStrong"), BorderThickness = new Thickness(1), Child = stack,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 30, ShadowDepth = 6, Opacity = 0.6 },
            };
            MouseLeftButtonDown += (_, e) => { if (e.OriginalSource is Border) DragMove(); };
            KeyDown += (_, e) => { if (e.Key == Key.Escape) { DialogResult = false; } };
        }

        public Button AddButton(string text, string style, bool result, bool isDefault = false)
        {
            var b = new Button { Content = text, Style = S<Style>(style), Margin = new Thickness(8, 0, 0, 0), MinWidth = 90, IsDefault = isDefault, IsCancel = !result };
            b.Click += (_, _) => DialogResult = result;
            Buttons.Children.Add(b);
            return b;
        }
    }

    static T S<T>(string key) => (T)Application.Current.FindResource(key);

    static TextBlock FieldLabel(string text) => new() { Text = text, Style = S<Style>("Overline"), Margin = new Thickness(0, 12, 0, 6) };

    public static bool Confirm(string title, string message, string confirmText, bool danger = false)
    {
        var d = new DialogWindow(title, message);
        d.AddButton("Cancel", "BtnGhost", false);
        d.AddButton(confirmText, danger ? "BtnDanger" : "BtnPrimary", true, isDefault: true);
        return d.ShowDialog() == true;
    }

    public static string? Prompt(string title, string label, string initial)
    {
        var d = new DialogWindow(title, null, 380);
        var box = new TextBox { Style = S<Style>("Input"), Text = initial };
        d.Body.Children.Add(FieldLabel(label));
        d.Body.Children.Add(box);
        d.AddButton("Cancel", "BtnGhost", false);
        d.AddButton("Save", "BtnPrimary", true, isDefault: true);
        d.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return d.ShowDialog() == true ? box.Text : null;
    }

    /// <summary>Edit name, description, category, display, game and hotkey of a profile/preset in place. Returns false on cancel.</summary>
    public static bool EditProfile(ColorProfile p, string title, IEnumerable<DisplayViewModel> displays, IEnumerable<string> categories, bool isPreset)
    {
        var d = new DialogWindow(title, isPreset ? "Presets are reusable colour looks you can apply to any display." :
            "Profiles store a full set of colour settings, plus optional display, game and hotkey associations.", 480);

        var name = new TextBox { Style = S<Style>("Input"), Text = p.Name };
        var desc = new TextBox { Style = S<Style>("Input"), Text = p.Description, Tag = "Optional", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 64, VerticalContentAlignment = VerticalAlignment.Top, Padding = new Thickness(10, 8, 10, 8) };
        var cat = new TextBox { Style = S<Style>("Input"), Text = p.Category, Tag = "e.g. Gaming" };
        var chips = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        foreach (var c in categories.Take(8))
        {
            var chip = new Button { Content = c, Style = S<Style>("BtnGhost"), Height = 26, Padding = new Thickness(10, 0, 10, 0), FontSize = 12, Margin = new Thickness(0, 0, 4, 0) };
            chip.Click += (_, _) => cat.Text = c;
            chips.Children.Add(chip);
        }

        d.Body.Children.Add(FieldLabel("NAME")); d.Body.Children.Add(name);
        d.Body.Children.Add(FieldLabel("DESCRIPTION")); d.Body.Children.Add(desc);
        d.Body.Children.Add(FieldLabel("CATEGORY")); d.Body.Children.Add(cat); d.Body.Children.Add(chips);

        ComboBox? display = null; TextBox? game = null; HotkeyBox? hotkey = null;
        if (!isPreset)
        {
            var choices = new[] { new Choice("", "Any display") }.Concat(displays.Select(x => new Choice(x.Key, $"{x.Name} ({x.Badge})"))).ToList();
            display = new ComboBox { Style = S<Style>("Combo"), ItemsSource = choices, DisplayMemberPath = "Label", SelectedValuePath = "Key", SelectedValue = p.DisplayKey ?? "" };
            if (display.SelectedIndex < 0) display.SelectedIndex = 0;
            d.Body.Children.Add(FieldLabel("DISPLAY")); d.Body.Children.Add(display);

            var gameRow = new DockPanel();
            var browse = new Button { Content = "Browse…", Style = S<Style>("Btn"), Margin = new Thickness(8, 0, 0, 0) };
            DockPanel.SetDock(browse, Dock.Right);
            game = new TextBox { Style = S<Style>("Input"), Text = p.GameExe ?? "", Tag = "e.g. RustClient.exe — switches automatically when it runs" };
            browse.Click += (_, _) => { if (OpenFile("Programs (*.exe)|*.exe") is { } path) game.Text = System.IO.Path.GetFileName(path); };
            gameRow.Children.Add(browse); gameRow.Children.Add(game);
            d.Body.Children.Add(FieldLabel("GAME (OPTIONAL)")); d.Body.Children.Add(gameRow);
        }
        hotkey = new HotkeyBox { Style = S<Style>("Input"), BindingValue = p.Hotkey };
        d.Body.Children.Add(FieldLabel("HOTKEY (OPTIONAL)")); d.Body.Children.Add(hotkey);
        d.Body.Children.Add(new TextBlock { Text = "Click the box and press a combination. Backspace clears.", Style = S<Style>("Caption"), Margin = new Thickness(0, 6, 0, 0) });

        d.AddButton("Cancel", "BtnGhost", false);
        var save = d.AddButton("Save", "BtnPrimary", true, isDefault: true);
        name.TextChanged += (_, _) => save.IsEnabled = !string.IsNullOrWhiteSpace(name.Text);
        d.Loaded += (_, _) => { name.Focus(); name.SelectAll(); };
        if (d.ShowDialog() != true) return false;

        p.Name = name.Text.Trim();
        p.Description = desc.Text.Trim();
        p.Category = string.IsNullOrWhiteSpace(cat.Text) ? "Custom" : cat.Text.Trim();
        if (display != null) p.DisplayKey = display.SelectedValue as string is { Length: > 0 } k ? k : null;
        if (game != null) p.GameExe = string.IsNullOrWhiteSpace(game.Text) ? null : game.Text.Trim();
        p.Hotkey = hotkey.BindingValue;
        return true;
    }

    public static string? OpenFile(string filter)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = filter };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }

    public static string? SaveFile(string defaultName)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { FileName = defaultName, Filter = "Colourwave profiles (*.cwave)|*.cwave|JSON (*.json)|*.json", DefaultExt = ".cwave" };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }

    public static string? PickFolder()
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Choose where Colourwave stores profiles" };
        return dlg.ShowDialog() == true ? dlg.FolderName : null;
    }
}
