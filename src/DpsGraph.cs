using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace GiBossDps;

/// <summary>10 s rolling DPS over the fight. The dashed line is the overall average.</summary>
sealed class DpsGraph : Canvas
{
    readonly Polyline _line;
    readonly Line _avg;
    readonly Polygon _fill = new();
    readonly double _w, _h;

    /// <summary>Optional: below the line, at its newest point, and to the right of the average.</summary>
    public Brush? Fill { set => _fill.Fill = value; }
    public FrameworkElement? Tip { get => _tip; init { _tip = value; Children.Add(value); } }
    public FrameworkElement? AvgLabel { get => _avgLabel; init { _avgLabel = value; Children.Add(value); } }
    readonly FrameworkElement? _tip, _avgLabel;
    /// <summary>For a fight that is over: always use the full width for it.</summary>
    public bool Finished { get; init; }
    /// <summary>The most HP lost per second over any full 10 s, as a fraction of max HP. 0 for shorter fights.</summary>
    public double Best { get; private set; }

    public DpsGraph(double width, double height, Brush line, double thickness, Brush avg, double avgThickness)
    {
        Width = _w = width; Height = _h = height;
        _line = new() { Stroke = line, StrokeThickness = thickness, StrokeLineJoin = PenLineJoin.Round };
        _avg = new() { Stroke = avg, StrokeThickness = avgThickness, StrokeDashArray = new() { 3, 3 }, X2 = width };
        Children.Add(_fill); Children.Add(_avg); Children.Add(_line);
    }

    public void Update(Snapshot s)
    {
        var h = s.History;
        var any = h.Length > 1 ? Visibility.Visible : Visibility.Hidden;
        foreach (UIElement e in Children) e.Visibility = any;
        if (h.Length <= 1) return;

        // Two-minute fights get a fixed axis; ten-minute ones usually end in seconds, so there the axis grows instead.
        double span = Finished ? Math.Max(1, h[^1].T) : s.TimeLimit <= 120 && !s.Other ? s.TimeLimit : Math.Max(20, s.Elapsed);
        double max = 1e-6, seen = FightTracker.SeenFrom(h); int j = 0;
        var rate = new double[h.Length];
        Best = 0;
        for (int i = 0; i < h.Length; i++)
        {
            // Same as "Last 10 s DPS": early in a fight, the average since its start.
            double from = Math.Max(seen, h[i].T - 10);
            while (j < i && h[j + 1].T <= from) j++;
            rate[i] = Math.Max(0, h[j].Frac - h[i].Frac) / Math.Max(1, h[i].T - from);
            max = Math.Max(max, rate[i]);
            if (h[i].T - 10 >= seen) Best = Math.Max(Best, rate[i]);
        }
        double X(double t) => Math.Min(1, t / span) * _w;
        double Y(double r) => _h - 2 - Math.Min(1, r / max) * (_h - 6);
        var pts = new PointCollection();
        for (int i = 0; i < h.Length; i++)
            if (i % 3 == 0 || i == h.Length - 1) pts.Add(new(X(h[i].T), Y(rate[i])));
        _line.Points = pts;
        _avg.Y1 = _avg.Y2 = Y(s.AvgRate);

        if (_fill.Fill != null) _fill.Points = new(pts) { new(pts[^1].X, _h), new(pts[0].X, _h) };
        if (_tip != null) { SetLeft(_tip, pts[^1].X - _tip.Width / 2); SetTop(_tip, pts[^1].Y - _tip.Height / 2); }
        if (_avgLabel != null) { SetLeft(_avgLabel, _w + 14); SetTop(_avgLabel, _avg.Y1 - _avgLabel.Height / 2); }
    }
}
