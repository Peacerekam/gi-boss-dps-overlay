using System;
using System.Collections.Generic;
using System.Linq;

namespace StygianDps;

/// <summary>
/// Works out a boss's max HP from hits: a hit for 280 766 that takes 5 % off the bar means about 5,6 million HP.
/// Many hits are misread or overlap, so each one only votes, and the value most hits agree on wins.
/// </summary>
sealed class HpEstimator
{
    readonly List<(double Drop, double Error, double[] Damage)> _hits = new();
    readonly Dictionary<int, double> _seen = new();

    /// <param name="scale">Of the screen. The bar is only 540 px long at 1440p, and shorter below that.</param>
    public void Add(double t, double drop, double scale, List<int> numbers)
    {
        // Numbers stay on screen for about a second, so the same one again soon after belongs to the earlier hit.
        var fresh = numbers.Where(n => !_seen.TryGetValue(n, out double last) || t - last > 1.3 || t < last).Select(n => (double)n).ToList();
        foreach (int n in numbers) _seen[n] = t;
        if (fresh.Count == 0 || drop < 0.008 || _hits.Count >= 400) return;
        if (fresh.Count > 1) fresh.Add(fresh.Sum());   // several hits at once
        _hits.Add((drop, 0.0013 / Math.Min(1, scale), fresh.ToArray()));
    }

    /// <summary>How well a max HP explains the hits so far.</summary>
    double Score(double hp)
    {
        double sum = 0;
        foreach (var (drop, error, damage) in _hits)
        {
            double sigma = Math.Sqrt(Math.Pow(error / drop, 2) + 0.0001);
            sum += damage.Max(d => Math.Exp(-Math.Pow(Math.Log(d / drop / hp) / sigma, 2) / 2)) / Math.Sqrt(damage.Length) * Math.Min(1, 0.03 / sigma);
        }
        return sum;
    }

    /// <summary>Null until enough hits agree.</summary>
    /// <param name="candidates">Values from the game data. Hits only decide between them, so the result is exact.</param>
    public (double Hp, bool Exact)? Resolve(double[] candidates)
    {
        if (_hits.Count < 3) return null;
        var scan = Enumerable.Range(0, 1300).Select(i => 5e4 * Math.Pow(1.005, i)).Select(hp => (Hp: hp, S: Score(hp))).ToList();
        var peak = scan.MaxBy(x => x.S);
        double rival = scan.Where(x => Math.Abs(Math.Log(x.Hp / peak.Hp)) > 0.2).Max(x => x.S);
        if (candidates.Length > 0)
        {
            var best = candidates.Select(hp => (Hp: hp, S: Score(hp))).MaxBy(x => x.S);
            double next = candidates.Where(hp => Math.Abs(Math.Log(hp / best.Hp)) > 0.03).Select(Score).DefaultIfEmpty(0).Max();
            double near = Math.Abs(Math.Log(best.Hp / peak.Hp)) < 0.05 ? 0.5 : 0.7;
            if (best.S >= 2 && best.S >= 1.3 * next && best.S >= near * peak.S) return (best.Hp, true);
        }
        return peak.S >= 3 && peak.S >= 1.5 * rival ? (peak.Hp, false) : null;
    }
}
