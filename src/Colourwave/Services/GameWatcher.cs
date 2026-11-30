using System.Diagnostics;
using System.Windows.Threading;
using Colourwave.Core;
using Colourwave.Native;

namespace Colourwave.Services;

/// <summary>Polls the process list (or the foreground process) to activate game profiles. Read-only: never opens or touches game processes beyond their name.</summary>
public sealed class GameWatcher
{
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    GameRule? _active;

    /// <summary>(rule started or null when the active game closed).</summary>
    public event Action<GameRule?, GameRule?>? ActiveRuleChanged;

    public Func<AppSettings> Settings { get; set; } = () => new AppSettings();

    public GameWatcher() => _timer.Tick += (_, _) => Poll();

    public void Start() => _timer.Start();
    public void Stop() => _timer.Stop();

    public static string Normalize(string exe)
    {
        var name = System.IO.Path.GetFileName(exe.Trim().Trim('"'));
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    void Poll()
    {
        var s = Settings();
        GameRule? match = null;
        if (s.GameRulesEnabled && s.GameRules.Any(r => r.Enabled))
        {
            var names = s.GameTrigger == GameTrigger.Focused ? ForegroundName() : RunningNames();
            match = s.GameRules.FirstOrDefault(r => r.Enabled && names.Contains(Normalize(r.Exe)));
        }
        if (match?.Id == _active?.Id) return;
        var previous = _active;
        _active = match;
        ActiveRuleChanged?.Invoke(match, previous);
    }

    static HashSet<string> RunningNames()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses()) { try { set.Add(p.ProcessName); } catch { } finally { p.Dispose(); } }
        return set;
    }

    static HashSet<string> ForegroundName()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            Win32.GetWindowThreadProcessId(Win32.GetForegroundWindow(), out var pid);
            if (pid != 0 && pid != Environment.ProcessId) { using var p = Process.GetProcessById((int)pid); set.Add(p.ProcessName); }
        }
        catch { }
        return set;
    }

    public static List<string> RunningApps()
    {
        var list = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            try { if (p.MainWindowHandle != IntPtr.Zero && p.Id != Environment.ProcessId) list.Add(p.ProcessName + ".exe"); } catch { }
            finally { p.Dispose(); }
        }
        return list.ToList();
    }
}
