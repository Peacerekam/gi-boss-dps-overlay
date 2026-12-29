using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace StygianDps;

/// <summary>
/// The optional in-game overlay: click-through, never focused, always on top. Controlled from <see cref="MainWindow"/>.
/// This window is the panel. The in-game look uses one small window per piece instead, because the space between them
/// belongs to the game.
/// </summary>
sealed class Overlay : Window
{
    readonly Config _cfg; readonly Live _live;
    readonly DpsPanel _panel;
    readonly GameHud _hud = new();
    readonly HudWindow[] _pieces;
    readonly Button _done = new() { Content = "Done", Margin = new(0, 6, 0, 0), Padding = new(12, 2, 12, 2), HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
    IntPtr _hwnd;

    static readonly TimeSpan FadeAfter = TimeSpan.FromMinutes(1);
    readonly Stopwatch _unchanged = Stopwatch.StartNew(), _quiet = Stopwatch.StartNew();
    (FightState, double, double) _last;
    bool _faded;

    /// <summary>Unlocked, so it can be dragged with the mouse.</summary>
    public bool Moving { get; private set; }
    /// <summary>What it hides from its own screenshots, or "".</summary>
    public string InTheWayOf { get; private set; } = "";
    /// <summary>True while the user is working in the app window, so the effect of a setting can be seen on the game.</summary>
    public Func<bool> Preview = () => false;

    public Overlay(Config cfg, Live live)
    {
        _cfg = cfg; _live = live;
        Setup(this);
        _pieces = _hud.Pieces.Select(p => new HudWindow(p)).ToArray();
        Content = _panel = new DpsPanel(alwaysFull: false, _done);
        _done.Click += (_, _) => ToggleMove();
        MouseLeftButtonDown += (_, _) => { if (Moving) DragMove(); };

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            ClickThrough(_hwnd, true);
            ApplySettings();
            HwndSource.FromHwnd(_hwnd)!.AddHook((IntPtr h, int msg, IntPtr wp, IntPtr lp, ref bool handled) =>
            {
                if (msg == 0x0312) { if (wp == 1) ToggleMove(); else if (wp == 2) _cfg.ShowOverlay = !_cfg.ShowOverlay; else Application.Current.MainWindow.Close(); }
                return IntPtr.Zero;
            });
        };
        new WindowInteropHelper(this).EnsureHandle();   // hotkeys need a window, even while the overlay is switched off
        var timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) => Refresh(); timer.Start();
    }

    /// <summary>Applies the settings that Windows has to be told about. The others are read on every refresh.</summary>
    public void ApplySettings()
    {
        foreach (var h in _pieces.Select(p => p.Handle).Append(_hwnd)) Native.SetWindowDisplayAffinity(h, _cfg.HideFromRecordings ? 0x11u : 0);
        const uint ctrlAltNoRepeat = 0x4003;
        for (int id = 1; id <= 3; id++)
        {
            Native.UnregisterHotKey(_hwnd, id);
            if (_cfg.Hotkeys) Native.RegisterHotKey(_hwnd, id, ctrlAltNoRepeat, "MHQ"[id - 1]);
        }
    }

    public void ToggleMove()
    {
        if (!Moving && _cfg.Look == OverlayLook.Game) return;   // has a fixed place
        Moving = !Moving;
        ClickThrough(_hwnd, !Moving);
        if (Moving) { _cfg.ShowOverlay = true; return; }
        if (_live.Latest is not { GameFound: true } s) return;
        Native.GetWindowRect(_hwnd, out var r);
        _cfg.X = Math.Round((r.L - s.WinX) / s.Scale); _cfg.Y = Math.Round((r.T - s.WinY) / s.Scale); _cfg.Save();
    }

    /// <summary>What all overlay windows have in common.</summary>
    static void Setup(Window w)
    {
        w.Title = "Stygian DPS overlay"; w.WindowStyle = WindowStyle.None; w.AllowsTransparency = true; w.Background = Brushes.Transparent;
        w.Topmost = true; w.ShowInTaskbar = false; w.ShowActivated = false; w.ResizeMode = ResizeMode.NoResize; w.SizeToContent = SizeToContent.WidthAndHeight;
    }

    static void ClickThrough(IntPtr hwnd, bool on)
    {
        const int exStyle = -20, transparent = 0x20, toolWindow = 0x80, noActivate = 0x08000000;
        int v = Native.GetWindowLong(hwnd, exStyle) | toolWindow | noActivate;
        Native.SetWindowLong(hwnd, exStyle, on ? v | transparent : v & ~transparent);
    }

    void Refresh()
    {
        var s = _live.Latest;
        bool any = s is { GameFound: true } && _cfg.ShowOverlay && (s.Foreground || Moving || Preview()), show = any && _cfg.Look == OverlayLook.Panel;
        var cover = RefreshHud(s, any && _cfg.Look == OverlayLook.Game);
        Visibility v = show ? Visibility.Visible : Visibility.Hidden;
        if (Visibility != v) Visibility = v;
        Fade(s);
        if (show && s != null && !_faded) { Native.GetWindowRect(_hwnd, out var me); cover = new[] { new Rect(me.L - s.WinX, me.T - s.WinY, Math.Max(0, me.R - me.L), Math.Max(0, me.B - me.T)) }; }
        _live.Cover = _cfg.HideFromRecordings ? Array.Empty<Rect>() : cover;
        if (!show || s == null) { InTheWayOf = ""; return; }

        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX, z = s.Scale * _cfg.Size / dpi;
        if (_panel.LayoutTransform is not ScaleTransform st || Math.Abs(st.ScaleX - z) > 0.001) _panel.LayoutTransform = new ScaleTransform(z, z);
        _panel.Opacity = _cfg.Opacity;
        if (!Moving)
            Native.SetWindowPos(_hwnd, new IntPtr(-1), s.WinX + (int)(_cfg.X * s.Scale), s.WinY + (int)(_cfg.Y * s.Scale), 0, 0, 0x0011);

        InTheWayOf = Covered(s);
        _done.Visibility = Moving ? Visibility.Visible : Visibility.Collapsed;
        _panel.BorderBrush = InTheWayOf != "" ? DpsPanel.Red : Moving ? DpsPanel.Gold : Brushes.Transparent;
        _panel.Update(s, string.Join("\n", new[]
        {
            InTheWayOf == "" ? null : $"In the way of: {InTheWayOf}.",
            Moving ? "Drag me, then click Done." : InTheWayOf == "" ? null : "Move me from the app window.",
            s.Error
        }.Where(l => l != null)));
    }

    /// <summary>Shows or hides the pieces of the in-game look, which come and go with the game's own HUD.</summary>
    /// <returns>Where they are in the game window.</returns>
    Rect[] RefreshHud(Snapshot? s, bool show)
    {
        if (show && s != null)
        {
            // While the user is in the app window, show where everything goes, even without a fight. Not right after one,
            // because the results screen is coming up.
            if (s.View != GameView.None || s.State == FightState.Fighting) _quiet.Restart();
            bool example = (s.State == FightState.Idle || _quiet.Elapsed.TotalSeconds > 8) && Preview();
            var view = example && s.View == GameView.None ? GameView.Fight : s.View;
            _hud.Update(s, view);
            foreach (var p in _pieces) p.Refresh(s, p.Piece.Shown, view == GameView.Paused);
        }
        else foreach (var p in _pieces) p.Refresh(s, false, false);
        return s == null ? Array.Empty<Rect>() : _pieces.Where(p => p.IsVisible).Select(p => { var (x, y, w, h) = p.Piece.In(s.WinW, s.WinH); return new Rect(x, y, w, h); }).ToArray();
    }

    /// <summary>One piece of the in-game look.</summary>
    sealed class HudWindow : Window
    {
        public readonly GameHud.Piece Piece;
        public readonly IntPtr Handle;
        double _opacity;

        public HudWindow(GameHud.Piece piece)
        {
            Piece = piece;
            Setup(this);
            Content = piece.View; piece.View.Opacity = 0;
            // Windows does not make a window as small as some pieces are.
            piece.View.HorizontalAlignment = HorizontalAlignment.Left; piece.View.VerticalAlignment = VerticalAlignment.Top;
            Handle = new WindowInteropHelper(this).EnsureHandle();
            ClickThrough(Handle, true);
        }

        public void Refresh(Snapshot? s, bool show, bool dimmed)
        {
            double opacity = !show ? 0 : dimmed ? 0.4 : 1;
            if (opacity != _opacity) { _opacity = opacity; Piece.View.BeginAnimation(OpacityProperty, new DoubleAnimation(opacity, TimeSpan.FromSeconds(0.2))); }
            if (s is not { GameFound: true } || !show && Piece.View.Opacity == 0) { if (IsVisible) Hide(); return; }

            double z = s.Scale / VisualTreeHelper.GetDpi(this).DpiScaleX;
            if (Piece.View.LayoutTransform is not ScaleTransform st || Math.Abs(st.ScaleX - z) > 0.001) Piece.View.LayoutTransform = new ScaleTransform(z, z);
            var (x, y, _, _) = Piece.In(s.WinW, s.WinH);
            Native.SetWindowPos(Handle, new IntPtr(-1), s.WinX + x, s.WinY + y, 0, 0, 0x0011);
            if (!IsVisible) Show();
        }
    }

    /// <summary>Fades the overlay out once the DPS has not changed for a while, and back in as soon as it does.</summary>
    void Fade(Snapshot? s)
    {
        var now = s == null ? _last : (s.State, s.Elapsed, s.Fraction);
        // Switching it on, moving it or changing its settings has to show it as well.
        if (now != _last || s is not { GameFound: true } || !_cfg.ShowOverlay || Moving || Preview()) _unchanged.Restart();
        _last = now;
        bool fade = _unchanged.Elapsed > FadeAfter;
        if (fade == _faded) return;
        _faded = fade;
        BeginAnimation(OpacityProperty, new DoubleAnimation(fade ? 0 : 1, TimeSpan.FromSeconds(fade ? 2 : 0.2)));
    }

    /// <summary>
    /// What the overlay hides from its own screenshots, or "". Uses the size it has during a fight, so a bad position
    /// already shows while waiting for the boss.
    /// </summary>
    string Covered(Snapshot s)
    {
        if (_cfg.HideFromRecordings || _panel.ActualWidth == 0) return "";
        double px = _cfg.Size * s.Scale, x = _cfg.X * s.Scale, y = _cfg.Y * s.Scale;
        if (Moving) { Native.GetWindowRect(_hwnd, out var r); x = r.L - s.WinX; y = r.T - s.WinY; }
        var me = new Rect(x, y, _panel.ActualWidth * px, _panel.FullHeight * px);
        return string.Join(", ", Region.Needed.Where(n =>
        {
            var a = n.Area.In(s.WinW, s.WinH);
            return a.X < me.Right && a.X + a.W > me.Left && a.Y < me.Bottom && a.Y + a.H > me.Top;
        }).Select(n => n.What).Distinct());
    }
}
