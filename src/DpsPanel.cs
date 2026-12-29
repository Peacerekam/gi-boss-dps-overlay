using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;

namespace StygianDps;

/// <summary>The DPS read-out itself. Shown both in the app window and in the in-game overlay.</summary>
sealed class DpsPanel : Border
{
    public static readonly Brush Fg = B(0xF4F1EA), Dim = B(0xA9AFBF), Gold = B(0xFFCE8C), Red = B(0xFF7A78), Green = B(0x86E0A8);
    const double W = 300, GraphH = 44;

    readonly TextBlock _title = T(15, Fg, true), _status = T(13, Dim), _dps = T(38, Fg, true), _dpsUnit = T(13, Dim), _recent = T(15, Gold, true),
        _hp = T(15, Fg, true), _est = T(15, Fg, true), _need = T(15, Fg, true), _note = T(12, Red);
    readonly Rectangle _bar = new() { Height = 4, Fill = B(0xFD5858), HorizontalAlignment = HorizontalAlignment.Left };
    readonly Polyline _line = new() { Stroke = Gold, StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round };
    readonly Line _avgLine = new() { Stroke = Dim, StrokeThickness = 1, StrokeDashArray = new() { 3, 3 } };
    readonly StackPanel _details = new(), _footer = new();
    readonly Grid _needRow;
    readonly bool _alwaysFull;
    readonly double _detailsHeight;

    /// <param name="alwaysFull">Keep the details visible while waiting for a boss instead of shrinking to two lines.</param>
    /// <param name="extra">Shown below everything else.</param>
    public DpsPanel(bool alwaysFull, UIElement? extra = null)
    {
        _alwaysFull = alwaysFull;
        TextElement.SetFontFamily(this, new FontFamily("Segoe UI"));
        var head = new DockPanel(); DockPanel.SetDock(_status, Dock.Right); head.Children.Add(_status); head.Children.Add(_title);
        _title.TextTrimming = TextTrimming.CharacterEllipsis;
        var big = new StackPanel { Orientation = Orientation.Horizontal };
        _dpsUnit.VerticalAlignment = VerticalAlignment.Bottom; _dpsUnit.Margin = new(6, 0, 0, 8);
        big.Children.Add(_dps); big.Children.Add(_dpsUnit);

        var barBack = new Grid { Height = 4, Margin = new(0, 2, 0, 6), Background = B(0x4A2E38) }; barBack.Children.Add(_bar);
        var graph = new Canvas { Height = GraphH, Width = W, Margin = new(0, 4, 0, 6), ClipToBounds = true };
        graph.Children.Add(_avgLine); graph.Children.Add(_line);
        foreach (var e in new UIElement[] { barBack, Row("Boss HP", _hp), graph, Row("Last 10 s DPS", _recent), Row("Est. clear", _est), _needRow = Row("DPS needed", _need) }) _details.Children.Add(e);
        _note.TextWrapping = TextWrapping.Wrap;
        _footer.Children.Add(_note);
        if (extra != null) _footer.Children.Add(extra);
        var stack = new StackPanel { Width = W };
        foreach (var e in new UIElement[] { head, big, _details, _footer }) stack.Children.Add(e);
        Child = stack; Padding = new(14, 10, 14, 10); CornerRadius = new(8); BorderThickness = new(1); BorderBrush = Brushes.Transparent;
        Background = B(0x141826);
        _details.Measure(new Size(W, double.PositiveInfinity)); _detailsHeight = _details.DesiredSize.Height;
    }

    /// <summary>Height during a fight, without notes, even while the panel is still small.</summary>
    public double FullHeight => ActualHeight - _footer.ActualHeight + (_details.IsVisible ? 0 : _detailsHeight);

