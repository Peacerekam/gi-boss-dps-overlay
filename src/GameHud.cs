using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace GiBossDps;

/// <summary>
/// The "In-game" look: the DPS numbers as loose pieces that continue the game's own HUD, in its font, colours and sizes.
/// The boss name, level, HP bar and time are left out, because the game already shows them. Every piece has a fixed place
/// that covers nothing the app has to read.
/// </summary>
sealed class GameHud
{
    static readonly Brush White = B(0xFFFFFF), Soft = B(0xD9DCE6), Gold = B(0xFADE8C), Teal = B(0x3FA9C4), Red = B(0xFF8A7A), Green = B(0xB5F08A);

    /// <summary>One part of the look, drawn in reference pixels.</summary>
    public sealed class Piece(Region area, bool left, FrameworkElement view)
    {
        public Region Area = area;
        public readonly FrameworkElement View = view;
        public bool Shown;
        /// <summary>Position in a game window of the given size.</summary>
        public (int X, int Y, int W, int H) In(int clientW, int clientH) => left ? Area.InLeft(clientW, clientH) : Area.In(clientW, clientH);
    }

    // To the right of the HP bar, like "Lv. 110" on its left. Leaves room for the wider kind of bar.
    readonly TextBlock _hp = T(24, Soft);
    // On both sides of the countdown, or in the middle below its place when there is none.
    readonly TextBlock _dps = T(32, White), _clear = T(32, White), _middle = T(32, White);
    // More lines below "Best Record: 102s".
    readonly TextBlock _recent = T(28.5, White), _need = T(28.5, White);
    readonly UIElement _needRow;
    // Below those lines. The left edge is free there in every kind of fight, and the graph shows the "last 10s" over time.
    readonly DpsGraph _graph = new(GraphW, GraphH, Gold, 3, Soft, 2)
    {
        Fill = new LinearGradientBrush(C(0x70FADE8C), C(0x08FADE8C), 90), Tip = Diamond(), AvgLabel = new TextBlock { Text = "avg", FontSize = 20, Height = 24, Foreground = Soft }
    };
    // One more line on the results screen.
    readonly TextBlock _result = T(32, Gold);
    // To the right of the list there, and below the "New Record" mark. Larger, because now there is time to look at it.
    readonly DpsGraph _resultGraph = new(ResultW, ResultH, Gold, 3, Soft, 2)
    {
        Finished = true, Fill = new LinearGradientBrush(C(0x70FADE8C), C(0x08FADE8C), 90), AvgLabel = new TextBlock { Text = "avg", FontSize = 20, Height = 24, Foreground = Soft }
    };
    readonly TextBlock _best = T(22, Soft), _half = T(20, Soft), _end = T(20, Soft);
    readonly Piece _hpPiece, _dpsPiece, _clearPiece, _middlePiece, _list, _graphPiece, _resultPiece, _resultGraphPiece;
    public readonly Piece[] Pieces;

    const int Row = 48, Plate = 300, GraphW = 440, GraphH = 96, ResultW = 500, ResultH = 220;
    long _nextText; (GameView, FightState) _shown;

    public GameHud()
    {
        _hp.VerticalAlignment = VerticalAlignment.Center;
        _hpPiece = new(new(1616, 96, 300, 38), false, Shadow(_hp));
        _dpsPiece = new(new(1134 - Plate, 184, Plate, 60), false, PlateOf(_dps));
        _clearPiece = new(new(1426, 184, Plate, 60), false, PlateOf(_clear));
        _middlePiece = new(new(1280 - Plate / 2, 246, Plate, 60), false, PlateOf(_middle));
        var rows = new StackPanel { Children = { ListRow(_recent) } };
        rows.Children.Add(_needRow = ListRow(_need));
        _list = new(new(56, 430, 700, 2 * Row), true, Shadow(rows));
        _graphPiece = new(new(56, 430 + 2 * Row, 576, 132), true, GraphPlate(_graph));
        _resultPiece = new(new(676, 1059, 1208, 60), false, ResultRow("Average DPS", _result));
        _resultGraphPiece = new(new(1930, 640, 590, 370), false, ResultGraph());
        Pieces = new[] { _hpPiece, _dpsPiece, _clearPiece, _middlePiece, _list, _graphPiece, _resultPiece, _resultGraphPiece };
        foreach (var p in Pieces) { p.View.Width = p.Area.W; p.View.Height = p.Area.H; UseFont(p.View); }
    }

