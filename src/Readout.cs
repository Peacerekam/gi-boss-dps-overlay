namespace GiBossDps;

enum Pace { Unknown, InTime, TooSlow }

/// <summary>The numbers of a snapshot as text, the same for every look.</summary>
/// <param name="Hp">HP left, or "" while the max HP is not known.</param>
/// <param name="Clear">Estimated clear time in whole seconds, or null.</param>
readonly record struct Readout(string Dps, string Unit, string Recent, string Hp, string HpShare, double? Clear, Pace Pace, string Need)
{
    public const string None = "–";
    /// <summary>Longer estimates say nothing.</summary>
    public const double MaxClear = 600;

    /// <summary>DPS, or % of boss HP per second while the max HP is not known.</summary>
    public static string Rate(Snapshot s, double rate) => s.MaxHp > 0 ? (s.Approx ? "~" : "") + Num.Int(rate * s.MaxHp) : Num.Dec(rate * 100, 2) + " %/s";

    public static Readout Of(Snapshot s)
    {
        if (s.State == FightState.Idle) return new(None, "DPS", None, "", None, null, Pace.Unknown, None);
        bool known = s.MaxHp > 0, running = s.State == FightState.Fighting;
        // Without a known max HP everything still works, just in % of boss HP.
        string about = s.Approx ? "~" : "";   // max HP not certain yet
        string Rate(double r) => Readout.Rate(s, r);
        double left = s.TimeLimit - s.Elapsed;
        double? clear = running && s.AvgRate > 0 && 1 - s.Fraction > 0.03 ? s.Elapsed + s.Fraction / s.AvgRate : null;
        return new(Rate(s.AvgRate), known ? "DPS" : "", Rate(s.WindowRate), known ? about + Num.Int(s.Fraction * s.MaxHp) : "", Num.Dec(s.Fraction * 100) + " %",
            clear, s.Other || !running ? Pace.Unknown : clear > s.TimeLimit ? Pace.TooSlow : clear != null ? Pace.InTime : Pace.Unknown,
            running && left > 1 ? Rate(s.Fraction / left) : None);
    }
}
