using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Threading;
using Colourwave.Core;
using Colourwave.Services;
using Colourwave.Views;

namespace Colourwave.ViewModels;

public enum ToastKind { Info, Success, Warning, Error }

public sealed class Toast : Observable
{
    public required string Title { get; init; }
    public string Message { get; init; } = "";
    public ToastKind Kind { get; init; }
    public string? ActionText { get; init; }
    public RelayCommand? Action { get; init; }
    public RelayCommand? Dismiss { get; set; }
    public bool HasAction => ActionText != null;
    public string Glyph => Kind switch { ToastKind.Success => "", ToastKind.Warning => "", ToastKind.Error => "", _ => "" };
}

/// <summary>Application state and behaviour. Split across partial files: core/displays (this), library, automation & settings.</summary>
public sealed partial class MainViewModel : Observable
{
    readonly Storage _storage;
    public AppSettings Settings { get; private set; }
    public ColorEngine Engine { get; }

    readonly DispatcherTimer _commitTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly DispatcherTimer _enforceTimer = new();
    readonly DispatcherTimer _fullscreenTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    IntPtr _lastForeground;
    bool _fullscreen;
    DateTime _lastForcedPush;
    readonly List<DateTime> _burst = new();
    readonly HashSet<DisplayViewModel> _dirty = new();
    double? _nextTransition;
    bool _loaded;

    DisplayViewModel? _selected;
    string _page = "dashboard";
    string _compareMode = "Tuned";
    bool _holding;

    public ObservableCollection<DisplayViewModel> Displays { get; } = new();
    public ObservableCollection<DisplayViewModel> ActiveDisplays { get; } = new();
    public ObservableCollection<Toast> Toasts { get; } = new();

