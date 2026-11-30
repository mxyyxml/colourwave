using System.Windows.Interop;
using Colourwave.Core;
using Colourwave.Native;

namespace Colourwave.Services;

/// <summary>System-wide hotkeys via RegisterHotKey on a message-only window. No keyboard hooks.</summary>
public sealed class HotkeyService : IDisposable
{
    readonly HwndSource _source;
    readonly Dictionary<int, Action> _handlers = new();
    int _nextId = 1;

    public HotkeyService()
    {
        _source = new HwndSource(new HwndSourceParameters("ColourwaveHotkeys") { ParentWindow = new IntPtr(-3), WindowStyle = 0 });
        _source.AddHook(WndProc);
    }

    /// <summary>Replace all registrations. Returns the names of hotkeys Windows refused (already taken by another app).</summary>
    public List<string> RegisterAll(IEnumerable<(HotkeyBinding Binding, string Name, Action Handler)> keys)
    {
        UnregisterAll();
        var failed = new List<string>();
        var seen = new HashSet<HotkeyBinding>();
        foreach (var (b, name, handler) in keys)
        {
            if (b.Vk == 0 || !seen.Add(b)) { if (b.Vk != 0) failed.Add(name + " (duplicate)"); continue; }
            int id = _nextId++;
            if (Win32.RegisterHotKey(_source.Handle, id, b.Modifiers | Win32.MOD_NOREPEAT, b.Vk)) _handlers[id] = handler;
            else failed.Add(name);
        }
        return failed;
    }

    public void UnregisterAll()
    {
        foreach (var id in _handlers.Keys) Win32.UnregisterHotKey(_source.Handle, id);
        _handlers.Clear();
    }

    public static bool IsDown(int vk) => (Win32.GetAsyncKeyState(vk) & 0x8000) != 0;

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Win32.WM_HOTKEY && _handlers.TryGetValue(wParam.ToInt32(), out var h))
        {
            handled = true;
            try { h(); } catch (Exception ex) { App.Log(ex); }
        }
        return IntPtr.Zero;
    }

    public void Dispose() { UnregisterAll(); _source.Dispose(); }
}
