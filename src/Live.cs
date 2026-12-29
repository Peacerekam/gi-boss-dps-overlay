using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace StygianDps;

/// <param name="Foreground">The game is the active window.</param>
/// <param name="Timed">The fight has a countdown.</param>
/// <param name="Reading">The boss HUD can be seen, so it is being read. Also true while another window is active next to the game.</param>
sealed record Snapshot(bool GameFound, bool Foreground, bool Reading, int WinX, int WinY, int WinW, int WinH, double Scale, GameView View, FightState State, string? Boss, int Level,
    double MaxHp, bool Timed, bool Other, bool Approx, double Fraction, double Elapsed, int TimeLimit, double AvgRate, double WindowRate, (double T, double Frac)[] History, string? Error, double FrameMs);

/// <summary>Background loop: locate the game window, screenshot the HUD strip, run the pipeline, publish a snapshot.</summary>
sealed class Live
{
    public volatile Snapshot? Latest;
    readonly Config _cfg;
    public static readonly string RunsFile = Path.Combine(AppContext.BaseDirectory, "runs.csv");
    /// <summary>Boss list in use, or null until it is loaded.</summary>
    public volatile BossDb? Db;
    /// <summary>Bosses outside Stygian Onslaught met since the start.</summary>
    public System.Collections.Generic.ICollection<Boss> Others => _pipe.Others.Values;
    /// <summary>Where the overlay is, in the game window. It must not be mistaken for damage numbers.</summary>
    public volatile System.Windows.Rect[] Cover = Array.Empty<System.Windows.Rect>();   // empty if it is not in the screenshots
    readonly Pipeline _pipe;
    volatile bool _reload;
    readonly string _cache;
    readonly string? _title;

    public Live(Config cfg, string cacheDir, string? titleOverride)
    {
        _cfg = cfg; _cache = cacheDir; _title = titleOverride;
        _pipe = new Pipeline(Path.Combine(cacheDir, "measured.json")) { Overrides = () => _cfg.HpOverrides, WatchResults = () => _cfg is { Look: OverlayLook.Game, ShowOverlay: true } };
        new Thread(Loop) { IsBackground = true, Name = "capture", Priority = ThreadPriority.BelowNormal }.Start();
    }

    /// <summary>Applies changed HP overrides.</summary>
    public void ReloadBosses() => _reload = true;

    void Loop()
    {
        string? error = null;
        try { Run(ref error); }
        catch (Exception e) { Latest = Empty(e.Message); }
    }

    static Snapshot Empty(string? err) => new(false, false, false, 0, 0, 0, 0, 1, GameView.None, FightState.Idle, null, 0, 0, false, false, false, 1, 0, 120, 0, 0, Array.Empty<(double, double)>(), err, 0);