    /// <param name="view">What the game shows. Usually from the snapshot.</param>
    /// <param name="graph">With the DPS graph.</param>
    public void Update(Snapshot s, GameView view, bool graph)
    {
        bool fight = view is GameView.Fight or GameView.Paused, summary = view == GameView.Summary, timed = s.Timed || s.State == FightState.Idle;
        // For the first moment of an Abyss fight it is not known yet that the list has to go further down.
        bool placed = s.State != FightState.Fighting || !s.Timed || s.Boss != null || s.Elapsed > 5;
        _hpPiece.Shown = fight;
        _dpsPiece.Shown = _clearPiece.Shown = fight && timed;
        _middlePiece.Shown = fight && !timed || summary;
        _list.Shown = fight && placed || summary;
        _graphPiece.Shown = graph && _list.Shown;
        _resultPiece.Shown = view == GameView.Results;
        _resultGraphPiece.Shown = graph && _resultPiece.Shown && s.History.Length > 1;

        // Numbers that change many times per second would not look like the game, and are hard to read.
        long now = Environment.TickCount64;
        if (now < _nextText && _shown == (view, s.State)) return;
        _nextText = now + 400; _shown = (view, s.State);
        if (view == GameView.None) return;   // keep the last numbers while fading out

        // The Spiral Abyss has a longer list of its own, and its countdown sits a little higher.
        bool abyss = s.Other && s.Timed;
        _list.Area = _list.Area with { Y = abyss ? 758 : 430 };
        _graphPiece.Area = _graphPiece.Area with { Y = _list.Area.Y + (abyss ? 1 : 2) * Row };
        _dpsPiece.Area = _dpsPiece.Area with { Y = abyss ? 175 : 184 };
        _clearPiece.Area = _clearPiece.Area with { Y = _dpsPiece.Area.Y };
        var r = Readout.Of(s);
        _hp.Inlines.Clear();
        _hp.Inlines.Add(new Run(r.HpShare));
        if (r.Hp != "") _hp.Inlines.Add(new Run("   " + r.Hp) { FontSize = 20, Foreground = B(0xC0C5D2) });
        Value(_dps, r.Dps, r.Unit); Value(_middle, r.Dps, r.Unit);
        string clear = r.Clear is not double c ? Readout.None : c > Readout.MaxClear ? $"> {Readout.MaxClear:0}s" : $"{c:0}s";
        _clear.Inlines.Clear();
        _clear.Inlines.Add(new Run("Est. clear  ") { FontSize = 22, Foreground = Soft });
        _clear.Inlines.Add(new Run(clear) { Foreground = r.Pace switch { Pace.TooSlow => Red, Pace.InTime => Green, _ => White } });
        // Afterwards it is more interesting how long it took. There is only one line in the Abyss.
        string time = $"Fight time: {s.Elapsed:0}s";
        _recent.Text = summary && abyss ? time : "DPS in last 10s: " + r.Recent;
        // Without a countdown there is no place for the clear time next to it, and no DPS that would be needed.
        _needRow.Visibility = abyss ? Visibility.Collapsed : Visibility.Visible;
        _need.Text = summary ? time : s.Other && !s.Timed ? "Estimated clear: " + clear : "DPS needed: " + r.Need;
        _result.Text = r.Dps;
        _graph.Update(s);
        if (!_resultGraphPiece.Shown) return;
        _resultGraph.Update(s);
        _best.Text = _resultGraph.Best > 0 ? "Best: " + Readout.Rate(s, _resultGraph.Best) : "";
        _half.Text = $"{s.Elapsed / 2:0}s"; _end.Text = $"{s.Elapsed:0}s";
    }

    static void Value(TextBlock t, string value, string unit)
    {
        t.Inlines.Clear();
        t.Inlines.Add(new Run(value));
        if (unit != "") t.Inlines.Add(new Run("  " + unit) { FontSize = 22, Foreground = Soft });
    }

    /// <summary>The same pointed, faintly outlined plate as behind the countdown.</summary>
    public static FrameworkElement PlateOf(TextBlock text, double width = Plate)
    {
        static LinearGradientBrush Fade(uint middle, uint end) => new(new GradientStopCollection { new(C(end), 0), new(C(middle), 0.25), new(C(middle), 0.75), new(C(end), 1) }, 0);
        const double top = 4, bottom = 56, tip = 40;
        var plate = new Polygon
        {
            Points = new() { new(2, 30), new(tip, top), new(width - tip, top), new(width - 2, 30), new(width - tip, bottom), new(tip, bottom) },
            Fill = Fade(0x99101A38, 0x33101A38), Stroke = Fade(0x55C8D4F0, 0x22C8D4F0), StrokeThickness = 2
        };
        text.HorizontalAlignment = HorizontalAlignment.Center; text.VerticalAlignment = VerticalAlignment.Center;
        return new Grid { Width = width, Height = 60, Children = { plate, text } };
    }

