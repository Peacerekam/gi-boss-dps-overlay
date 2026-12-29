using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace StygianDps;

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

/// <summary>Boss max HP per level for one Stygian season, from lunaris.moe. Fetched once per season, then cached.</summary>
sealed class BossDb
{
    const int FirstSeason = 5269001, SeasonDays = 42;
    public static readonly DateTime FirstStart = new(2025, 6, 25, 10, 0, 0);

    public readonly int Season;
    public readonly List<Boss> Bosses = new();

    readonly Dictionary<string, double> _defaults = new();

    public BossDb(int season) => Season = season;

    /// <summary>Max HP according to lunaris.moe, whatever the override.</summary>
    public double DefaultHp(Boss b) => _defaults.GetValueOrDefault(b.Key, b.MaxHp);

    public static int SeasonAt(DateTime when) => FirstSeason + (int)((when - FirstStart).TotalDays / SeasonDays);

    /// <param name="overrides">Manual max HP by "Name@Level"; replaces the lunaris value but is never cached.</param>
    public static async Task<BossDb> LoadAsync(int season, string cacheDir, IReadOnlyDictionary<string, double> overrides)
    {
        var db = await LoadAsync(season, cacheDir);
        for (int i = 0; i < db.Bosses.Count; i++)
        {
            var b = db.Bosses[i];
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
        http.DefaultRequestHeaders.UserAgent.ParseAdd("stygian-dps-overlay/0.1");
        using var doc = JsonDocument.Parse(await http.GetStringAsync($"https://lunaris.moe/data/leylinechallenge/{season}.json"));
        foreach (var level in doc.RootElement.GetProperty("levels").EnumerateArray())
        foreach (var cfg in level.GetProperty("levelConfigs").EnumerateArray())
        {
            if (!cfg.TryGetProperty("monsterStats", out var st) || !st.TryGetProperty("hp", out var hp)) continue;
            // "Chimeric Shellspinner: Immutable Chitin" -> the HUD only shows the part before the colon.
            string name = cfg.GetProperty("enLevelName").GetString()!.Split(':')[0].Trim();
            db.Bosses.Add(new(name, level.GetProperty("monsterLevel").GetInt32(), Math.Round(hp.GetDouble())));
        }
        if (db.Bosses.Count == 0) throw new InvalidDataException($"No boss data in season {season}.");
        Directory.CreateDirectory(cacheDir);
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(db.Bosses, new JsonSerializerOptions { WriteIndented = true }));
        return db;
    }

    /// <summary>Fuzzy-matches an OCR'd name; tolerates a few misread characters.</summary>
    public string? MatchName(string ocr) => Closest(ocr, Bosses.Select(b => b.Name).Distinct(), 0.7);

    public static string? Closest(string ocr, IEnumerable<string> names, double similarity)
    {
        string a = Norm(ocr);
        if (a.Length < 4) return null;
        var best = names
            .Select(n => (n, sim: 1 - Distance(a, Norm(n)) / (double)Math.Max(a.Length, Norm(n).Length)))
            .OrderByDescending(x => x.sim).FirstOrDefault();
        return best.sim >= similarity ? best.n : null;
    }

    public Boss? Find(string name, int level) => Bosses.FirstOrDefault(b => b.Name == name && b.Level == level);

    static string Norm(string s) => new(s.Where(char.IsLetter).Select(char.ToLowerInvariant).ToArray());

    static int Distance(string a, string b)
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
