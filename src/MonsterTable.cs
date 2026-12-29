using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace StygianDps;

/// <summary>
/// Max HP of every named monster at every level, from the game's own data (bosses.json, made by tools/update_bosses.py).
/// A name can have several versions with different HP, e.g. one in the open world and one in an event.
/// </summary>
static class MonsterTable
{
    /// <summary>Spiral Abyss Floor 12 multiplies HP by this. Measured on four bosses; the datamine does not say it in plain numbers.</summary>
    const double Abyss = 3.75;

    sealed record Data(double[][] curves, Dictionary<string, double[][]> bosses);
    static readonly Data D = Load();

    static Data Load()
    {
        using var s = typeof(MonsterTable).Assembly.GetManifestResourceStream("bosses.json")!;
        return JsonSerializer.Deserialize<Data>(s)!;
    }

    public static string? MatchName(string ocr) => BossDb.Closest(ocr, D.bosses.Keys, 0.8);

    /// <summary>Possible max HP values, the likeliest first. Empty if the name is unknown, e.g. for local legends.</summary>
    /// <param name="timed">There is a countdown, so this is the Spiral Abyss.</param>
    public static double[] Candidates(string name, int level, bool timed)
    {
        if (!D.bosses.TryGetValue(name, out var versions) || level < 1 || level > 200) return Array.Empty<double>();
        var hp = versions.Select(v => v[0] * D.curves[(int)v[1]][level]).ToList();
        return (timed ? hp.Select(h => h * Abyss).Concat(hp) : hp).Select(h => Math.Round(h)).ToArray();
    }
}
