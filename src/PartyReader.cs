using System;

namespace StygianDps;

/// <summary>
/// Finds out which character is on the field. Each party member has a white box with their key number at the right edge of
/// the screen, except the active one, whose box is see-through.
/// </summary>
static class PartyReader
{
    const int Members = 4;
    const double FirstY = 26, StepY = 122;   // centres of the boxes, in Region.Party

    /// <param name="f">The <see cref="Region.Party"/> part of the screen.</param>
    /// <returns>1 to 4, or 0 if it can't be told: no full party, a cutscene, or something bright or opaque in the way.</returns>
    public static int Read(Frame f)
    {
        int active = 0;
        for (int i = 0; i < Members; i++)
        {
            if (IsWhite(f, FirstY + i * StepY)) continue;
            if (active != 0) return 0;
            active = i + 1;
        }
        return active;
    }

    /// <summary>Looks left and right of the digit.</summary>
    static bool IsWhite(Frame f, double centre)
    {
        int white = 0, all = 0;
        foreach (double x in stackalloc double[] { 6, 9, 33, 36 })
            for (int dy = -4; dy <= 4; dy += 2, all++)
            {
                int px = Math.Clamp((int)Math.Round(x * f.Scale), 0, f.Width - 1), py = Math.Clamp((int)Math.Round((centre + dy) * f.Scale), 0, f.Height - 1);
                int i = (py * f.Width + px) * 4;
                if (f.Data[i] > 222 && f.Data[i + 1] > 222 && f.Data[i + 2] > 222) white++;
            }
        return white >= all * 0.8;
    }
}
