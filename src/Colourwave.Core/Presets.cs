namespace Colourwave.Core;

/// <summary>Built-in preset library. Values are tuned for an sRGB-ish ~2.2 gamma display at default monitor settings.</summary>
public static class Presets
{
    public const string Gaming = "Gaming";
    public const string Styles = "Colour styles";
    public const string Games = "Game profiles";
    public const string Comfort = "Comfort";

    public static readonly IReadOnlyList<string> Categories = new[] { Gaming, Games, Styles, Comfort };

    static readonly CurvePoint[] SCurve = { new(0, 0), new(0.25, 0.21), new(0.75, 0.81), new(1, 1) };
    static readonly CurvePoint[] SoftS = { new(0, 0), new(0.25, 0.235), new(0.75, 0.775), new(1, 1) };
    static readonly CurvePoint[] ShadowLift = { new(0, 0), new(0.12, 0.17), new(0.5, 0.54), new(1, 1) };

    public static readonly IReadOnlyList<ColorProfile> BuiltIn = new[]
    {
        // ── Gaming ────────────────────────────────────────────────
        P("Competitive", Gaming, "Crisp, high-clarity image for ranked play: brighter mids, punchy colour, controlled highlights.",
            ("gamma", 1.12), ("contrast", 10), ("vibrance", 35), ("saturation", 8), ("shadows", 18), ("blackLevel", 4)),
        P("FPS", Gaming, "Shooter-tuned: opens up dark corners and makes models pop against the background.",
            ("gamma", 1.18), ("contrast", 8), ("vibrance", 45), ("shadows", 25), ("highlights", -6), ("blackLevel", 6)),
        P("Visibility", Gaming, "Maximum readability in mixed lighting. Lifts shadows and midtones while keeping colour natural.",
            ("gamma", 1.30), ("brightness", 6), ("contrast", -4), ("vibrance", 20), ("shadows", 35), ("midtones", 12), ("blackLevel", 10)),
        P("Low-light visibility", Gaming, "For night maps, caves and interiors. Strong shadow recovery with a custom lift curve.",
            ("gamma", 1.45), ("brightness", 8), ("contrast", -8), ("vibrance", 15), ("shadows", 50), ("midtones", 18), ("blackLevel", 14))
            .WithCurve(ShadowLift),
        P("High contrast", Gaming, "Hard separation between light and dark for fast target acquisition.",
            ("gamma", 0.95), ("contrast", 35), ("saturation", 12), ("highlights", 8), ("blackLevel", -6)),
        P("Enemy visibility", Gaming, "Saturated character colours, lifted shadows and a slightly cool white point so outlines stand out.",
            ("gamma", 1.22), ("contrast", 12), ("saturation", 10), ("vibrance", 60), ("temperature", -6), ("shadows", 30), ("blackLevel", 5)),
        P("Balanced gaming", Gaming, "A gentle all-rounder: a touch more colour, depth and shadow detail without looking processed.",
            ("gamma", 1.06), ("contrast", 6), ("vibrance", 25), ("shadows", 10)),

        // ── Game profiles ────────────────────────────────────────
        P("Rust", Games, "Night and building interiors become readable; players separate from foliage.",
            ("gamma", 1.35), ("contrast", 6), ("saturation", 8), ("vibrance", 40), ("temperature", -4), ("shadows", 40), ("blackLevel", 10)),
        P("CS2", Games, "Classic CS look: high digital vibrance, slightly brighter mids for corners and dark boxes.",
            ("gamma", 1.10), ("contrast", 8), ("saturation", 12), ("vibrance", 70), ("shadows", 14), ("blackLevel", 3)),
        P("Fortnite", Games, "Bright, saturated and clean with tamed highlights for bright build battles.",
            ("gamma", 1.05), ("contrast", 10), ("saturation", 15), ("vibrance", 45), ("highlights", -6)),
        P("Valorant", Games, "Agent and ability colours pop; cool, crisp white point and slightly lifted shadows.",
            ("gamma", 1.08), ("contrast", 12), ("saturation", 10), ("vibrance", 55), ("temperature", -3), ("shadows", 12)),
        P("Call of Duty", Games, "Opens up dark interiors and smoke while keeping bright skies under control.",
            ("gamma", 1.25), ("contrast", 10), ("vibrance", 35), ("shadows", 30), ("highlights", -8), ("blackLevel", 6)),
        P("Minecraft", Games, "Warm, colourful blocks with visible caves.",
            ("gamma", 1.12), ("saturation", 14), ("vibrance", 20), ("temperature", 6), ("shadows", 22)),
        P("GTA", Games, "Rich cinematic city look with a soft S-curve and warm sunlight.",
            ("contrast", 6), ("saturation", 10), ("vibrance", 18), ("temperature", 6), ("highlights", -4))
            .WithCurve(SoftS),
        P("Apex Legends", Games, "Clean, vibrant and readable at range.",
            ("gamma", 1.12), ("contrast", 10), ("vibrance", 50), ("shadows", 16)),
        P("Escape from Tarkov", Games, "Very dark scenes made playable: aggressive shadow and black lift.",
            ("gamma", 1.40), ("contrast", 4), ("saturation", 6), ("vibrance", 30), ("shadows", 45), ("blackLevel", 12)),
        P("PUBG", Games, "Spot players in grass and buildings: brighter mids, stronger vibrance, protected skies.",
            ("gamma", 1.18), ("contrast", 10), ("vibrance", 45), ("shadows", 20), ("highlights", -6)),
        P("Overwatch 2", Games, "Bold hero colours with slightly deeper contrast.",
            ("contrast", 6), ("saturation", 12), ("vibrance", 40)),
        P("General gaming", Games, "Safe default for any game: slightly brighter, slightly more colourful.",
            ("gamma", 1.08), ("contrast", 8), ("saturation", 6), ("vibrance", 30), ("shadows", 10)),

        // ── Colour styles ────────────────────────────────────────
        P("Vibrant", Styles, "Lively colour for everyday use.",
            ("contrast", 8), ("saturation", 22), ("vibrance", 30)),
        P("Ultra vibrant", Styles, "Maximum colour punch with deeper blacks.",
            ("contrast", 14), ("saturation", 45), ("vibrance", 60), ("blackLevel", -3)),
        P("Natural", Styles, "Barely-there enhancement: a hint of contrast and warmth.",
            ("contrast", 3), ("temperature", 3), ("vibrance", 5)),
        P("Cinematic", Styles, "Film-style S-curve with teal shadows and warm highlights.",
            ("saturation", -8), ("temperature", 8), ("blackLevel", 3), ("shadowBlue", 15), ("shadowGreen", 4),
            ("highlightRed", 10), ("highlightGreen", 4)).WithCurve(SCurve),
        P("Warm", Styles, "Amber-leaning white point for a cosy look.",
            ("temperature", 30), ("tint", 4), ("saturation", 4)),
        P("Cool", Styles, "Clean blue-leaning white point.",
            ("temperature", -28), ("tint", -2)),
        P("Neutral", Styles, "No adjustment: your display's native response.", Array.Empty<(string, double)>()),
        P("Soft", Styles, "Gentle contrast and softened highlights, easy on the eyes.",
            ("gamma", 1.04), ("contrast", -15), ("saturation", -6), ("highlights", -10), ("blackLevel", 6)),
        P("Deep contrast", Styles, "Inky blacks and bright highlights.",
            ("contrast", 28), ("saturation", 6), ("shadows", -12), ("highlights", 10), ("blackLevel", -10)),
        P("Rich colour", Styles, "Dense, saturated colour with slightly darker mids.",
            ("gamma", 0.96), ("contrast", 10), ("saturation", 28), ("vibrance", 20), ("midtones", -4)),

        // ── Comfort ──────────────────────────────────────────────
        P("Night", Comfort, "Warm, dimmed screen for late sessions. Reduces blue light.",
            ("brightness", -20), ("contrast", -6), ("temperature", 70), ("blue", -10)),
        P("Reading", Comfort, "Paper-like warmth and lower glare for text.",
            ("brightness", -8), ("contrast", -8), ("saturation", -10), ("temperature", 25)),
        P("Movie", Comfort, "Darker cinema gamma (≈2.4) with natural colour for films and series.",
            ("gamma", 0.92), ("contrast", 8), ("saturation", 4), ("temperature", 4)),
        P("Greyscale focus", Comfort, "Removes colour entirely to reduce distraction.",
            ("saturation", -100)),
    };

    static ColorProfile P(string name, string category, string description, params (string Key, double Value)[] values)
    {
        var s = new ColorSettings();
        foreach (var (k, v) in values) s[k] = v;
        return new ColorProfile
        {
            Id = "builtin-" + new string(name.ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) ? ch : '-').ToArray()),
            Name = name, Category = category, Description = description, IsBuiltIn = true, Settings = s,
            Created = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        };
    }

    static ColorProfile WithCurve(this ColorProfile p, CurvePoint[] master)
    {
        p.Settings.Curves.Master.Points = master.ToList();
        return p;
    }
}
