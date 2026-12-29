using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace StygianDps;

/// <summary>DPS over one past fight, with its rotations. Shows the DPS at the mouse pointer.</summary>
sealed class RunChart : FrameworkElement
{
    /// <summary>Lengths in seconds over which the DPS is averaged. Any other can be set as <see cref="Window"/>.</summary>
    public static readonly double[] Windows = { 5, 10, 20 };

    const double Left = 62, Right = 10, Top = 38, Bottom = 20;   // the top is for the rotations and their DPS
    static readonly Brush Back = Solid(0xFF141826), Band = Solid(0x0DFFFFFF), Picked = Solid(0x30FFCE8C), Box = Solid(0xF0242A3D);
    static readonly Pen Curve = Line(DpsPanel.Gold, 2), GridLine = Line(Solid(0x18FFFFFF), 1), Average = Line(DpsPanel.Dim, 1, dashed: true), Border = Line(Solid(0x50FFFFFF), 1), Cross = Line(Solid(0x90FFFFFF), 1);

    Timeline? _run; Rotations? _rotations; double _maxHp; bool _approx;
    double _window = 10; int _selected = -1;
    double? _mouse;

    public RunChart()
    {
        ClipToBounds = true; SnapsToDevicePixels = true;
        MouseMove += (_, e) => { _mouse = e.GetPosition(this).X; InvalidateVisual(); };
        MouseLeave += (_, _) => { _mouse = null; InvalidateVisual(); };
    }

    /// <summary>Seconds over which the drawn DPS is averaged.</summary>
    public double Window { set { _window = value; InvalidateVisual(); } }
    /// <summary>Index of the rotation to highlight, or -1.</summary>
    public int Selected { set { _selected = value; InvalidateVisual(); } }

    /// <param name="maxHp">0 if not known; then the DPS is in % of boss HP.</param>
    /// <param name="approx">The max HP is not certain.</param>
    public void Show(Timeline run, Rotations rotations, double maxHp, bool approx)
    {
        (_run, _rotations, _maxHp, _approx, _selected) = (run, rotations, maxHp, approx, -1);
        InvalidateVisual();
    }

    public static string Seconds(double s) => s == Math.Round(s) ? Num.Int(s) : Num.Dec(s);

    /// <param name="rate">Fraction of max HP per second.</param>
    public static string Dps(double rate, double maxHp, bool approx) => maxHp > 0 ? (approx ? "~" : "") + Num.Int(rate * maxHp) : Num.Dec(rate * 100, 2) + " %/s";

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, pw = w - Left - Right, ph = h - Top - Bottom;
        dc.DrawRoundedRectangle(Back, null, new Rect(0, 0, w, h), 6, 6);
        if (_run is not { } run || _rotations is not { } rotations || pw < 50) return;

        double length = Math.Max(1, run.Length);
        int n = (int)Math.Min(1500, Math.Ceiling(length / 0.1));
        var rate = Enumerable.Range(0, n + 1).Select(i => run.Rate(length * i / n, _window)).ToArray();
        double unit = _maxHp > 0 ? _maxHp : 100, step = Nice(Math.Max(1e-9, rate.Max() * unit) / 3), max = Math.Max(step, Math.Ceiling(rate.Max() * unit / step) * step);
        double X(double t) => Left + t / length * pw;
        double Y(double r) => Top + ph - Math.Min(1, r * unit / max) * ph;

        for (int i = 0; i < rotations.All.Count; i++)
        {
            var (from, to) = rotations.All[i];
            if (i == _selected || rotations.Found && i % 2 == 1) dc.DrawRectangle(i == _selected ? Picked : Band, null, new Rect(X(from), 2, X(to) - X(from), Top + ph - 2));
        }
        for (double v = 0; v < max * 1.001; v += step)
        {
            double y = Math.Round(Y(v / unit)) + 0.5;
            dc.DrawLine(GridLine, new(Left, y), new(w - Right, y));
            var text = Text(_maxHp > 0 ? Num.Int(v) : v.ToString("0.##", CultureInfo.InvariantCulture).Replace('.', ',') + " %/s", 11, DpsPanel.Dim);
            dc.DrawText(text, new(Left - 6 - text.Width, Math.Clamp(y - text.Height / 2, 0, h - text.Height)));
        }
        double every = new double[] { 5, 10, 20, 30, 60, 120, 300 }.FirstOrDefault(s => s / length * pw >= 45, 600);
        for (double s = 0; s <= length; s += every)
        {
            var text = Text($"{s:0} s", 11, DpsPanel.Dim);
            dc.DrawText(text, new(Math.Min(X(s) - text.Width / 2, w - text.Width - 2), h - Bottom + 3));
        }

