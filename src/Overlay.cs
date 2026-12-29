using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace StygianDps;

/// <summary>Click-through, never-focused, always-on-top panel.</summary>
sealed class Overlay : Window
{
    static readonly Brush Fg = B(0xF4F1EA), Dim = B(0xA9AFBF), Gold = B(0xFFCE8C), Red = B(0xFF7A78), Green = B(0x86E0A8);
    const double W = 300, GraphH = 44;

    readonly Config _cfg; readonly Live _live; 
    readonly TextBlock _title = T(15, Fg, true), _status = T(13, Dim), _dps = T(38, Fg, true), _dpsUnit = T(13, Dim), _recent = T(15, Gold, true),
        _hp = T(15, Fg, true), _est = T(15, Fg, true), _need = T(15, Fg, true), _note = T(12, Red);
    readonly Rectangle _bar = new() { Height = 4, Fill = B(0xFD5858), HorizontalAlignment = HorizontalAlignment.Left };
    readonly Polyline _line = new() { Stroke = Gold, StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round };
    readonly Line _avgLine = new() { Stroke = Dim, StrokeThickness = 1, StrokeDashArray = new() { 3, 3 } };
    readonly Border _panel;
    readonly StackPanel _details = new();
    readonly double _detailsHeight;
    IntPtr _hwnd; bool _moving, _hidden;