    public MainViewModel(Storage storage, AppSettings settings, ColorEngine engine)
    {
        _storage = storage;
        Settings = settings;
        Engine = engine;
        _commitTimer.Tick += (_, _) => CommitDirty();
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveAll(); };
        _enforceTimer.Tick += (_, _) => { if (Engine.Enforce() > 0) RefreshStatuses(); };
        _fullscreenTimer.Tick += (_, _) => FullscreenGuard();
        Engine.GammaProblem += OnGammaProblem;
        CreateCommands();
        CreateLibraryCommands();
        CreateAutomationCommands();
    }

    public void Initialize()
    {
        LoadLibrary();
        RefreshDisplays(initial: true);
        foreach (var w in _storage.Warnings) Notify("Settings recovered", w, ToastKind.Warning);
        _loaded = true;
        ApplyEnforceInterval();
        ScheduleReapplyBurst();
        InitAutomation();
        ShowOnboarding = !Settings.FirstRunDone;
        StartUpdateChecks();
    }

    // ── Navigation ─────────────────────────────────────────────
    public string Page { get => _page; set { if (Set(ref _page, value)) { Raise(nameof(IsEditorPage)); CancelPreviewIfLeaving(); } } }
    public bool IsEditorPage => Page is "dashboard" or "tuning" or "rgb" or "curves";
    public RelayCommand Navigate { get; private set; } = null!;

    // ── Displays ───────────────────────────────────────────────
    public DisplayViewModel? Selected
    {
        get => _selected;
        set
        {
            if (value == _selected || value == null && ActiveDisplays.Count > 0) return; // ignore transient nulls from bound lists
            CancelPreview();
            _selected = value;
            foreach (var d in Displays) d.IsSelected = d == value;
            Raise();
            Raise(nameof(HasSelection)); Raise(nameof(CanUndo)); Raise(nameof(CanRedo));
            UpdateActiveFlags();
        }
    }
    public bool HasSelection => _selected != null;
    public bool NoDisplays => ActiveDisplays.Count == 0;
    public int DisplayCount => ActiveDisplays.Count;

    public void RefreshDisplays(bool initial = false)
    {
        List<DisplayInfo> infos;
        try { infos = DisplayService.Enumerate(); }
        catch (Exception ex) { App.Log(ex); infos = new(); }
        Engine.SetDisplays(infos);

        var byKey = Displays.ToDictionary(d => d.Key);
        var seen = new HashSet<string>();
        foreach (var info in infos)
        {
            seen.Add(info.Key);
            if (byKey.TryGetValue(info.Key, out var d)) { d.Info = info; continue; }
            if (!Settings.Displays.TryGetValue(info.Key, out var state))
                state = DisplayState.FindMoved(Settings.Displays, info.Name, infos.Select(i => i.Key).ToList()); // same monitor, new port/driver
            d = new DisplayViewModel(info, Settings.RememberLastProfile ? state : null);
            d.Settings.Changed += () => OnEdited(d);
            d.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(DisplayViewModel.Enabled)) return;
                Push(d, TransitionMs); ApplySaturation(); ScheduleSave();
            };
            Displays.Add(d);
            if (!initial && info.IsActive) Notify("Display connected", $"{info.Name} ({info.Resolution}) is ready.", ToastKind.Info);
        }
        foreach (var gone in Displays.Where(d => !seen.Contains(d.Key)).ToList())
        {
            Settings.Displays[gone.Key] = gone.ToState(); // keep its settings for when it returns
            Displays.Remove(gone);
            Notify("Display disconnected", $"{gone.Name} was removed. Its settings are kept for when it reconnects.", ToastKind.Info);
        }

        // Sync in place: clearing would make bound ComboBoxes push null selections back into settings.
        var wanted = Displays.Where(d => d.Info.IsActive).OrderByDescending(d => d.Info.IsPrimary).ThenBy(d => d.Info.Number).ToList();
        foreach (var d in ActiveDisplays.Where(d => !wanted.Contains(d)).ToList()) ActiveDisplays.Remove(d);
        for (int i = 0; i < wanted.Count; i++)
        {
            int at = ActiveDisplays.IndexOf(wanted[i]);
            if (at < 0) ActiveDisplays.Insert(i, wanted[i]);
            else if (at != i) ActiveDisplays.Move(at, i);
        }
        foreach (var d in Displays) d.IsDefault = d.Key == Settings.DefaultDisplay;
        LayoutMap();

        if (_selected == null || !ActiveDisplays.Contains(_selected))
            Selected = ActiveDisplays.FirstOrDefault(d => d.Key == Settings.DefaultDisplay) ?? ActiveDisplays.FirstOrDefault();

        foreach (var d in ActiveDisplays) { UpdateModified(d); Push(d, initial ? TransitionMs : 0); }
        ApplySaturation();
        Raise(nameof(NoDisplays)); Raise(nameof(DisplayCount));
        RefreshStatuses();
    }

    void LayoutMap()
    {
        var act = Displays.Where(d => d.Info.IsActive && d.Info.Width > 0).ToList();
        if (act.Count == 0) return;
        double minX = act.Min(d => d.Info.X), minY = act.Min(d => d.Info.Y);
        double w = act.Max(d => d.Info.X + d.Info.Width) - minX, h = act.Max(d => d.Info.Y + d.Info.Height) - minY;
        double scale = Math.Min(520 / w, 150 / h);
        double ox = (560 - w * scale) / 2, oy = (170 - h * scale) / 2;
        foreach (var d in act)
        {
            d.MapLeft = ox + (d.Info.X - minX) * scale + 3; d.MapTop = oy + (d.Info.Y - minY) * scale + 3;
            d.MapWidth = Math.Max(20, d.Info.Width * scale - 6); d.MapHeight = Math.Max(14, d.Info.Height * scale - 6);
        }
    }

    // ── Live pipeline ──────────────────────────────────────────
    double TransitionMs => Settings.Animations switch { AnimationLevel.Full => Settings.TransitionMs, AnimationLevel.Reduced => Math.Min(Settings.TransitionMs, 100), _ => 0 };
    double InteractiveMs => Settings.Animations == AnimationLevel.Full ? 50 : 0;

    void OnEdited(DisplayViewModel d)
    {
        if (!_loaded) return;
        Push(d, _nextTransition ?? InteractiveMs);
        _nextTransition = null;
        ApplySaturation();
        _dirty.Add(d);
        _commitTimer.Stop(); _commitTimer.Start();
    }

    ColorSettings? Effective(DisplayViewModel d)
    {
        if (!GlobalEnabled || !d.Enabled || _holding || CompareMode == "Original") return null;
        if (CompareMode == "Previous" && d.PreviousSettings != null) return d.PreviousSettings;
        return d.Settings;
    }

    void Push(DisplayViewModel d, double ms)
    {
        if (!d.Info.IsActive) return;
        Engine.Apply(d.Gdi, Effective(d), ms);
    }

    void ApplyAll(double ms)
    {
        foreach (var d in ActiveDisplays) Push(d, ms);
        ApplySaturation();
    }

    void ApplySaturation()
    {
        var order = ActiveDisplays.OrderByDescending(d => d == _selected);
        Engine.ApplySaturation(order.Select(d => (d.Gdi, Effective(d), d.Info.HdrEnabled || Engine.Status(d.Gdi) == GammaStatus.Failed)).ToList());
        foreach (var d in ActiveDisplays) d.SaturationBackend = Engine.SaturationBackend(d.Gdi);
        Raise(nameof(SaturationInfo));
    }

    void CommitDirty()
    {
        _commitTimer.Stop();
        foreach (var d in _dirty)
        {
            if (_preview?.Display != d) d.History.Commit(d.Settings);
            UpdateModified(d);
        }
        _dirty.Clear();
        Raise(nameof(CanUndo)); Raise(nameof(CanRedo));
        RefreshStatuses();
        ScheduleSave();
    }

    void UpdateModified(DisplayViewModel d)
    {
        var src = Find(d.ProfileId);
        d.IsModified = src != null && !d.Settings.SameAs(src.Model.Settings);
        d.SourceName = src?.Name ?? (d.Settings.IsDefault ? "Original colours" : "Custom");
        if (d == _selected) { Raise(nameof(ActiveProfileName)); Raise(nameof(CanSaveToProfile)); }
    }

    void RefreshStatuses()
    {
        foreach (var d in Displays)
        {
            d.GammaStatus = !d.Info.IsActive ? "Inactive" : d.Info.HdrEnabled ? "HDR on · tone via Windows colour matrix" : Engine.Status(d.Gdi) switch
            {
                GammaStatus.Ok => "Hardware gamma ramp active",
                GammaStatus.Limited => "Limited by Windows: unlock full range in Settings",
                GammaStatus.Failed => "Ramp refused · tone via Windows colour matrix",
                _ => "Ready",
            };
        }
        Raise(nameof(StatusLine));
    }

    void OnGammaProblem(string gdi, GammaStatus status)
    {
        var d = Displays.FirstOrDefault(x => x.Gdi == gdi);
        if (d == null) return;
        RefreshStatuses();
        ApplySaturation(); // a failed ramp moves tone adjustments onto the Windows colour matrix
        if (status == GammaStatus.Limited && !WindowsIntegration.IsGammaRangeUnlocked())
            Notify("Adjustment range limited", $"Windows only allows part of this adjustment on {d.Name}. Unlock the full range to apply it completely.",
                ToastKind.Warning, "Unlock", () => UnlockGammaRange.Execute(null));
        else if (status == GammaStatus.Failed)
            Notify("Display not adjustable", d.Info.HdrEnabled
                ? $"{d.Name} has HDR enabled, which bypasses gamma ramps. Brightness, contrast, colour and saturation now use the Windows colour matrix; turn HDR off for gamma and curves."
                : $"The driver for {d.Name} refused the gamma ramp. Brightness, contrast, colour and saturation now use the Windows colour matrix instead; gamma and curves need a driver update.", ToastKind.Warning);
    }

    void ScheduleSave() { _saveTimer.Stop(); _saveTimer.Start(); }

    public void SaveAll()
    {
        try
        {
            foreach (var d in Displays) Settings.Displays[d.Key] = d.ToState();
            Settings.DefaultDisplay ??= ActiveDisplays.FirstOrDefault(d => d.Info.IsPrimary)?.Key;
            _storage.SaveSettings(Settings);
            _storage.SaveProfiles(Settings, Profiles.Select(p => p.Model));
            _storage.SaveUserPresets(Settings, Presets.Where(p => !p.IsBuiltIn).Select(p => p.Model));
        }
        catch (Exception ex)
        {
            App.Log(ex);
            Notify("Could not save", ex.Message, ToastKind.Error);
        }
    }

    // ── Global state, compare, undo ────────────────────────────
    public bool GlobalEnabled
    {
        get => Settings.AdjustmentsEnabled;
        set
        {
            if (Settings.AdjustmentsEnabled == value) return;
            Settings.AdjustmentsEnabled = value;
            Raise(); Raise(nameof(StatusLine));
            ApplyAll(TransitionMs);
            ScheduleSave();
        }
    }

    /// <summary>"Tuned", "Original" or "Previous".</summary>
    public string CompareMode
    {
        get => _compareMode;
        set { if (Set(ref _compareMode, value)) { ApplyAll(TransitionMs); Raise(nameof(StatusLine)); } }
    }

    public bool HoldingOriginal
    {
        get => _holding;
        set { if (Set(ref _holding, value)) { ApplyAll(0); Raise(nameof(StatusLine)); } }
    }

    public bool CanUndo => _selected?.History.CanUndo == true;
    public bool CanRedo => _selected?.History.CanRedo == true;
    public string ActiveProfileName => _selected == null ? "—" : _selected.SourceName + (_selected.IsModified ? " (edited)" : "");
    public string SaturationInfo => _selected?.SaturationBackend is { Length: > 0 } b ? b : "Not in use";

    public string StatusLine =>
        !GlobalEnabled ? "Adjustments off" : _holding || CompareMode == "Original" ? "Showing original colours"
        : CompareMode == "Previous" ? "Showing previous profile" : _fullscreen ? "Fullscreen game · holding colours" : $"Live on {DisplayCount} display{(DisplayCount == 1 ? "" : "s")}";

    public RelayCommand Undo { get; private set; } = null!;
    public RelayCommand Redo { get; private set; } = null!;
    public RelayCommand ResetSelected { get; private set; } = null!;
    public RelayCommand ResetGroup { get; private set; } = null!;
    public RelayCommand CopyToAll { get; private set; } = null!;
    public RelayCommand SelectDisplay { get; private set; } = null!;
    public RelayCommand SetDefaultDisplay { get; private set; } = null!;
    public RelayCommand RefreshDisplaysCommand { get; private set; } = null!;
    public RelayCommand ToggleEnabled { get; private set; } = null!;
    public RelayCommand EmergencyResetCommand { get; private set; } = null!;
    public RelayCommand ApplyCurvePreset { get; private set; } = null!;
    public RelayCommand ResetCurveChannel { get; private set; } = null!;
    public RelayCommand DismissToast { get; private set; } = null!;

    void CreateCommands()
    {
        Navigate = new RelayCommand(p => Page = p as string ?? "dashboard");
        Undo = new RelayCommand(() => { if (_selected?.History.Undo() is { } s) _selected.Settings.CopyFrom(s); Raise(nameof(CanUndo)); Raise(nameof(CanRedo)); }, () => CanUndo);
        Redo = new RelayCommand(() => { if (_selected?.History.Redo() is { } s) _selected.Settings.CopyFrom(s); Raise(nameof(CanUndo)); Raise(nameof(CanRedo)); }, () => CanRedo);
        ResetSelected = new RelayCommand(() => { if (_selected == null) return; _nextTransition = TransitionMs; _selected.Settings.Reset(); Notify("Adjustments reset", "Undo is available if you change your mind.", ToastKind.Info, "Undo", () => Undo.Execute(null)); });
        ResetGroup = new RelayCommand(p => { if (_selected != null && p is string g) _selected.Settings.ResetGroup(g); });
        CopyToAll = new RelayCommand(() =>
        {
            if (_selected == null) return;
            foreach (var d in ActiveDisplays.Where(d => d != _selected))
            {
                d.PreviousSettings = d.Settings.Clone(); d.ProfileId = _selected.ProfileId;
                _nextTransition = TransitionMs; d.Settings.CopyFrom(_selected.Settings);
            }
            Notify("Copied to all displays", $"{ActiveDisplays.Count - 1} other display(s) now use these settings.", ToastKind.Success);
        }, () => ActiveDisplays.Count > 1);
        SelectDisplay = new RelayCommand(p => { if (p is DisplayViewModel d && d.Info.IsActive) Selected = d; });
        SetDefaultDisplay = new RelayCommand(p =>
        {
            if (p is not DisplayViewModel d) return;
            Settings.DefaultDisplay = d.Key;
            foreach (var x in Displays) x.IsDefault = x == d;
            ScheduleSave();
            Notify("Default display set", $"{d.Name} opens first and receives hotkey and game-profile changes.", ToastKind.Success);
        });
        RefreshDisplaysCommand = new RelayCommand(() => { RefreshDisplays(); Notify("Displays refreshed", $"{ActiveDisplays.Count} active display(s) found.", ToastKind.Info); });
        ToggleEnabled = new RelayCommand(() => GlobalEnabled = !GlobalEnabled);
        EmergencyResetCommand = new RelayCommand(EmergencyReset);
        ApplyCurvePreset = new RelayCommand(p =>
        {
            if (_selected == null || p is not string name) return;
            var c = _selected.Settings.Curves[CurveChannel == 0 ? -1 : CurveChannel - 1];
            c.Points = name switch
            {
                "soft" => new() { new(0, 0), new(0.25, 0.22), new(0.75, 0.79), new(1, 1) },
                "strong" => new() { new(0, 0), new(0.25, 0.17), new(0.75, 0.85), new(1, 1) },
                "lift" => new() { new(0, 0), new(0.12, 0.18), new(0.5, 0.55), new(1, 1) },
                "fade" => new() { new(0, 0.07), new(0.5, 0.52), new(1, 0.95) },
                "bright" => new() { new(0, 0), new(0.5, 0.6), new(1, 1) },
                "dark" => new() { new(0, 0), new(0.5, 0.42), new(1, 1) },
                _ => new() { new(0, 0), new(1, 1) },
            };
            _selected.Settings.NotifyAll();
        });
        ResetCurveChannel = new RelayCommand(p =>
        {
            if (_selected == null) return;
            if (p as string == "all") { var c = _selected.Settings.Curves; c.Master.Reset(); c.Red.Reset(); c.Green.Reset(); c.Blue.Reset(); }
            else _selected.Settings.Curves[CurveChannel == 0 ? -1 : CurveChannel - 1].Reset();
            _selected.Settings.NotifyAll();
        });
        DismissToast = new RelayCommand(p => { if (p is Toast t) Toasts.Remove(t); });
    }

    int _curveChannel;
    /// <summary>0 = master (RGB), 1 = red, 2 = green, 3 = blue.</summary>
    public int CurveChannel { get => _curveChannel; set => Set(ref _curveChannel, value); }

    /// <summary>Instantly returns every display to safe defaults (undoable per display).</summary>
    public void EmergencyReset()
    {
        CancelPreview();
        Engine.RestoreAll();
        _compareMode = "Tuned"; Raise(nameof(CompareMode));
        foreach (var d in Displays)
        {
            d.PreviousSettings = d.Settings.Clone();
            _nextTransition = 0;
            d.Settings.Reset();
            d.ProfileId = null;
        }
        _nextTransition = null;
        ApplyAll(0);
        App.Osd("Emergency reset", "All displays restored to original colours");
        Notify("Emergency reset", "All displays were returned to their original colours. Use Undo on each display to recover your settings.", ToastKind.Warning);
    }

    // ── Notifications ──────────────────────────────────────────
    public void Notify(string title, string message, ToastKind kind = ToastKind.Info, string? actionText = null, Action? action = null)
    {
        Toast final = null!;
        final = new Toast
        {
            Title = title, Message = message, Kind = kind, ActionText = actionText,
            Action = action == null ? null : new RelayCommand(() => { Toasts.Remove(final); action(); }),
            Dismiss = new RelayCommand(() => Toasts.Remove(final)),
        };
        Toasts.Add(final);
        while (Toasts.Count > 4) Toasts.RemoveAt(0);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(kind is ToastKind.Error or ToastKind.Warning || action != null ? 8 : 4.5) };
        timer.Tick += (_, _) => { timer.Stop(); Toasts.Remove(final); };
        timer.Start();
        App.TrayBalloon(title, message, kind);
    }

    // ── Shutdown ───────────────────────────────────────────────
    public void Shutdown()
    {
        _commitTimer.Stop(); _saveTimer.Stop(); _enforceTimer.Stop(); _fullscreenTimer.Stop(); _holdTimer.Stop(); _updateTimer.Stop();
        CancelPreview();
        CommitDirty();
        SaveAll();
        StopAutomation();
        if (Settings.RestoreOnExit) Engine.RestoreAll();
        Engine.MarkClean(leftAdjusted: !Settings.RestoreOnExit);
        Engine.Dispose();
        HandOffUpdate(force: _installRequested);
    }

    void ApplyEnforceInterval()
    {
        _enforceTimer.Stop();
        _fullscreenTimer.Stop();
        if (Settings.EnforceSeconds > 0)
        {
            _enforceTimer.Interval = TimeSpan.FromSeconds(Settings.EnforceSeconds); _enforceTimer.Start();
            _fullscreenTimer.Start();
        }
    }

    public bool FullscreenActive => _fullscreen;

    /// <summary>Re-apply a few times over the next half minute: drivers that are still loading (startup, resume) can drop the first ramp.</summary>
    void ScheduleReapplyBurst()
    {
        var now = DateTime.UtcNow;
        foreach (var sec in new[] { 2, 6, 15, 30 }) _burst.Add(now.AddSeconds(sec));
    }

    /// <summary>
    /// Exclusive-fullscreen games reset gamma when they create their swapchain, change mode or regain focus,
    /// often through DXGI in a way GetDeviceGammaRamp does not report. So: on every focus change re-push a few
    /// times over the next seconds, and while a fullscreen app is in front re-push periodically. Pushing an
    /// identical ramp is invisible and cheap.
    /// </summary>
    void FullscreenGuard()
    {
        var fg = Native.Win32.GetForegroundWindow();
        bool fs = Native.Win32.FullscreenAppInForeground();
        var now = DateTime.UtcNow;
        if (fg != _lastForeground || fs != _fullscreen)
        {
            _lastForeground = fg;
            if (fs != _fullscreen) { _fullscreen = fs; Raise(nameof(FullscreenActive)); Raise(nameof(StatusLine)); }
            foreach (var ms in new[] { 300, 1500, 4000, 8000 }) _burst.Add(now.AddMilliseconds(ms));
        }
        bool due = _burst.RemoveAll(t => t <= now) > 0;
        if (due) Engine.InvalidateDriverCache(); // driver saturation can be reset by a mode switch too
        if (due || fs && now - _lastForcedPush > TimeSpan.FromSeconds(1.5))
        {
            _lastForcedPush = now;
            Engine.ForceReapply();
            if (due) ApplySaturation();
        }
    }

    /// <summary>After sleep/resume, unlock or a display change Windows may reset ramps.</summary>
    public void OnSystemChanged(bool displaysChanged)
    {
        if (displaysChanged) RefreshDisplays();
        else { Engine.ReapplyAll(); ApplySaturation(); RefreshStatuses(); }
        ScheduleReapplyBurst();
    }

    static string Unique(string name, IEnumerable<string> existing)
    {
        var set = existing.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!set.Contains(name)) return name;
        for (int i = 2; ; i++) if (!set.Contains($"{name} ({i})")) return $"{name} ({i})";
    }

    static string SafeFileName(string name) => string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
}
