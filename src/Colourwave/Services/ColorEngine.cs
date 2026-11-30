using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using Colourwave.Core;
using Colourwave.Native;

namespace Colourwave.Services;

public enum GammaStatus { Unknown, Ok, Limited, Failed, Inactive }

/// <summary>
/// Applies colour settings to real displays:
///  • tone/colour → per-display hardware gamma ramp (GDI SetDeviceGammaRamp), with smooth transitions;
///  • saturation/vibrance → NVIDIA Digital Vibrance per display when present, else the Windows
///    Magnification full-screen colour matrix.
/// Originals are captured and stored in a recovery file so they can always be restored, even after a crash.
/// </summary>
public sealed class ColorEngine : IDisposable
{
    sealed class Slot
    {
        public required string Gdi;
        public IntPtr Hdc;
        public double[][] Original = ColorMath.Identity();
        public double[][] Current = ColorMath.Identity();   // what we last pushed (pre-driver)
        public double[][]? Readback;                          // what the driver reports after a push
        public double[][] From = ColorMath.Identity(), To = ColorMath.Identity();
        public long StartTicks; public double DurationMs; public bool Animating;
        public GammaStatus Status = GammaStatus.Unknown;
        public bool Touched;
    }

    sealed class Recovery
    {
        public bool CleanExit { get; set; } = true;
        public bool LeftAdjusted { get; set; }
        public Dictionary<string, ushort[]> Ramps { get; set; } = new();
        public Dictionary<string, int> Dvc { get; set; } = new();
    }

    readonly Dictionary<string, Slot> _slots = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, string> _satBackend = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, int> _lastDvc = new(StringComparer.OrdinalIgnoreCase);
    readonly string _recoveryPath;
    readonly Recovery _recovery;
    readonly bool _trustStored;
    readonly DispatcherTimer _timer;
    readonly List<IDriverSaturation> _drivers = new();
    readonly Dictionary<string, IDriverSaturation> _driverFor = new(StringComparer.OrdinalIgnoreCase);
    bool _magReady, _magTried, _matrixActive;
    AppSettings _settings;

    /// <summary>Name of the driver saturation path in use, or null when only the Windows matrix is available.</summary>
    public string? DriverName => _driverFor.Values.FirstOrDefault()?.Name ?? _drivers.FirstOrDefault()?.Name;
    public bool MatrixAvailable { get { EnsureMag(); return _magReady; } }
    /// <summary>Raised when Windows refuses a ramp (Limited = applied at reduced strength).</summary>
    public event Action<string, GammaStatus>? GammaProblem;

    public ColorEngine(string recoveryPath, AppSettings settings)
    {
        _settings = settings;
        _recoveryPath = recoveryPath;
        Recovery? rec = null;
        try { if (File.Exists(recoveryPath)) rec = Json.Deserialize<Recovery>(File.ReadAllText(recoveryPath)); } catch { }
        _recovery = rec ?? new Recovery();
        // If we crashed or deliberately left adjustments on screen, the live ramps are ours: trust what we stored.
        _trustStored = rec != null && (!rec.CleanExit || rec.LeftAdjusted);
        if (!_trustStored) { _recovery.Ramps.Clear(); _recovery.Dvc.Clear(); }
        _recovery.CleanExit = false; _recovery.LeftAdjusted = false;
        if (NvApi.TryCreate() is { } nv) _drivers.Add(nv);
        if (AdlApi.TryCreate() is { } adl) _drivers.Add(adl);
        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
        _timer.Tick += (_, _) => Step();
    }

    public void UpdateSettings(AppSettings s) => _settings = s;

