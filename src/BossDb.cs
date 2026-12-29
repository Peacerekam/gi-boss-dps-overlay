using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace GiBossDps;

sealed record Boss(string Name, int Level, double MaxHp)
{
    /// <summary>How the boss is named in config.json's HpOverrides.</summary>
    [JsonIgnore] public string Key => $"{Name}@{Level}";
    /// <summary>Not a Stygian Onslaught boss.</summary>
    [JsonIgnore] public bool Other { get; init; }
    /// <summary>MaxHp (0 if unknown) is only the likeliest value so far.</summary>
    [JsonIgnore] public bool Approx { get; init; }
    /// <summary>Hits have not confirmed the max HP yet. It can still be certain, if the game data has only one value.</summary>
    [JsonIgnore] public bool Unconfirmed { get; init; }
}

/// <summary>Boss max HP per level for one Stygian season, from lunaris.moe except for Menacing. Fetched once per season, then cached.</summary>
sealed class BossDb
{
    const int FirstSeason = 5269001, SeasonDays = 42;
    public static readonly DateTime FirstStart = new(2025, 6, 25, 10, 0, 0);

    public readonly int Season;
    public readonly List<Boss> Bosses = new();

    readonly Dictionary<string, double> _defaults = new();

    /// <summary>
    /// Menacing (Lv. 100) multiplies HP, by a different factor for every boss. lunaris.moe leaves that out: it only has the HP
    /// scaled up from Lv. 90, which is up to 4 times too low. These are from gamesandchill.com/en/end-game/conflagration, and
    /// the one of the Guardian Blade was confirmed by damage numbers.
    /// </summary>
    static readonly Dictionary<(int Season, string Name), double> Menacing = new()
    {
        [(5269014, "Chimeric Shellspinner")] = 10_281_600,
        [(5269014, "Guardian Blade of Drifting Snow")] = 5_958_678,
        [(5269014, "Battle-Hardened Glacial Wolf")] = 5_320_342
    };
    const int MenacingLevel = 100;
    const double PlainScaling = 1.49487;   // from Lv. 90 to 100

    public BossDb(int season) => Season = season;

    /// <summary>Max HP whatever the override. 0 if not known.</summary>
    public double DefaultHp(Boss b) => _defaults.GetValueOrDefault(b.Key, b.MaxHp);

    public static int SeasonAt(DateTime when) => FirstSeason + (int)((when - FirstStart).TotalDays / SeasonDays);

    /// <param name="overrides">Manual max HP by "Name@Level"; replaces the lunaris value but is never cached.</param>
    public static async Task<BossDb> LoadAsync(int season, string cacheDir, IReadOnlyDictionary<string, double> overrides)
    {
        var db = await LoadAsync(season, cacheDir);
        for (int i = 0; i < db.Bosses.Count; i++)
        {
            var b = db.Bosses[i];
            // No DPS is better than a wrong one, so without a known value the max HP is 0 and everything is shown in %.
            if (b.Level == MenacingLevel && db.Find(b.Name, 90) is Boss hard && Math.Abs(b.MaxHp / hard.MaxHp - PlainScaling) < 0.002)
                db.Bosses[i] = b = b with { MaxHp = Menacing.GetValueOrDefault((season, b.Name)) };
            db._defaults[b.Key] = b.MaxHp;
            if (overrides.TryGetValue(b.Key, out var hp)) db.Bosses[i] = b with { MaxHp = hp };
        }
        return db;
    }

    static async Task<BossDb> LoadAsync(int season, string cacheDir)
    {
        var path = Path.Combine(cacheDir, $"season-{season}.json");
        var db = new BossDb(season);
        if (File.Exists(path))
        {
            db.Bosses.AddRange(JsonSerializer.Deserialize<List<Boss>>(await File.ReadAllTextAsync(path))!);
            return db;
        }
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("gi-boss-dps-overlay/0.1");
        using var doc = JsonDocument.Parse(await http.GetStringAsync($"https://lunaris.moe/data/leylinechallenge/{season}.json"));
        foreach (var level in doc.RootElement.GetProperty("levels").EnumerateArray())
        foreach (var cfg in level.GetProperty("levelConfigs").EnumerateArray())
        {
            if (!cfg.TryGetProperty("monsterStats", out var st) || !st.TryGetProperty("hp", out var hp)) continue;
            string name = HudName(cfg.GetProperty("enLevelName").GetString()!);
            db.Bosses.Add(new(name, level.GetProperty("monsterLevel").GetInt32(), Math.Round(hp.GetDouble())));
        }
        if (db.Bosses.Count == 0) throw new InvalidDataException($"No boss data in season {season}.");
        Directory.CreateDirectory(cacheDir);
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(db.Bosses, new JsonSerializerOptions { WriteIndented = true }));
        return db;
    }

    /// <summary>
    /// The name above the HP bar leaves out the variant: "Chimeric Shellspinner: Immutable Chitin" is just "Chimeric Shellspinner".
    /// If the name itself has a colon, the variant is after a dash: "Secret Source Automaton: Overseer Device - Swift Strike".
    /// </summary>
    internal static string HudName(string levelName) =>
        System.Text.RegularExpressions.Regex.Match(levelName, @"^[^:]*(:.*(?= [-\u2013\u2014] ))?").Value.Trim();

    /// <summary>Fuzzy-matches an OCR'd name; tolerates a few misread characters.</summary>
    /// <returns>The English name.</returns>
    public string? MatchName(string ocr, GameLanguage language) => language.Match(ocr, Bosses.Select(b => b.Name).ToHashSet(), 0.7);

    /// <returns>The result that belongs to the closest name. Null if nothing is close, or if names with different results are equally close.</returns>
    public static string? Closest(string ocr, IEnumerable<(string Name, string Result)> names, double similarity, int minLetters)
    {
        string a = GameLanguage.Letters(ocr);
        if (ocr.Count(char.IsLetter) < minLetters) return null;
        var best = names
            .Select(n => (n.Result, b: GameLanguage.Letters(n.Name)))
            .Select(n => (n.Result, sim: 1 - Distance(a, n.b) / (double)Math.Max(a.Length, n.b.Length)))
            .OrderByDescending(x => x.sim).ToList();
        if (best.Count == 0 || best[0].sim < similarity) return null;
        return best.TakeWhile(x => x.sim == best[0].sim).All(x => x.Result == best[0].Result) ? best[0].Result : null;
    }

    public Boss? Find(string name, int level) => Bosses.FirstOrDefault(b => b.Name == name && b.Level == level);

    public static int Distance(string a, string b)
    {
        var d = Enumerable.Range(0, b.Length + 1).ToArray();
        for (int i = 1; i <= a.Length; i++)
        {
            int prev = d[0]; d[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int cur = d[j];
                d[j] = Math.Min(Math.Min(d[j] + 1, d[j - 1] + 1), prev + (a[i - 1] == b[j - 1] ? 0 : 1));
                prev = cur;
            }
        }
        return d[b.Length];
    }
}
