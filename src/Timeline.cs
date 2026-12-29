using System;
using System.Collections.Generic;
using System.Linq;

namespace StygianDps;

/// <summary>Boss HP over the time of one fight, and who was on the field.</summary>
/// <param name="points">Time in the fight, HP as a fraction of max HP, party slot (0 if not known).</param>
sealed class Timeline(IReadOnlyList<(double T, double Frac, int Slot)> points)
{
    public IReadOnlyList<(double T, double Frac, int Slot)> Points => points;
    public double Length => points[^1].T;
    /// <summary>Time from which all damage is known.</summary>
    public readonly double Seen = FightTracker.SeenFrom(points.Select(p => (p.T, p.Frac)).ToList());

    public Timeline WithoutSwaps() => new(points.Select(p => (p.T, p.Frac, 0)).ToList());

    /// <summary>HP as a fraction of max HP.</summary>
    public double At(double t)
    {
        int lo = 0, hi = points.Count - 1;
        while (lo < hi) { int mid = (lo + hi + 1) / 2; if (points[mid].T <= t) lo = mid; else hi = mid - 1; }
        return points[lo].Frac;
    }

    /// <summary>Fraction of max HP dealt between two times.</summary>
    public double Dealt(double from, double to) => Math.Max(0, At(from) - At(to));

    /// <summary>
    /// Fraction of max HP per second over the last few seconds before t. Same as "Last 10 s DPS" during a fight: before that
    /// much time has passed, the average since the start.
    /// </summary>
    public double Rate(double t, double window)
    {
        double from = Math.Max(Seen, t - window);
        return t <= from ? 0 : Dealt(from, t) / Math.Max(1, t - from);
    }

    /// <summary>Over the part of the fight that was seen.</summary>
    public double AverageRate => Dealt(Seen, Length) / Math.Max(1, Length - Seen);
}