    /// <summary>Sync with the current display list: opens DCs and captures original ramps for new displays.</summary>
    public void SetDisplays(IEnumerable<DisplayInfo> displays)
    {
        var active = displays.Where(d => d.IsActive).Select(d => d.GdiName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var gone in _slots.Keys.Where(k => !active.Contains(k)).ToList())
        {
            if (_slots[gone].Hdc != IntPtr.Zero) Win32.DeleteDC(_slots[gone].Hdc);
            _slots.Remove(gone);
        }
        foreach (var gdi in active)
        {
            if (_slots.TryGetValue(gdi, out var existing))
            {
                // Display mode changes can invalidate DCs; reopen.
                if (existing.Hdc != IntPtr.Zero) Win32.DeleteDC(existing.Hdc);
                existing.Hdc = Win32.CreateDC("DISPLAY", gdi, null, IntPtr.Zero);
                continue;
            }
            var slot = new Slot { Gdi = gdi, Hdc = Win32.CreateDC("DISPLAY", gdi, null, IntPtr.Zero) };
            if (_recovery.Ramps.TryGetValue(gdi, out var stored) && stored.Length == 768)
                slot.Original = ColorMath.FromWords(stored);
            else
            {
                var live = Read(slot);
                slot.Original = live != null && _settings.PreserveCalibration && ColorMath.LooksLikeCalibration(live) ? live : ColorMath.Identity();
                _recovery.Ramps[gdi] = ColorMath.ToWords(slot.Original);
            }
            slot.Current = slot.Original;
            _slots[gdi] = slot;

        }
        foreach (var adl in _drivers.OfType<AdlApi>()) { try { adl.Refresh(); } catch { } }
        _driverFor.Clear();
        foreach (var gdi in active)
        {
            foreach (var drv in _drivers)
            {
                int? level = null;
                try { level = drv.GetLevel(gdi); } catch { }
                if (level == null) continue;
                _driverFor[gdi] = drv;
                _recovery.Dvc.TryAdd(gdi, level.Value); // the user's own level, restored on exit
                break;
            }
        }
        SaveRecovery();
    }

    public GammaStatus Status(string gdi) => _slots.TryGetValue(gdi, out var s) ? s.Status : GammaStatus.Inactive;
    public string SaturationBackend(string gdi) => _satBackend.TryGetValue(gdi, out var b) ? b : "Not in use";

    /// <summary>Set a display's target. <paramref name="s"/> = null shows the original (unadjusted) output.</summary>
    public void Apply(string gdi, ColorSettings? s, double transitionMs)
    {
        if (!_slots.TryGetValue(gdi, out var slot)) return;
        var ours = s == null || s.IsDefault ? ColorMath.Identity() : ColorMath.BuildRamp(s);
        var target = ColorMath.Compose(ours, slot.Original);
        slot.Touched = true;
        if (_settings.Animations == AnimationLevel.Off || transitionMs <= 0)
        {
            slot.Animating = false; slot.To = target;
            Push(slot, target, final: true);
            return;
        }
        slot.From = slot.Current; slot.To = target;
        slot.StartTicks = Stopwatch.GetTimestamp(); slot.DurationMs = transitionMs;
        slot.Animating = true;
        if (!_timer.IsEnabled) _timer.Start();
    }

    void Step()
    {
        bool any = false;
        foreach (var slot in _slots.Values.Where(s => s.Animating))
        {
            double t = Stopwatch.GetElapsedTime(slot.StartTicks).TotalMilliseconds / slot.DurationMs;
            if (t >= 1) { slot.Animating = false; Push(slot, slot.To, final: true); continue; }
            double e = 1 - Math.Pow(1 - t, 3); // ease-out cubic
            Push(slot, ColorMath.Lerp(slot.From, slot.To, e), final: false);
            any = true;
        }
        if (!any) _timer.Stop();
    }

