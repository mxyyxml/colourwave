using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Windows.Threading;
using Colourwave.Core;
using Colourwave.Services;
using Colourwave.Views;

namespace Colourwave.ViewModels;

public sealed class HotkeyRow : Observable
{
    readonly Action<HotkeyRow> _changed;
    HotkeyBinding? _binding;
    public HotkeyRow(HotkeyAction action, string label, string description, HotkeyBinding? binding, Action<HotkeyRow> changed)
    { Action = action; Label = label; Description = description; _binding = binding; _changed = changed; }
    public HotkeyAction Action { get; }
    public string Label { get; }
    public string Description { get; }
    public HotkeyBinding? Binding { get => _binding; set { if (Set(ref _binding, value)) { Raise(nameof(Text)); _changed(this); } } }
    public string Text => HotkeyFormat.Format(_binding);
    bool _conflict;
    public bool Conflict { get => _conflict; set => Set(ref _conflict, value); }
}

public sealed class GameRuleViewModel : Observable
{
    readonly Action _changed;
    public GameRule Model { get; }
    public GameRuleViewModel(GameRule model, Action changed) { Model = model; _changed = changed; }
    public string Exe { get => Model.Exe; set { Model.Exe = (value ?? "").Trim(); Raise(); _changed(); } }
    // Null comes from a ComboBox whose list was refreshed, not from the user: ignore it.
    public string ProfileId { get => Model.ProfileId; set { if (string.IsNullOrEmpty(value)) return; Model.ProfileId = value; Raise(); _changed(); } }
    public string DisplayKey { get => Model.DisplayKey ?? ""; set { if (value == null) return; Model.DisplayKey = value.Length == 0 ? null : value; Raise(); _changed(); } }
    public bool Enabled { get => Model.Enabled; set { Model.Enabled = value; Raise(); _changed(); } }
    bool _running;
    public bool IsRunning { get => _running; set => Set(ref _running, value); }
}

public sealed record Choice(string Key, string Label);

public sealed partial class MainViewModel
{
    HotkeyService? _hotkeys;
    readonly GameWatcher _games = new();
    readonly DispatcherTimer _holdTimer = new() { Interval = TimeSpan.FromMilliseconds(30) };
    int _holdVk;
    (string Key, ColorSettings Settings, string? ProfileId)? _gameBackup;
    string? _activeGame;

    public ObservableCollection<HotkeyRow> HotkeyRows { get; } = new();
    public ObservableCollection<GameRuleViewModel> Rules { get; } = new();
    public List<Choice> ProfileChoices => Profiles.Select(p => new Choice(p.Id, p.Name)).Concat(Presets.Select(p => new Choice(p.Id, "Preset · " + p.Name))).ToList();
    public List<Choice> DisplayChoices => new[] { new Choice("", "Default display") }.Concat(ActiveDisplays.Select(d => new Choice(d.Key, $"{d.Name} ({d.Badge})"))).ToList();
    public List<string> RunningApps { get; private set; } = new();
    public string? ActiveGame { get => _activeGame; private set { Set(ref _activeGame, value); Raise(nameof(HasActiveGame)); } }
    public bool HasActiveGame => _activeGame != null;
    public string HotkeyWarning { get; private set; } = "";

    public RelayCommand AddRule { get; private set; } = null!;
    public RelayCommand RemoveRule { get; private set; } = null!;
    public RelayCommand BrowseExe { get; private set; } = null!;
    public RelayCommand RefreshRunningApps { get; private set; } = null!;
    public RelayCommand ResetHotkeys { get; private set; } = null!;
    public RelayCommand ClearHotkey { get; private set; } = null!;
    public RelayCommand SetAccent { get; private set; } = null!;
    public RelayCommand ChooseStorageFolder { get; private set; } = null!;
    public RelayCommand OpenStorageFolder { get; private set; } = null!;
    public RelayCommand UnlockGammaRange { get; private set; } = null!;
    public RelayCommand CheckUpdatesNow { get; private set; } = null!;
    public RelayCommand InstallUpdate { get; private set; } = null!;
    bool _installRequested;
    public RelayCommand ResetAppSettings { get; private set; } = null!;
    public RelayCommand FactoryReset { get; private set; } = null!;
    public RelayCommand OnboardingNext { get; private set; } = null!;
    public RelayCommand OnboardingBack { get; private set; } = null!;
    public RelayCommand OnboardingFinish { get; private set; } = null!;
    public RelayCommand OnboardingPreset { get; private set; } = null!;
    public RelayCommand ShowOnboardingAgain { get; private set; } = null!;
    public RelayCommand OpenLink { get; private set; } = null!;

