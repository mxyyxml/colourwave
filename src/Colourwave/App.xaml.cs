using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Colourwave.Core;
using Colourwave.Services;
using Colourwave.ViewModels;
using Colourwave.Views;
using Microsoft.Win32;

namespace Colourwave;

public partial class App : Application
{
    public static MainViewModel? Vm { get; private set; }
    static MainWindow? _window;
    static TrayService? _tray;
    static OsdWindow? _osd;
    static string _logPath = "";
    Mutex? _mutex;
    EventWaitHandle? _showSignal;
    bool _shuttingDown;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Colourwave");
        Directory.CreateDirectory(folder);
        _logPath = Path.Combine(folder, "colourwave.log");

        int st = Array.IndexOf(e.Args, "--selftest");
        if (st >= 0)
        {
            ApplyAccent("#7B83FF");
            var dir = st + 1 < e.Args.Length ? e.Args[st + 1] : Path.Combine(Path.GetTempPath(), "colourwave-selftest");
            Dispatcher.InvokeAsync(async () =>
            {
                int code = await SelfTest.Run(dir, vm => { Vm = vm; _window = new MainWindow { DataContext = vm }; _window.Show(); return _window; });
                _window?.Close();
                Shutdown(code);
            });
            return;
        }

        // Single instance: a second launch just brings the first window forward.
        _mutex = new Mutex(true, @"Local\Colourwave.SingleInstance", out bool first);
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Colourwave.Show");
        if (!first) { _showSignal.Set(); Shutdown(); return; }
        new Thread(() => { while (_showSignal.WaitOne()) Dispatcher.BeginInvoke(ShowMainWindow); }) { IsBackground = true }.Start();

        DispatcherUnhandledException += (_, ex) =>
        {
            Log(ex.Exception);
            Notify("Unexpected error", ex.Exception.Message, ToastKind.Error);
            ex.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, ex) =>
        {
            Log(ex.ExceptionObject as Exception);
            try { Vm?.Engine.RestoreAll(); Vm?.Engine.MarkClean(false); } catch { } // never leave a broken screen behind
        };
        // Double-click a parameter slider to reset it.
        EventManager.RegisterClassHandler(typeof(Slider), Control.MouseDoubleClickEvent, new MouseButtonEventHandler((s, m) =>
        {
            if (s is Slider { DataContext: ParamViewModel p }) { p.Reset.Execute(null); m.Handled = true; }
        }));
        // Enter commits inline value boxes.
        EventManager.RegisterClassHandler(typeof(TextBox), UIElement.KeyDownEvent, new KeyEventHandler((s, k) =>
        {
            if (k.Key == Key.Enter && s is TextBox { Tag: "commit" } tb) { tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource(); Keyboard.ClearFocus(); }
        }));

        var storage = new Storage(folder);
        var settings = storage.LoadSettings();
        ApplyAccent(settings.Accent);
        var engine = new ColorEngine(Path.Combine(folder, "recovery.json"), settings);
        Vm = new MainViewModel(storage, settings, engine);
        Vm.Initialize();

        _tray = new TrayService(Vm);
        _window = new MainWindow { DataContext = Vm };
        bool toTray = e.Args.Contains("--tray") || settings.StartMinimized;
        if (!toTray || !settings.FirstRunDone) _window.Show();

        SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(() => Vm?.OnSystemChanged(true));
        SystemEvents.PowerModeChanged += (_, p) => { if (p.Mode == PowerModes.Resume) Delayed(() => Vm?.OnSystemChanged(false)); };
        SystemEvents.SessionSwitch += (_, s) => { if (s.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect) Delayed(() => Vm?.OnSystemChanged(false)); };
    }

    void Delayed(Action a)
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        t.Tick += (_, _) => { t.Stop(); a(); };
        Dispatcher.BeginInvoke(t.Start);
    }

    public static void ExitApp()
    {
        if (Current is not App app || app._shuttingDown) return;
        app._shuttingDown = true;
        try { Vm?.Shutdown(); } catch (Exception ex) { Log(ex); }
        _tray?.Dispose();
        _osd?.Close();
        app.Shutdown();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        ExitApp();
        base.OnSessionEnding(e);
    }

    public static void ShowMainWindow()
    {
        if (_window == null) return;
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
        _window.Topmost = true; _window.Topmost = false;
        _window.Focus();
    }

    public static bool WindowVisible => _window is { IsVisible: true, WindowState: not WindowState.Minimized };

    public static void Notify(string title, string message, ToastKind kind = ToastKind.Info) => Vm?.Notify(title, message, kind);

    public static void TrayBalloon(string title, string message, ToastKind kind)
    {
        if (!WindowVisible && Vm?.Settings.ShowNotifications == true && kind != ToastKind.Info) _tray?.Balloon(title, message, kind);
    }

    /// <summary>Small non-activating overlay for hotkey feedback while the window is hidden or in the background.</summary>
    public static void Osd(string title, string detail, double? level = null)
    {
        if (Vm?.Settings.ShowNotifications != true) return;
        if (_window is { IsActive: true }) { Vm.Notify(title, detail); return; }
        // A topmost window over an exclusive-fullscreen game can knock it out of exclusive mode: stay silent.
        if (Native.Win32.FullscreenAppInForeground()) return;
        _osd ??= new OsdWindow();
        _osd.Show(title, detail, level);
    }

    public static void ApplyAccent(string hex)
    {
        Color c;
        try { c = (Color)ColorConverter.ConvertFromString(hex); } catch { c = Color.FromRgb(0x7B, 0x83, 0xFF); }
        var r = Current.Resources;
        r["AccentColor"] = c;
        r["AccentBrush"] = new SolidColorBrush(c);
        r["AccentSoftBrush"] = new SolidColorBrush(Color.FromArgb(0x26, c.R, c.G, c.B));
        r["AccentMidBrush"] = new SolidColorBrush(Color.FromArgb(0x55, c.R, c.G, c.B));
        r["AccentTextBrush"] = new SolidColorBrush(Color.FromRgb((byte)((c.R + 255 * 2) / 3 * 0.85 + c.R * 0.15), (byte)((c.G + 255 * 2) / 3 * 0.85 + c.G * 0.15), (byte)((c.B + 255 * 2) / 3 * 0.85 + c.B * 0.15)));
    }

    public static void Log(Exception? ex)
    {
        if (ex == null) return;
        try
        {
            if (File.Exists(_logPath) && new FileInfo(_logPath).Length > 1_000_000) File.Delete(_logPath);
            File.AppendAllText(_logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n");
        }
        catch { }
    }
}
