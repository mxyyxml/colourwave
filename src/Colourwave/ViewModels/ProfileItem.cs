using System.Windows;
using System.Windows.Media;
using Colourwave.Core;

namespace Colourwave.ViewModels;

/// <summary>Card view-model over a preset or profile.</summary>
public sealed class ProfileItem : Observable
{
    Brush? _swatch;
    bool _isActive;

    public ProfileItem(ColorProfile model) => Model = model;

    public ColorProfile Model { get; }
    public string Id => Model.Id;
    public string Name => Model.Name;
    public string Description => Model.Description;
    public string Category => Model.Category;
    public bool IsBuiltIn => Model.IsBuiltIn;
    public bool IsUser => !Model.IsBuiltIn;
    public string? GameExe => Model.GameExe;
    public bool HasGame => !string.IsNullOrWhiteSpace(Model.GameExe);
    public string HotkeyText => Model.Hotkey == null ? "" : HotkeyFormat.Format(Model.Hotkey);
    public bool HasHotkey => Model.Hotkey != null;
    public string? DisplayName { get; set; }
    public bool HasDisplay => !string.IsNullOrEmpty(DisplayName);
    public string Source => string.IsNullOrEmpty(Model.PresetSource) ? "" : "From " + Model.PresetSource;
    public string LastUsedText => Model.LastUsed is { } t ? "Used " + Ago(t) : "Never used";

    public bool Favourite
    {
        get => Model.Favourite;
        set { if (Model.Favourite == value) return; Model.Favourite = value; Raise(); FavouriteChanged?.Invoke(this); }
    }
    public event Action<ProfileItem>? FavouriteChanged;

    public bool IsActive { get => _isActive; set => Set(ref _isActive, value); }

    public Brush Swatch => _swatch ??= Swatches.For(Model.Settings);

    /// <summary>The three most significant adjustments, for the card subtitle.</summary>
    public string Summary
    {
        get
        {
            var parts = Model.Settings.Values
                .Select(kv => (P: Params.ByKey[kv.Key], V: kv.Value))
                .OrderByDescending(x => Math.Abs(x.V - x.P.Default) / (x.P.Max - x.P.Min))
                .Take(3)
                .Select(x => x.P.Label.Replace("Shadows · ", "Sh ").Replace("Highlights · ", "Hi ") + " " + string.Format(x.P.Format, x.V))
                .ToList();
            if (!Model.Settings.Curves.IsIdentity) parts.Add("Curve");
            return parts.Count == 0 ? "No adjustment" : string.Join("  ·  ", parts);
        }
    }

    public void Refresh()
    {
        _swatch = null;
        foreach (var n in new[] { nameof(Name), nameof(Description), nameof(Category), nameof(Swatch), nameof(Summary), nameof(GameExe), nameof(HasGame),
                     nameof(HotkeyText), nameof(HasHotkey), nameof(DisplayName), nameof(HasDisplay), nameof(Source), nameof(LastUsedText), nameof(Favourite) })
            Raise(n);
    }

    static string Ago(DateTime utc)
    {
        var d = DateTime.UtcNow - utc;
        return d.TotalMinutes < 1 ? "just now" : d.TotalHours < 1 ? $"{(int)d.TotalMinutes} min ago"
            : d.TotalDays < 1 ? $"{(int)d.TotalHours} h ago" : d.TotalDays < 30 ? $"{(int)d.TotalDays} d ago" : utc.ToLocalTime().ToString("d MMM yyyy");
    }
}

public static class Swatches
{
    static readonly string[] Samples = { "#1C1D22", "#E5484D", "#F5A524", "#46A758", "#2FB8C6", "#3E7BDB", "#8E4EC6", "#C9C9CF" };

    /// <summary>Gradient of sample colours transformed by the settings' ramp and saturation: a visual fingerprint of a preset.</summary>
    public static Brush For(ColorSettings s)
    {
        var ramp = ColorMath.BuildRamp(s);
        var m = ColorMath.SaturationMatrix(ColorMath.SaturationFactor(s));
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        for (int i = 0; i < Samples.Length; i++)
        {
            var c = (Color)ColorConverter.ConvertFromString(Samples[i]);
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
            double r2 = r * m[0] + g * m[5] + b * m[10], g2 = r * m[1] + g * m[6] + b * m[11], b2 = r * m[2] + g * m[7] + b * m[12];
            byte L(int ch, double v) => (byte)Math.Round(ramp[ch][(int)Math.Round(Math.Clamp(v, 0, 1) * 255)] * 255);
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(L(0, r2), L(1, g2), L(2, b2)), i / (double)(Samples.Length - 1)));
        }
        brush.Freeze();
        return brush;
    }
}

public static class HotkeyFormat
{
    public static string Format(HotkeyBinding? b)
    {
        if (b == null || b.Vk == 0) return "Not set";
        var parts = new List<string>();
        if ((b.Modifiers & 2) != 0) parts.Add("Ctrl");
        if ((b.Modifiers & 1) != 0) parts.Add("Alt");
        if ((b.Modifiers & 4) != 0) parts.Add("Shift");
        if ((b.Modifiers & 8) != 0) parts.Add("Win");
        var key = System.Windows.Input.KeyInterop.KeyFromVirtualKey(b.Vk);
        parts.Add(key switch
        {
            System.Windows.Input.Key.Up => "↑", System.Windows.Input.Key.Down => "↓",
            System.Windows.Input.Key.Left => "←", System.Windows.Input.Key.Right => "→",
            >= System.Windows.Input.Key.D0 and <= System.Windows.Input.Key.D9 => ((int)(key - System.Windows.Input.Key.D0)).ToString(),
            System.Windows.Input.Key.Next => "PageDown", System.Windows.Input.Key.Prior => "PageUp",
            System.Windows.Input.Key.OemPlus => "+", System.Windows.Input.Key.OemMinus => "-",
            _ => key.ToString(),
        });
        return string.Join(" + ", parts);
    }
}