    public static string[] AccentOptions { get; } = { "#7B83FF", "#3DD6F5", "#34D399", "#F5B83D", "#F2668B", "#A78BFA", "#60A5FA", "#F97362" };
    public static string Version => Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";
    public bool GammaUnlocked => WindowsIntegration.IsGammaRangeUnlocked();
    public string SaturationPath => Engine.DriverName ?? "Windows matrix";
    public bool MatrixAvailable => Engine.MatrixAvailable;
    public string StorageFolderText => _storage.DataFolder(Settings);
    public string? UpdateTag { get; private set; }

    static readonly (HotkeyAction A, string Label, string Desc)[] HotkeyMeta =
    {
        (HotkeyAction.ToggleAdjustments, "Toggle adjustments", "Turn all colour adjustments on or off."),
        (HotkeyAction.HoldOriginal, "Hold to compare", "Shows original colours while held, tuned colours when released."),
        (HotkeyAction.NextProfile, "Next profile", "Cycle forward through your profiles on the default display."),
        (HotkeyAction.PreviousProfile, "Previous profile", "Cycle backward through your profiles."),
        (HotkeyAction.BrightnessUp, "Brightness up", "Raise brightness by the hotkey step."),
        (HotkeyAction.BrightnessDown, "Brightness down", "Lower brightness by the hotkey step."),
        (HotkeyAction.SaturationUp, "Saturation up", "Raise saturation by the hotkey step."),
        (HotkeyAction.SaturationDown, "Saturation down", "Lower saturation by the hotkey step."),
        (HotkeyAction.TogglePreset, "Toggle preset", "Switch between the chosen toggle preset and what you had before."),
        (HotkeyAction.ResetAdjustments, "Reset adjustments", "Reset the default display to neutral (undoable)."),
        (HotkeyAction.EmergencyReset, "Emergency reset", "Instantly restore original colours on every display."),
        (HotkeyAction.ShowWindow, "Show Colourwave", "Bring the window to the front."),
    };

