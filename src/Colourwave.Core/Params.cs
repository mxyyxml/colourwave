namespace Colourwave.Core;

/// <summary>Metadata for one adjustable colour parameter. Drives sliders, clamping, presets and the engine.</summary>
public sealed record ParamInfo(
    string Key, string Label, string Group,
    double Min, double Max, double Default, double Step,
    string Format, string Tooltip, string[]? Gradient = null)
{
    public double Clamp(double v) => double.IsFinite(v) ? Math.Clamp(v, Min, Max) : Default;
}

public static class Params
{
    public const string Light = "Light";
    public const string Colour = "Colour";
    public const string Channels = "Channels";
    public const string Tone = "Tone";
    public const string ChannelGamma = "ChannelGamma";
    public const string Levels = "Levels";
    public const string Balance = "Balance";

    static readonly string[] Warm = { "#5AA8FF", "#E8EAED", "#FFB25A" };
    static readonly string[] TintG = { "#4ADE80", "#E8EAED", "#F062C0" };
    static readonly string[] RedG = { "#2A1010", "#FF4D4D" };
    static readonly string[] GreenG = { "#0F2414", "#3DDC6A" };
    static readonly string[] BlueG = { "#0F1530", "#4D7CFF" };
    static readonly string[] Sat = { "#8A8F98", "#FF5D8F", "#FFC24D", "#3DDC97", "#4DA3FF" };

    public static readonly IReadOnlyList<ParamInfo> All = new[]
    {
        new ParamInfo("brightness", "Brightness", Light, -100, 100, 0, 1, "{0:+0;-0;0}", "Overall output brightness. Negative values dim, positive values brighten without crushing highlights."),
        new ParamInfo("contrast", "Contrast", Light, -100, 100, 0, 1, "{0:+0;-0;0}", "Separation between dark and bright tones around mid grey."),
        new ParamInfo("gamma", "Gamma", Light, 0.3, 3.0, 1.0, 0.01, "{0:0.00}", "Midtone response. Above 1.00 brightens dark/mid tones (great for visibility), below 1.00 deepens them."),

        new ParamInfo("saturation", "Saturation", Colour, -100, 100, 0, 1, "{0:+0;-0;0}", "Colour intensity. Uses the NVIDIA driver (Digital Vibrance) when available, otherwise the Windows colour matrix.", Sat),
        new ParamInfo("vibrance", "Vibrance", Colour, 0, 100, 0, 1, "{0:0}", "Boosts muted colours more than already-saturated ones. Maps to NVIDIA Digital Vibrance when available.", Sat),
        new ParamInfo("temperature", "Temperature", Colour, -100, 100, 0, 1, "{0:+0;-0;0}", "White point temperature. Negative is cooler (blue), positive is warmer (amber).", Warm),
        new ParamInfo("tint", "Tint", Colour, -100, 100, 0, 1, "{0:+0;-0;0}", "Green / magenta balance of the white point.", TintG),

        new ParamInfo("red", "Red", Channels, -100, 100, 0, 1, "{0:+0;-0;0}", "Red channel gain.", RedG),
        new ParamInfo("green", "Green", Channels, -100, 100, 0, 1, "{0:+0;-0;0}", "Green channel gain.", GreenG),
        new ParamInfo("blue", "Blue", Channels, -100, 100, 0, 1, "{0:+0;-0;0}", "Blue channel gain.", BlueG),

        new ParamInfo("shadows", "Shadows", Tone, -100, 100, 0, 1, "{0:+0;-0;0}", "Lifts or deepens the darkest third of the tonal range. Positive values reveal detail in dark areas."),
        new ParamInfo("midtones", "Midtones", Tone, -100, 100, 0, 1, "{0:+0;-0;0}", "Brightens or darkens mid tones without moving black and white."),
        new ParamInfo("highlights", "Highlights", Tone, -100, 100, 0, 1, "{0:+0;-0;0}", "Raises or tames the brightest third of the tonal range."),
        new ParamInfo("blackLevel", "Black level", Tone, -100, 100, 0, 1, "{0:+0;-0;0}", "Output black. Positive lifts blacks (more shadow detail), negative crushes them (deeper blacks)."),
        new ParamInfo("whiteLevel", "White level", Tone, -100, 100, 0, 1, "{0:+0;-0;0}", "Output white. Negative lowers peak white, positive pushes near-whites to full white."),

        new ParamInfo("redGamma", "Red gamma", ChannelGamma, 0.3, 3.0, 1.0, 0.01, "{0:0.00}", "Gamma applied to the red channel only.", RedG),
        new ParamInfo("greenGamma", "Green gamma", ChannelGamma, 0.3, 3.0, 1.0, 0.01, "{0:0.00}", "Gamma applied to the green channel only.", GreenG),
        new ParamInfo("blueGamma", "Blue gamma", ChannelGamma, 0.3, 3.0, 1.0, 0.01, "{0:0.00}", "Gamma applied to the blue channel only.", BlueG),

        new ParamInfo("blackPoint", "Black point", Levels, 0, 50, 0, 1, "{0:0}%", "Input black point. Everything at or below this input level becomes black."),
        new ParamInfo("whitePoint", "White point", Levels, 50, 100, 100, 1, "{0:0}%", "Input white point. Everything at or above this input level becomes full white."),

        new ParamInfo("shadowRed", "Shadows · Red", Balance, -100, 100, 0, 1, "{0:+0;-0;0}", "Cyan ↔ red balance in the shadows.", RedG),
        new ParamInfo("shadowGreen", "Shadows · Green", Balance, -100, 100, 0, 1, "{0:+0;-0;0}", "Magenta ↔ green balance in the shadows.", GreenG),
        new ParamInfo("shadowBlue", "Shadows · Blue", Balance, -100, 100, 0, 1, "{0:+0;-0;0}", "Yellow ↔ blue balance in the shadows.", BlueG),
        new ParamInfo("highlightRed", "Highlights · Red", Balance, -100, 100, 0, 1, "{0:+0;-0;0}", "Cyan ↔ red balance in the highlights.", RedG),
        new ParamInfo("highlightGreen", "Highlights · Green", Balance, -100, 100, 0, 1, "{0:+0;-0;0}", "Magenta ↔ green balance in the highlights.", GreenG),
        new ParamInfo("highlightBlue", "Highlights · Blue", Balance, -100, 100, 0, 1, "{0:+0;-0;0}", "Yellow ↔ blue balance in the highlights.", BlueG),
    };

    public static readonly IReadOnlyDictionary<string, ParamInfo> ByKey = All.ToDictionary(p => p.Key);

    public static IEnumerable<ParamInfo> InGroup(string group) => All.Where(p => p.Group == group);
}
