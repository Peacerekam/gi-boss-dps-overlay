using System;

namespace GiBossDps;

/// <param name="Wide">The longer kind of bar, see <see cref="Region.WideBar"/>.</param>
readonly record struct BarReading(bool Visible, double Fraction, bool Wide = false)
{
    public static readonly BarReading Hidden = new(false, 0);
}

/// <summary>
/// Measures the boss HP bar. The fill is an opaque constant red (253,88,88); recently lost HP lingers as a
/// yellow chunk (255,206,140) to its right and must not be counted; the empty part is dark and translucent.
/// </summary>
static class BarReader
{
    const double Left = 230, Right = 770, WideLeft = 183, WideRight = 817, CentreY = 98.5;

    /// <summary>Length in reference pixels.</summary>
    public static double Length(bool wide) => wide ? WideRight - WideLeft : Right - Left;

    /// <summary>Whether the round close button of a full-screen menu is there: a cream disc with a dark X.</summary>
    /// <param name="f">The <see cref="Region.Close"/> part of the screen.</param>
    public static bool IsMenu(Frame f)
    {
        bool Cream(double x, double y) { var (r, g, b) = At(x, y); return r is > 215 and < 250 && g > 205 && b is > 185 and < 230 && r - b is > 8 and < 40; }
        bool Dark(double x, double y) { var (r, g, b) = At(x, y); return r < 110 && g < 120 && b < 140; }
        (int R, int G, int B) At(double x, double y)
        {
            int i = (Math.Clamp((int)((40 + y) * f.Scale), 0, f.Height - 1) * f.Width + Math.Clamp((int)((40 + x) * f.Scale), 0, f.Width - 1)) * 4;
            return (f.Data[i + 2], f.Data[i + 1], f.Data[i]);
        }
        return Cream(-22, 0) && Cream(22, 0) && Cream(0, -22) && Cream(0, 22) && Dark(0, 0) && Dark(-10, -10) && Dark(10, -10) && Dark(-10, 10) && Dark(10, 10);
    }

    static bool IsRed(int r, int g, int b) => r > 205 && g < 165 && Math.Abs(g - b) < 45 && r - g > 85;
    /// <summary>The fill without anything over it. Lights behind the empty part can make that red as well, but not this red.</summary>
    static bool IsFill(int r, int g, int b) => r > 238 && g is > 65 and < 112 && Math.Abs(g - b) < 14;
    /// <summary>Torches in the background are nearly this yellow, but paler.</summary>
    static bool IsTrail(int r, int g, int b) => r > 225 && g is > 185 and < 220 && b > 100 && g + b < 370;

    /// <param name="wide">Which kind of bar the current boss has; null if not known yet.</param>
    public static BarReading Read(Frame f, bool? wide)
    {
        if (wide is bool known) return Read(f, known);
        var normal = Read(f, false);
        if (normal.Fraction > 0) return normal;
        // The gold star next to a normal bar is where a wide one starts, and looks like the trail of an empty bar.
        var other = Read(f, true);
        return other.Fraction > 0 ? other : normal;
    }

    static BarReading Read(Frame f, bool wide)
    {
        double s = f.Scale;
        int y0 = Math.Min(f.Height - 2, (int)Math.Round(CentreY * s - 0.5));
        (int r, int g, int b) Px(int x)
        {
            int i = (y0 * f.Width + x) * 4, j = i + f.Width * 4;
            var d = f.Data;
            return ((d[i + 2] + d[j + 2]) / 2, (d[i + 1] + d[j + 1]) / 2, (d[i] + d[j]) / 2);
        }

        int left = (int)Math.Round((wide ? WideLeft : Left) * s), right = (int)Math.Round((wide ? WideRight : Right) * s);

        // Anything red right outside the bar means a red screen effect or a HUD transition, not a bar.
        var o = Px(left - (int)Math.Ceiling(10 * s));
        if (IsRed(o.r, o.g, o.b)) return BarReading.Hidden;

        int start = left + Math.Max(1, (int)Math.Round(2 * s)), x = start;
        while (x < right) { var p = Px(x); if (!IsRed(p.r, p.g, p.b)) break; x++; }

        // Sparkles of a shield or damage numbers can cover a part of the fill. Then it goes on to the right of them.
        if (x > start)
            for (int k = x, run = 0, pure = 0, dark = 0; k < right; k++)
            {
                var p = Px(k);
                if (p.r < 205) dark++;
                run = IsRed(p.r, p.g, p.b) ? run + 1 : 0;
                pure = run == 0 ? 0 : IsFill(p.r, p.g, p.b) ? pure + 1 : pure;
                // A bright flash makes the fill paler, but unlike the empty part it is nowhere dark.
                if (pure >= Math.Max(4, 10 * s) || dark == 0 && run >= 40 * s) x = k + 1;
            }

        if (x == start)
        {
            // No red at the tip, but the damage trail starts right there: the boss just hit 0 HP.
            int n = Math.Max(2, (int)Math.Round(3 * s));
            for (int k = 0; k < n; k++) { var p = Px(start + 1 + k); if (!IsTrail(p.r, p.g, p.b)) return BarReading.Hidden; }
            return new(true, 0, wide);
        }

        double frac = (x - left) / (double)(right - left);
        return new(true, frac > 0.996 ? 1 : frac, wide);
    }

    /// <summary>
    /// True if a bar of the given length is still there but darkened, which is how the HUD looks behind the pause menu.
    /// After a kill the HUD breaks apart at full brightness instead, but a red arena fading to black behind it can have
    /// the same colour as a dimmed bar, so the bar must also stand out from what is right above and below it.
    /// </summary>
    public static bool IsDimmed(Frame f, double fraction)
    {
        double s = f.Scale, len = (Right - Left) * fraction;
        if (len < 6) return false;
        // The known fraction can lag a big hit by a frame or two, so only look at the near part of the bar.
        len = Math.Max(6, len * 0.45);
        int y = (int)Math.Round(CentreY * s), min = 255, max = 0;
        const int n = 16;
        int ok = 0, contrast = 0, off = (int)Math.Round(15 * s);
        int Redness(int x, int y) { int i = (y * f.Width + x) * 4; return f.Data[i + 2] - f.Data[i + 1]; }
        for (int k = 0; k < n; k++)
        {
            int x = (int)((Left + 3 + (len - 6) * k / (n - 1)) * s), i = (y * f.Width + x) * 4;
            contrast += Redness(x, y) - (Redness(x, y - off) + Redness(x, y + off)) / 2;
            int b = f.Data[i], g = f.Data[i + 1], r = f.Data[i + 2];
            if (r is < 30 or > 215 || r < 1.5 * g || Math.Abs(g - b) > 0.25 * r) continue;
            ok++;
            min = Math.Min(min, r); max = Math.Max(max, r);
        }
        return ok >= 13 && max - min < 45 && contrast > 20 * n;   // seen: 40+ in the menu, up to 10 in a red arena
    }
}