    void CreateAutomationCommands()
    {
        _holdTimer.Tick += (_, _) => { if (!HotkeyService.IsDown(_holdVk)) { _holdTimer.Stop(); HoldingOriginal = false; } };

        AddRule = new RelayCommand(p =>
        {
            var exe = p as string;
            var profile = Profiles.FirstOrDefault() ?? Presets.FirstOrDefault(x => x.Id == "builtin-general-gaming");
            var rule = new GameRule { Exe = exe ?? "", ProfileId = profile?.Id ?? "" };
            Settings.GameRules.Add(rule);
            RebuildRules(); ScheduleSave();
        });
        RemoveRule = new RelayCommand(p => { if (p is GameRuleViewModel r) { Settings.GameRules.Remove(r.Model); RebuildRules(); ScheduleSave(); } });
        BrowseExe = new RelayCommand(p =>
        {
            var path = Dialogs.OpenFile("Programs (*.exe)|*.exe");
            if (path == null) return;
            if (p is GameRuleViewModel r) r.Exe = Path.GetFileName(path);
            else AddRule.Execute(Path.GetFileName(path));
        });
        RefreshRunningApps = new RelayCommand(() => { RunningApps = GameWatcher.RunningApps(); Raise(nameof(RunningApps)); });
        ResetHotkeys = new RelayCommand(() =>
        {
            Settings.Hotkeys = AppSettings.DefaultHotkeys();
            BuildHotkeyRows(); RegisterHotkeys(); ScheduleSave();
            Notify("Hotkeys restored", "Default shortcuts are active again.", ToastKind.Success);
        });
        ClearHotkey = new RelayCommand(p => { if (p is HotkeyRow r) r.Binding = null; });
        SetAccent = new RelayCommand(p => { if (p is string hex) { Settings.Accent = hex; App.ApplyAccent(hex); ScheduleSave(); } });
        ChooseStorageFolder = new RelayCommand(ChangeStorageFolder);
        OpenStorageFolder = new RelayCommand(() => WindowsIntegration.OpenUrl(_storage.DataFolder(Settings)));
        UnlockGammaRange = new RelayCommand(() =>
        {
            bool unlock = !GammaUnlocked;
            if (unlock && !Dialogs.Confirm("Unlock full gamma range?",
                "Windows limits how strongly software can change gamma ramps. Colourwave can set the documented GdiIcmGammaRange value (256) so " +
                "every adjustment applies fully. This needs administrator approval and takes effect after you sign out or restart. " +
                "You can lock it again here at any time.", "Unlock")) return;
            if (WindowsIntegration.SetGammaRangeUnlocked(unlock))
                Notify(unlock ? "Full range unlocked" : "Range locked", "Restart Windows (or sign out and back in) for this to take effect.", ToastKind.Success);
            else Notify("Not changed", "Administrator approval was not given.", ToastKind.Warning);
            Raise(nameof(GammaUnlocked));
        });
        CheckUpdatesNow = new RelayCommand(() => _ = CheckUpdatesAsync(silent: false));
        InstallUpdate = new RelayCommand(() => { _installRequested = true; InstallUpdateNow(); }, () => UpdateReady);
        ResetAppSettings = new RelayCommand(() =>
        {
            if (!Dialogs.Confirm("Reset all settings?", "Preferences, hotkeys and automation return to defaults. Your profiles and presets are kept.", "Reset settings", danger: true)) return;
            var keep = Settings;
            Settings = new AppSettings
            {
                FirstRunDone = true, StorageFolder = keep.StorageFolder, Displays = keep.Displays, FavouritePresets = keep.FavouritePresets,
                RecentProfiles = keep.RecentProfiles, DefaultDisplay = keep.DefaultDisplay,
            };
            AfterSettingsReplaced();
            Notify("Settings reset", "Default preferences restored.", ToastKind.Success);
        });
        FactoryReset = new RelayCommand(() =>
        {
            if (!Dialogs.Confirm("Restore factory defaults?", "Deletes all custom profiles, custom presets, game rules and display settings, and resets every display to its original colours.", "Restore defaults", danger: true)) return;
            Settings = new AppSettings { FirstRunDone = true };
            Profiles.Clear();
            foreach (var p in Presets.Where(p => !p.IsBuiltIn).ToList()) Presets.Remove(p);
            foreach (var p in Presets) p.Favourite = false;
            foreach (var d in Displays) { d.ProfileId = null; d.Enabled = true; d.Settings.Reset(); d.History.Reset(d.Settings); }
            AfterSettingsReplaced();
            Notify("Factory defaults restored", "Colourwave is back to a clean state.", ToastKind.Success);
        });

        OnboardingNext = new RelayCommand(() => OnboardingStep = Math.Min(2, OnboardingStep + 1));
        OnboardingBack = new RelayCommand(() => OnboardingStep = Math.Max(0, OnboardingStep - 1));
        OnboardingFinish = new RelayCommand(() => { Settings.FirstRunDone = true; ShowOnboarding = false; ScheduleSave(); });
        OnboardingPreset = new RelayCommand(p => { if (p is string id && Find(id) is { } i) ApplyItem(i, _selected, silent: true); OnboardingChoice = p as string; });
        ShowOnboardingAgain = new RelayCommand(() => { OnboardingStep = 0; ShowOnboarding = true; });
        OpenLink = new RelayCommand(p => { if (p is string url) WindowsIntegration.OpenUrl(url); });
    }

    void InitAutomation()
    {
        try { _hotkeys = new HotkeyService(); } catch (Exception ex) { App.Log(ex); }
        BuildHotkeyRows();
        RegisterHotkeys();
        RebuildRules();
        _games.Settings = () => Settings;
        _games.ActiveRuleChanged += OnGameRule;
        _games.Start();
        try { Settings.LaunchOnStartup = WindowsIntegration.IsLaunchOnStartup(); } catch { }
    }

    void StopAutomation() { _games.Stop(); _hotkeys?.Dispose(); _hotkeys = null; }

    void AfterSettingsReplaced()
    {
        Engine.UpdateSettings(Settings);
        App.ApplyAccent(Settings.Accent);
        try { WindowsIntegration.SetLaunchOnStartup(Settings.LaunchOnStartup); } catch { }
        BuildHotkeyRows(); RegisterHotkeys(); RebuildRules(); RefreshFavourites();
        ApplyEnforceInterval();
        foreach (var d in Displays) d.IsDefault = d.Key == Settings.DefaultDisplay;
        Raise(nameof(Settings)); Raise(nameof(GlobalEnabled)); Raise(nameof(StorageFolderText)); Raise(nameof(NoProfiles));
        ApplyAll(TransitionMs);
        UpdateActiveFlags();
        SaveAll();
    }

