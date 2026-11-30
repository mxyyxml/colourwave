using System.IO;
using System.Diagnostics;
using System.Net.Http;
using Colourwave.Core;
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
            using var p = Process.Start(new ProcessStartInfo(System32("reg.exe"), args) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden });
            p?.WaitForExit(15000);
            return p?.ExitCode == 0;
        }
        catch { return false; } // UAC cancelled
    }

    static string System32(string exe) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), exe);

    /// <summary>Opens an https link or an existing folder. Anything else (files, other schemes) is refused.</summary>
    public static void OpenUrl(string url)
    {
        bool ok = Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps || Directory.Exists(url);
        if (!ok) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    public const string ReleasesUrl = "https://github.com/mxyyxml/colourwave/releases";

    static HttpClient Http(int seconds) => new(new HttpClientHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 5 })
    {
        Timeout = TimeSpan.FromSeconds(seconds),
        DefaultRequestHeaders = { { "User-Agent", "Colourwave-Updater" } },
    };

    /// <summary>Newer, complete release from GitHub, or null (up to date, offline, or the release is missing its checksums).</summary>
    public static async Task<ReleaseInfo?> CheckForUpdateAsync(Version current)
    {
        try
        {
            using var http = Http(10);
            return Updates.Parse(await http.GetStringAsync(Updates.LatestReleaseApi), current);
        }
        catch { return null; }
    }

    static string Quote(string path) => path.Replace("'", "''"); // PowerShell single-quoted literal

    static string UpdateFolder => Path.Combine(Path.GetTempPath(), "Colourwave-Update");

    /// <summary>Downloads the installer and verifies it against the release's SHA256SUMS.txt. Returns the verified path.</summary>
    public static async Task<string> DownloadUpdateAsync(ReleaseInfo r)
    {
        using var http = Http(600);
        var sums = await http.GetStringAsync(r.ChecksumsUrl);
        var expected = Updates.ExpectedHash(sums, r.InstallerName) ?? throw new InvalidDataException("The release has no checksum for its installer.");

        Directory.CreateDirectory(UpdateFolder);
        var path = Path.Combine(UpdateFolder, r.InstallerName);
        var tmp = path + ".part";
        using (var resp = await http.GetAsync(r.InstallerUrl, HttpCompletionOption.ResponseHeadersRead))
        {
            resp.EnsureSuccessStatusCode();
            // Redirects must stay on GitHub's own hosts.
            if (!Updates.IsTrustedUrl(resp.RequestMessage?.RequestUri?.ToString())) throw new InvalidDataException("The download was redirected to an untrusted host.");
            if (resp.Content.Headers.ContentLength > Updates.MaxInstallerBytes) throw new InvalidDataException("The update is unexpectedly large.");
            await using var src = await resp.Content.ReadAsStreamAsync();
            await using var dst = File.Create(tmp);
            var buf = new byte[81920]; long total = 0; int n;
            while ((n = await src.ReadAsync(buf)) > 0)
            {
                if ((total += n) > Updates.MaxInstallerBytes) throw new InvalidDataException("The update is unexpectedly large.");
                await dst.WriteAsync(buf.AsMemory(0, n));
            }
        }
        string actual;
        using (var fs = File.OpenRead(tmp)) actual = Updates.Sha256(fs);
        if (actual != expected) { File.Delete(tmp); throw new InvalidDataException("The downloaded update failed its integrity check and was deleted."); }
        File.Move(tmp, path, true);
        return path;
    }

    /// <summary>Runs the verified installer silently once this process has exited (the installer relaunches the app).</summary>
    public static void LaunchInstallerAfterExit(string installer, bool relaunch)
    {
        if (!File.Exists(installer) || !installer.StartsWith(UpdateFolder, StringComparison.OrdinalIgnoreCase)) return;
        int pid = Environment.ProcessId;
        // Wait for our PID to exit so the installer's AppMutex check passes, then install.
        var script = $"Wait-Process -Id {pid} -Timeout 30 -ErrorAction SilentlyContinue; Start-Process -Wait -FilePath '{Quote(installer)}' -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART'"
            + (relaunch && ExePath.Length > 0 ? $"; Start-Process -FilePath '{Quote(ExePath)}'" : "");
        Process.Start(new ProcessStartInfo(System32(@"WindowsPowerShell\v1.0\powershell.exe"))
        {
            ArgumentList = { "-NoProfile", "-NonInteractive", "-WindowStyle", "Hidden", "-Command", script },
            UseShellExecute = false, CreateNoWindow = true,
        });
    }
}
