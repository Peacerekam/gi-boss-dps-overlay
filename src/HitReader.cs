using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace GiBossDps;

/// <summary>Reads the damage numbers that pop up on hits. Misses many of them, so nothing may depend on a single one.</summary>
sealed class HitReader
{
    /// <summary>Colours of damage numbers by element. White (physical) is left out: too much other text is white.</summary>
    static readonly (int R, int G, int B)[] Colours =
        { (153, 255, 255), (255, 155, 0), (51, 204, 255), (225, 155, 255), (102, 255, 204), (255, 204, 102), (0, 234, 83) };
    /// <summary>
    /// The Stellar and Lunar reactions have slanted numbers that fade between white and one of these: Stellar-Conduct (the first two),
    /// Lunar-Charged (the second as well), Lunar-Bloom, Stellar-Swirl, Lunar-Crystallize.
    /// </summary>
    static readonly (int R, int G, int B)[] Fading = { (140, 250, 255), (190, 170, 250), (170, 250, 160), (120, 250, 190), (250, 205, 135) };
    /// <summary>How far a pixel may be from the colour. Strict separates digits from bright effects behind them, loose keeps faint digits whole.</summary>
    static readonly int[] Limits = { 55, 40, 28 };
    /// <summary>How far slanted digits lean to the right, per pixel of height.</summary>
    const double Slant = 0.25;

    readonly OcrEngine? _engine = OcrEngine.TryCreateFromLanguage(new Language("en-US")) ?? OcrEngine.TryCreateFromUserProfileLanguages();

    readonly record struct Piece(int Id, int X0, int Y0, int X1, int Y1) { public int H => Y1 - Y0 + 1; }