    void Push(Slot slot, double[][] ramp, bool final)
    {
        if (slot.Hdc == IntPtr.Zero) { slot.Status = GammaStatus.Failed; return; }
        if (Win32.SetDeviceGammaRamp(slot.Hdc, ColorMath.ToWords(ramp)))
        {
            slot.Current = ramp;
            if (final) { slot.Status = GammaStatus.Ok; slot.Readback = Read(slot); }
            return;
        }
        if (!final) return; // skip a rejected intermediate frame

        // Windows rejects ramps that stray too far from linear (unless the gamma range is unlocked).
        // Find the strongest blend toward the original that is accepted.
        double lo = 0, hi = 1; double[][]? best = null;
        for (int i = 0; i < 7; i++)
        {
            double mid = (lo + hi) / 2;
            var r = ColorMath.Lerp(slot.Original, ramp, mid);
            if (Win32.SetDeviceGammaRamp(slot.Hdc, ColorMath.ToWords(r))) { lo = mid; best = r; } else hi = mid;
        }
        if (best != null && lo > 0.05)
        {
            Win32.SetDeviceGammaRamp(slot.Hdc, ColorMath.ToWords(best));
            slot.Current = best; slot.Readback = Read(slot);
            Report(slot, GammaStatus.Limited);
        }
        else Report(slot, GammaStatus.Failed);
    }

    void Report(Slot slot, GammaStatus status)
    {
        bool changed = slot.Status != status;
        slot.Status = status;
        if (changed) GammaProblem?.Invoke(slot.Gdi, status);
    }

    static double[][]? Read(Slot slot)
    {
        var w = new ushort[768];
        return slot.Hdc != IntPtr.Zero && Win32.GetDeviceGammaRamp(slot.Hdc, w) ? ColorMath.FromWords(w) : null;
    }

    /// <summary>Re-push ramps that a game, driver, sleep/resume or lock screen has reset. Cheap enough to call every few seconds.</summary>
    public int Enforce()
    {
        int fixedCount = 0;
        foreach (var slot in _slots.Values.Where(s => s.Touched && !s.Animating && s.Readback != null))
        {
            var live = Read(slot);
            if (live == null || ColorMath.MaxDiff(live, slot.Readback!) <= 3 / 255.0) continue;
            if (Win32.SetDeviceGammaRamp(slot.Hdc, ColorMath.ToWords(slot.Current))) { slot.Readback = Read(slot); fixedCount++; }
        }
        return fixedCount;
    }

    /// <summary>Re-send the current ramps unconditionally. Exclusive-fullscreen games reset gamma through DXGI,
    /// which GetDeviceGammaRamp does not always report, so comparing is not enough there.</summary>
    public void ForceReapply()
    {
        foreach (var slot in _slots.Values.Where(s => s.Touched && !s.Animating && s.Hdc != IntPtr.Zero))
            Win32.SetDeviceGammaRamp(slot.Hdc, ColorMath.ToWords(slot.Current));
    }

    /// <summary>Force every touched display to be re-pushed (after resume, unlock or display change).</summary>
    public void ReapplyAll()
    {
        foreach (var slot in _slots.Values.Where(s => s.Touched))
        {
            slot.Animating = false;
            Push(slot, slot.To, final: true);
        }
    }

    /// <summary>Saturation for all displays at once (the Windows matrix is global, the NVIDIA path is per display).</summary>
    /// <param name="displays">Selected display first. ToneViaMatrix = this display cannot use its gamma ramp (HDR, refused by driver).</param>
    public void ApplySaturation(IReadOnlyList<(string Gdi, ColorSettings? Settings, bool ToneViaMatrix)> displays)
    {
        _satBackend.Clear();
        var pref = _settings.Saturation;
        float[]? matrix = null;

        foreach (var (gdi, s, toneViaMatrix) in displays)
        {
            double factor = s == null ? 1 : ColorMath.SaturationFactor(s);
            var drv = _driverFor.GetValueOrDefault(gdi);
            // No gamma ramp on this display: approximate everything linear (incl. saturation) with the Windows matrix.
            if (toneViaMatrix && s != null && !s.IsDefault && matrix == null && pref != Core.SaturationBackend.Driver)
            {
                ResetDriver(gdi);
                matrix = ColorMath.LinearMatrix(s);
                _satBackend[gdi] = "Windows colour matrix (tone + saturation)";
                continue;
            }
            if (pref == Core.SaturationBackend.Off) { ResetDriver(gdi); continue; }

            bool useDriver = drv != null && pref != Core.SaturationBackend.WindowsMatrix
                && (factor >= 1 || drv.CanDesaturate || pref == Core.SaturationBackend.Driver);
            if (useDriver)
            {
                int level = drv!.LevelFor(gdi, factor, _recovery.Dvc[gdi]);
                if (SetDriver(gdi, drv, level))
                {
                    _satBackend[gdi] = drv.Name;
                    if (factor >= 1 || drv.CanDesaturate) continue;
                }
            }
            else ResetDriver(gdi);

            if (Math.Abs(factor - 1) > 0.001 && pref != Core.SaturationBackend.Driver && matrix == null)
            {
                matrix = ColorMath.SaturationMatrix(factor);
                _satBackend[gdi] = "Windows colour matrix";
            }
        }

        SetMatrix(matrix);
        if (matrix != null && !_magReady)
            foreach (var k in _satBackend.Where(kv => kv.Value.StartsWith("Windows colour matrix")).Select(kv => kv.Key).ToList())
                _satBackend[k] = "Unavailable";
    }

