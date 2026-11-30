using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using Colourwave.Core;
using Colourwave.Views;

namespace Colourwave.ViewModels;

public sealed record FilterOption(string Key, string Label, string Glyph);

public sealed partial class MainViewModel
{
    public ObservableCollection<ProfileItem> Presets { get; } = new();
    public ObservableCollection<ProfileItem> Profiles { get; } = new();
    public ICollectionView PresetsView { get; private set; } = null!;
    public ICollectionView ProfilesView { get; private set; } = null!;
    public ObservableCollection<ProfileItem> FavouritePresets { get; } = new();

    public List<FilterOption> PresetFilters { get; } = new[]
    {
        new FilterOption("All", "All presets", ""), new FilterOption("Favourites", "Favourites", ""),
        new FilterOption(Core.Presets.Gaming, "Gaming", ""), new FilterOption(Core.Presets.Games, "Game profiles", ""),
        new FilterOption(Core.Presets.Styles, "Colour styles", ""), new FilterOption(Core.Presets.Comfort, "Comfort", ""),
        new FilterOption("Mine", "My presets", ""),
    }.ToList();

    public List<string> ProfileFilters { get; } = new() { "All", "Favourites", "Recent" };
    public IEnumerable<string> ProfileCategories => Profiles.Select(p => p.Category).Append("Custom").Append("Gaming").Append("Work").Distinct().OrderBy(x => x);

    string _presetFilter = "All", _presetSearch = "", _profileFilter = "All", _profileSearch = "";
    public string PresetFilter { get => _presetFilter; set { if (Set(ref _presetFilter, value ?? "All")) PresetsView.Refresh(); } }
    public string PresetSearch { get => _presetSearch; set { if (Set(ref _presetSearch, value ?? "")) PresetsView.Refresh(); } }
    public string ProfileFilter { get => _profileFilter; set { if (Set(ref _profileFilter, value ?? "All")) ProfilesView.Refresh(); } }
    public string ProfileSearch { get => _profileSearch; set { if (Set(ref _profileSearch, value ?? "")) ProfilesView.Refresh(); } }
    public bool NoProfiles => Profiles.Count == 0;

    // Preview (try a preset on the selected display without committing)
    sealed record PreviewState(DisplayViewModel Display, ColorSettings Backup, ProfileItem Item);
    PreviewState? _preview;
    public bool IsPreviewing => _preview != null;
    public string PreviewName => _preview?.Item.Name ?? "";

    public RelayCommand PreviewItem { get; private set; } = null!;
    public RelayCommand ApplyItemCommand { get; private set; } = null!;
    public RelayCommand ConfirmPreview { get; private set; } = null!;
    public RelayCommand CancelPreviewCommand { get; private set; } = null!;
    public RelayCommand ToggleFavourite { get; private set; } = null!;
    public RelayCommand DuplicateItem { get; private set; } = null!;
    public RelayCommand EditItem { get; private set; } = null!;
    public RelayCommand RenameItem { get; private set; } = null!;
    public RelayCommand DeleteItem { get; private set; } = null!;
    public RelayCommand ExportItem { get; private set; } = null!;
    public RelayCommand ResetProfile { get; private set; } = null!;
    public RelayCommand MakeProfileFrom { get; private set; } = null!;
    public RelayCommand NewProfile { get; private set; } = null!;
    public RelayCommand SaveToProfile { get; private set; } = null!;
    public RelayCommand SaveAsPreset { get; private set; } = null!;
    public RelayCommand Import { get; private set; } = null!;
    public RelayCommand ExportAll { get; private set; } = null!;
    public RelayCommand SetFilter { get; private set; } = null!;
    public RelayCommand SetProfileFilter { get; private set; } = null!;

    public bool CanSaveToProfile => _selected != null && Find(_selected.ProfileId) is { IsBuiltIn: false } p && Profiles.Contains(p) && _selected.IsModified;