    /// <summary>Called by the Settings page after any bound preference changes.</summary>
    public void OnPreferencesChanged()
    {
        Engine.UpdateSettings(Settings);
        foreach (var d in Displays) d.IsDefault = d.Key == Settings.DefaultDisplay;
        try { if (WindowsIntegration.IsLaunchOnStartup() != Settings.LaunchOnStartup) WindowsIntegration.SetLaunchOnStartup(Settings.LaunchOnStartup); }
        catch (Exception ex) { Notify("Startup setting failed", ex.Message, ToastKind.Error); }
        ApplyEnforceInterval();
        ApplySaturation();
        ScheduleSave();
    }

    // ── Hotkeys ────────────────────────────────────────────────
    void BuildHotkeyRows()
    {
        HotkeyRows.Clear();
        foreach (var (a, label, desc) in HotkeyMeta)
            HotkeyRows.Add(new HotkeyRow(a, label, desc, Settings.Hotkeys.GetValueOrDefault(a), r =>
            {
                Settings.Hotkeys[r.Action] = r.Binding;
                RegisterHotkeys(); ScheduleSave();
            }));
    }

    public void RegisterHotkeys()
    {
        if (_hotkeys == null) return;
        var keys = new List<(HotkeyBinding, string, Action)>();
        foreach (var row in HotkeyRows)
            if (row.Binding is { Vk: > 0 } b) keys.Add((b, row.Label, () => OnHotkey(row.Action, b)));
        foreach (var p in Profiles.Concat(Presets).Where(p => p.Model.Hotkey is { Vk: > 0 }))
        {
            var item = p;
            keys.Add((p.Model.Hotkey!, $"Profile \"{p.Name}\"", () => { ApplyItem(item, HotkeyTarget, silent: true); App.Osd(item.Name, HotkeyTarget?.Name ?? ""); }));
        }
        var failed = _hotkeys.RegisterAll(keys);
        foreach (var row in HotkeyRows) row.Conflict = failed.Contains(row.Label) || failed.Contains(row.Label + " (duplicate)");
        HotkeyWarning = failed.Count == 0 ? "" : "In use by another app or duplicated: " + string.Join(", ", failed);
        Raise(nameof(HotkeyWarning));
        if (failed.Count > 0 && _loaded) Notify("Some hotkeys are unavailable", HotkeyWarning, ToastKind.Warning, "Edit", () => Page = "hotkeys");
    }

    public void RunHotkey(HotkeyAction a) => OnHotkey(a, Settings.Hotkeys.GetValueOrDefault(a) ?? new HotkeyBinding(0, 0));

    public DisplayViewModel? HotkeyTarget => ActiveDisplays.FirstOrDefault(d => d.Key == Settings.DefaultDisplay) ?? _selected ?? ActiveDisplays.FirstOrDefault();

    void OnHotkey(HotkeyAction a, HotkeyBinding b)
    {
        var d = HotkeyTarget;
        int step = Settings.HotkeyStep;
        switch (a)
        {
            case HotkeyAction.ToggleAdjustments:
                GlobalEnabled = !GlobalEnabled; App.Osd(GlobalEnabled ? "Adjustments on" : "Adjustments off", ""); break;
            case HotkeyAction.HoldOriginal:
                _holdVk = b.Vk; HoldingOriginal = true; _holdTimer.Start(); App.Osd("Original colours", "Release to return"); break;
            case HotkeyAction.NextProfile or HotkeyAction.PreviousProfile:
                CycleProfile(d, a == HotkeyAction.NextProfile ? 1 : -1); break;
            case HotkeyAction.BrightnessUp or HotkeyAction.BrightnessDown:
                if (d == null) break;
                d.Settings["brightness"] += a == HotkeyAction.BrightnessUp ? step : -step;
                App.Osd("Brightness", string.Format("{0:+0;-0;0}", d.Settings["brightness"]), (d.Settings["brightness"] + 100) / 200); break;
            case HotkeyAction.SaturationUp or HotkeyAction.SaturationDown:
                if (d == null) break;
                d.Settings["saturation"] += a == HotkeyAction.SaturationUp ? step : -step;
                App.Osd("Saturation", string.Format("{0:+0;-0;0}", d.Settings["saturation"]), (d.Settings["saturation"] + 100) / 200); break;
            case HotkeyAction.TogglePreset:
                TogglePreset(d); break;
            case HotkeyAction.ResetAdjustments:
                if (d == null) break;
                d.PreviousSettings = d.Settings.Clone(); _nextTransition = TransitionMs; d.Settings.Reset(); d.ProfileId = null; UpdateModified(d);
                App.Osd("Adjustments reset", d.Name); break;
            case HotkeyAction.EmergencyReset:
                EmergencyReset(); break;
            case HotkeyAction.ShowWindow:
                App.ShowMainWindow(); break;
        }
    }

