namespace Colourwave.Core;

/// <summary>JSON persistence with atomic writes and a .bak copy, so a crash mid-save never loses data.</summary>
public sealed class Storage
{
    public string ConfigFolder { get; }
    public string SettingsPath => Path.Combine(ConfigFolder, "settings.json");
    public string DataFolder(AppSettings s) => string.IsNullOrWhiteSpace(s.StorageFolder) ? ConfigFolder : s.StorageFolder!;
    public string ProfilesPath(AppSettings s) => Path.Combine(DataFolder(s), "profiles.json");
    public string PresetsPath(AppSettings s) => Path.Combine(DataFolder(s), "user-presets.json");

    /// <summary>Messages about recovered/corrupt files, for the UI to surface.</summary>
    public List<string> Warnings { get; } = new();

    public Storage(string configFolder)
    {
        ConfigFolder = configFolder;
        Directory.CreateDirectory(configFolder);
    }

    public AppSettings LoadSettings()
    {
        var s = Load<AppSettings>(SettingsPath) ?? new AppSettings();
        foreach (var kv in AppSettings.DefaultHotkeys())
            s.Hotkeys.TryAdd(kv.Key, kv.Value);
        s.TransitionMs = Math.Clamp(s.TransitionMs, 0, 2000);
        s.EnforceSeconds = Math.Clamp(s.EnforceSeconds, 0, 60);
        s.HotkeyStep = Math.Clamp(s.HotkeyStep, 1, 25);
        return s;
    }

    public void SaveSettings(AppSettings s) => Save(SettingsPath, s);

    public List<ColorProfile> LoadProfiles(AppSettings s) => Sanitize(Load<List<ColorProfile>>(ProfilesPath(s)));
    public void SaveProfiles(AppSettings s, IEnumerable<ColorProfile> p) => Save(ProfilesPath(s), p.ToList());

    public List<ColorProfile> LoadUserPresets(AppSettings s) => Sanitize(Load<List<ColorProfile>>(PresetsPath(s)));
    public void SaveUserPresets(AppSettings s, IEnumerable<ColorProfile> p) => Save(PresetsPath(s), p.Where(x => !x.IsBuiltIn).ToList());

    public static void Export(string path, IEnumerable<ColorProfile> profiles) =>
        WriteAtomic(path, Json.Serialize(new ProfilePack { Profiles = profiles.ToList() }));

    /// <summary>Reads a pack, a bare list or a single profile. Returned profiles get fresh ids and are never built-in.</summary>
    public const long MaxImportBytes = 5 * 1024 * 1024;

    public static List<ColorProfile> Import(string path)
    {
        // Untrusted input: cap size and count, and strip anything that could act on the system (hotkeys).
        if (new FileInfo(path).Length > MaxImportBytes) throw new InvalidDataException("The file is too large to be a Colourwave profile pack.");
        var text = File.ReadAllText(path);
        List<ColorProfile>? list = null;
        var trimmed = text.TrimStart();
        if (trimmed.StartsWith("[")) list = Json.Deserialize<List<ColorProfile>>(text);
        else if (text.Contains("\"profiles\"", StringComparison.OrdinalIgnoreCase)) list = Json.Deserialize<ProfilePack>(text)?.Profiles;
        else { var one = Json.Deserialize<ColorProfile>(text); if (one != null) list = new() { one }; }
        if (list == null || list.Count == 0) throw new InvalidDataException("The file does not contain any Colourwave profiles.");
        if (list.Count > 500) throw new InvalidDataException("The file contains too many profiles.");
        foreach (var p in list)
        {
            p.Id = Guid.NewGuid().ToString("N");
            p.IsBuiltIn = false;
            p.Hotkey = null;
        }
        return Sanitize(list);
    }

    static List<ColorProfile> Sanitize(List<ColorProfile>? list)
    {
        list ??= new();
        list.RemoveAll(p => p == null);
        foreach (var p in list)
        {
            p.Settings ??= new();
            p.Settings.Curves ??= new();
            foreach (var c in new[] { p.Settings.Curves.Master, p.Settings.Curves.Red, p.Settings.Curves.Green, p.Settings.Curves.Blue })
                c?.Normalize();
            p.Settings.Curves.Master ??= new(); p.Settings.Curves.Red ??= new(); p.Settings.Curves.Green ??= new(); p.Settings.Curves.Blue ??= new();
            p.Name = Clip(string.IsNullOrWhiteSpace(p.Name) ? "Untitled" : p.Name.Trim(), 80);
            p.Description = Clip(p.Description ?? "", 500);
            p.Category = Clip(string.IsNullOrWhiteSpace(p.Category) ? "Custom" : p.Category.Trim(), 40);
            p.GameExe = string.IsNullOrWhiteSpace(p.GameExe) ? null : Clip(Path.GetFileName(p.GameExe.Trim()), 260);
            foreach (var c in new[] { p.Settings.Curves.Master, p.Settings.Curves.Red, p.Settings.Curves.Green, p.Settings.Curves.Blue })
                if (c.Points.Count > 32) c.Points = c.Points.Take(32).ToList();
        }
        return list;
    }

    static string Clip(string s, int max) => s.Length > max ? s[..max] : s;

    T? Load<T>(string path) where T : class
    {
        foreach (var candidate in new[] { path, path + ".bak" })
        {
            if (!File.Exists(candidate)) continue;
            try
            {
                var v = Json.Deserialize<T>(File.ReadAllText(candidate));
                if (v != null)
                {
                    if (candidate != path) Warnings.Add($"{Path.GetFileName(path)} was damaged; restored from backup.");
                    return v;
                }
            }
            catch (Exception ex)
            {
                var aside = candidate + ".corrupt-" + DateTime.Now.ToString("yyyyMMddHHmmss");
                try { File.Copy(candidate, aside, true); } catch { }
                Warnings.Add($"{Path.GetFileName(candidate)} could not be read ({ex.Message}). A copy was kept as {Path.GetFileName(aside)}.");
            }
        }
        return null;
    }

    static void Save<T>(string path, T value) => WriteAtomic(path, Json.Serialize(value));

    public static void WriteAtomic(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, content);
        if (File.Exists(path))
        {
            try { File.Copy(path, path + ".bak", true); } catch { }
            File.Move(tmp, path, true);
        }
        else File.Move(tmp, path);
    }
}

/// <summary>Bounded undo/redo of settings snapshots.</summary>
public sealed class History
{
    readonly List<string> _undo = new(), _redo = new();
    string? _current;
    const int Limit = 200;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    /// <summary>Record the current state. Call after an edit settles. Returns false if nothing changed.</summary>
    public bool Commit(ColorSettings s)
    {
        var snap = Json.Serialize(s);
        if (snap == _current) return false;
        if (_current != null) { _undo.Add(_current); if (_undo.Count > Limit) _undo.RemoveAt(0); }
        _redo.Clear();
        _current = snap;
        return true;
    }

    /// <summary>Set the baseline without creating an undo step (e.g. after loading).</summary>
    public void Reset(ColorSettings s) { _undo.Clear(); _redo.Clear(); _current = Json.Serialize(s); }

    public ColorSettings? Undo() => Step(_undo, _redo);
    public ColorSettings? Redo() => Step(_redo, _undo);

    ColorSettings? Step(List<string> from, List<string> to)
    {
        if (from.Count == 0) return null;
        if (_current != null) to.Add(_current);
        _current = from[^1];
        from.RemoveAt(from.Count - 1);
        return Json.Deserialize<ColorSettings>(_current);
    }
}