    void LoadLibrary()
    {
        Presets.Clear(); Profiles.Clear();
        foreach (var p in Core.Presets.BuiltIn) { var copy = p.Duplicate(p.Name); copy.Id = p.Id; copy.IsBuiltIn = true; copy.Favourite = Settings.FavouritePresets.Contains(p.Id); Add(Presets, copy); }
        foreach (var p in _storage.LoadUserPresets(Settings)) Add(Presets, p);
        foreach (var p in _storage.LoadProfiles(Settings)) Add(Profiles, p);
        SyncGameExeFromRules();

        PresetsView = new CollectionViewSource { Source = Presets }.View;
        PresetsView.Filter = o => o is ProfileItem i && MatchesPreset(i);
        ProfilesView = new CollectionViewSource { Source = Profiles }.View;
        ProfilesView.Filter = o => o is ProfileItem i && MatchesProfile(i);
        ProfilesView.SortDescriptions.Add(new SortDescription(nameof(ProfileItem.Favourite), ListSortDirection.Descending));
        ProfilesView.SortDescriptions.Add(new SortDescription(nameof(ProfileItem.Name), ListSortDirection.Ascending));
        Raise(nameof(PresetsView)); Raise(nameof(ProfilesView));
        RefreshFavourites();
    }

    ProfileItem Add(ObservableCollection<ProfileItem> list, ColorProfile p, int index = -1)
    {
        var item = new ProfileItem(p);
        item.FavouriteChanged += OnFavouriteChanged;
        if (index >= 0 && index <= list.Count) list.Insert(index, item); else list.Add(item);
        if (list == Profiles) { Raise(nameof(NoProfiles)); Raise(nameof(ProfileCategories)); }
        return item;
    }

    void OnFavouriteChanged(ProfileItem i)
    {
        if (i.IsBuiltIn) { if (i.Favourite) Settings.FavouritePresets.Add(i.Id); else Settings.FavouritePresets.Remove(i.Id); }
        RefreshFavourites();
        if (PresetFilter == "Favourites") PresetsView.Refresh();
        ProfilesView.Refresh();
        ScheduleSave();
    }

    void RefreshFavourites()
    {
        FavouritePresets.Clear();
        var favs = Profiles.Where(p => p.Favourite).Concat(Presets.Where(p => p.Favourite)).ToList();
        if (favs.Count == 0) favs = new[] { "builtin-balanced-gaming", "builtin-competitive", "builtin-vibrant", "builtin-cinematic", "builtin-low-light-visibility", "builtin-night" }
            .Select(Find).Where(x => x != null).Cast<ProfileItem>().ToList();
        foreach (var f in favs.Take(8)) FavouritePresets.Add(f);
    }

    bool MatchesPreset(ProfileItem i)
    {
        bool cat = PresetFilter switch
        {
            "All" => true, "Favourites" => i.Favourite, "Mine" => !i.IsBuiltIn, _ => i.Category == PresetFilter,
        };
        return cat && Matches(i, PresetSearch);
    }

    bool MatchesProfile(ProfileItem i)
    {
        bool cat = ProfileFilter switch
        {
            "All" => true, "Favourites" => i.Favourite, "Recent" => Settings.RecentProfiles.Contains(i.Id), _ => i.Category == ProfileFilter,
        };
        return cat && Matches(i, ProfileSearch);
    }

    static bool Matches(ProfileItem i, string q) => string.IsNullOrWhiteSpace(q)
        || i.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || i.Description.Contains(q, StringComparison.OrdinalIgnoreCase)
        || i.Category.Contains(q, StringComparison.OrdinalIgnoreCase) || (i.GameExe?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false);

    public ProfileItem? Find(string? id) => id == null ? null : Profiles.FirstOrDefault(p => p.Id == id) ?? Presets.FirstOrDefault(p => p.Id == id);

    bool IsProfile(ProfileItem i) => Profiles.Contains(i);

    void UpdateActiveFlags()
    {
        foreach (var i in Profiles.Concat(Presets)) i.IsActive = _selected?.ProfileId == i.Id;
        Raise(nameof(ActiveProfileName)); Raise(nameof(CanSaveToProfile)); Raise(nameof(SaturationInfo));
    }

    /// <summary>Apply a preset or profile to a display with a smooth transition.</summary>
    public void ApplyItem(ProfileItem item, DisplayViewModel? d, bool silent = false)
    {
        if (d == null) return;
        if (_preview != null && _preview.Display == d) _preview = null; // applying supersedes a preview
        d.PreviousSettings = d.Settings.Clone(); d.PreviousName = d.SourceName;
        d.ProfileId = item.Id;
        _nextTransition = TransitionMs;
        d.Settings.CopyFrom(item.Model.Settings);
        _nextTransition = null;
        item.Model.LastUsed = DateTime.UtcNow;
        if (IsProfile(item))
        {
            Settings.RecentProfiles.Remove(item.Id); Settings.RecentProfiles.Insert(0, item.Id);
            if (Settings.RecentProfiles.Count > 10) Settings.RecentProfiles.RemoveAt(10);
        }
        item.Refresh();
        UpdateModified(d);
        UpdateActiveFlags();
        RaisePreview();
        ScheduleSave();
        if (!silent) Notify($"{item.Name} applied", $"Now active on {d.Name}.", ToastKind.Success, "Undo", () => Undo.Execute(null));
    }