    /// <summary>The diamond in front of an objective.</summary>
    public static FrameworkElement Mark() => new Path
    {
        Data = Geometry.Parse("M 14,1.5 L 26.5,14 14,26.5 1.5,14 Z"), Stroke = Teal, StrokeThickness = 2.5, Width = 28, Height = 28,
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center
    };

    public static void UseFont(FrameworkElement e)
    {
        GameFont.Use(e);
        // The font's own hinting makes small text much bolder than it is in the game.
        TextOptions.SetTextHintingMode(e, TextHintingMode.Animated); TextOptions.SetTextRenderingMode(e, TextRenderingMode.Grayscale);
    }

    static UIElement ListRow(TextBlock text)
    {
        var mark = Mark(); mark.Margin = new(8, 0, 0, 0);
        text.Margin = new(54, 0, 0, 0); text.VerticalAlignment = VerticalAlignment.Center;
        return new Grid { Height = Row, Children = { mark, text } };
    }

    /// <summary>The graph on a dark strip that fades out at both ends, in line with the text above it.</summary>
    static FrameworkElement GraphPlate(DpsGraph graph)
    {
        graph.HorizontalAlignment = HorizontalAlignment.Left; graph.VerticalAlignment = VerticalAlignment.Top; graph.Margin = new(54, 18, 0, 0);
        var strip = new Rectangle { Margin = new(0, 8, 0, 8), Fill = new LinearGradientBrush(new GradientStopCollection { new(C(0x00101A38), 0), new(C(0x70101A38), 0.14), new(C(0x60101A38), 0.7), new(C(0x00101A38), 1) }, 0) };
        var floor = new Rectangle
        {
            Height = 2, Margin = new(54, 114, 0, 0), VerticalAlignment = VerticalAlignment.Top,
            Fill = new LinearGradientBrush(new GradientStopCollection { new(C(0x88C8D4F0), 0), new(C(0x66C8D4F0), 0.75), new(C(0x00C8D4F0), 1) }, 0)
        };
        return new Grid { Children = { strip, floor, Shadow(graph) } };
    }

    /// <summary>The whole fight, with a title and a time axis.</summary>
    FrameworkElement ResultGraph()
    {
        const int left = 24, top = 72, floor = top + ResultH;
        var c = new Canvas { Background = new SolidColorBrush(C(0x0EFFFFFF)) };
        void Add(FrameworkElement e, double x, double y) { Canvas.SetLeft(e, x); Canvas.SetTop(e, y); c.Children.Add(e); }
        void Centred(TextBlock t, double x, double y) { t.HorizontalAlignment = HorizontalAlignment.Center; Add(new Grid { Width = 100, Children = { t } }, x - 50, y); }
        var title = T(26, White); title.Text = "DPS in last 10s"; Add(title, left, 16);
        _best.HorizontalAlignment = HorizontalAlignment.Right; Add(new Grid { Width = 300, Children = { _best } }, left + ResultW - 300, 20);
        Add(_resultGraph, left, top);
        Add(new Rectangle { Width = ResultW, Height = 2, Fill = new SolidColorBrush(C(0x66C8D4F0)) }, left, floor);
        var start = T(20, Soft); start.Text = "0s"; Centred(start, left + 8, floor + 12); Centred(_half, left + ResultW / 2, floor + 12); Centred(_end, left + ResultW - 8, floor + 12);
        return Shadow(c);
    }

    /// <summary>Marks the newest point of the graph.</summary>
    static FrameworkElement Diamond() => new Path { Data = Geometry.Parse("M 9,1 L 17,9 9,17 1,9 Z"), Fill = White, Stroke = Gold, StrokeThickness = 2.5, Width = 18, Height = 18 };

    static FrameworkElement ResultRow(string label, TextBlock value)
    {
        var name = T(31, White); name.Text = label; name.Margin = new(24, 0, 0, 0); name.VerticalAlignment = value.VerticalAlignment = VerticalAlignment.Center;
        value.HorizontalAlignment = HorizontalAlignment.Right; value.Margin = new(0, 0, 26, 0);
        return new Grid { Background = new SolidColorBrush(C(0x0EFFFFFF)), Children = { name, value } };
    }

    static FrameworkElement Shadow(UIElement e) => new Grid { Children = { e }, Effect = new DropShadowEffect { BlurRadius = 5, ShadowDepth = 1, Opacity = 0.6, Color = Colors.Black } };
    static TextBlock T(double size, Brush b) => new() { FontSize = size, Foreground = b };
    static Color C(uint argb) => Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
    static Brush B(uint rgb) { var b = new SolidColorBrush(C(0xFF000000 | rgb)); b.Freeze(); return b; }
}
