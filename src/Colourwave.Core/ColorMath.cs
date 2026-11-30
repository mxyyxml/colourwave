namespace Colourwave.Core;

/// <summary>
/// Turns <see cref="ColorSettings"/> into what the hardware understands:
/// a per-channel 1D lookup table (the display gamma ramp) and a saturation amount
/// (driver digital vibrance or a 5x5 colour matrix). Pure math, no Windows calls.
/// </summary>
public static class ColorMath
{
    public const int RampSize = 256;

    /// <summary>Returns [3][256] channel transfer values in 0..1 (R, G, B).</summary>
    public static double[][] BuildRamp(ColorSettings s)
    {
        var r = new double[3][];
        for (int c = 0; c < 3; c++) r[c] = new double[RampSize];

        double bp = s["blackPoint"] / 100, wp = s["whitePoint"] / 100;
        double mid = Math.Pow(2, -s["midtones"] / 100 * 0.8);
        double sh = s["shadows"] / 100 * 0.25, hi = s["highlights"] / 100 * 0.25;
        double k = Math.Pow(2, s["contrast"] / 100);
        double b = s["brightness"] / 100;
        double gamma = s["gamma"];
        double[] chGamma = { s["redGamma"], s["greenGamma"], s["blueGamma"] };
        var gains = Gains(s);
        double[] shBal = { s["shadowRed"], s["shadowGreen"], s["shadowBlue"] };
        double[] hiBal = { s["highlightRed"], s["highlightGreen"], s["highlightBlue"] };
        double bl = s["blackLevel"] / 100 * 0.2;
        double wl = s["whiteLevel"] / 100;
        var curves = s.Curves;

        for (int c = 0; c < 3; c++)
        {
            var ch = curves[c];
            for (int i = 0; i < RampSize; i++)
            {
                double x = i / (double)(RampSize - 1);

                x = Clamp01((x - bp) / Math.Max(wp - bp, 1e-3));          // input levels
                x = ch.Evaluate(curves.Master.Evaluate(x));               // curves
                x = Math.Pow(x, mid);                                     // midtones
                double ns = x * (1 - x) * (1 - x) * 6.75, nh = x * x * (1 - x) * 6.75; // peak 1 at 1/3 and 2/3
                x += sh * ns + hi * nh;                                   // shadows / highlights
                x += shBal[c] / 100 * 0.12 * ns + hiBal[c] / 100 * 0.12 * nh; // colour balance
                x = Clamp01((x - 0.5) * k + 0.5);                          // contrast
                if (b < 0) x *= 1 + b * 0.7;                              // brightness: dim
                else if (b > 0) x = Math.Min(1, Math.Pow(x, 1 / (1 + b * 0.6)) * (1 + b * 0.15)); // brighten, protect highlights
                x = Math.Pow(Clamp01(x), 1 / (gamma * chGamma[c]));      // gamma
                x *= gains[c];                                            // temperature / tint / RGB gain
                x = bl >= 0 ? bl + x * (1 - bl) : Clamp01((x + bl) / (1 + bl)); // black level
                x *= wl < 0 ? 1 + wl * 0.5 : 1 + wl * 0.3;               // white level
                r[c][i] = Clamp01(x);
            }
        }
        return SafetyClamp(r);
    }

    /// <summary>Per-channel multipliers from temperature, tint and RGB gain.</summary>
    public static double[] Gains(ColorSettings s)
    {
        var (kr, kg, kb) = Kelvin(6500 * Math.Pow(2, -s["temperature"] / 100 * 0.85));
        var (nr, ng, nb) = Kelvin(6500);
        double[] g = { kr / nr, kg / ng * (1 - s["tint"] / 100 * 0.2), kb / nb };
        double max = g.Max();
        for (int c = 0; c < 3; c++) g[c] /= max; // white point shift never clips
        string[] keys = { "red", "green", "blue" };
        for (int c = 0; c < 3; c++)
        {
            double v = s[keys[c]] / 100;
            g[c] *= v < 0 ? 1 + v : 1 + v * 0.5;
        }
        return g;
    }

    /// <summary>Approximate blackbody RGB (Tanner Helland fit), 0..255.</summary>
    public static (double R, double G, double B) Kelvin(double kelvin)
    {
        double t = Math.Clamp(kelvin, 1000, 40000) / 100;
        double r = t <= 66 ? 255 : 329.698727446 * Math.Pow(t - 60, -0.1332047592);
        double g = t <= 66 ? 99.4708025861 * Math.Log(t) - 161.1195681661 : 288.1221695283 * Math.Pow(t - 60, -0.0755148492);
        double b = t >= 66 ? 255 : t <= 19 ? 0 : 138.5177312231 * Math.Log(t - 10) - 305.0447927307;
        return (Math.Clamp(r, 1, 255), Math.Clamp(g, 1, 255), Math.Clamp(b, 1, 255));
    }

    /// <summary>Never let a ramp make the screen unreadable: peak output is kept at or above 25%.</summary>
    public static double[][] SafetyClamp(double[][] r)
    {
        double peak = r.Max(ch => ch.Max());
        if (peak < 0.25)
        {
            double f = peak <= 1e-6 ? 0 : 0.25 / peak;
            for (int c = 0; c < 3; c++)
                for (int i = 0; i < r[c].Length; i++)
                    r[c][i] = f == 0 ? i / (double)(r[c].Length - 1) : Math.Min(1, r[c][i] * f);
        }
        return r;
    }