        double avg = Y(run.AverageRate);
        dc.DrawLine(Average, new(Left, avg), new(w - Right, avg));
        var curve = new StreamGeometry();
        using (var g = curve.Open())
        {
            g.BeginFigure(new(X(0), Y(rate[0])), false, false);
            for (int i = 1; i <= n; i++) g.LineTo(new(X(length * i / n), Y(rate[i])), true, true);
        }
        curve.Freeze();
        dc.DrawGeometry(null, Curve, curve);

        if (rotations.Found)
            for (int i = 0; i < rotations.All.Count; i++)
            {
                var (from, to) = rotations.All[i];
                double room = X(to) - X(from) - 8;
                string dps = Dps(run.Dealt(from, to) / Math.Max(1, to - from), _maxHp, _approx);
                Fit(4, DpsPanel.Dim, $"Rotation {i + 1}", $"{i + 1}");
                Fit(19, DpsPanel.Fg, _maxHp > 0 ? dps + " DPS" : dps, dps);

                void Fit(double y, Brush brush, params string[] options)
                {
                    if (options.Select(o => Text(o, 11, brush)).FirstOrDefault(o => o.Width <= room) is { } text) dc.DrawText(text, new(X(from) + 5, y));
                }
            }

        if (_mouse is double m && m >= Left - 6 && m <= w - Right + 6) Tooltip(dc, run, rotations, Math.Clamp((m - Left) / pw, 0, 1) * length, X, Y);
    }

    void Tooltip(DrawingContext dc, Timeline run, Rotations rotations, double t, Func<double, double> X, Func<double, double> Y)
    {
        double x = X(t);
        dc.DrawLine(Cross, new(x, Top), new(x, ActualHeight - Bottom));
        dc.DrawEllipse(DpsPanel.Gold, Line(Back, 2), new(x, Y(run.Rate(t, _window))), 5, 5);

        int rotation = rotations.All.ToList().FindLastIndex(r => r.From <= t);
        var windows = Windows.Append(_window).Distinct().Order().ToArray();
        var rows = new[] { ("Boss HP", Num.Dec(run.At(t) * 100) + " %") }
            .Concat(windows.Select(s => ($"Last {Seconds(s)} s DPS", Dps(run.Rate(t, s), _maxHp, _approx)))).ToArray();
        var head = Text($"{Num.Dec(t)} s" + (rotations.Found && rotation >= 0 ? $"   rotation {rotation + 1}" : ""), 12, DpsPanel.Fg, bold: true);
        var labels = rows.Select(r => Text(r.Item1, 12, DpsPanel.Dim)).ToArray();
        var values = rows.Select((r, i) => Text(r.Item2, 12, DpsPanel.Fg, bold: i > 0 && windows[i - 1] == _window)).ToArray();
        double line = head.Height + 1, width = Math.Max(head.Width, labels.Max(l => l.Width) + 14 + values.Max(v => v.Width)) + 16, height = line * (rows.Length + 1) + 10;
        double left = x + 12 + width < ActualWidth ? x + 12 : Math.Max(2, x - 12 - width), top = Top + 4;
        dc.DrawRoundedRectangle(Box, Border, new Rect(left, top, width, height), 5, 5);
        dc.DrawText(head, new(left + 8, top + 5));
        for (int i = 0; i < rows.Length; i++)
        {
            double y = top + 5 + line * (i + 1);
            dc.DrawText(labels[i], new(left + 8, y));
            dc.DrawText(values[i], new(left + width - 8 - values[i].Width, y));
        }
    }

    /// <summary>The next larger 1, 2 or 5 followed by zeros.</summary>
    static double Nice(double v)
    {
        double ten = Math.Pow(10, Math.Floor(Math.Log10(v)));
        return ten * new[] { 1, 2, 5, 10 }.First(f => f * ten >= v * 0.999);
    }

    FormattedText Text(string s, double size, Brush brush, bool bold = false) =>
        new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal), size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    static Brush Solid(uint argb) { var b = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb)); b.Freeze(); return b; }
    static Pen Line(Brush b, double width, bool dashed = false) { var p = new Pen(b, width) { LineJoin = PenLineJoin.Round }; if (dashed) p.DashStyle = new(new double[] { 3, 3 }, 0); p.Freeze(); return p; }
}
