using System;
using System.Collections.Generic;
using System.Linq;

namespace StygianDps;

/// <summary>
/// Estimates where each character rotation of a fight starts. A rotation starts when the main damage dealer leaves the field
/// for a while so that the supports can set up again, which is also when the DPS drops. Without a readable party list only
/// the drop is left to go by. Rotations of one fight are assumed to be of similar, but not equal length.
/// </summary>
/// <param name="All">Just one for the whole fight if there is no clear cycle.</param>
/// <param name="Length">Typical length, or null if there is not one whole rotation to measure.</param>
/// <param name="FromSwaps">Found with the help of character swaps, so more exact.</param>
sealed record Rotations(IReadOnlyList<(double From, double To)> All, double? Length, bool FromSwaps)
{
    const double Shortest = 8, MinPeriod = 11, MaxPeriod = 36, Step = 0.5;

    public bool Found => All.Count > 1;

    public override string ToString() => !Found ? "no clear rotations" :
        $"rotations{(Length is double l ? $" of about {Num.Dec(l)} s" : "")} ({(FromSwaps ? "swaps" : "DPS only")}), starting at {string.Join(" | ", All.Select(r => Num.Dec(r.From)))}";

    public static Rotations Find(Timeline t)
    {
        double left = t.Seen, end = t.Length, avg = t.AverageRate;
        if (avg > 0)
        {
            var swaps = Swaps(t);
            // How sure one start has to be on its own. The drop of the DPS alone is a much weaker sign.
            var r = swaps != null ? Best(t, avg, swaps, 0.45) : Best(t, avg, Drops(t, avg), 0.7);
            if (r.Starts.Count >= (swaps != null ? 1 : 2))
            {
                var at = r.Starts.Prepend(left).Append(end).ToList();
                return new(at.Zip(at.Skip(1)).ToList(), Median(at), swaps != null);
            }
        }
        return new(new[] { (left, end) }, null, false);
    }

    /// <summary>Of the whole rotations; the first one can include a wait for the boss, and the last one is cut off by the kill.</summary>
    static double? Median(List<double> at)
    {
        var whole = at.Zip(at.Skip(1), (a, b) => b - a).Skip(1).SkipLast(1).Order().ToList();
        return whole.Count == 0 ? null : (whole[(whole.Count - 1) / 2] + whole[whole.Count / 2]) / 2;
    }

    /// <summary>How much the DPS drops at a time, compared with the average DPS of the fight: from -1 to 1.</summary>
    static double Drop(Timeline t, double avg, double at)
    {
        double before = t.Dealt(at - 8, at) / 8, after = t.Dealt(at, at + 5) / 5;
        return Math.Clamp((before - after) / avg, -1, 1);
    }

    static List<(double T, double Score)> Drops(Timeline t, double avg)
    {
        var all = new List<(double, double)>();
        for (double at = t.Seen + Shortest; at < t.Length - 3; at += Step) all.Add((at, Drop(t, avg, at)));
        return all;
    }

    /// <summary>Times at which the main damage dealer leaves, or null if it is not known who was on the field.</summary>
    static List<(double T, double Score)>? Swaps(Timeline t)
    {
        const double brief = 1.5;   // e.g. a swap back in between two supports
        var p = t.Points;
        var time = new double[5];
        for (int i = 1; i < p.Count; i++) if (p[i].T > t.Seen) time[p[i - 1].Slot] += p[i].T - p[i - 1].T;
        int main = Array.IndexOf(time, time.Skip(1).Max(), 1);
        double known = time.Skip(1).Sum();
        if (known < 0.7 * (time[0] + known) || known - time[main] < 0.1 * known) return null;

        var away = new List<(double From, double To)>();
        for (int i = 1; i < p.Count; i++)
        {
            if (p[i].Slot == 0 || p[i].Slot == main) continue;
            double from = p[i].T;
            while (i < p.Count && p[i].Slot != main) i++;
            double to = p[Math.Min(i, p.Count - 1)].T;
            if (away.Count > 0 && from - away[^1].To < brief) away[^1] = (away[^1].From, to); else away.Add((from, to));
        }
        double avg = t.AverageRate;
        return away.Select(a => (a.From, Math.Min(1, (a.To - a.From) / 5) + 0.3 * Math.Max(0, Drop(t, avg, a.From)))).ToList();
    }

    /// <summary>The most convincing series of starts at roughly equal distances.</summary>
    static (List<double> Starts, double Period, double Score) Best(Timeline t, double avg, List<(double T, double Score)> all, double need)
    {
        double left = t.Seen, end = t.Length;
        (List<double> Starts, double Period, double Score) best = (new(), 0, 0);
        for (double period = MinPeriod; period <= Math.Min(MaxPeriod, (end - left) / 1.3); period += Step)
        {
            // Twice as bad once it is off by about 25 %.
            double Off(double length) => 0.5 * Math.Pow(Math.Log(length / period) / 0.25, 2);
            double LateOff(double length) => length > period ? Off(length) : 0;
            // Cooldowns make most rotations about 20 s long. Without this, two rotations are easily taken for one.
            double unusual = 0.15 * Math.Pow(Math.Log(period / 20) / 0.35, 2);
            // The first rotation needs some damage: before that, the boss just could not be hit yet.
            var c = all.Where(x => x.T - left >= Math.Max(Shortest, 0.5 * period) && x.T < end - 3 && t.Dealt(left, x.T) > 0.3 * avg * period).ToList();
            var sum = new double[c.Count]; var prev = new int[c.Count];
            for (int i = 0; i < c.Count; i++)
            {
                sum[i] = -0.3 * LateOff(c[i].T - left); prev[i] = -1;
                for (int j = i - 1; j >= 0 && c[i].T - c[j].T < 2.5 * period; j--)
                    if (c[i].T - c[j].T >= Shortest && sum[j] - Off(c[i].T - c[j].T) is double v && v > sum[i]) { sum[i] = v; prev[i] = j; }
                sum[i] += c[i].Score - need - unusual;
            }
            for (int i = 0; i < c.Count; i++)
            {
                double score = sum[i] - LateOff(end - c[i].T);
                if (score <= best.Score) continue;
                var starts = new List<double>();
                for (int j = i; j >= 0; j = prev[j]) starts.Insert(0, c[j].T);
                best = (starts, period, score);
            }
        }
        return best;
    }
}