    public Overlay(Config cfg, Live live)
    {
        _cfg = cfg; _live = live;
        Title = "Stygian DPS"; WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        Topmost = true; ShowInTaskbar = false; ShowActivated = false; ResizeMode = ResizeMode.NoResize; SizeToContent = SizeToContent.WidthAndHeight;
        FontFamily = new FontFamily("Segoe UI");

        var head = new DockPanel(); DockPanel.SetDock(_status, Dock.Right); head.Children.Add(_status); head.Children.Add(_title);
        _title.TextTrimming = TextTrimming.CharacterEllipsis;
        var big = new StackPanel { Orientation = Orientation.Horizontal };
        _dpsUnit.VerticalAlignment = VerticalAlignment.Bottom; _dpsUnit.Margin = new(6, 0, 0, 8);
        big.Children.Add(_dps); big.Children.Add(_dpsUnit);

        var barBack = new Grid { Height = 4, Margin = new(0, 2, 0, 6), Background = B(0x4A2E38) }; barBack.Children.Add(_bar);
        var graph = new Canvas { Height = GraphH, Width = W, Margin = new(0, 4, 0, 6), ClipToBounds = true };
        graph.Children.Add(_avgLine); graph.Children.Add(_line);
        foreach (var e in new UIElement[] { barBack, Row("Boss HP", _hp), graph, Row("Last 10 s DPS", _recent), Row("Est. clear", _est), Row("DPS needed", _need) }) _details.Children.Add(e);
        var stack = new StackPanel { Width = W };
        foreach (var e in new UIElement[] { head, big, _details, _note }) stack.Children.Add(e);
        _note.TextWrapping = TextWrapping.Wrap;
        _panel = new Border { Child = stack, Padding = new(14, 10, 14, 10), CornerRadius = new(8), Background = new SolidColorBrush(Color.FromArgb(0xC8, 0x14, 0x18, 0x26)), BorderThickness = new(1), BorderBrush = Brushes.Transparent, Opacity = cfg.Opacity };
        Content = _panel;
        _details.Measure(new Size(W, double.PositiveInfinity)); _detailsHeight = _details.DesiredSize.Height;
        MouseLeftButtonDown += (_, _) => { if (_moving) DragMove(); };

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            ClickThrough(true);
            if (cfg.HideFromRecordings) Native.SetWindowDisplayAffinity(_hwnd, 0x11);
            const uint ctrlAltNoRepeat = 0x4003;
            Native.RegisterHotKey(_hwnd, 1, ctrlAltNoRepeat, 'M'); Native.RegisterHotKey(_hwnd, 2, ctrlAltNoRepeat, 'H'); Native.RegisterHotKey(_hwnd, 3, ctrlAltNoRepeat, 'Q');
            HwndSource.FromHwnd(_hwnd)!.AddHook((IntPtr h, int msg, IntPtr wp, IntPtr lp, ref bool handled) =>
            {
                if (msg == 0x0312) { if (wp == 1) ToggleMove(); else if (wp == 2) _hidden = !_hidden; else Application.Current.Shutdown(); }
                return IntPtr.Zero;
            });
        };
        var timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) => Refresh(); timer.Start();
        Refresh();
    }

    public void ToggleMove()
    {
        _moving = !_moving;
        ClickThrough(!_moving);
        if (_moving || _live.Latest is not { GameFound: true } s) return;
        Native.GetWindowRect(_hwnd, out var r);
        _cfg.X = Math.Round((r.L - s.WinX) / s.Scale); _cfg.Y = Math.Round((r.T - s.WinY) / s.Scale); _cfg.Save();
    }

    void ClickThrough(bool on)
    {
        const int exStyle = -20, transparent = 0x20, toolWindow = 0x80, noActivate = 0x08000000;
        int v = Native.GetWindowLong(_hwnd, exStyle) | toolWindow | noActivate;
        Native.SetWindowLong(_hwnd, exStyle, on ? v | transparent : v & ~transparent);
    }

    void Refresh()
    {
        var s = _live.Latest;
        bool show = s is { GameFound: true } && (s.Foreground || _moving) && !_hidden;
        Visibility v = show ? Visibility.Visible : Visibility.Hidden;
        if (Visibility != v && _hwnd != IntPtr.Zero) Visibility = v;
        if (!show || s == null) return;

        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX, z = s.Scale * _cfg.Size / dpi;
        if (_panel.LayoutTransform is not ScaleTransform st || Math.Abs(st.ScaleX - z) > 0.001) _panel.LayoutTransform = new ScaleTransform(z, z);
        if (!_moving && _hwnd != IntPtr.Zero)
            Native.SetWindowPos(_hwnd, new IntPtr(-1), s.WinX + (int)(_cfg.X * s.Scale), s.WinY + (int)(_cfg.Y * s.Scale), 0, 0, 0x0011);

        string covered = Covered(s);
        _panel.BorderBrush = covered != "" ? Red : _moving ? Gold : Brushes.Transparent;
        _note.Text = string.Join("\n", new[]
        {
            covered == "" ? null : $"In the way of: {covered}.",
            _moving ? "Drag me. Ctrl+Alt+M to lock." : covered == "" ? null : "Ctrl+Alt+M to move me.",
            s.Error
        }.Where(l => l != null));
        _note.Visibility = _note.Text == "" ? Visibility.Collapsed : Visibility.Visible;

        if (s.State == FightState.Idle)
        {
            _title.Text = "Stygian DPS"; _status.Text = "waiting for boss"; _dps.Text = "–"; _dpsUnit.Text = "DPS";
            _details.Visibility = Visibility.Collapsed; return;
        }
        _details.Visibility = Visibility.Visible;

        bool known = s.MaxHp > 0;
        // Without a known max HP everything still works, just in % of boss HP.
        string Rate(double r) => known ? Num.Int(r * s.MaxHp) : Num.Dec(r * 100, 2) + " %/s";
        double left = s.TimeLimit - s.Elapsed, dealt = 1 - s.Fraction;

        _title.Text = s.Boss != null ? $"{s.Boss}  Lv. {s.Level}" : "Unknown boss";
        _dps.Text = Rate(s.AvgRate); _dpsUnit.Text = known ? "DPS" : "";
        _hp.Text = (known ? Num.Int(s.Fraction * s.MaxHp) + "   " : "") + Num.Dec(s.Fraction * 100) + " %";
        _bar.Width = W * s.Fraction;
        _recent.Text = Rate(s.WindowRate);
        (_status.Text, _status.Foreground) = s.State switch
        {
            FightState.Cleared => ($"cleared {s.Elapsed:0} s", Green),
            FightState.TimedOut => ("time out", Red),
            FightState.Failed => ($"failed at {s.Elapsed:0} s", Red),
            FightState.Aborted => ($"reset at {s.Elapsed:0} s", Dim),
            _ => ($"{s.Elapsed:0} s", Dim)
        };
        bool running = s.State == FightState.Fighting;
        double est = dealt > 0.03 ? s.Elapsed / dealt : double.NaN;
        _est.Text = !running || double.IsNaN(est) ? "–" : est > 600 ? "> 600 s" : $"{est:0} s";
        _est.Foreground = running && est > s.TimeLimit ? Red : running && est <= s.TimeLimit ? Green : Fg;
        _need.Text = running && left > 1 ? Rate(s.Fraction / left) : "–";
        Graph(s);
    }

    /// <summary>
    /// What the overlay hides from its own screenshots, or "". Uses the size it has during a fight, so a bad position
    /// already shows while waiting for the boss.
    /// </summary>
    string Covered(Snapshot s)
    {
        if (_cfg.HideFromRecordings || _hwnd == IntPtr.Zero || _panel.ActualWidth == 0) return "";
        double px = _cfg.Size * s.Scale, x = _cfg.X * s.Scale, y = _cfg.Y * s.Scale;
        if (_moving) { Native.GetWindowRect(_hwnd, out var r); x = r.L - s.WinX; y = r.T - s.WinY; }
        double height = _panel.ActualHeight - (_note.IsVisible ? _note.ActualHeight : 0) + (_details.IsVisible ? 0 : _detailsHeight);
        var me = new Rect(x, y, _panel.ActualWidth * px, height * px);
        return string.Join(", ", Region.Needed.Where(n =>
        {
            var a = n.Area.In(s.WinW, s.WinH);
            return a.X < me.Right && a.X + a.W > me.Left && a.Y < me.Bottom && a.Y + a.H > me.Top;
        }).Select(n => n.What).Distinct());
    }

    /// <summary>10 s rolling DPS over the fight; the dashed line is the overall average.</summary>
    void Graph(Snapshot s)
    {
        var h = s.History;
        // Two-minute fights get a fixed axis; ten-minute ones usually end in seconds, so there the axis grows instead.
        double span = s.TimeLimit <= 120 ? s.TimeLimit : Math.Max(20, s.Elapsed);
        var pts = new PointCollection();
        double max = 1e-6; int j = 0;
        var rate = new double[h.Length];
        for (int i = 0; i < h.Length; i++)
        {
            while (j < i && h[j].T < h[i].T - 10) j++;
            rate[i] = Math.Max(0, h[j].Frac - h[i].Frac) / 10;
            max = Math.Max(max, rate[i]);
        }
        for (int i = 0; i < h.Length; i += 3) pts.Add(new(h[i].T / span * W, GraphH - 2 - rate[i] / max * (GraphH - 6)));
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
        System.Windows.Documents.Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
        return t;
    }
    static Brush B(int rgb) { var b = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb)); b.Freeze(); return b; }
}