    void Run(ref string? error)
    {
        var pipe = _pipe;
        var hud = new Native.ScreenGrabber(Region.Hud);
        var results = new Native.ScreenGrabber(Region.Results);
        var field = new Native.ScreenGrabber(Region.Field);
        var corner = new Native.ScreenGrabber(Region.Close);
        var clock = Stopwatch.StartNew();
        pipe.Tracker.Finished += () => LogRun(pipe);
        Task<BossDb> load = BossDb.LoadAsync(BossDb.SeasonAt(DateTime.Now), _cache, _cfg.HpOverrides);
        double nextLoad = 0, ms = 0;
        IntPtr win = IntPtr.Zero;
        bool reloading = false;

        for (; ; Thread.Sleep(Math.Max(1, (int)(1000.0 / _cfg.CaptureFps - ms))))
        {
            double t = clock.Elapsed.TotalSeconds;
            if (_reload && pipe.Db != null) { _reload = false; load = BossDb.LoadAsync(pipe.Db.Season, _cache, _cfg.HpOverrides); reloading = true; }
            if ((pipe.Db == null || reloading) && load.IsCompleted)
            {
                if (load.IsCompletedSuccessfully) { Db = pipe.Db = load.Result; error = null; reloading = false; }
                else
                {
                    error = "Boss HP download failed, showing % only";
                    if (nextLoad == 0) nextLoad = t + 30;
                    else if (t > nextLoad) { nextLoad = 0; load = BossDb.LoadAsync(BossDb.SeasonAt(DateTime.Now), _cache, _cfg.HpOverrides); }
                }
            }

            win = _title != null ? Native.FindWindow(null, _title) : _cfg.WindowTitles.Select(x => Native.FindWindow("UnityWndClass", x)).FirstOrDefault(h => h != IntPtr.Zero);
            if (win == IntPtr.Zero || Native.IsIconic(win) || !Native.GetClientRect(win, out var rc) || rc.R < 640) { Latest = Empty(error); ms = -450; continue; }
            var o = new Native.POINT(); Native.ClientToScreen(win, ref o);
            bool fg = _title != null || Native.GetForegroundWindow() == win;

            // Another window may be active next to the game (the app itself, on a second monitor). If it is in front of the
            // HUD, the screen shows something else there, so don't read that.
            bool reading = fg && _title == null || HudVisible(win, o, rc);
            if (reading)
            {
                var f = hud.Grab(o.X, o.Y, rc.R, rc.B);
                if (f != null) pipe.Process(f, t, () => results.Grab(o.X, o.Y, rc.R, rc.B), () => Blank(field.Grab(o.X, o.Y, rc.R, rc.B), rc),
                    () => corner.Grab(o.X, o.Y, rc.R, rc.B));
            }

            var k = pipe.Tracker; var b = pipe.Boss;
            double hp = b?.MaxHp ?? 0;
            ms = clock.Elapsed.TotalSeconds * 1000 - t * 1000;
            Latest = new(true, fg, reading, o.X, o.Y, rc.R, rc.B, Math.Min(rc.B / 1440.0, rc.R / 2560.0), reading ? pipe.View : GameView.None, k.State, b?.Name, b?.Level ?? 0, hp, k.Timed, k.Other, b?.Approx ?? false, k.Fraction, k.Elapsed, k.TimeLimit,
                k.AverageRate, k.WindowRate, k.History.ToArray(), error, ms);
        }
    }

    /// <summary>Blacks out our own overlay.</summary>
    Frame? Blank(Frame? f, Native.RECT rc)
    {
        if (f == null) return f;
        var (x, y, _, _) = Region.Field.In(rc.R, rc.B);
        foreach (var r in Cover)
        {
            int x0 = Math.Clamp((int)r.Left - x, 0, f.Width), x1 = Math.Clamp((int)r.Right - x + 1, 0, f.Width);
            for (int row = Math.Clamp((int)r.Top - y, 0, f.Height); row < Math.Clamp((int)r.Bottom - y + 1, 0, f.Height); row++)
                Array.Clear(f.Data, (row * f.Width + x0) * 4, (x1 - x0) * 4);
        }
        return f;
    }

    static bool HudVisible(IntPtr win, Native.POINT o, Native.RECT rc)
    {
        foreach (var r in new[] { Region.Name, Region.Level, Region.WideBar, Region.Timer })
        {
            var (x, y, w, h) = r.In(rc.R, rc.B);
            const uint root = 2;
            if (Native.GetAncestor(Native.WindowFromPoint(new() { X = o.X + x + w / 2, Y = o.Y + y + h / 2 }), root) != win) return false;
        }
        return true;
    }

    void LogRun(Pipeline p)
    {
        var k = p.Tracker; var b = p.Boss;
        if (k.DealtFraction <= 0) return;   // reset before doing any damage
        string Hp(double share) => b is not { MaxHp: > 0 } ? "" : (b.Approx ? "~" : "") + Num.Int(share * b.MaxHp);
        try
        {
            if (!File.Exists(RunsFile)) File.WriteAllText(RunsFile, "Date;Boss;Level;Result;Time [s];Damage dealt [%];Max HP;Average DPS\r\n", new UTF8Encoding(true));
            File.AppendAllText(RunsFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss};{b?.Name ?? "?"};{b?.Level};{k.State};{k.Elapsed:0};{Num.Dec(k.DealtFraction * 100)};{Hp(1)};{Hp(k.AverageRate)}\r\n");
        }
        catch (IOException) { /* open in Excel: skip this row rather than crash mid-run */ }
    }
}