    void StartPreview(ProfileItem item)
    {
        if (_selected == null) return;
        if (_preview == null || _preview.Display != _selected) { CancelPreview(); _preview = new(_selected, _selected.Settings.Clone(), item); }
        else _preview = _preview with { Item = item };
        _nextTransition = TransitionMs;
        _selected.Settings.CopyFrom(item.Model.Settings);
        _nextTransition = null;
        RaisePreview();
    }

    public void CancelPreview()
    {
        if (_preview == null) return;
        var p = _preview; _preview = null;
        _nextTransition = TransitionMs;
        p.Display.Settings.CopyFrom(p.Backup);
        _nextTransition = null;
        RaisePreview();
    }

    void CancelPreviewIfLeaving() { if (Page != "presets" && Page != "profiles") CancelPreview(); }

    void RaisePreview() { Raise(nameof(IsPreviewing)); Raise(nameof(PreviewName)); }

    void CreateLibraryCommands()
    {
        PreviewItem = new RelayCommand(p => { if (p is ProfileItem i) StartPreview(i); });
        ApplyItemCommand = new RelayCommand(p => { if (p is ProfileItem i) ApplyItem(i, _selected); });
        ConfirmPreview = new RelayCommand(() =>
        {
            if (_preview == null) return;
            var (d, backup, item) = (_preview.Display, _preview.Backup, _preview.Item);
            _preview = null;
            d.Settings.CopyFrom(backup); // restore so ApplyItem records the right "previous" state
            ApplyItem(item, d);
        });
        CancelPreviewCommand = new RelayCommand(CancelPreview);
        ToggleFavourite = new RelayCommand(p => { if (p is ProfileItem i) i.Favourite = !i.Favourite; });
        SetFilter = new RelayCommand(p => { if (p is string s) PresetFilter = s; });
        SetProfileFilter = new RelayCommand(p => { if (p is string s) ProfileFilter = s; });

        DuplicateItem = new RelayCommand(p =>
        {
            if (p is not ProfileItem i) return;
            var list = IsProfile(i) ? Profiles : Presets;
            var copy = i.Model.Duplicate(Unique(i.Name + " copy", list.Select(x => x.Name)));
            if (!IsProfile(i)) copy.Category = "Custom";
            copy.PresetSource ??= i.IsBuiltIn ? i.Name : i.Model.PresetSource;
            Add(list, copy, list.IndexOf(i) + 1);
            if (list == Presets) PresetsView.Refresh();
            ScheduleSave();
            Notify("Duplicated", $"Created \"{copy.Name}\".", ToastKind.Success);
        });

        EditItem = new RelayCommand(p =>
        {
            if (p is not ProfileItem i) return;
            if (i.IsBuiltIn)
            {
                // Built-ins are read-only: edit a copy.
                var copy = i.Model.Duplicate(Unique(i.Name + " (custom)", Presets.Select(x => x.Name)));
                copy.Category = "Custom"; copy.PresetSource = i.Name;
                if (!Dialogs.EditProfile(copy, "Customise preset", ActiveDisplays, ProfileCategories, isPreset: true)) return;
                var added = Add(Presets, copy, Presets.IndexOf(i) + 1);
                PresetsView.Refresh(); ScheduleSave();
                Notify("Custom preset created", $"\"{added.Name}\" saved to My presets.", ToastKind.Success);
                return;
            }
            var game = GameExeFor(i.Id);
            i.Model.GameExe = game;
            if (!Dialogs.EditProfile(i.Model, IsProfile(i) ? "Edit profile" : "Edit preset", ActiveDisplays, ProfileCategories, isPreset: !IsProfile(i))) return;
            AfterProfileEdited(i);
        });

        RenameItem = new RelayCommand(p =>
        {
            if (p is not ProfileItem i || i.IsBuiltIn) return;
            var name = Dialogs.Prompt("Rename", "Name", i.Name);
            if (string.IsNullOrWhiteSpace(name)) return;
            i.Model.Name = name.Trim();
            i.Refresh(); UpdateActiveFlags(); ScheduleSave();
        });

        DeleteItem = new RelayCommand(p =>
        {
            if (p is not ProfileItem i || i.IsBuiltIn) return;
            if (!Dialogs.Confirm($"Delete \"{i.Name}\"?", "This cannot be undone. Displays using it keep their current colours.", "Delete", danger: true)) return;
            (IsProfile(i) ? Profiles : Presets).Remove(i);
            foreach (var d in Displays.Where(d => d.ProfileId == i.Id)) { d.ProfileId = null; UpdateModified(d); }
            Settings.GameRules.RemoveAll(r => r.ProfileId == i.Id);
            Settings.RecentProfiles.Remove(i.Id);
            if (Settings.TogglePresetId == i.Id) Settings.TogglePresetId = null;
            RebuildRules(); RefreshFavourites(); RegisterHotkeys();
            Raise(nameof(NoProfiles)); ScheduleSave();
            Notify("Deleted", $"\"{i.Name}\" was removed.", ToastKind.Info);
        });

        ExportItem = new RelayCommand(p =>
        {
            if (p is not ProfileItem i) return;
            var path = Dialogs.SaveFile(SafeFileName(i.Name) + ".cwave");
            if (path == null) return;
            i.Model.GameExe = GameExeFor(i.Id);
            Storage.Export(path, new[] { i.Model });
            Notify("Exported", $"Saved \"{i.Name}\" to {System.IO.Path.GetFileName(path)}.", ToastKind.Success);
        });

        ResetProfile = new RelayCommand(p =>
        {
            if (p is not ProfileItem i || i.IsBuiltIn) return;
            var src = i.Model.PresetSource == null ? null : Presets.FirstOrDefault(x => x.Name == i.Model.PresetSource);
            if (!Dialogs.Confirm($"Reset \"{i.Name}\"?", src != null ? $"Its colours return to the \"{src.Name}\" preset it was created from." : "All colour adjustments in this profile return to neutral.", "Reset")) return;
            i.Model.Settings = src?.Model.Settings.Clone() ?? new ColorSettings();
            i.Refresh();
            foreach (var d in ActiveDisplays.Where(d => d.ProfileId == i.Id)) ApplyItem(i, d, silent: true);
            ScheduleSave();
        });

        MakeProfileFrom = new RelayCommand(p =>
        {
            if (p is not ProfileItem i) return;
            var prof = i.Model.Duplicate(Unique(i.Name, Profiles.Select(x => x.Name)));
            prof.PresetSource = i.IsBuiltIn ? i.Name : i.Model.PresetSource ?? i.Name;
            prof.Category = i.IsBuiltIn ? (i.Category == Core.Presets.Games ? "Gaming" : "Custom") : i.Category;
            if (!Dialogs.EditProfile(prof, "New profile from preset", ActiveDisplays, ProfileCategories, isPreset: false)) return;
            AddProfile(prof);
            Notify("Profile created", $"\"{prof.Name}\" is in your profiles.", ToastKind.Success, "Open", () => Page = "profiles");
        });

        NewProfile = new RelayCommand(() =>
        {
            var src = Find(_selected?.ProfileId);
            var prof = new ColorProfile
            {
                Name = Unique(src != null ? src.Name : "My profile", Profiles.Select(x => x.Name)),
                Settings = _selected?.Settings.Clone() ?? new ColorSettings(),
                PresetSource = src?.IsBuiltIn == true ? src.Name : src?.Model.PresetSource,
                DisplayKey = null, Category = "Custom",
            };
            if (!Dialogs.EditProfile(prof, "New profile", ActiveDisplays, ProfileCategories, isPreset: false)) return;
            AddProfile(prof);
            if (_selected != null) { _selected.ProfileId = prof.Id; UpdateModified(_selected); UpdateActiveFlags(); }
            Notify("Profile saved", $"\"{prof.Name}\" now holds the current settings.", ToastKind.Success);
        });

        SaveToProfile = new RelayCommand(() =>
        {
            if (_selected == null) return;
            if (Find(_selected.ProfileId) is { IsBuiltIn: false } i && IsProfile(i))
            {
                i.Model.Settings = _selected.Settings.Clone();
                i.Refresh(); UpdateModified(_selected); ScheduleSave();
                Notify("Profile updated", $"\"{i.Name}\" saved.", ToastKind.Success);
            }
            else NewProfile.Execute(null);
        });

        SaveAsPreset = new RelayCommand(() =>
        {
            var name = Dialogs.Prompt("Save as preset", "Preset name", Unique("My preset", Presets.Select(x => x.Name)));
            if (string.IsNullOrWhiteSpace(name)) return;
            var src = Find(_selected?.ProfileId);
            var p = new ColorProfile { Name = name.Trim(), Category = "Custom", Settings = _selected?.Settings.Clone() ?? new(), PresetSource = src?.Name };
            Add(Presets, p); PresetsView.Refresh(); ScheduleSave();
            Notify("Preset saved", $"\"{p.Name}\" added to My presets.", ToastKind.Success, "Show", () => { Page = "presets"; PresetFilter = "Mine"; });
        });

        Import = new RelayCommand(p =>
        {
            bool toPresets = p as string == "presets";
            var path = Dialogs.OpenFile("Colourwave profiles (*.cwave;*.json)|*.cwave;*.json|All files|*.*");
            if (path == null) return;
            try
            {
                var items = Storage.Import(path);
                var list = toPresets ? Presets : Profiles;
                foreach (var it in items)
                {
                    it.Name = Unique(it.Name, list.Select(x => x.Name));
                    if (toPresets) it.GameExe = null;
                    Add(list, it);
                    if (!toPresets && !string.IsNullOrWhiteSpace(it.GameExe) && !Settings.GameRules.Any(r => r.ProfileId == it.Id))
                        Settings.GameRules.Add(new GameRule { Exe = it.GameExe!, ProfileId = it.Id });
                }
                RebuildRules(); PresetsView.Refresh(); ProfilesView.Refresh(); ScheduleSave();
                Notify("Import complete", $"{items.Count} {(toPresets ? "preset" : "profile")}{(items.Count == 1 ? "" : "s")} imported.", ToastKind.Success);
            }
            catch (Exception ex) { Notify("Import failed", ex.Message, ToastKind.Error); }
        });

        ExportAll = new RelayCommand(p =>
        {
            bool presets = p as string == "presets";
            var items = (presets ? Presets.Where(x => !x.IsBuiltIn) : Profiles).Select(x => { x.Model.GameExe = GameExeFor(x.Id); return x.Model; }).ToList();
            if (items.Count == 0) { Notify("Nothing to export", presets ? "Create or import a custom preset first." : "Create a profile first.", ToastKind.Info); return; }
            var path = Dialogs.SaveFile(presets ? "Colourwave presets.cwave" : "Colourwave profiles.cwave");
            if (path == null) return;
            Storage.Export(path, items);
            Notify("Export complete", $"{items.Count} item(s) saved to {System.IO.Path.GetFileName(path)}.", ToastKind.Success);
        });
    }

