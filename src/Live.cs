using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace StygianDps;

sealed record Snapshot(bool GameFound, bool Foreground, int WinX, int WinY, double Scale, FightState State, string? Boss, int Level,
    double MaxHp, double Fraction, double Elapsed, int TimeLimit, double AvgRate, double WindowRate, (double T, double Frac)[] History, string? Error, double FrameMs);

/// <summary>Background loop: locate the game window, screenshot the HUD strip, run the pipeline, publish a snapshot.</summary>
sealed class Live
{
    public volatile Snapshot? Latest;
    readonly Config _cfg;
    readonly string _cache, _runs;
    readonly string? _title;

    public Live(Config cfg, string cacheDir, string? titleOverride)
    {
        _cfg = cfg; _cache = cacheDir; _title = titleOverride;
        _runs = Path.Combine(AppContext.BaseDirectory, "runs.csv");
        new Thread(Loop) { IsBackground = true, Name = "capture", Priority = ThreadPriority.BelowNormal }.Start();
    }

    void Loop()
    {
        string? error = null;
        try { Run(ref error); }
        catch (Exception e) { Latest = Empty(e.Message); }
    }

    static Snapshot Empty(string? err) => new(false, false, 0, 0, 1, FightState.Idle, null, 0, 0, 1, 0, 120, 0, 0, Array.Empty<(double, double)>(), err, 0);

    void Run(ref string? error)
    {
        var pipe = new Pipeline();
        var hud = new Native.ScreenGrabber(Region.Hud);
        var results = new Native.ScreenGrabber(Region.Results);
        var clock = Stopwatch.StartNew();
        pipe.Tracker.Finished += () => LogRun(pipe);
        Task<BossDb> load = BossDb.LoadAsync(BossDb.SeasonAt(DateTime.Now), _cache);
        double nextLoad = 0, ms = 0;
        IntPtr win = IntPtr.Zero;

        for (; ; Thread.Sleep(Math.Max(1, (int)(1000.0 / _cfg.CaptureFps - ms))))
        {
            double t = clock.Elapsed.TotalSeconds;
            if (pipe.Db == null && load.IsCompleted)
            {
                if (load.IsCompletedSuccessfully) { pipe.Db = load.Result; error = null; }
                else
                {
                    error = "Boss HP download failed, showing % only";
                    if (nextLoad == 0) nextLoad = t + 30;
                    else if (t > nextLoad) { nextLoad = 0; load = BossDb.LoadAsync(BossDb.SeasonAt(DateTime.Now), _cache); }
                }
            }

            win = _title != null ? Native.FindWindow(null, _title) : _cfg.WindowTitles.Select(x => Native.FindWindow("UnityWndClass", x)).FirstOrDefault(h => h != IntPtr.Zero);
            if (win == IntPtr.Zero || Native.IsIconic(win) || !Native.GetClientRect(win, out var rc) || rc.R < 640) { Latest = Empty(error); ms = -450; continue; }
            var o = new Native.POINT(); Native.ClientToScreen(win, ref o);
            bool fg = _title != null || Native.GetForegroundWindow() == win;

            // When alt-tabbed the screen shows something else, so don't read it as if it were the HUD.
            if (fg)
            {
                var f = hud.Grab(o.X, o.Y, rc.R, rc.B);
                if (f != null) pipe.Process(f, t, () => results.Grab(o.X, o.Y, rc.R, rc.B));
            }

            var k = pipe.Tracker; var b = pipe.Boss;
            double hp = b == null ? 0 : _cfg.HpOverrides.TryGetValue($"{b.Name}@{b.Level}", out var v) ? v : b.MaxHp;
            ms = clock.Elapsed.TotalSeconds * 1000 - t * 1000;
            Latest = new(true, fg, o.X, o.Y, Math.Min(rc.B / 1440.0, rc.R / 2560.0), k.State, b?.Name, b?.Level ?? 0, hp, k.Fraction, k.Elapsed, k.TimeLimit,
                k.AverageRate, k.WindowRate, k.History.ToArray(), error, ms);
        }
    }

    void LogRun(Pipeline p)
    {
        var k = p.Tracker; var b = p.Boss;
        if (k.DealtFraction <= 0) return;   // reset before doing any damage
        try
        {
            if (!File.Exists(_runs)) File.WriteAllText(_runs, "Date;Boss;Level;Result;Time [s];Damage dealt [%];Max HP;Average DPS\r\n", new UTF8Encoding(true));
            File.AppendAllText(_runs, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss};{b?.Name ?? "?"};{b?.Level};{k.State};{k.Elapsed:0};{Num.Dec(k.DealtFraction * 100)};{(b == null ? "" : Num.Int(b.MaxHp))};{(b == null ? "" : Num.Int(k.AverageRate * b.MaxHp))}\r\n");
        }
        catch (IOException) { /* open in Excel: skip this row rather than crash mid-run */ }
    }
}