    /// <param name="f">The <see cref="Region.Field"/> part of the screen.</param>
    public List<int> Read(Frame f)
    {
        var found = new List<int>();
        // Half the reference resolution is enough, and makes this independent of the game's resolution.
        int w = Region.Field.W / 2, h = Region.Field.H / 2;
        var dist = new int[w * h];
        foreach (var c in Colours)
        {
            int near = 0, close = 0;
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (Math.Min(f.Height - 1, (int)(y * 2 * f.Scale)) * f.Width + Math.Min(f.Width - 1, (int)(x * 2 * f.Scale))) * 4;
                int d = dist[y * w + x] = Math.Abs(f.Data[i + 2] - c.R) + Math.Abs(f.Data[i + 1] - c.G) + Math.Abs(f.Data[i] - c.B);
                if (d < 70) near++;
                if (d < 55) close++;
            }
            // The two ways complement each other: whole lines read better on calm backgrounds, rows among bright effects.
            if (near >= 250 && near <= w * h / 6) Lines(dist, w, h, found);
            if (close >= 200) Rows(dist, w, h, Limits[0], found);
        }
        foreach (var c in Fading)
        {
            // Straightened up while reading, because slanted digits overlap.
            int dr = 255 - c.R, dg = 255 - c.G, db = 255 - c.B; double len = dr * dr + dg * dg + db * db;
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int sx = x + (int)Math.Round((h / 2 - y) * Slant);
                if (sx < 0 || sx >= w) { dist[y * w + x] = 765; continue; }
                int i = (Math.Min(f.Height - 1, (int)(y * 2 * f.Scale)) * f.Width + Math.Min(f.Width - 1, (int)(sx * 2 * f.Scale))) * 4;
                int r = 255 - f.Data[i + 2], g = 255 - f.Data[i + 1], b = 255 - f.Data[i];
                double k = Math.Clamp((r * dr + g * dg + b * db) / len, 0, 1);
                dist[y * w + x] = (int)(Math.Abs(r - k * dr) + Math.Abs(g - k * dg) + Math.Abs(b - k * db));
            }
            foreach (int limit in Limits) Rows(dist, w, h, limit, found);
        }
        // Leave out cut-off copies of a number that was also read completely, and a second reading with one digit wrong.
        return found.Where((n, i) => !found.Any(m => m > n && m.ToString().Contains(n.ToString())) && !found.Take(i).Any(m => OneDigitOff(m, n))).ToList();
    }

    static bool OneDigitOff(int a, int b)
    {
        string s = a.ToString(), t = b.ToString();
        return s.Length == t.Length && s.Zip(t).Count(x => x.First != x.Second) == 1;
    }

    void Lines(int[] dist, int w, int h, List<int> found)
    {
        var g = new byte[w * h];
        for (int i = 0; i < g.Length; i++) g[i] = (byte)Math.Clamp((dist[i] - 70) * 4, 0, 255);
        foreach (var word in Ocr(g, w, h).SelectMany(l => l.Words)) Add(word.Text.Trim('.', ',', '!', '\''), found);
    }

    /// <summary>Picks out digit-shaped pieces, joins neighbours of equal height, and reads each such row by itself.</summary>
    void Rows(int[] dist, int w, int h, int limit, List<int> found)
    {
        var label = new int[w * h];
        var pieces = new List<Piece>();
        var todo = new Stack<int>();
        int id = 0;
        for (int p0 = 0; p0 < dist.Length; p0++)
        {
            if (dist[p0] >= limit || label[p0] != 0) continue;
            int x0 = w, y0 = h, x1 = 0, y1 = 0, n = 0;
            label[p0] = ++id; todo.Push(p0);
            while (todo.Count > 0)
            {
                int p = todo.Pop(), x = p % w, y = p / w; n++;
                x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
                if (x > 0) Visit(p - 1); if (x < w - 1) Visit(p + 1); if (y > 0) Visit(p - w); if (y < h - 1) Visit(p + w);
            }
            int pw = x1 - x0 + 1, ph = y1 - y0 + 1; double fill = n / (double)(pw * ph);
            if (ph is >= 14 and <= 80 && pw >= ph * 0.22 && pw <= ph * 0.95 && fill is > 0.28 and < 0.9) pieces.Add(new(id, x0, y0, x1, y1));

            void Visit(int q) { if (dist[q] < limit && label[q] == 0) { label[q] = id; todo.Push(q); } }
        }

        pieces.Sort((a, b) => a.X0.CompareTo(b.X0));
        var used = new HashSet<int>();
        foreach (var first in pieces)
        {
            if (used.Contains(first.Id)) continue;
            var row = new List<Piece> { first };
            foreach (var q in pieces)
            {
                double gap = q.X0 - row[^1].X1;
                if (q.X0 > row[^1].X0 && !used.Contains(q.Id) && gap <= first.H * 0.3 && gap >= first.H * -0.12
                    && Math.Abs(q.H - first.H) <= first.H * 0.12 && Math.Abs(q.Y1 - first.Y1) <= first.H * 0.1) row.Add(q);
            }
            if (row.Count is < 4 or > 7) continue;
            foreach (var q in row) used.Add(q.Id);

            const int size = 40, pad = 20;
            int rx = first.X0, ry = row.Min(q => q.Y0), rh = row.Max(q => q.Y1) - ry + 1;
            double k = size / (double)rh;
            int ow = (int)((row[^1].X1 - rx + 1) * k) + 2 * pad, oh = size + 2 * pad;
            var g = new byte[ow * oh]; Array.Fill(g, (byte)255);
            var ids = row.Select(q => q.Id).ToHashSet();
            for (int y = 0; y < size; y++)
            for (int x = 0; x < ow - 2 * pad; x++)
                if (ids.Contains(label[Math.Min(h - 1, ry + (int)(y / k)) * w + Math.Min(w - 1, rx + (int)(x / k))])) g[(y + pad) * ow + x + pad] = 0;
            string t = string.Concat(Ocr(g, ow, oh).Select(l => l.Text)).Replace(" ", "");
            if (t.Length == row.Count) Add(t, found);
        }
    }

    static void Add(string text, List<int> found)
    {
        text = HudOcr.Digits(text);
        if (text.Length is >= 4 and <= 7 && text.All(char.IsAsciiDigit) && text[0] != '0' && int.Parse(text) is int n && !found.Contains(n)) found.Add(n);
    }

    IReadOnlyList<OcrLine> Ocr(byte[] grey, int w, int h)
    {
        if (_engine == null) return Array.Empty<OcrLine>();
        using var bmp = SoftwareBitmap.CreateCopyFromBuffer(grey.AsBuffer(), BitmapPixelFormat.Gray8, w, h);
        return _engine.RecognizeAsync(bmp).AsTask().GetAwaiter().GetResult().Lines;
    }
}
