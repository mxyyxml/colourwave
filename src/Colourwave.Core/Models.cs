using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Colourwave.Core;

/// <summary>A named set of colour settings. Used both for library presets (built-in or user) and for user profiles.</summary>
public sealed class ColorProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Untitled";
    public string Description { get; set; } = "";
    public string Category { get; set; } = "Custom";
    public bool IsBuiltIn { get; set; }
    public bool Favourite { get; set; }
    /// <summary>Display key this profile is associated with (null = any display).</summary>
    public string? DisplayKey { get; set; }
    /// <summary>Executable name (e.g. "RustClient.exe") that auto-activates this profile.</summary>
    public string? GameExe { get; set; }
    /// <summary>Name of the preset this profile was created from.</summary>
    public string? PresetSource { get; set; }
    public HotkeyBinding? Hotkey { get; set; }
    public DateTime Created { get; set; } = DateTime.UtcNow;
    public DateTime? LastUsed { get; set; }
    public ColorSettings Settings { get; set; } = new();

    public ColorProfile Duplicate(string? name = null)
    {
        var c = Json.Deserialize<ColorProfile>(Json.Serialize(this))!;
        c.Id = Guid.NewGuid().ToString("N");
        c.Name = name ?? Name + " copy";
        c.IsBuiltIn = false;
        c.Hotkey = null;
        c.Created = DateTime.UtcNow;
        c.LastUsed = null;
        return c;
    }
}

/// <summary>Win32 RegisterHotKey modifiers (MOD_ALT=1, MOD_CONTROL=2, MOD_SHIFT=4, MOD_WIN=8) plus a virtual-key code.</summary>
public sealed record HotkeyBinding(int Modifiers, int Vk);

public enum HotkeyAction
{
    ToggleAdjustments, HoldOriginal, NextProfile, PreviousProfile,
    BrightnessUp, BrightnessDown, SaturationUp, SaturationDown,
    TogglePreset, ResetAdjustments, EmergencyReset, ShowWindow,
}

public sealed class GameRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public bool Enabled { get; set; } = true;
    public string Exe { get; set; } = "";
    public string ProfileId { get; set; } = "";
    /// <summary>Display to apply to; null = the profile's display, else the default display.</summary>
    public string? DisplayKey { get; set; }
}

public enum AnimationLevel { Full, Reduced, Off }
public enum SaturationBackend { Auto, Driver, WindowsMatrix, Off }
public enum GameTrigger { Running, Focused }

public sealed class AppSettings
{
    public int Version { get; set; } = 1;
    public bool FirstRunDone { get; set; }
    public bool LaunchOnStartup { get; set; }
    public bool StartMinimized { get; set; }
    public bool MinimizeToTray { get; set; } = true;
    public bool CloseToTray { get; set; } = true;
    public bool RememberLastProfile { get; set; } = true;
    public bool RestoreOnExit { get; set; } = true;
    public bool PreserveCalibration { get; set; } = true;
    public bool CheckForUpdates { get; set; } = true;
    /// <summary>Download and verify updates in the background; install when the app exits.</summary>
    public bool AutoUpdate { get; set; } = true;
    public double[]? WindowBounds { get; set; }
    public bool ShowNotifications { get; set; } = true;
    public string? DefaultDisplay { get; set; }
    public string? StorageFolder { get; set; }
    public string Accent { get; set; } = "#7B83FF";
    public AnimationLevel Animations { get; set; } = AnimationLevel.Full;
    public int TransitionMs { get; set; } = 250;
    /// <summary>Seconds between checks that re-apply adjustments if a game or driver reset them (0 = off).</summary>
    public int EnforceSeconds { get; set; } = 3;
    public int HotkeyStep { get; set; } = 5;
    public SaturationBackend Saturation { get; set; } = SaturationBackend.Auto;
    public bool GameRulesEnabled { get; set; } = true;
    public GameTrigger GameTrigger { get; set; } = GameTrigger.Running;
    public List<GameRule> GameRules { get; set; } = new();
    public Dictionary<HotkeyAction, HotkeyBinding?> Hotkeys { get; set; } = DefaultHotkeys();
    public string? TogglePresetId { get; set; }
    public HashSet<string> FavouritePresets { get; set; } = new();
    public List<string> RecentProfiles { get; set; } = new();
    /// <summary>Last applied state per display key (survives restarts).</summary>
    public Dictionary<string, DisplayState> Displays { get; set; } = new();
    public bool AdjustmentsEnabled { get; set; } = true;

    public const int Ctrl = 2, Alt = 1, Shift = 4;

    public static Dictionary<HotkeyAction, HotkeyBinding?> DefaultHotkeys() => new()
    {
        [HotkeyAction.ToggleAdjustments] = new(Ctrl | Alt, 0x70),        // Ctrl+Alt+F1
        [HotkeyAction.HoldOriginal] = new(Ctrl | Alt, 0x71),             // Ctrl+Alt+F2 (hold)
        [HotkeyAction.TogglePreset] = new(Ctrl | Alt, 0x72),             // Ctrl+Alt+F3
        [HotkeyAction.ResetAdjustments] = new(Ctrl | Alt, 0x74),         // Ctrl+Alt+F5
        [HotkeyAction.NextProfile] = new(Ctrl | Alt, 0x27),              // Ctrl+Alt+Right
        [HotkeyAction.PreviousProfile] = new(Ctrl | Alt, 0x25),          // Ctrl+Alt+Left
        [HotkeyAction.BrightnessUp] = new(Ctrl | Alt, 0x26),             // Ctrl+Alt+Up
        [HotkeyAction.BrightnessDown] = new(Ctrl | Alt, 0x28),           // Ctrl+Alt+Down
        [HotkeyAction.SaturationUp] = new(Ctrl | Alt | Shift, 0x26),     // Ctrl+Alt+Shift+Up
        [HotkeyAction.SaturationDown] = new(Ctrl | Alt | Shift, 0x28),   // Ctrl+Alt+Shift+Down
        [HotkeyAction.EmergencyReset] = new(Ctrl | Alt, 0x7B),           // Ctrl+Alt+F12
        [HotkeyAction.ShowWindow] = new(Ctrl | Alt, 0x43),               // Ctrl+Alt+C
    };
}

public sealed class DisplayState
{
    /// <summary>Monitor name, used to find these settings again if the monitor moves to another port.</summary>
    public string? Name { get; set; }

    /// <summary>Saved state for a monitor whose key changed (new port/cable/driver): same name, and that saved entry is not in use by a connected monitor.</summary>
    public static DisplayState? FindMoved(IReadOnlyDictionary<string, DisplayState> saved, string name, ICollection<string> connectedKeys) =>
        saved.Where(kv => !connectedKeys.Contains(kv.Key) && string.Equals(kv.Value.Name, name, StringComparison.OrdinalIgnoreCase))
             .Select(kv => kv.Value).FirstOrDefault();

    public string? ProfileId { get; set; }
    public bool Enabled { get; set; } = true;
    public ColorSettings Settings { get; set; } = new();
}

/// <summary>Import/export file format (.cwave): one or many profiles.</summary>
public sealed class ProfilePack
{
    public string Format { get; set; } = "colourwave-profiles";
    public int Version { get; set; } = 1;
    public List<ColorProfile> Profiles { get; set; } = new();
}

public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DictionaryKeyPolicy = null,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);
    public static T? Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, Options);
}
