using System;
using System.Collections.Generic;
using System.Linq;

namespace GiBossDps;

/// <summary>
/// Works out a boss's max HP from hits: a hit for 280 766 that takes 5 % off the bar means about 5,6 million HP.
/// One hit proves little: numbers get misread, a drop often includes hits that were not read (so HP looks too low), and small
/// drops are rounded to whole pixels of the bar. So each hit adds a little evidence for or against every possible max HP.
/// </summary>
sealed class HpEstimator
{
    /// <summary>Smallest drop of the bar that is compared with damage numbers.</summary>
    public const double MinDrop = 0.003;

    // How often a number fits the drop alone, fits it together with unread hits, or has nothing to do with it (the rest).
    const double Fits = 0.35, Partly = 0.35, Unrelated = 1 - Fits - Partly;

    readonly record struct Hit(double Pixels, double Smallest, double Pixel, (double Damage, double Weight)[] Numbers);
    readonly List<Hit> _hits = new();
    readonly Dictionary<int, double> _seen = new();
    static readonly double[] Scan = Enumerable.Range(0, 370).Select(i => 5e4 * Math.Pow(1.02, i)).ToArray();
    readonly double[] _scan = new double[Scan.Length];

    /// <param name="barLength">In screen pixels. It is only 540 at 1440p, and shorter below that.</param>
    public void Add(double t, double drop, double barLength, List<int> numbers)
    {
        // Numbers stay on screen for about a second, so the same one again soon after probably belongs to the earlier hit.
        var fresh = numbers.Where(n => !_seen.TryGetValue(n, out double last) || t - last > 1.3 || t < last).ToList();
        foreach (int n in numbers) _seen[n] = t;
        if (numbers.Count == 0 || drop < MinDrop || _hits.Count >= 400) return;
        var damage = numbers.Select(n => ((double)n, fresh.Contains(n) ? 1 : 0.5)).ToList();
        if (fresh.Count > 1) damage.Add((fresh.Sum(n => (double)n), 1));   // several hits at once
        double pixel = 1 / barLength;
        var hit = new Hit(drop / pixel, MinDrop / pixel, pixel, damage.ToArray());
        _hits.Add(hit);
        for (int i = 0; i < Scan.Length; i++) _scan[i] += Evidence(hit, Scan[i]);
    }

    /// <summary>How much more likely the hit is with this max HP than by chance, as a logarithm. Negative speaks against it.</summary>
    static double Evidence(Hit hit, double hp)
    {
        double chance = 1 / (hit.Pixels * 5.6), sum = 0, weights = 0;
        foreach (var (damage, weight) in hit.Numbers)
        {
            double expected = damage / hp / hit.Pixel, extra = hit.Pixels - expected;
            double sigma = Math.Sqrt(0.36 + Math.Pow(0.01 * expected, 2));
            // Hits too small to move the bar never get here, so a small one that did is more likely to look too big.
            double noticed = Math.Max(0.05, 1 / (1 + Math.Exp(-1.702 * (expected - hit.Smallest) / sigma)));
            double p = Fits * Math.Exp(-Math.Pow(extra / sigma, 2) / 2) / (sigma * 2.5066) / noticed;
            double usual = Math.Max(5, 0.5 * expected);
            if (extra > 0) p += Partly * Math.Exp(-extra / usual) / usual;
            sum += weight * p; weights += weight;
        }
        return Math.Log((sum / weights + Unrelated * chance) / chance);
    }

    double Evidence(double hp) => _hits.Sum(h => Evidence(h, hp));

    /// <summary>Null until enough hits agree.</summary>
    /// <param name="candidates">Values from the game data, the likeliest first. Hits only decide between them, so the result is exact.</param>
    public (double Hp, bool Exact)? Resolve(double[] candidates)
    {
        if (_hits.Count < 3) return null;
        int peak = Array.IndexOf(_scan, _scan.Max());
        if (candidates.Length > 0)
        {
            var best = candidates.Select(hp => (Hp: hp, E: Evidence(hp))).MaxBy(x => x.E);
            double next = candidates.Where(hp => Math.Abs(Math.Log(hp / best.Hp)) > 0.03).Select(Evidence).DefaultIfEmpty(0).Max();
            if (best.E >= 8 && best.E >= next + 4 && best.E >= Elsewhere(best.Hp)) return (best.Hp, true);
            if (_hits.Count < 4) return null;   // three can agree on a wrong value by chance
            // When it is about a tie, the likeliest value from the game data wins.
            if (best.E >= 5 && best.E >= _scan[peak] - 4) return (Evidence(candidates[0]) >= best.E - 1 ? candidates[0] : best.Hp, false);
            // Something else only if hits clearly speak for it.
            if (_scan[peak] < best.E + 8 || Math.Abs(Math.Log(best.Hp / Scan[peak])) < 0.15) return null;
        }
        return _scan[peak] >= 6 && _scan[peak] >= Elsewhere(Scan[peak]) + 3 ? (Scan[peak], false) : null;
    }

    /// <summary>Best evidence for any clearly different max HP.</summary>
    double Elsewhere(double hp) => Scan.Zip(_scan).Where(x => Math.Abs(Math.Log(x.First / hp)) > 0.15).Max(x => x.Second);
}