    public static double[][] Identity()
    {
        var r = new double[3][];
        for (int c = 0; c < 3; c++) { r[c] = new double[RampSize]; for (int i = 0; i < RampSize; i++) r[c][i] = i / (double)(RampSize - 1); }
        return r;
    }

    /// <summary>Apply our ramp, then an underlying (calibration) ramp, so existing ICC calibration is preserved.</summary>
    public static double[][] Compose(double[][] ours, double[][]? underlying)
    {
        if (underlying == null) return ours;
        var r = new double[3][];
        for (int c = 0; c < 3; c++)
        {
            r[c] = new double[RampSize];
            for (int i = 0; i < RampSize; i++)
            {
                double pos = ours[c][i] * (RampSize - 1);
                int lo = (int)Math.Floor(pos), hi = Math.Min(lo + 1, RampSize - 1);
                double f = pos - lo;
                r[c][i] = underlying[c][lo] * (1 - f) + underlying[c][hi] * f;
            }
        }
        return r;
    }

    public static double[][] Lerp(double[][] a, double[][] b, double t)
    {
        var r = new double[3][];
        for (int c = 0; c < 3; c++)
        {
            r[c] = new double[RampSize];
            for (int i = 0; i < RampSize; i++) r[c][i] = a[c][i] + (b[c][i] - a[c][i]) * t;
        }
        return r;
    }

    /// <summary>Flatten to the 768-entry WORD layout SetDeviceGammaRamp expects.</summary>
    public static ushort[] ToWords(double[][] r)
    {
        var w = new ushort[RampSize * 3];
        for (int c = 0; c < 3; c++)
            for (int i = 0; i < RampSize; i++)
                w[c * RampSize + i] = (ushort)Math.Round(Clamp01(r[c][i]) * 65535);
        return w;
    }

    public static double[][] FromWords(ushort[] w)
    {
        var r = new double[3][];
        for (int c = 0; c < 3; c++) { r[c] = new double[RampSize]; for (int i = 0; i < RampSize; i++) r[c][i] = w[c * RampSize + i] / 65535.0; }
        return r;
    }

    /// <summary>Largest per-entry difference between two ramps (0..1).</summary>
    public static double MaxDiff(double[][] a, double[][] b)
    {
        double m = 0;
        for (int c = 0; c < 3; c++) for (int i = 0; i < RampSize; i++) m = Math.Max(m, Math.Abs(a[c][i] - b[c][i]));
        return m;
    }

    /// <summary>A ramp is "plausible" as a pre-existing calibration if it rises and is not crushed.</summary>
    public static bool LooksLikeCalibration(double[][] r) =>
        r.All(ch => ch[^1] - ch[0] > 0.5 && ch.Zip(ch.Skip(1)).All(p => p.Second >= p.First - 0.01));

    /// <summary>Combined saturation factor: 1 = unchanged, 0 = greyscale, 2 = double.</summary>
    public static double SaturationFactor(ColorSettings s) =>
        Math.Clamp(1 + s["saturation"] / 100 + s["vibrance"] / 100 * 0.5, 0, 2.5);

    /// <summary>NVIDIA Digital Vibrance level (0..63) for a factor above 1, or 0.</summary>
    public static int DvcLevel(double factor, int min = 0, int max = 63) =>
        (int)Math.Round(Math.Clamp(min + (factor - 1) / 1.0 * (max - min), min, max));

    /// <summary>5x5 row-vector colour matrix (Windows Magnification layout) for a saturation factor.</summary>
    public static float[] SaturationMatrix(double s)
    {
        const double lr = 0.2126, lg = 0.7152, lb = 0.0722;
        double i = 1 - s;
        return new[]
        {
            (float)(lr * i + s), (float)(lr * i), (float)(lr * i), 0f, 0f,
            (float)(lg * i), (float)(lg * i + s), (float)(lg * i), 0f, 0f,
            (float)(lb * i), (float)(lb * i), (float)(lb * i + s), 0f, 0f,
            0f, 0f, 0f, 1f, 0f,
            0f, 0f, 0f, 0f, 1f,
        };
    }

    /// <summary>
    /// Linear (5x5 row-vector) approximation of the settings for when no gamma ramp is available, e.g. HDR on
    /// or a driver that refuses ramps. Covers saturation, contrast, brightness, black level, temperature, tint
    /// and RGB gain; gamma, curves and tonal ranges are non-linear and are left out.
    /// </summary>
    public static float[] LinearMatrix(ColorSettings s)
    {
        var sat = SaturationMatrix(SaturationFactor(s));
        var g = Gains(s);
        double k = Math.Pow(2, s["contrast"] / 100), b = s["brightness"] / 100;
        double bs = b < 0 ? 1 + b * 0.7 : 1 + b * 0.25;
        double bl = Math.Max(0, s["blackLevel"] / 100 * 0.2);
        var m = new float[25];
        for (int j = 0; j < 3; j++)
        {
            double scale = k * g[j] * bs * (1 - bl);
            for (int i = 0; i < 3; i++) m[i * 5 + j] = (float)(sat[i * 5 + j] * scale);
            m[20 + j] = (float)((0.5 * (1 - k) * g[j] * bs) * (1 - bl) + bl); // offset row
        }
        m[18] = 1; m[24] = 1;
        return m;
    }

    static double Clamp01(double v) => double.IsNaN(v) ? 0 : v < 0 ? 0 : v > 1 ? 1 : v;
}
