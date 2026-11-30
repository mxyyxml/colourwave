using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Colourwave.Views;

/// <summary>Click-through, non-activating on-screen display for hotkey feedback. Never steals focus from a game.</summary>
public sealed class OsdWindow : Window
{
    readonly TextBlock _title = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
    readonly TextBlock _detail = new() { FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(162, 166, 176)), Margin = new Thickness(0, 2, 0, 0) };
    readonly Border _bar = new() { Height = 4, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left };
    readonly Grid _barHost = new() { Height = 4, Margin = new Thickness(0, 10, 0, 0) };
    readonly DispatcherTimer _hide = new() { Interval = TimeSpan.FromSeconds(1.6) };

    public OsdWindow()
    {
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ShowInTaskbar = false; Topmost = true; ShowActivated = false; ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight; Focusable = false;
        _bar.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
        _barHost.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromRgb(42, 45, 54)) });
        _barHost.Children.Add(_bar);
        var panel = new StackPanel { Width = 240 };
        panel.Children.Add(_title); panel.Children.Add(_detail); panel.Children.Add(_barHost);
        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(235, 19, 20, 25)), BorderBrush = new SolidColorBrush(Color.FromRgb(46, 49, 58)),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(18, 14, 18, 14), Margin = new Thickness(12),
            Child = panel, Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 20, ShadowDepth = 4, Opacity = 0.5 },
        };
        _hide.Tick += (_, _) =>
        {
            _hide.Stop();
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(250));
            fade.Completed += (_, _) => { if (Opacity == 0) Hide(); };
            BeginAnimation(OpacityProperty, fade);
        };
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            // WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x20 | 0x80 | 0x08000000);
        };
    }

    public void Show(string title, string detail, double? level)
    {
        _title.Text = title;
        _detail.Text = detail;
        _detail.Visibility = string.IsNullOrEmpty(detail) ? Visibility.Collapsed : Visibility.Visible;
        _barHost.Visibility = level == null ? Visibility.Collapsed : Visibility.Visible;
        _bar.Width = 240 * Math.Clamp(level ?? 0, 0, 1);
        var wa = SystemParameters.WorkArea;
        if (!IsVisible) Show();
        UpdateLayout();
        Left = wa.Left + (wa.Width - ActualWidth) / 2;
        Top = wa.Bottom - ActualHeight - 60;
        BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(120)));
        _hide.Stop(); _hide.Start();
    }

    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
}