    bool SetDriver(string gdi, IDriverSaturation drv, int level)
    {
        if (_lastDvc.TryGetValue(gdi, out var last) && last == level) return true;
        bool ok = false;
        try { ok = drv.SetLevel(gdi, level); } catch { }
        if (ok) _lastDvc[gdi] = level;
        return ok;
    }

    void ResetDriver(string gdi)
    {
        if (_driverFor.TryGetValue(gdi, out var drv) && _recovery.Dvc.TryGetValue(gdi, out var orig)) SetDriver(gdi, drv, orig);
    }

    /// <summary>Forget cached driver levels so the next ApplySaturation re-sends them (a game or mode switch may have reset them).</summary>
    public void InvalidateDriverCache() => _lastDvc.Clear();

    void EnsureMag()
    {
        if (_magTried) return;
        _magTried = true;
        try { _magReady = Win32.MagInitialize(); } catch { _magReady = false; }
    }

    void SetMatrix(float[]? matrix)
    {
        if (matrix == null && !_matrixActive) return;
        EnsureMag();
        if (!_magReady) return;
        var effect = new Win32.MAGCOLOREFFECT { transform = matrix ?? ColorMath.SaturationMatrix(1) };
        try { Win32.MagSetFullscreenColorEffect(ref effect); _matrixActive = matrix != null; } catch { }
    }

    /// <summary>Instant return to original output on every display (used by emergency reset and exit).</summary>
    public void RestoreAll()
    {
        {
            foreach (var slot in _slots.Values)
            {
                slot.Animating = false;
                if (slot.Hdc == IntPtr.Zero) continue;
                if (!Win32.SetDeviceGammaRamp(slot.Hdc, ColorMath.ToWords(slot.Original)))
                    Win32.SetDeviceGammaRamp(slot.Hdc, ColorMath.ToWords(ColorMath.Identity()));
                slot.Current = slot.Original; slot.To = slot.Original; slot.Readback = Read(slot);
            }
            _lastDvc.Clear();
            foreach (var gdi in _recovery.Dvc.Keys.ToList()) ResetDriver(gdi);
            SetMatrix(null);
        }
    }

    void SaveRecovery()
    {
        try { Storage.WriteAtomic(_recoveryPath, Json.Serialize(_recovery)); } catch { }
    }

    public void Dispose()
    {
        _timer.Stop();
        foreach (var s in _slots.Values) if (s.Hdc != IntPtr.Zero) Win32.DeleteDC(s.Hdc);
        _slots.Clear();
        if (_magReady) { try { Win32.MagUninitialize(); } catch { } }
    }

    /// <summary>Marks the session as ended cleanly without touching the screen.</summary>
    public void MarkClean(bool leftAdjusted)
    {
        _recovery.CleanExit = true; _recovery.LeftAdjusted = leftAdjusted;
        SaveRecovery();
    }
}
