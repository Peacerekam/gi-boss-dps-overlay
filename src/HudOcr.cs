using System;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.RegularExpressions;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace GiBossDps;

/// <summary>Reads the timer, boss name and boss level with the OCR engine built into Windows.</summary>
sealed class HudOcr
{
    readonly OcrEngine _engine = OcrEngine.TryCreateFromLanguage(new Language("en-US"))
        ?? OcrEngine.TryCreateFromUserProfileLanguages()
        ?? throw new InvalidOperationException("No Windows OCR language installed (Settings > Language > add English with OCR).");

    /// <summary>Seconds left on the mm:ss countdown, or null if it is not readable.</summary>
    public int? ReadTimer(Frame f)
    {
        // The timer is white and turns red near the end; the red channel is bright in both cases.
        string t = Ocr(f, Region.Timer, redOnly: true, lo: 165, hi: 245);
        t = Digits(t).Replace("•", "").Replace('.', ':').Replace(';', ':').Replace(" ", "").TrimEnd('-', '_', ',', ':');
        var m = Regex.Match(t, @"([01]\d):?([0-5]\d)$");
        if (!m.Success) return null;
        int s = int.Parse(m.Groups[1].Value) * 60 + int.Parse(m.Groups[2].Value);
        return s <= FightTracker.LongLimit ? s : null;
    }

    /// <summary>
    /// Results screen: "Battle Complete" / "Challenge Completed" / "Battle Failed", and further down one row per boss
    /// with its official time ("Battle-Hardened Glacial Wolf: Glacial Soul   103s"). Rows fade in after the title.
    /// </summary>
    public (ResultTitle Title, int? Seconds) ReadResults(Frame f, string? boss, int expected)
    {
        const double up = 0.75;
        var lines = Recognize(f, 0, 0, Region.Results.W, Region.Results.H, redOnly: true, lo: 130, hi: 225, up).Lines;
        string all = string.Join(" ", lines.Select(l => l.Text)).ToLowerInvariant();
        var title = all.Contains("complet") ? ResultTitle.Complete : all.Contains("failed") ? ResultTitle.Failed : ResultTitle.None;
        if (title != ResultTitle.Complete || boss == null) return (title, null);

        string want = Letters(boss.Split(':')[0]);   // the rest of a long name can be on the next line
        var row = lines.FirstOrDefault(l => Letters(l.Text).Contains(want));
        if (row == null) return (title, null);
        double y = row.Words.Average(w => w.BoundingRect.Y + w.BoundingRect.Height / 2);
        foreach (var w in lines.SelectMany(l => l.Words))
        {
            // Long names wrap onto a second line, which leaves the time half a line lower. Rows are 150 px apart.
            if (Math.Abs(w.BoundingRect.Y + w.BoundingRect.Height / 2 - y) > 45 * up || w.BoundingRect.X < 900 * up) continue;
            string t = Digits(w.Text.TrimEnd('.', ','));   // turns the trailing "s" into a 5
            if (t.Length >= 2 && int.TryParse(t[..^1], out int s) && Math.Abs(s - expected) <= 2) return (title, s);
        }
        return (title, null);
    }

    static string Letters(string s) => new(s.Where(char.IsLetter).Select(char.ToLowerInvariant).ToArray());

    public string ReadName(Frame f) => Ocr(f, Region.Name, redOnly: false, lo: 150, hi: 235).Trim();

    public int? ReadLevel(Frame f, bool wide)
    {
        string t = Ocr(f, wide ? Region.WideLevel : Region.Level, redOnly: false, lo: 150, hi: 235);
        int v = t.IndexOf("v", StringComparison.OrdinalIgnoreCase);
        var m = Regex.Match(Digits(v >= 0 ? t[(v + 1)..] : t).Replace(" ", ""), @"\d{2,3}");
        // The slim 1 of "100" is easily read as a letter, but no level starts with 0.
        return !m.Success ? null : m.Value[0] == '0' ? 100 + int.Parse(m.Value[..2]) : int.Parse(m.Value);
    }

    public static string Digits(string s) => new(s.Select(c => c switch
    {
        'O' or 'o' or 'Q' or 'D' => '0',
        'I' or 'l' or '|' or 'i' or '!' => '1',
        'S' or 's' => '5',
        'B' => '8',
        'Z' or 'z' => '2',
        _ => c
    }).ToArray());

    /// <param name="r">Part of the HUD frame to read.</param>
    string Ocr(Frame f, Region r, bool redOnly, int lo, int hi) =>
        Recognize(f, r.X - Region.Hud.X, r.Y - Region.Hud.Y, r.W, r.H, redOnly, lo, hi, 1.5).Text;

    OcrResult Recognize(Frame f, double rx, double ry, double rw, double rh, bool redOnly, int lo, int hi, double up)
    {
        double s = f.Scale;
        int sx = (int)(rx * s), sy = (int)(ry * s);
        // Normalise text size so OCR sees the same thing at every game resolution.
        const int pad = 16;
        int w = (int)(rw * up), h = (int)(rh * up), W = w + 2 * pad, H = h + 2 * pad;
        var g = new byte[W * H];
        Array.Fill(g, (byte)255);
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            double fx = sx + x * s / up, fy = sy + y * s / up;
            int x0 = Math.Min((int)fx, f.Width - 2), y0 = Math.Min((int)fy, f.Height - 2);
            double ax = fx - x0, ay = fy - y0;
            double v = (V(x0, y0) * (1 - ax) + V(x0 + 1, y0) * ax) * (1 - ay) + (V(x0, y0 + 1) * (1 - ax) + V(x0 + 1, y0 + 1) * ax) * ay;
            g[(y + pad) * W + x + pad] = (byte)(255 - Math.Clamp((v - lo) * 255 / (hi - lo), 0, 255));
        }
        using var bmp = SoftwareBitmap.CreateCopyFromBuffer(g.AsBuffer(), BitmapPixelFormat.Gray8, W, H);
        return _engine.RecognizeAsync(bmp).AsTask().GetAwaiter().GetResult();

        int V(int x, int y)
        {
            int i = (y * f.Width + x) * 4;
            return redOnly ? f.Data[i + 2] : Math.Min(f.Data[i], Math.Min(f.Data[i + 1], f.Data[i + 2]));
        }
    }
}
