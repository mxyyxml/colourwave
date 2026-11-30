using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Colourwave.Core;

namespace Colourwave.Controls;

/// <summary>
/// Interactive tone-curve editor bound to a display's live settings.
/// Click to add a point, drag to move, double-click or right-click to remove. Every move is applied to the display immediately.
/// </summary>
public sealed class CurveEditor : FrameworkElement
{
    public static readonly DependencyProperty SettingsProperty = DependencyProperty.Register(nameof(Settings), typeof(ColorSettings), typeof(CurveEditor),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => ((CurveEditor)d).Rewire(e.OldValue as ColorSettings, e.NewValue as ColorSettings)));
    public static readonly DependencyProperty ChannelProperty = DependencyProperty.Register(nameof(Channel), typeof(int), typeof(CurveEditor),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    public ColorSettings? Settings { get => (ColorSettings?)GetValue(SettingsProperty); set => SetValue(SettingsProperty, value); }
    /// <summary>0 = master, 1 = red, 2 = green, 3 = blue.</summary>
    public int Channel { get => (int)GetValue(ChannelProperty); set => SetValue(ChannelProperty, value); }

    const double Pad = 14, Hit = 11;
    int _drag = -1, _hover = -1;
    Point? _cursor;

    static readonly Color[] ChannelColors = { Color.FromRgb(236, 237, 240), Color.FromRgb(255, 92, 92), Color.FromRgb(70, 220, 120), Color.FromRgb(90, 140, 255) };

    public CurveEditor()
    {
        Focusable = true;
        Cursor = Cursors.Cross;
        ToolTip = "Click to add a point · drag to shape · double-click or right-click to remove";
    }

    void Rewire(ColorSettings? old, ColorSettings? now)
    {
        if (old != null) old.Changed -= InvalidateVisual;
        if (now != null) now.Changed += InvalidateVisual;
    }

    Curve? Active => Settings?.Curves[Channel == 0 ? -1 : Channel - 1];
    Rect Plot => new(Pad, Pad, Math.Max(1, ActualWidth - Pad * 2), Math.Max(1, ActualHeight - Pad * 2));
    Point ToScreen(CurvePoint p) { var r = Plot; return new Point(r.X + p.X * r.Width, r.Bottom - p.Y * r.Height); }
    CurvePoint ToCurve(Point s) { var r = Plot; return new CurvePoint(Math.Clamp((s.X - r.X) / r.Width, 0, 1), Math.Clamp((r.Bottom - s.Y) / r.Height, 0, 1)); }

    int HitTestPoint(Point s)
    {
        var c = Active; if (c == null) return -1;
        for (int i = 0; i < c.Points.Count; i++)
            if ((ToScreen(c.Points[i]) - s).Length <= Hit) return i;
        return -1;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        var c = Active; if (c == null) return;
        var pos = e.GetPosition(this);
        int i = HitTestPoint(pos);
        if (e.ClickCount == 2 && i > 0 && i < c.Points.Count - 1) { c.Points.RemoveAt(i); Commit(); e.Handled = true; return; }
        if (i < 0)
        {
            var p = ToCurve(pos);
            if (c.Points.Any(q => Math.Abs(q.X - p.X) < 0.02)) return;
            c.Points.Add(p);
            c.Points.Sort((a, b) => a.X.CompareTo(b.X));
            i = c.Points.IndexOf(p);
            Commit();
        }
        _drag = i;
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var pos = e.GetPosition(this);
        _cursor = pos;
        var c = Active;
        if (_drag >= 0 && c != null && e.LeftButton == MouseButtonState.Pressed)
        {
            var p = ToCurve(pos);
            int n = c.Points.Count;
            double minX = _drag == 0 ? 0 : c.Points[_drag - 1].X + 0.01;
            double maxX = _drag == n - 1 ? 1 : c.Points[_drag + 1].X - 0.01;
            // Endpoints stay on the left/right edges; they move vertically (output black/white).
            double x = _drag == 0 ? 0 : _drag == n - 1 ? 1 : Math.Clamp(p.X, minX, maxX);
            c.Points[_drag] = new CurvePoint(x, p.Y);
            Commit();
        }
        else
        {
            int h = HitTestPoint(pos);
            if (h != _hover) { _hover = h; Cursor = h >= 0 ? Cursors.SizeAll : Cursors.Cross; }
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { _drag = -1; ReleaseMouseCapture(); }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        var c = Active; if (c == null) return;
        int i = HitTestPoint(e.GetPosition(this));
        if (i > 0 && i < c.Points.Count - 1) { c.Points.RemoveAt(i); Commit(); e.Handled = true; }
    }

    protected override void OnMouseLeave(MouseEventArgs e) { _cursor = null; _hover = -1; InvalidateVisual(); }

    void Commit() => Settings?.NotifyAll(); // pushes to the display and records undo history

    protected override void OnRender(DrawingContext dc)
    {
        var r = Plot;
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(16, 17, 21)), new Pen(new SolidColorBrush(Color.FromRgb(36, 38, 45)), 1), new Rect(0, 0, ActualWidth, ActualHeight), 12, 12);

        // Shadows/mids/highlights zones + grid
        var grid = new Pen(new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)), 1);
        for (int i = 1; i < 4; i++)
        {
            dc.DrawLine(grid, new Point(r.X + r.Width * i / 4, r.Y), new Point(r.X + r.Width * i / 4, r.Bottom));
            dc.DrawLine(grid, new Point(r.X, r.Y + r.Height * i / 4), new Point(r.Right, r.Y + r.Height * i / 4));
        }
        var gradient = new LinearGradientBrush(Color.FromArgb(0, 255, 255, 255), Color.FromArgb(16, 255, 255, 255), 0);
        dc.DrawRectangle(gradient, null, new Rect(r.X, r.Bottom - 6, r.Width, 6));
        dc.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), 1) { DashStyle = new DashStyle(new double[] { 3, 4 }, 0) },
            new Point(r.X, r.Bottom), new Point(r.Right, r.Y));

        var s = Settings; if (s == null) return;

        // Other channels, faint, behind the active one.
        for (int ch = 0; ch < 4; ch++)
            if (ch != Channel) DrawCurve(dc, s.Curves[ch == 0 ? -1 : ch - 1], ChannelColors[ch], 0.22, 1.2);

        var active = Active!;
        var col = ChannelColors[Channel];

        // Soft fill under the active curve.
        var fill = new StreamGeometry();
        using (var ctx = fill.Open())
        {
            ctx.BeginFigure(new Point(r.X, r.Bottom), true, true);
            for (int i = 0; i <= 128; i++) { double x = i / 128.0; ctx.LineTo(ToScreen(new CurvePoint(x, active.Evaluate(x))), true, false); }
            ctx.LineTo(new Point(r.Right, r.Bottom), true, false);
        }
        dc.DrawGeometry(new LinearGradientBrush(Color.FromArgb(46, col.R, col.G, col.B), Color.FromArgb(0, col.R, col.G, col.B), 90), null, fill);
        DrawCurve(dc, active, col, 1, 2.2);

        var accent = (Application.Current.TryFindResource("AccentColor") as Color?) ?? Colors.White;
        for (int i = 0; i < active.Points.Count; i++)
        {
            var p = ToScreen(active.Points[i]);
            bool hot = i == _drag || i == _hover;
            if (hot) dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(60, accent.R, accent.G, accent.B)), null, p, 12, 12);
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(13, 14, 17)), new Pen(new SolidColorBrush(hot ? accent : col), 2), p, 5.5, 5.5);
        }

        // Readout for the dragged/hovered point or the cursor position.
        CurvePoint? readout = _drag >= 0 ? active.Points[_drag] : _hover >= 0 ? active.Points[_hover] : _cursor is { } cp && r.Contains(cp) ? ToCurve(cp) : null;
        if (readout is { } ro)
        {
            int inV = (int)Math.Round(ro.X * 255), outV = (int)Math.Round((_drag >= 0 || _hover >= 0 ? ro.Y : active.Evaluate(ro.X)) * 255);
            var text = new FormattedText($"In {inV}   Out {outV}", System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface("Cascadia Mono, Consolas"), 11.5, new SolidColorBrush(Color.FromRgb(162, 166, 176)), VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(text, new Point(r.X + 8, r.Y + 6));
        }
    }

    void DrawCurve(DrawingContext dc, Curve curve, Color col, double opacity, double thickness)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            for (int i = 0; i <= 160; i++)
            {
                double x = i / 160.0;
                var p = ToScreen(new CurvePoint(x, curve.Evaluate(x)));
                if (i == 0) ctx.BeginFigure(p, false, false); else ctx.LineTo(p, true, true);
            }
        }
        dc.PushOpacity(opacity);
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(col), thickness) { LineJoin = PenLineJoin.Round }, g);
        dc.Pop();
    }
}
