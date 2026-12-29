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

/// <summary>The optional in-game panel: click-through, never focused, always on top. Controlled from <see cref="MainWindow"/>.</summary>
sealed class Overlay : Window
{
    readonly Config _cfg; readonly Live _live;
    readonly DpsPanel _panel;
    readonly Button _done = new() { Content = "Done", Margin = new(0, 6, 0, 0), Padding = new(12, 2, 12, 2), HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
    IntPtr _hwnd;

    static readonly TimeSpan FadeAfter = TimeSpan.FromMinutes(1);
    readonly Stopwatch _unchanged = Stopwatch.StartNew();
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
        Title = "Stygian DPS overlay"; WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        Topmost = true; ShowInTaskbar = false; ShowActivated = false; ResizeMode = ResizeMode.NoResize; SizeToContent = SizeToContent.WidthAndHeight;
        Content = _panel = new DpsPanel(alwaysFull: false, _done);
        _done.Click += (_, _) => ToggleMove();
        MouseLeftButtonDown += (_, _) => { if (Moving) DragMove(); };

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            ClickThrough(true);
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
        Native.SetWindowDisplayAffinity(_hwnd, _cfg.HideFromRecordings ? 0x11u : 0);
        const uint ctrlAltNoRepeat = 0x4003;
        for (int id = 1; id <= 3; id++)
        {
            Native.UnregisterHotKey(_hwnd, id);
            if (_cfg.Hotkeys) Native.RegisterHotKey(_hwnd, id, ctrlAltNoRepeat, "MHQ"[id - 1]);
        }
    }

    public void ToggleMove()
    {
        Moving = !Moving;
        ClickThrough(!Moving);
        if (Moving) { _cfg.ShowOverlay = true; return; }
        if (_live.Latest is not { GameFound: true } s) return;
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
        bool show = s is { GameFound: true } && _cfg.ShowOverlay && (s.Foreground || Moving || Preview());
        Visibility v = show ? Visibility.Visible : Visibility.Hidden;
        if (Visibility != v) Visibility = v;
        Fade(s);
        if (!show || s == null || _cfg.HideFromRecordings || _faded) _live.Cover = null;
        else { Native.GetWindowRect(_hwnd, out var me); _live.Cover = new Rect(me.L - s.WinX, me.T - s.WinY, Math.Max(0, me.R - me.L), Math.Max(0, me.B - me.T)); }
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