    void CycleProfile(DisplayViewModel? d, int dir)
    {
        if (d == null) return;
        var list = Profiles.Count > 0 ? Profiles.ToList() : FavouritePresets.ToList();
        if (list.Count == 0) return;
        int idx = list.FindIndex(p => p.Id == d.ProfileId);
        var next = list[((idx < 0 ? (dir > 0 ? -1 : 0) : idx) + dir + list.Count) % list.Count];
        ApplyItem(next, d, silent: true);
        App.Osd(next.Name, $"Profile {list.IndexOf(next) + 1} of {list.Count}");
    }

    void TogglePreset(DisplayViewModel? d)
    {
        if (d == null) return;
        var target = Find(Settings.TogglePresetId) ?? Find("builtin-low-light-visibility");
        if (target == null) return;
        if (d.ProfileId == target.Id && d.PreviousSettings != null)
        {
            var prev = d.PreviousSettings; var prevName = d.PreviousName;
            d.PreviousSettings = d.Settings.Clone();
            _nextTransition = TransitionMs; d.Settings.CopyFrom(prev); d.ProfileId = Profiles.Concat(Presets).FirstOrDefault(p => p.Name == prevName)?.Id;
            UpdateModified(d); UpdateActiveFlags();
            App.Osd(prevName ?? "Previous", "Toggle preset off");
        }
        else { ApplyItem(target, d, silent: true); App.Osd(target.Name, "Toggle preset on"); }
    }

    public ProfileItem? TogglePresetItem
    {
        get => Find(Settings.TogglePresetId) ?? Find("builtin-low-light-visibility");
        set { if (value == null) return; Settings.TogglePresetId = value.Id; Raise(); ScheduleSave(); }
    }
    public IEnumerable<ProfileItem> AllItems => Profiles.Concat(Presets);

    /// <summary>Stops global hotkeys while a hotkey box is capturing input.</summary>
    public void SuspendHotkeys() => _hotkeys?.UnregisterAll();

    /// <summary>Hold-to-compare from the UI button.</summary>
    public void SetHold(bool down) => HoldingOriginal = down;

    // ── Game automation ────────────────────────────────────────
    void RebuildRules()
    {
        Rules.Clear();
        foreach (var r in Settings.GameRules) Rules.Add(new GameRuleViewModel(r, () => { SyncGameExeFromRules(); ScheduleSave(); }));
        SyncGameExeFromRules();
        Raise(nameof(ProfileChoices)); Raise(nameof(DisplayChoices)); Raise(nameof(HasRules)); Raise(nameof(AllItems));
    }
    public bool HasRules => Rules.Count > 0;

    void OnGameRule(GameRule? rule, GameRule? previous)
    {
        if (previous != null && _gameBackup is { } b && Displays.FirstOrDefault(d => d.Key == b.Key) is { } pd)
        {
            pd.PreviousSettings = pd.Settings.Clone();
            _nextTransition = TransitionMs; pd.Settings.CopyFrom(b.Settings); pd.ProfileId = b.ProfileId;
            UpdateModified(pd); UpdateActiveFlags();
            _gameBackup = null;
            if (rule == null) Notify("Game closed", $"{GameWatcher.Normalize(previous.Exe)} ended — previous colours restored.", ToastKind.Info);
        }
        foreach (var r in Rules) r.IsRunning = r.Model.Id == rule?.Id;
        ActiveGame = rule == null ? null : GameWatcher.Normalize(rule.Exe);
        if (rule == null || Find(rule.ProfileId) is not { } item) return;

        var key = rule.DisplayKey ?? item.Model.DisplayKey ?? Settings.DefaultDisplay;
        var d = ActiveDisplays.FirstOrDefault(x => x.Key == key) ?? HotkeyTarget;
        if (d == null) return;
        _gameBackup = (d.Key, d.Settings.Clone(), d.ProfileId);
        ApplyItem(item, d, silent: true);
        Notify("Game profile active", $"{ActiveGame} detected — \"{item.Name}\" applied to {d.Name}.", ToastKind.Success);
    }