    public void Update(Snapshot s, string note)
    {
        _note.Text = note;
        _note.Visibility = note == "" ? Visibility.Collapsed : Visibility.Visible;

        bool idle = s.State == FightState.Idle;
        _needRow.Visibility = s.Other && !idle ? Visibility.Hidden : Visibility.Visible;   // only Stygian has a time limit that matters
        _details.Visibility = idle && !_alwaysFull ? Visibility.Collapsed : Visibility.Visible;
        if (idle)
        {
            _title.Text = "Stygian DPS"; _status.Text = "waiting for boss"; _status.Foreground = Dim; _dpsUnit.Text = "DPS";
            _dps.Text = _hp.Text = _recent.Text = _est.Text = _need.Text = "–"; _bar.Width = 0;
            return;
        }

        bool known = s.MaxHp > 0;
        // Without a known max HP everything still works, just in % of boss HP.
        string about = s.Approx ? "~" : "";   // max HP not certain yet
        string Rate(double r) => known ? about + Num.Int(r * s.MaxHp) : Num.Dec(r * 100, 2) + " %/s";
        double left = s.TimeLimit - s.Elapsed, est = s.AvgRate > 0 && 1 - s.Fraction > 0.03 ? s.Elapsed + s.Fraction / s.AvgRate : double.NaN;

        _title.Text = s.Boss != null ? $"{s.Boss}  Lv. {s.Level}" : "Unknown boss";
        _dps.Text = Rate(s.AvgRate); _dpsUnit.Text = known ? "DPS" : "";
        _hp.Text = (known ? about + Num.Int(s.Fraction * s.MaxHp) + "   " : "") + Num.Dec(s.Fraction * 100) + " %";
        _bar.Width = W * s.Fraction;
        _recent.Text = Rate(s.WindowRate);
        (_status.Text, _status.Foreground) = s.State switch
        {
            FightState.Cleared => ($"cleared {s.Elapsed:0} s", Green),
            FightState.TimedOut => ("time out", Red),
            FightState.Failed => ($"failed at {s.Elapsed:0} s", Red),
            FightState.Ended => ($"ended at {s.Elapsed:0} s", Dim),
            FightState.Aborted => ($"reset at {s.Elapsed:0} s", Dim),
            _ => ($"{s.Elapsed:0} s", Dim)
        };
        bool running = s.State == FightState.Fighting;
        _est.Text = !running || double.IsNaN(est) ? "–" : est > 600 ? "> 600 s" : $"{est:0} s";
        _est.Foreground = s.Other ? Fg : running && est > s.TimeLimit ? Red : running && est <= s.TimeLimit ? Green : Fg;
        _need.Text = running && left > 1 ? Rate(s.Fraction / left) : "–";
        Graph(s);
    }

    /// <summary>10 s rolling DPS over the fight; the dashed line is the overall average.</summary>
    void Graph(Snapshot s)
    {
        var h = s.History;
        // Two-minute fights get a fixed axis; ten-minute ones usually end in seconds, so there the axis grows instead.
        double span = s.TimeLimit <= 120 && !s.Other ? s.TimeLimit : Math.Max(20, s.Elapsed);
        var pts = new PointCollection();
        double max = 1e-6, seen = FightTracker.SeenFrom(h); int j = 0;
        var rate = new double[h.Length];
        for (int i = 0; i < h.Length; i++)
        {
            // Same as "Last 10 s DPS": early in a fight, the average since its start.
            double from = Math.Max(seen, h[i].T - 10);
            while (j < i && h[j + 1].T <= from) j++;
            rate[i] = Math.Max(0, h[j].Frac - h[i].Frac) / Math.Max(1, h[i].T - from);
            max = Math.Max(max, rate[i]);
        }
        for (int i = 0; i < h.Length; i++)
            if (i % 3 == 0 || i == h.Length - 1) pts.Add(new(h[i].T / span * W, GraphH - 2 - rate[i] / max * (GraphH - 6)));
        _line.Points = pts;
        _avgLine.X1 = 0; _avgLine.X2 = W; _avgLine.Y1 = _avgLine.Y2 = GraphH - 2 - Math.Min(1, s.AvgRate / max) * (GraphH - 6);
    }

    static Grid Row(string label, TextBlock value)
    {
        var g = new Grid { Margin = new(0, 1, 0, 1) };
        var l = T(13, Dim); l.Text = label; l.VerticalAlignment = VerticalAlignment.Center;
        value.HorizontalAlignment = HorizontalAlignment.Right;
        g.Children.Add(l); g.Children.Add(value);
        return g;
    }
    static TextBlock T(double size, Brush b, bool bold = false)
    {
        var t = new TextBlock { FontSize = size, Foreground = b, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
        Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
        return t;
    }
    static Brush B(int rgb) { var b = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb)); b.Freeze(); return b; }
}
