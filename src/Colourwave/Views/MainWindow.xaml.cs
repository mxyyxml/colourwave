using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Colourwave.Core;
using Colourwave.Native;
using Colourwave.ViewModels;
using Colourwave.Views.Pages;

namespace Colourwave.Views;

public partial class MainWindow : Window
{
    readonly Dictionary<string, FrameworkElement> _pages = new();
    MainViewModel Vm => (MainViewModel)DataContext;

    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            Vm.PropertyChanged += OnVmChanged;
            ApplySavedBounds(Vm.Settings.WindowBounds);
            ShowPage(Vm.Page, animate: false);
        };
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            int round = 2, dark = 1;
            try
            {
                Win32.DwmSetWindowAttribute(h, 33, ref round, sizeof(int)); // Windows 11 rounded corners
                Win32.DwmSetWindowAttribute(h, 20, ref dark, sizeof(int));  // dark frame
            }
            catch { }
        };
        StateChanged += (_, _) =>
        {
            Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0); // WindowChrome overhang
            MaxBtn.Content = WindowState == WindowState.Maximized ? "" : "";
            if (WindowState == WindowState.Minimized && Vm.Settings.MinimizeToTray) Hide();
        };
        InputBindings.Add(new KeyBinding(new RelayCommand(() => Vm.Undo.Execute(null)), Key.Z, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(new RelayCommand(() => Vm.Redo.Execute(null)), Key.Y, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(new RelayCommand(() => Vm.Redo.Execute(null)), Key.Z, ModifierKeys.Control | ModifierKeys.Shift));
    }

    void OnVmChanged(object? s, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.Page)) ShowPage(Vm.Page, animate: true);
        if (e.PropertyName == nameof(MainViewModel.OnboardingStep))
        {
            Dot2.Background = (Brush)FindResource(Vm.OnboardingStep >= 1 ? "AccentBrush" : "Surface4");
            Dot3.Background = (Brush)FindResource(Vm.OnboardingStep >= 2 ? "AccentBrush" : "Surface4");
        }
    }

    void ShowPage(string key, bool animate)
    {
        if (!_pages.TryGetValue(key, out var page))
        {
            page = key switch
            {
                "displays" => new DisplaysPage(),
                "tuning" => new TuningPage(),
                "rgb" => new RgbPage(),
                "curves" => new CurvesPage(),
                "presets" => new PresetsPage(),
                "profiles" => new ProfilesPage(),
                "automation" => new AutomationPage(),
                "hotkeys" => new HotkeysPage(),
                "settings" => new SettingsPage(),
                "about" => new AboutPage(),
                _ => new DashboardPage(),
            };
            _pages[key] = page;
        }
        PageHost.Content = page;
        var level = Vm.Settings.Animations;
        if (!animate || level == AnimationLevel.Off) { PageHost.Opacity = 1; PageShift.Y = 0; return; }
        var dur = TimeSpan.FromMilliseconds(level == AnimationLevel.Full ? 260 : 140);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        PageHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, dur) { EasingFunction = ease });
        if (level == AnimationLevel.Full) PageShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(14, 0, dur) { EasingFunction = ease });
    }

    void Minimize_Click(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Maximize_Click(object s, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void Close_Click(object s, RoutedEventArgs e) => Close();

    void Hold_Down(object s, MouseButtonEventArgs e) { Vm.SetHold(true); HoldBtn.CaptureMouse(); }
    void Hold_Up(object s, MouseEventArgs e) { if (!Vm.HoldingOriginal) return; Vm.SetHold(false); HoldBtn.ReleaseMouseCapture(); }

    void ApplySavedBounds(double[]? b)
    {
        if (b is not { Length: 5 }) return;
        // Only restore if the saved rectangle is still mostly on a connected screen.
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        var r = new Rect(b[0], b[1], Math.Max(MinWidth, b[2]), Math.Max(MinHeight, b[3]));
        if (!screen.Contains(new Point(r.Left + 60, r.Top + 20))) return;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = r.Left; Top = r.Top; Width = r.Width; Height = r.Height;
        if (b[4] == 1) WindowState = WindowState.Maximized;
    }

    void SaveBounds()
    {
        var r = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        if (!r.IsEmpty) Vm.Settings.WindowBounds = new[] { r.Left, r.Top, r.Width, r.Height, WindowState == WindowState.Maximized ? 1 : 0 };
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        SaveBounds();
        if (Vm.Settings.CloseToTray)
        {
            e.Cancel = true;
            Hide();
            if (!Vm.Settings.FirstRunDone || !_trayHintShown)
            {
                _trayHintShown = true;
                App.TrayBalloon("Colourwave is still running", "Your colours stay active. Right-click the tray icon for quick controls or to exit.", ToastKind.Warning);
            }
            return;
        }
        e.Cancel = true;
        App.ExitApp();
    }
    bool _trayHintShown;
}
