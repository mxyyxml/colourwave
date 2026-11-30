using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;
using Microsoft.Win32;

namespace Colourwave.Services;

/// <summary>Startup registration, gamma range unlock and update checks.</summary>
public static class WindowsIntegration
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string AppName = "Colourwave";
    const string IcmKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ICM";

    public static string ExePath => Environment.ProcessPath ?? "";

    public static void SetLaunchOnStartup(bool enable)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enable) key.SetValue(AppName, $"\"{ExePath}\" --tray");
        else key.DeleteValue(AppName, false);
    }

    public static bool IsLaunchOnStartup()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(AppName) is string s && s.Contains(ExePath, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Windows limits how far a gamma ramp may deviate from linear unless GdiIcmGammaRange = 256.</summary>
    public static bool IsGammaRangeUnlocked()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(IcmKey);
            return key?.GetValue("GdiIcmGammaRange") is int v && v >= 256;
        }
        catch { return false; }
    }

    /// <summary>Asks for elevation (UAC) and writes the documented registry value. Returns false if the user declined.</summary>
    public static bool SetGammaRangeUnlocked(bool unlock)
    {
        var args = unlock
            ? $"add \"HKLM\\{IcmKey}\" /v GdiIcmGammaRange /t REG_DWORD /d 256 /f"
            : $"delete \"HKLM\\{IcmKey}\" /v GdiIcmGammaRange /f";
        try
        {
            using var p = Process.Start(new ProcessStartInfo("reg.exe", args) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden });
            p?.WaitForExit(15000);
            return p?.ExitCode == 0;
        }
        catch { return false; } // UAC cancelled
    }

    public static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    public const string ReleasesUrl = "https://github.com/mxyyxml/colourwave/releases";

    /// <summary>Returns the newer version tag, or null if up to date / unreachable.</summary>
    public static async Task<string?> CheckForUpdateAsync(Version current)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Colourwave-UpdateCheck");
            var json = await http.GetStringAsync("https://api.github.com/repos/mxyyxml/colourwave/releases/latest");
            using var doc = JsonDocument.Parse(json);
            var tag = doc.RootElement.GetProperty("tag_name").GetString() ?? "";
            return Version.TryParse(tag.TrimStart('v', 'V'), out var latest) && latest > current ? tag : null;
        }
        catch { return null; }
    }
}
