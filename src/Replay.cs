using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;

namespace GiBossDps;

/// <summary>Feeds a recording through the live pipeline.</summary>
static class Replay
{
    public const int Fps = 20;

    /// <summary>Decodes at the given screen size, keeping only the given area. The returned buffer is reused.</summary>
    static IEnumerable<(byte[] Image, double T)> Frames(string file, int w, int h, (int X, int Y, int W, int H) keep, double start)
    {
        var psi = new ProcessStartInfo("ffmpeg") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { "-v", "error", "-hwaccel", "auto", "-threads", "1", "-ss", start.ToString(CultureInfo.InvariantCulture), "-i", file,
            "-an", "-vf", $"fps={Fps},scale={w}:{h},format=bgra,crop={keep.W}:{keep.H}:{keep.X}:{keep.Y}", "-f", "rawvideo", "-pix_fmt", "bgra", "-" }) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var buf = new byte[keep.W * keep.H * 4];
        for (int n = 0; ; n++)
        {
            if (p.StandardOutput.BaseStream.ReadAtLeast(buf, buf.Length, false) < buf.Length) yield break;
            yield return (buf, start + n / (double)Fps);
        }
    }

    public static async Task Run(string file, int height, double start, string? csv, string cacheDir, bool save, string? language)
    {
        // Stygian Onslaught did not exist yet in older recordings.
        var recorded = File.GetLastWriteTime(file);
        var db = recorded < BossDb.FirstStart ? new BossDb(0) : await BossDb.LoadAsync(BossDb.SeasonAt(recorded), cacheDir, Config.Load().HpOverrides);
        var pipe = new Pipeline(null, wait: true) { Db = db, Recorded = recorded, Overrides = () => Config.Load().HpOverrides, WatchResults = () => csv != null };
        if (language != null && (GameLanguage.Find(language) is not GameLanguage l || !pipe.Use(l))) { Console.WriteLine($"Unknown language, or Windows cannot read it: {language}"); return; }
        var log = csv == null ? null : new StreamWriter(csv);
        log?.WriteLine("t,visible,raw,timer,state,elapsed,frac,winrate,name,level,boss,view,slot");
        double t0 = 0;
        string name = Path.GetFileNameWithoutExtension(file);
        pipe.Tracker.Started += () => t0 = _t;
        pipe.Tracker.Finished += () =>
        {
            var k = pipe.Tracker;
            var b = pipe.Boss;
            if (save) RunLog.Add(k, b, recorded.AddSeconds(_t));
            Console.WriteLine($"{name,-10} start {Num.Dec(t0),6} s  {(b == null ? $"? ('{pipe.RawName}')" : $"{b.Name} Lv.{b.Level}"),-36} {k.State,-9} {k.Elapsed,4:0} s  dealt {Num.Dec(k.DealtFraction * 100),5} %  avg DPS {(b is not { MaxHp: > 0 } ? "?" : (b.Approx ? "~" : "") + Num.Int(k.AverageRate * b.MaxHp)),9}{(b is { Other: true } ? $"  max HP {(b.MaxHp > 0 ? (b.Approx ? "~" : "") + Num.Int(b.MaxHp) : "?")}" : "")}");
        };
        var sw = Stopwatch.StartNew(); int n = 0; double proc = 0;
        int w = height * 16 / 9;
        var keep = Region.All.In(w, height);
        Frame Cut(byte[] image, Region r) => Frame.Cut(image, keep.W, keep.X, keep.Y, w, height, r);
        foreach (var (image, t) in Frames(file, w, height, keep, start))
        {
            _t = t;
            double a = sw.Elapsed.TotalMilliseconds;
            pipe.Process(Cut(image, Region.Hud), t, () => Cut(image, Region.Results), () => Cut(image, Region.Field), () => Cut(image, Region.Close), () => Cut(image, Region.Party));
            proc += sw.Elapsed.TotalMilliseconds - a; n++;
            var k = pipe.Tracker;
            log?.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{t:0.00},{(pipe.Bar.Visible ? 1 : 0)},{pipe.Bar.Fraction:0.0000},{pipe.Timer},{k.State},{k.Elapsed:0.00},{k.Fraction:0.0000},{k.WindowRate:0.00000},{pipe.RawName.Replace(',', ' ')},{pipe.RawLevel},{pipe.Boss?.Key},{pipe.View},{pipe.Slot}"));
        }
        pipe.Tracker.Flush();
        log?.Dispose();
        Console.WriteLine($"{name,-10} {n} frames, {Num.Dec(proc / n, 2)} ms/frame average");
    }

    static double _t;
}
