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
    /// <summary>For the numbers, which look the same in every language.</summary>
    readonly OcrEngine _engine = OcrEngine.TryCreateFromLanguage(new Language("en-US"))
        ?? OcrEngine.TryCreateFromUserProfileLanguages()
        ?? throw new InvalidOperationException("No Windows OCR language installed (Settings > Language > add English with OCR).");
    /// <summary>For names and titles, in the language of the game.</summary>
    OcrEngine _text;
    public GameLanguage Language { get; private set; } = GameLanguage.English;

    public HudOcr() => _text = _engine;

    /// <returns>False if Windows cannot read this language. The language stays as it was then.</returns>
    public bool Use(GameLanguage language)
    {
        if (language == Language) return true;
        if ((language == GameLanguage.English ? _engine : language.Engine()) is not OcrEngine engine) return false;
        (_text, Language) = (engine, language);
        return true;
    }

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
    /// The time is the best one so far, so it can be from an earlier fight (Record).
    /// </summary>
    public (ResultTitle Title, int? Seconds, int? Record) ReadResults(Frame f, string? boss, int expected)
    {
        const double up = 0.75;
        var lines = Recognize(f, 0, 0, Region.Results.W, Region.Results.H, redOnly: true, lo: 130, hi: 225, up, _text).Lines;
        var title = Language.Title(string.Join(" ", lines.Select(l => l.Text)));
        // Where the title cannot be read, a time next to the boss that fits the countdown means the same.
        if (boss == null || title != ResultTitle.Complete && (title != ResultTitle.None || Language.ReadableTitles)) return (title, null, null);

        // The rest of a long name can be on the next line.
        var want = Language.Local(boss).Select(n => GameLanguage.Letters(Regex.Split(n, @"[:：·・（«]| [-–—] ").First(p => p.Any(char.IsLetter)))).ToArray();
        var row = lines.FirstOrDefault(l => want.Any(w => IsRow(GameLanguage.Letters(l.Text), w)));
        double y = row?.Words.Average(Middle) ?? 0;
        // Long names wrap onto a second line, which leaves the time half a line lower. Rows are 150 px apart, below the total time.
        var words = lines.SelectMany(l => l.Words).Where(w => w.BoundingRect.X >= 900 * up && (row != null ? Math.Abs(Middle(w) - y) <= 45 * up : Middle(w) > 330 * up))
            .Select(w => w.Text).ToArray();
        var times = words.Select(Time).OfType<int>().Distinct().ToArray();
        if (row != null && times.Length > 0) return (ResultTitle.Complete, times[0], null);
        if (row != null && words.Length == 1 && Digits(words[0].TrimEnd('.', ',')) is { Length: >= 2 } d && int.TryParse(d[..^1], out int best) && best > 0 && best < expected - 2) return (title, null, best);
        // Outside of English a name can be unreadable. Then a time will do if it is the only one that fits.
        return Language != GameLanguage.English && times.Length == 1 ? (ResultTitle.Complete, times[0], null) : (title, null, null);

        double Middle(OcrWord w) => w.BoundingRect.Y + w.BoundingRect.Height / 2;

        int? Time(string word)
        {
            string t = Digits(word.TrimEnd('.', ','));   // turns the trailing "s" into a 5
            if (t.Length >= 2 && Fits(t[..^1]) is int s) return s;
            // In other languages the unit can be a separate word, or longer: "71 сек.", "71sn".
            return Language == GameLanguage.English ? null : (t.Length >= 3 ? Fits(t[..3]) : null) ?? (t.Length >= 2 ? Fits(t[..2]) : null);
        }

        int? Fits(string digits) => int.TryParse(digits, out int s) && Math.Abs(s - expected) <= 2 ? s : null;

        // One misread character in five is fine, but English is read well enough without that.
        bool IsRow(string line, string name) => line.Contains(name) || Language != GameLanguage.English && line.Length >= name.Length
            && BossDb.Distance(line[..name.Length], name) <= name.Length / 5;
    }

    /// <param name="match">Finds the boss that a text means, or null.</param>
    /// <returns>The text on the screen, and the boss if it is a known one.</returns>
    public (string Raw, string? Boss) ReadName(Frame f, Func<string, string?> match)
    {
        var r = Region.Name;
        var read = Read(150, 235);
        // A long name goes on beyond the usual region.
        if (read.Lines.SelectMany(l => l.Words).Any(w => w.BoundingRect.Left < Pad + 8 || w.BoundingRect.Right > Pad + r.W * 1.5 - 8))
        {
            r = Region.Hud with { Y = r.Y, H = r.H };
            read = Read(150, 235);
        }
        string raw = read.Text.Trim();
        if (match(raw) is string boss) return (raw, boss);
        // Something bright behind the name can spoil it. The name itself is almost white.
        string strict = Read(205, 250).Text.Trim();
        return match(strict) is string b ? (strict, b) : (raw, null);

        OcrResult Read(int lo, int hi) => Recognize(f, r.X - Region.Hud.X, r.Y - Region.Hud.Y, r.W, r.H, redOnly: false, lo, hi, 1.5, _text);
    }

    public int? ReadLevel(Frame f, bool wide)
    {
        string t = Ocr(f, wide ? Region.WideLevel : Region.Level, redOnly: false, lo: 150, hi: 235);
        t = t.Replace("level", "Lv", StringComparison.OrdinalIgnoreCase);   // or its last letter is taken for a 1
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
        Recognize(f, r.X - Region.Hud.X, r.Y - Region.Hud.Y, r.W, r.H, redOnly, lo, hi, 1.5, _engine).Text;

    /// <summary>White edge around the image to read.</summary>
    const int Pad = 16;

    OcrResult Recognize(Frame f, double rx, double ry, double rw, double rh, bool redOnly, int lo, int hi, double up, OcrEngine engine)
    {
        double s = f.Scale;
        int sx = (int)(rx * s), sy = (int)(ry * s);
        // Normalise text size so OCR sees the same thing at every game resolution.
        int w = (int)(rw * up), h = (int)(rh * up), W = w + 2 * Pad, H = h + 2 * Pad;
        var g = new byte[W * H];
        Array.Fill(g, (byte)255);
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            double fx = sx + x * s / up, fy = sy + y * s / up;
            int x0 = Math.Min((int)fx, f.Width - 2), y0 = Math.Min((int)fy, f.Height - 2);
            double ax = fx - x0, ay = fy - y0;
            double v = (V(x0, y0) * (1 - ax) + V(x0 + 1, y0) * ax) * (1 - ay) + (V(x0, y0 + 1) * (1 - ax) + V(x0 + 1, y0 + 1) * ax) * ay;
            g[(y + Pad) * W + x + Pad] = (byte)(255 - Math.Clamp((v - lo) * 255 / (hi - lo), 0, 255));
        }
        using var bmp = SoftwareBitmap.CreateCopyFromBuffer(g.AsBuffer(), BitmapPixelFormat.Gray8, W, H);
        return engine.RecognizeAsync(bmp).AsTask().GetAwaiter().GetResult();

        int V(int x, int y)
        {
            int i = (y * f.Width + x) * 4;
            return redOnly ? f.Data[i + 2] : Math.Min(f.Data[i], Math.Min(f.Data[i + 1], f.Data[i + 2]));
        }
    }
}
