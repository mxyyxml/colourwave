namespace Colourwave.Core;

public record struct CurvePoint(double X, double Y);

/// <summary>Tone curve through control points, evaluated with monotone cubic (Fritsch–Carlson) interpolation so it never overshoots.</summary>
public sealed class Curve
{
    public List<CurvePoint> Points { get; set; } = new() { new(0, 0), new(1, 1) };

    public bool IsIdentity => Points.Count == 2 && Points[0] == new CurvePoint(0, 0) && Points[1] == new CurvePoint(1, 1);

    public Curve Clone() => new() { Points = new List<CurvePoint>(Points) };

    public void Reset() => Points = new() { new(0, 0), new(1, 1) };

    /// <summary>Sort, clamp and dedupe points; guarantees at least two points spanning x=0..1.</summary>
    public void Normalize()
    {
        var pts = Points.Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y))
            .Select(p => new CurvePoint(Math.Clamp(p.X, 0, 1), Math.Clamp(p.Y, 0, 1)))
            .OrderBy(p => p.X).ToList();
        var dedup = new List<CurvePoint>();
        foreach (var p in pts)
            if (dedup.Count == 0 || p.X - dedup[^1].X > 1e-4) dedup.Add(p);
        if (dedup.Count == 0 || dedup[0].X > 0) dedup.Insert(0, new(0, dedup.Count > 0 ? dedup[0].Y : 0));
        if (dedup[^1].X < 1) dedup.Add(new(1, dedup.Count > 1 ? dedup[^1].Y : 1));
        Points = dedup;
    }

    public double Evaluate(double x)
    {
        var p = Points;
        int n = p.Count;
        if (n < 2) return x;
        if (x <= p[0].X) return p[0].Y;
        if (x >= p[n - 1].X) return p[n - 1].Y;
        if (n == 2) return p[0].Y + (p[1].Y - p[0].Y) * (x - p[0].X) / (p[1].X - p[0].X);

        // Secant slopes and Fritsch–Carlson tangents.
        Span<double> d = stackalloc double[n - 1];
        Span<double> m = stackalloc double[n];
        for (int i = 0; i < n - 1; i++) d[i] = (p[i + 1].Y - p[i].Y) / (p[i + 1].X - p[i].X);
        m[0] = d[0]; m[n - 1] = d[n - 2];
        for (int i = 1; i < n - 1; i++) m[i] = d[i - 1] * d[i] <= 0 ? 0 : (d[i - 1] + d[i]) / 2;
        for (int i = 0; i < n - 1; i++)
        {
            if (d[i] == 0) { m[i] = 0; m[i + 1] = 0; continue; }
            double a = m[i] / d[i], b = m[i + 1] / d[i], s = a * a + b * b;
            if (s > 9) { double t = 3 / Math.Sqrt(s); m[i] = t * a * d[i]; m[i + 1] = t * b * d[i]; }
        }

        int k = 0;
        while (k < n - 2 && x > p[k + 1].X) k++;
        double h = p[k + 1].X - p[k].X, u = (x - p[k].X) / h;
        double h00 = (1 + 2 * u) * (1 - u) * (1 - u), h10 = u * (1 - u) * (1 - u), h01 = u * u * (3 - 2 * u), h11 = u * u * (u - 1);
        return Math.Clamp(h00 * p[k].Y + h10 * h * m[k] + h01 * p[k + 1].Y + h11 * h * m[k + 1], 0, 1);
    }
}

public sealed class CurveSet
{
    public Curve Master { get; set; } = new();
    public Curve Red { get; set; } = new();
    public Curve Green { get; set; } = new();
    public Curve Blue { get; set; } = new();

    public Curve this[int channel] => channel switch { 0 => Red, 1 => Green, 2 => Blue, _ => Master };

    public bool IsIdentity => Master.IsIdentity && Red.IsIdentity && Green.IsIdentity && Blue.IsIdentity;

    public CurveSet Clone() => new() { Master = Master.Clone(), Red = Red.Clone(), Green = Green.Clone(), Blue = Blue.Clone() };
}
