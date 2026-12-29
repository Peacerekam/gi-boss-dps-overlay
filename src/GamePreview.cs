using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace GiBossDps;

/// <summary>
/// The in-game look on a sketch of the top left part of the game's HUD, for the app window. Shows the current fight, or an
/// example while there is none.
/// </summary>
sealed class GamePreview : Border
{
    const int W = 1900, H = 560, GraphH = 690;
    static readonly Snapshot Example = new(true, true, true, 0, 0, 2560, 1440, 1, GameView.Fight, FightState.Fighting, "Boss name", 110, 20_000_000, true, false, false,
        0.468, 60, 120, 0.532 / 60, 0.01117, ExampleHistory(), null, 0);

    readonly GameHud _hud = new();
    readonly TextBlock _name = Text(38, 1), _level = Text(24, 0.9), _timer = Text(36, 1), _goal = Text(36, 1), _record = Text(28.5, 1);
    readonly Rectangle _bar = new() { Height = 12, Fill = new SolidColorBrush(Color.FromRgb(0xFD, 0x58, 0x58)) };
    readonly FrameworkElement _timerPlate;
    readonly UIElement[] _stygian;
    readonly Canvas _canvas;

    public GamePreview()
    {
        var c = _canvas = new Canvas { Width = W, Height = H, ClipToBounds = true, Background = new LinearGradientBrush(Color.FromRgb(0x24, 0x4A, 0x78), Color.FromRgb(0x1B, 0x24, 0x4E), 60) };
        _timerPlate = GameHud.PlateOf(_timer, 276);
        var map = new Ellipse { Width = 284, Height = 284, Stroke = Brushes.White, StrokeThickness = 2, Opacity = 0.25 };
        UIElement goalMark = GameHud.Mark(), recordMark = GameHud.Mark();
        _stygian = new[] { _goal, _record, goalMark, recordMark };
        void Add(UIElement e, double x, double y) { Canvas.SetLeft(e, x); Canvas.SetTop(e, y); c.Children.Add(e); }
        void AddCentred(UIElement e, double x, double y, double w, HorizontalAlignment a) { ((FrameworkElement)e).HorizontalAlignment = a; Add(new Grid { Width = w, Children = { e } }, x, y); }
        Add(map, 82, 22);
        AddCentred(_name, 880, 20, 800, HorizontalAlignment.Center); AddCentred(_level, 788, 99, 200, HorizontalAlignment.Right);
        Add(new Rectangle { Width = 540, Height = 12, Fill = new SolidColorBrush(Color.FromArgb(0xC0, 0x4A, 0x24, 0x38)) }, 1010, 109); Add(_bar, 1010, 109);
        Add(_timerPlate, 1142, 184);
        Add(goalMark, 64, 338); Add(_goal, 110, 329); Add(recordMark, 64, 392); Add(_record, 110, 389);
        foreach (var p in _hud.Pieces) Add(p.View, p.Area.X, p.Area.Y);
        GameHud.UseFont(c);
        Child = new Viewbox { Child = c };
    }

    public void Update(Snapshot s, bool graph)
    {
        _canvas.Height = graph ? GraphH : H;
        if (s.State == FightState.Idle) s = Example;
        _hud.Update(s, GameView.Fight, graph);
        // The whole list fits here, so it does not have to be where the Abyss leaves room for it.
        foreach (var p in _hud.Pieces) p.View.Visibility = p.Shown ? Visibility.Visible : Visibility.Hidden;
        _name.Text = s.Boss ?? "Unknown boss"; _level.Text = s.Boss != null ? $"Lv. {s.Level}" : "";
        _bar.Width = 540 * Math.Clamp(s.Fraction, 0, 1);
        int left = (int)Math.Max(0, s.TimeLimit - s.Elapsed);
        _timer.Text = $"{left / 60:00}:{left % 60:00}";
        _timerPlate.Visibility = s.Timed ? Visibility.Visible : Visibility.Hidden;
        _goal.Text = $"Complete the battle within {s.Elapsed:0}/{s.TimeLimit}s"; _record.Text = "Best Record: --";
        foreach (var e in _stygian) e.Visibility = s.Other ? Visibility.Hidden : Visibility.Visible;
    }

    /// <summary>Three rotations of 20 s that start with a burst, down to the HP of the example.</summary>
    static (double, double)[] ExampleHistory()
    {
        const int n = 300; const double end = 60, dealt = 0.532;
        double Damage(double t) => t + 3 * Math.Sin(2 * Math.PI * (t + 2) / 20) * Math.Min(1, t / 8) * (1 - 0.2 * t / end);
        return Enumerable.Range(0, n + 1).Select(i => end * i / n).Select(t => (t, 1 - dealt * Damage(t) / Damage(end))).ToArray();
    }

    static TextBlock Text(double size, double opacity) => new() { FontSize = size, Foreground = Brushes.White, Opacity = opacity };
}