    public ProfileItem AddProfile(ColorProfile p)
    {
        var item = Add(Profiles, p);
        AfterProfileEdited(item);
        return item;
    }

    void AfterProfileEdited(ProfileItem i)
    {
        // Game association lives in the automation rules; keep them in sync with the dialog's field.
        if (IsProfile(i))
        {
            var exe = i.Model.GameExe?.Trim();
            Settings.GameRules.RemoveAll(r => r.ProfileId == i.Id);
            if (!string.IsNullOrEmpty(exe)) Settings.GameRules.Add(new GameRule { Exe = exe, ProfileId = i.Id, DisplayKey = i.Model.DisplayKey });
            RebuildRules();
        }
        i.DisplayName = Displays.FirstOrDefault(d => d.Key == i.Model.DisplayKey)?.Name;
        i.Refresh();
        UpdateActiveFlags();
        PresetsView.Refresh(); ProfilesView.Refresh();
        Raise(nameof(ProfileCategories));
        RegisterHotkeys();
        ScheduleSave();
    }

    string? GameExeFor(string profileId) => Settings.GameRules.FirstOrDefault(r => r.ProfileId == profileId)?.Exe;

    void SyncGameExeFromRules()
    {
        foreach (var p in Profiles)
        {
            p.Model.GameExe = GameExeFor(p.Id);
            p.DisplayName = p.Model.DisplayKey == null ? null : Displays.FirstOrDefault(d => d.Key == p.Model.DisplayKey)?.Name ?? "Disconnected display";
            p.Refresh();
        }
    }
}
