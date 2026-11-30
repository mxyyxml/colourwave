using System.Windows;
using System.Windows.Media;
using Colourwave.Core;

namespace Colourwave.Controls;

/// <summary>Live plot of the R/G/B output transfer curves the display is receiving.</summary>
public sealed class RampPreview : FrameworkElement
{
    public static readonly DependencyProperty SettingsProperty = DependencyProperty.Register(nameof(Settings), typeof(ColorSettings), typeof(RampPreview),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => ((RampPreview)d).Rewire(e.OldValue as ColorSettings, e.NewValue as ColorSettings)));

    public ColorSettings? Settings { get => (ColorSettings?)GetValue(SettingsProperty); set => SetValue(SettingsProperty, value); }

    static readonly Pen Grid = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(22, 255, 255, 255)), 1));
    static readonly Pen Diagonal = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), 1) { DashStyle = new DashStyle(new double[] { 3, 4 }, 0) });
    static readonly Pen[] Channel =
    {
        Freeze(new Pen(new SolidColorBrush(Color.FromRgb(255, 92, 92)), 1.6)),
        Freeze(new Pen(new SolidColorBrush(Color.FromRgb(70, 220, 120)), 1.6)),
        Freeze(new Pen(new SolidColorBrush(Color.FromRgb(90, 140, 255)), 1.6)),
    };

    static Pen Freeze(Pen p) { p.Freeze(); return p; }

    void Rewire(ColorSettings? old, ColorSettings? now)
    {
        if (old != null) old.Changed -= InvalidateVisual;
        if (now != null) now.Changed += InvalidateVisual;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 10 || h < 10) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        for (int i = 1; i < 4; i++)
        {
            dc.DrawLine(Grid, new Point(w * i / 4, 0), new Point(w * i / 4, h));
            dc.DrawLine(Grid, new Point(0, h * i / 4), new Point(w, h * i / 4));
        }
        dc.DrawLine(Diagonal, new Point(0, h), new Point(w, 0));
        var ramp = ColorMath.BuildRamp(Settings ?? new ColorSettings());
        for (int c = 0; c < 3; c++)
        {
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                for (int i = 0; i < ColorMath.RampSize; i += 3)
                {
                    var pt = new Point(i / 255.0 * w, h - ramp[c][i] * h);
                    if (i == 0) ctx.BeginFigure(pt, false, false); else ctx.LineTo(pt, true, false);
                }
                ctx.LineTo(new Point(w, h - ramp[c][255] * h), true, false);
            }
            g.Freeze();
            dc.PushOpacity(0.9);
            dc.DrawGeometry(null, Channel[c], g);
            dc.Pop();
        }
    }
}
