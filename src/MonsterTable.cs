using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace GiBossDps;

/// <summary>
/// Max HP of every named monster at every level, from the game's own data (bosses.json, made by tools/update_bosses.py).
/// A name can have several versions with different HP, e.g. one in the open world and one in an event.
/// A third number marks the one in the open world or in the weekly domain, if the game's own lists say which it is.
/// </summary>
static class MonsterTable
{
    /// <summary>
    /// Fights with a countdown multiply HP: Spiral Abyss Floor 12, 11, 8-10 and 3-7, Imaginarium Theater and domains
    /// (genshin-impact.fandom.com/wiki/Enemy/Level_Scaling). The likeliest comes first; hits decide.
    /// 3,75 was measured before version 7.1 (2,5 in recordings from the first half of 2024). The values since then are only from the wiki, so 3,75 is still a candidate.
    /// </summary>
    static double[] Multipliers(int level, DateTime when) => (level >= 95, when >= new DateTime(2026, 9, 23)) switch   // version 7.1
    {
        (true, true) => new[] { 4.75, 3, 3.75, 2.5, 2, 1.5, 1 },
        (true, false) => new[] { 3.75, 2.5, 2, 1.5, 1 },
        (false, true) => new[] { 3, 4.75, 3.75, 2.5, 2, 1.5, 1 },
        (false, false) => new[] { 2.5, 3.75, 2, 1.5, 1 }
    };

    /// <summary>
    /// Base HP of the version in the Spiral Abyss, where single hits in a recording showed that it is not the first one in the list.
    /// Only for the order of the candidates, so that the right one is shown before (or without) enough hits.
    /// </summary>
    static readonly Dictionary<string, double> InAbyss = new()
    {
        ["Chimeric Winged Lion"] = 296.131,
        ["Battle-Scarred Rock Crab"] = 287.981,
        ["Secret Source Automaton: Overseer Device"] = 293.414
    };

    sealed record Data(double[][] curves, Dictionary<string, double[][]> bosses);
    static readonly Data D = Load();

    static Data Load()
    {
        using var s = typeof(MonsterTable).Assembly.GetManifestResourceStream("bosses.json")!;
        return JsonSerializer.Deserialize<Data>(s)!;
    }

    /// <returns>The English name.</returns>
    public static string? MatchName(string ocr, GameLanguage language) => language.Match(ocr, D.bosses.Keys, 0.8);

    /// <summary>The value outside fights with a countdown is known, although the name has several. Then it is the first of <see cref="Candidates"/>.</summary>
    public static bool Known(string name) => D.bosses.TryGetValue(name, out var versions) && versions.Any(Marked);
    static bool Marked(double[] version) => version.Length > 2;

    /// <summary>Possible max HP values, the likeliest first. Empty if the name is unknown, e.g. for a new boss.</summary>
    /// <param name="timed">There is a countdown, so HP can be multiplied.</param>
    /// <param name="when">Date of the fight, because the multipliers change between game versions.</param>
    public static double[] Candidates(string name, int level, bool timed, DateTime when)
    {
        if (!D.bosses.TryGetValue(name, out var versions) || level < 1 || level > 200) return Array.Empty<double>();
        double inAbyss = InAbyss.GetValueOrDefault(name);
        var hp = versions.OrderByDescending(v => timed ? v[0] == inAbyss : Marked(v)).Select(v => v[0] * D.curves[(int)v[1]][level]).ToList();
        return (timed ? Multipliers(level, when) : new[] { 1.0 }).SelectMany(m => hp.Select(h => Math.Round(h * m))).ToArray();
    }
}