    // ── Settings helpers ───────────────────────────────────────
    void ChangeStorageFolder()
    {
        var folder = Dialogs.PickFolder();
        if (folder == null) return;
        var old = Settings.StorageFolder;
        Settings.StorageFolder = folder;
        if (File.Exists(_storage.ProfilesPath(Settings)) &&
            Dialogs.Confirm("Use existing data?", "That folder already contains Colourwave profiles. Load them (replacing the list shown now)? Choose Cancel to overwrite them with your current profiles.", "Load them"))
        {
            LoadLibrary(); RebuildRules(); RegisterHotkeys();
        }
        else
        {
            try { SaveAll(); }
            catch (Exception ex) { Settings.StorageFolder = old; Notify("Folder not usable", ex.Message, ToastKind.Error); return; }
        }
        Raise(nameof(StorageFolderText)); ScheduleSave();
        Notify("Storage location changed", folder, ToastKind.Success);
    }

    readonly DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromHours(6) };
    string? _stagedInstaller;
    bool _updating;
    string _updateStatus = "Not checked yet";
    public string UpdateStatus { get => _updateStatus; private set => Set(ref _updateStatus, value); }
    public bool UpdateReady => _stagedInstaller != null;

    void StartUpdateChecks()
    {
        _updateTimer.Tick += (_, _) => { if (Settings.CheckForUpdates) _ = CheckUpdatesAsync(silent: true); };
        _updateTimer.Start();
        if (Settings.CheckForUpdates) _ = CheckUpdatesAsync(silent: true);
    }

    async Task CheckUpdatesAsync(bool silent)
    {
        if (_updating) return;
        if (_stagedInstaller != null) { if (!silent) OfferRestart(); return; }
        _updating = true;
        try
        {
            UpdateStatus = "Checking…";
            var current = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);
            var release = await WindowsIntegration.CheckForUpdateAsync(current);
            UpdateTag = release?.Tag; Raise(nameof(UpdateTag));
            if (release == null)
            {
                UpdateStatus = $"Up to date · checked {DateTime.Now:HH:mm}";
                if (!silent) Notify("You're up to date", $"Colourwave {Version} is the latest version available.", ToastKind.Success);
                return;
            }
            if (!Settings.AutoUpdate && silent)
            {
                UpdateStatus = $"{release.Tag} available";
                Notify("Update available", $"Colourwave {release.Tag} is available.", ToastKind.Info, "Download & install", () => _ = DownloadAndOffer(release));
                return;
            }
            await DownloadAndOffer(release);
        }
        finally { _updating = false; }
    }

    async Task DownloadAndOffer(Core.ReleaseInfo release)
    {
        try
        {
            UpdateStatus = $"Downloading {release.Tag}…";
            _stagedInstaller = await WindowsIntegration.DownloadUpdateAsync(release);
            UpdateStatus = $"{release.Tag} downloaded and verified";
            Raise(nameof(UpdateReady));
            OfferRestart();
        }
        catch (Exception ex)
        {
            App.Log(ex);
            UpdateStatus = "Update failed: " + ex.Message;
            Notify("Update not installed", ex.Message, ToastKind.Warning);
        }
    }

    void OfferRestart() => Notify("Update ready", Settings.AutoUpdate
        ? "Verified and ready. It installs automatically when Colourwave exits, or restart now."
        : "Verified and ready to install.", ToastKind.Success, "Restart & update", InstallUpdateNow);

    void InstallUpdateNow()
    {
        if (_stagedInstaller == null) return;
        _installRequested = true;
        App.ExitApp(); // Shutdown() hands the staged installer to Windows once we have exited
    }

    /// <summary>Called from Shutdown: installs a verified update when the user agreed (button) or auto-update is on.</summary>
    void HandOffUpdate(bool force)
    {
        if (_stagedInstaller == null || !(force || Settings.AutoUpdate)) return;
        try { WindowsIntegration.LaunchInstallerAfterExit(_stagedInstaller, relaunch: force); } catch (Exception ex) { App.Log(ex); }
    }

    // ── Onboarding ─────────────────────────────────────────────
    bool _showOnboarding;
    int _onboardingStep;
    string? _onboardingChoice;
    public bool ShowOnboarding { get => _showOnboarding; set => Set(ref _showOnboarding, value); }
    public int OnboardingStep { get => _onboardingStep; set { if (Set(ref _onboardingStep, value)) { Raise(nameof(IsStep0)); Raise(nameof(IsStep1)); Raise(nameof(IsStep2)); } } }
    public bool IsStep0 => _onboardingStep == 0;
    public bool IsStep1 => _onboardingStep == 1;
    public bool IsStep2 => _onboardingStep == 2;
    public string? OnboardingChoice { get => _onboardingChoice; set => Set(ref _onboardingChoice, value); }
}
