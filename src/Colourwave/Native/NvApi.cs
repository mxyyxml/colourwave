using System.Runtime.InteropServices;

namespace Colourwave.Native;

/// <summary>
/// NVIDIA Digital Vibrance through the public NVAPI driver library (nvapi64.dll), the same
/// mechanism the NVIDIA Control Panel uses. Driver-level and per-display, works in exclusive
/// fullscreen, and touches no game process.
/// </summary>
internal sealed class NvApi : IDriverSaturation
{
    public string Name => "NVIDIA Digital Vibrance";
    public bool CanDesaturate => false;
    public int? GetLevel(string gdi) => GetDvc(gdi)?.Current;
    public bool SetLevel(string gdi, int level) => SetDvc(gdi, level);

    public int LevelFor(string gdi, double factor, int original)
    {
        if (factor <= 1) return original;
        int max = GetDvc(gdi)?.Max ?? 63;
        return (int)Math.Round(original + Math.Min(1, factor - 1) * (max - original));
    }

    [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface", CallingConvention = CallingConvention.Cdecl)]
    static extern IntPtr QueryInterface(uint id);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int InitializeFn();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Ansi)] delegate int GetHandleFn(string displayName, out IntPtr handle);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int GetDvcInfoFn(IntPtr handle, uint outputId, ref DvcInfo info);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int SetDvcLevelFn(IntPtr handle, uint outputId, int level);

    [StructLayout(LayoutKind.Sequential)]
    struct DvcInfo { public uint version; public int currentLevel, minLevel, maxLevel; }

    GetHandleFn? _getHandle;
    GetDvcInfoFn? _getInfo;
    SetDvcLevelFn? _setLevel;

    public static NvApi? TryCreate()
    {
        try
        {
            if (!Environment.Is64BitProcess) return null;
            var init = Get<InitializeFn>(0x0150E828);
            if (init == null || init() != 0) return null;
            var api = new NvApi
            {
                _getHandle = Get<GetHandleFn>(0x35C29134),
                _getInfo = Get<GetDvcInfoFn>(0x4085DE45),
                _setLevel = Get<SetDvcLevelFn>(0x172409B4),
            };
            return api._getHandle != null && api._getInfo != null && api._setLevel != null ? api : null;
        }
        catch (Exception) { return null; } // no NVIDIA driver installed
    }

    static T? Get<T>(uint id) where T : Delegate
    {
        var p = QueryInterface(id);
        return p == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer<T>(p);
    }

    /// <summary>Returns (current, min, max) DVC for a GDI display name like \\.\DISPLAY1, or null if that display is not on an NVIDIA GPU.</summary>
    public (int Current, int Min, int Max)? GetDvc(string gdiName)
    {
        if (_getHandle!(gdiName, out var h) != 0 || h == IntPtr.Zero) return null;
        var info = new DvcInfo { version = (uint)Marshal.SizeOf<DvcInfo>() | (1u << 16) };
        if (_getInfo!(h, 0, ref info) != 0) return null;
        return (info.currentLevel, info.minLevel, info.maxLevel);
    }

    public bool SetDvc(string gdiName, int level) =>
        _getHandle!(gdiName, out var h) == 0 && h != IntPtr.Zero && _setLevel!(h, 0, level) == 0;
}
