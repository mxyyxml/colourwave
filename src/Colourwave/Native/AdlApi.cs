using System.Runtime.InteropServices;

namespace Colourwave.Native;

/// <summary>
/// AMD display saturation through the public ADL driver library (atiadlxx.dll), the same control as
/// AMD Software › Display › Custom Color › Saturation. Per display, driver-level, works in exclusive fullscreen.
/// </summary>
internal sealed class AdlApi : IDriverSaturation
{
    const string Dll = "atiadlxx.dll";
    const int ADL_OK = 0, ADL_MAX_PATH = 256, ADL_DISPLAY_COLOR_SATURATION = 4;
    const int DISPLAY_CONNECTED = 0x1, DISPLAY_MAPPED = 0x2;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr AllocFn(int size);
    static readonly AllocFn Alloc = size => Marshal.AllocCoTaskMem(size); // kept alive for the process lifetime

    [DllImport(Dll)] static extern int ADL_Main_Control_Create(AllocFn callback, int enumConnectedAdapters);
    [DllImport(Dll)] static extern int ADL_Adapter_NumberOfAdapters_Get(out int count);
    [DllImport(Dll)] static extern int ADL_Adapter_AdapterInfo_Get(IntPtr info, int size);
    [DllImport(Dll)] static extern int ADL_Display_DisplayInfo_Get(int adapter, out int count, out IntPtr info, int forceDetect);
    [DllImport(Dll)] static extern int ADL_Display_Color_Get(int adapter, int display, int type, out int current, out int def, out int min, out int max, out int step);
    [DllImport(Dll)] static extern int ADL_Display_Color_Set(int adapter, int display, int type, int current);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    struct AdapterInfo
    {
        public int Size, AdapterIndex;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = ADL_MAX_PATH)] public string UDID;
        public int BusNumber, DeviceNumber, FunctionNumber, VendorID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = ADL_MAX_PATH)] public string AdapterName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = ADL_MAX_PATH)] public string DisplayName;
        public int Present, Exist;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = ADL_MAX_PATH)] public string DriverPath;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = ADL_MAX_PATH)] public string DriverPathExt;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = ADL_MAX_PATH)] public string PNPString;
        public int OSDisplayIndex;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    struct DisplayInfo
    {
        public int LogicalIndex, PhysicalIndex, LogicalAdapterIndex, PhysicalAdapterIndex;
        public int ControllerIndex;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = ADL_MAX_PATH)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = ADL_MAX_PATH)] public string ManufacturerName;
        public int DisplayType, OutputType, Connector, InfoMask, InfoValue;
    }

    // GDI name (\\.\DISPLAYn) → (adapter index, display index)
    readonly Dictionary<string, (int Adapter, int Display)> _map = new(StringComparer.OrdinalIgnoreCase);

    public string Name => "AMD display saturation";
    public bool CanDesaturate => true;

    public static AdlApi? TryCreate()
    {
        try
        {
            if (!Environment.Is64BitProcess || ADL_Main_Control_Create(Alloc, 1) != ADL_OK) return null;
            var api = new AdlApi();
            api.Refresh();
            return api;
        }
        catch (Exception) { return null; } // no AMD driver installed
    }

    /// <summary>Rebuild the GDI → ADL mapping (after display changes).</summary>
    public void Refresh()
    {
        _map.Clear();
        if (ADL_Adapter_NumberOfAdapters_Get(out int n) != ADL_OK || n <= 0 || n > 256) return;
        int size = Marshal.SizeOf<AdapterInfo>();
        var buf = Marshal.AllocHGlobal(size * n);
        try
        {
            if (ADL_Adapter_AdapterInfo_Get(buf, size * n) != ADL_OK) return;
            for (int i = 0; i < n; i++)
            {
                var a = Marshal.PtrToStructure<AdapterInfo>(buf + i * size);
                if (a.Present == 0 || string.IsNullOrEmpty(a.DisplayName) || _map.ContainsKey(a.DisplayName)) continue;
                if (ADL_Display_DisplayInfo_Get(a.AdapterIndex, out int count, out var infos, 0) != ADL_OK || infos == IntPtr.Zero) continue;
                try
                {
                    int dsize = Marshal.SizeOf<DisplayInfo>();
                    for (int j = 0; j < count && j < 64; j++)
                    {
                        var d = Marshal.PtrToStructure<DisplayInfo>(infos + j * dsize);
                        bool live = (d.InfoValue & (DISPLAY_CONNECTED | DISPLAY_MAPPED)) == (DISPLAY_CONNECTED | DISPLAY_MAPPED);
                        if (live && d.LogicalAdapterIndex == a.AdapterIndex) { _map[a.DisplayName] = (a.AdapterIndex, d.LogicalIndex); break; }
                    }
                }
                finally { Marshal.FreeCoTaskMem(infos); }
            }
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    (int Cur, int Def, int Min, int Max)? Info(string gdi)
    {
        if (!_map.TryGetValue(gdi, out var m)) return null;
        return ADL_Display_Color_Get(m.Adapter, m.Display, ADL_DISPLAY_COLOR_SATURATION, out var cur, out var def, out var min, out var max, out _) == ADL_OK
            ? (cur, def, min, max) : null;
    }

    public int? GetLevel(string gdi) => Info(gdi)?.Cur;

    public int LevelFor(string gdi, double factor, int original)
    {
        var i = Info(gdi);
        if (i == null || Math.Abs(factor - 1) < 0.001) return original;
        // ADL saturation is a percentage around its default (usually 100, range 0..200).
        return (int)Math.Round(Math.Clamp(original * factor, i.Value.Min, i.Value.Max));
    }

    public bool SetLevel(string gdi, int level) =>
        _map.TryGetValue(gdi, out var m) && ADL_Display_Color_Set(m.Adapter, m.Display, ADL_DISPLAY_COLOR_SATURATION, level) == ADL_OK;
}
