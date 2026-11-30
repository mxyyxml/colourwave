using System.Runtime.InteropServices;
using Colourwave.Native;

namespace Colourwave.Services;

public sealed record DisplayInfo(
    string Key, string GdiName, string Name, string Adapter,
    int Width, int Height, double RefreshHz, int X, int Y,
    bool IsPrimary, bool IsActive, bool HdrSupported, bool HdrEnabled, int Number)
{
    public string Resolution => Width > 0 ? $"{Width} × {Height}" : "—";
    public string Refresh => RefreshHz > 0 ? $"{RefreshHz:0.##} Hz" : "—";
}

/// <summary>Detects connected displays via EnumDisplayDevices + QueryDisplayConfig.</summary>
public static class DisplayService
{
    const uint EDD_GET_DEVICE_INTERFACE_NAME = 1;

    public static List<DisplayInfo> Enumerate()
    {
        var config = QueryConfig();
        var list = new List<DisplayInfo>();
        for (uint i = 0; ; i++)
        {
            var dd = new Win32.DISPLAY_DEVICE { cb = Marshal.SizeOf<Win32.DISPLAY_DEVICE>() };
            if (!Win32.EnumDisplayDevices(null, i, ref dd, 0)) break;
            if ((dd.StateFlags & Win32.DISPLAY_DEVICE_MIRRORING_DRIVER) != 0) continue;

            bool active = (dd.StateFlags & Win32.DISPLAY_DEVICE_ATTACHED_TO_DESKTOP) != 0;
            var mon = new Win32.DISPLAY_DEVICE { cb = Marshal.SizeOf<Win32.DISPLAY_DEVICE>() };
            bool hasMonitor = Win32.EnumDisplayDevices(dd.DeviceName, 0, ref mon, EDD_GET_DEVICE_INTERFACE_NAME);
            if (!active && !hasMonitor) continue; // empty GPU output

            config.TryGetValue(dd.DeviceName, out var cfg);
            var dm = new Win32.DEVMODE { dmSize = (short)Marshal.SizeOf<Win32.DEVMODE>() };
            bool haveMode = active && Win32.EnumDisplaySettings(dd.DeviceName, Win32.ENUM_CURRENT_SETTINGS, ref dm);

            string name = !string.IsNullOrWhiteSpace(cfg.Friendly) ? cfg.Friendly
                : hasMonitor && !string.IsNullOrWhiteSpace(mon.DeviceString) ? mon.DeviceString : "Display";
            string key = (!string.IsNullOrEmpty(cfg.Path) ? cfg.Path : hasMonitor && !string.IsNullOrEmpty(mon.DeviceID) ? mon.DeviceID : dd.DeviceName).ToLowerInvariant();
            int number = int.TryParse(new string(dd.DeviceName.Where(char.IsDigit).ToArray()), out var n) ? n : list.Count + 1;

            list.Add(new DisplayInfo(key, dd.DeviceName, name, dd.DeviceString,
                haveMode ? dm.dmPelsWidth : 0, haveMode ? dm.dmPelsHeight : 0,
                cfg.Refresh > 0 ? cfg.Refresh : haveMode ? dm.dmDisplayFrequency : 0,
                haveMode ? dm.dmPositionX : 0, haveMode ? dm.dmPositionY : 0,
                (dd.StateFlags & Win32.DISPLAY_DEVICE_PRIMARY_DEVICE) != 0, active,
                cfg.HdrSupported, cfg.HdrEnabled, number));
        }
        // Duplicate keys can happen with cloned/odd configs; keep them distinct.
        return list.GroupBy(d => d.Key).SelectMany(g => g.Select((d, i) => i == 0 ? d : d with { Key = d.Key + "#" + d.GdiName.ToLowerInvariant() }))
            .OrderByDescending(d => d.IsActive).ThenByDescending(d => d.IsPrimary).ThenBy(d => d.Number).ToList();
    }

    record struct Cfg(string Friendly, string Path, double Refresh, bool HdrSupported, bool HdrEnabled);

    static Dictionary<string, Cfg> QueryConfig()
    {
        var map = new Dictionary<string, Cfg>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (Win32.GetDisplayConfigBufferSizes(Win32.QDC_ONLY_ACTIVE_PATHS, out var np, out var nm) != 0) return map;
            var paths = new Win32.DISPLAYCONFIG_PATH_INFO[np];
            var modes = new Win32.DISPLAYCONFIG_MODE_INFO[nm];
            if (Win32.QueryDisplayConfig(Win32.QDC_ONLY_ACTIVE_PATHS, ref np, paths, ref nm, modes, IntPtr.Zero) != 0) return map;

            for (int i = 0; i < np; i++)
            {
                var p = paths[i];
                var src = new Win32.DISPLAYCONFIG_SOURCE_DEVICE_NAME();
                src.header = Header(Win32.DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME, Marshal.SizeOf(src), p.sourceInfo.adapterId, p.sourceInfo.id);
                if (Win32.DisplayConfigGetDeviceInfo(ref src) != 0) continue;

                var tgt = new Win32.DISPLAYCONFIG_TARGET_DEVICE_NAME();
                tgt.header = Header(Win32.DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME, Marshal.SizeOf(tgt), p.targetInfo.adapterId, p.targetInfo.id);
                Win32.DisplayConfigGetDeviceInfo(ref tgt);

                var hdr = new Win32.DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO();
                hdr.header = Header(Win32.DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO, Marshal.SizeOf(hdr), p.targetInfo.adapterId, p.targetInfo.id);
                bool hdrOk = Win32.DisplayConfigGetDeviceInfo(ref hdr) == 0;

                var rr = p.targetInfo.refreshRate;
                map[src.viewGdiDeviceName] = new Cfg(tgt.monitorFriendlyDeviceName ?? "", tgt.monitorDevicePath ?? "",
                    rr.Denominator > 0 ? rr.Numerator / (double)rr.Denominator : 0,
                    hdrOk && (hdr.value & 1) != 0, hdrOk && (hdr.value & 2) != 0);
            }
        }
        catch (Exception) { /* older Windows / unusual drivers: fall back to EnumDisplayDevices data only */ }
        return map;
    }

    static Win32.DISPLAYCONFIG_DEVICE_INFO_HEADER Header(uint type, int size, Win32.LUID adapter, uint id) =>
        new() { type = type, size = (uint)size, adapterId = adapter, id = id };
}
