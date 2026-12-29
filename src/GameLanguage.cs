using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Windows.Globalization;
using Windows.Media.Ocr;

namespace GiBossDps;

/// <summary>
/// A text language of the game. Everywhere else in the app bosses have their English names, because those are the keys of the
/// max HP, the settings and runs.csv. Only what is read from the screen is in the game's language.
/// </summary>
/// <param name="Code">As in the names of the game's own text files.</param>
/// <param name="Number">As in the game's settings.</param>
/// <param name="Ocr">What Windows has to be able to read. Languages with Latin letters can do with English, because accents are ignored.</param>
/// <param name="Complete">Parts of the possible titles of the results screen, as <see cref="Letters"/>.</param>
sealed record GameLanguage(string Code, int Number, string Name, string Ocr, string Complete, string Failed)
{
    public static readonly GameLanguage English = new("EN", 1, "English", "en-US", "complet", "failed");

    /// <summary>In the order of the game's settings.</summary>
    public static readonly GameLanguage[] All =
    {
        English,
        new("CHS", 2, "简体中文", "zh-Hans", "完成|成功", "失败"),
        new("CHT", 3, "繁體中文", "zh-Hant", "完成|成功", "失敗"),
        new("FR", 4, "Français", "fr", "termine|reussi", "echoue"),
        new("DE", 5, "Deutsch", "de", "abgeschloss|bestand", "gescheit"),
        new("ES", 6, "Español", "es", "completad", "fallid|derrota"),
        new("PT", 7, "Português", "pt", "complet|concluid|sucedido", "fracass|derrota"),
        new("RU", 8, "Русский", "ru", "завершен|выполнен|проиден", "провален|поражение"),
        new("JP", 9, "日本語", "ja", "完了|成功", "失敗"),
        new("KR", 10, "한국어", "ko", "완료|성공", "실패"),
        new("TH", 11, "ภาษาไทย", "th", "สำเร็จ|เสร็จสิ้น", "ล้มเหลว"),
        new("VI", 12, "Tiếng Việt", "vi", "hoan thanh|thanh cong", "that bai"),
        new("ID", 13, "Bahasa Indonesia", "id", "selesai|berhasil", "gagal|kalah"),
        new("TR", 14, "Türkçe", "tr", "tamamland", "basarisiz"),
        new("IT", 15, "Italiano", "it", "completat", "fallit")
    };

    public static GameLanguage? Find(string? code) => All.FirstOrDefault(l => l.Code.Equals(code, StringComparison.OrdinalIgnoreCase));

    /// <summary>Windows cannot read Thai at all, but most bosses have their English name there.</summary>
    bool Latin => Code is not ("CHS" or "CHT" or "JP" or "KR" or "RU");
    public bool ReadableTitles => Code != "TH";
    /// <summary>Names can be as short as two characters.</summary>
    public int MinLetters => Code is "CHS" or "CHT" or "JP" or "KR" ? 2 : 4;

    /// <summary>What reads this language, or null if Windows does not have it.</summary>
    public OcrEngine? Engine()
    {
        var own = OcrEngine.TryCreateFromLanguage(new Language(Ocr));
        if (own == null && Code == "CHT") own = OcrEngine.TryCreateFromLanguage(new Language("zh-Hans"));   // reads many of these characters too
        return own ?? (Latin ? OcrEngine.TryCreateFromLanguage(new Language("en-US")) ?? OcrEngine.TryCreateFromUserProfileLanguages() : null);
    }

    /// <summary>What the game itself is set to, or null if that is not known. This is in the registry; the game is not asked.</summary>
    /// <param name="titles">Window titles of the game. Its settings are saved under the same name.</param>
    public static GameLanguage? OfGame(IEnumerable<string> titles)
    {
        try
        {
            foreach (string title in titles)
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\miHoYo\" + title);
                if (key?.GetValueNames().FirstOrDefault(n => n.StartsWith("GENERAL_DATA_h")) is not string name || key.GetValue(name) is not byte[] data) continue;
                var m = Regex.Match(Encoding.UTF8.GetString(data), @"""deviceLanguageType"":(\d+)");
                if (m.Success && int.TryParse(m.Groups[1].Value, out int number) && All.FirstOrDefault(l => l.Number == number) is GameLanguage found) return found;
            }
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return null;
    }

    // ---- Names

    static readonly Dictionary<string, Dictionary<string, string>> Names = Load();

    static Dictionary<string, Dictionary<string, string>> Load()
    {
        using var s = typeof(GameLanguage).Assembly.GetManifestResourceStream("names.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(s)!;
    }

    /// <summary>English name of the boss whose name was read from the screen, or null if it is none of these.</summary>
    /// <param name="among">English names.</param>
    public string? Match(string ocr, IReadOnlyCollection<string> among, double similarity)
    {
        if (!Names.TryGetValue(Code, out var names)) return BossDb.Closest(ocr, among.Select(n => (n, n)), similarity, MinLetters);
        var own = names.Where(n => among.Contains(n.Value)).Select(n => (Name: Plain(n.Key), n.Value));
        if (Code == "CHT") own = own.Concat(Names["CHS"].Where(n => among.Contains(n.Value)).Select(n => (Plain(n.Key), n.Value)));   // when read with Simplified Chinese
        return BossDb.Closest(Plain(ocr), own, similarity, MinLetters);
    }

    /// <summary>Makes letters the same that are easily read as each other.</summary>
    string Plain(string s) => Code switch
    {
        "TH" => new(   // the Thai part cannot be read. If the rest means several bosses, none is found.
            s.Where(c => c < 128).ToArray()),
        _ when Latin => new(s.Normalize(NormalizationForm.FormD).Select(c => c switch { 'l' or 'I' or 'ı' or '|' or '1' => 'i', 'q' => 'c', _ => c }).ToArray()),
        _ => s
    };

    /// <summary>What a boss is called in this language. There can be several ways to write it.</summary>
    public string[] Local(string english) =>
        Names.TryGetValue(Code, out var names) && names.Where(n => n.Value == english).Select(n => n.Key).ToArray() is { Length: > 0 } own ? own : new[] { english };

    // ---- Text

    /// <summary>Only the letters, in lower case and without accents, which OCR often gets wrong.</summary>
    public static string Letters(string s) => new(s.Normalize(NormalizationForm.FormD)
        .Where(char.IsLetter).Select(c => char.ToLowerInvariant(c) switch { 'đ' => 'd', 'ı' => 'i', var x => x }).ToArray());

    public ResultTitle Title(string text)
    {
        string t = Letters(text);
        return Any(Complete) ? ResultTitle.Complete : Any(Failed) ? ResultTitle.Failed : ResultTitle.None;
        bool Any(string words) => words.Split('|').Any(w => t.Contains(Letters(w)));
    }
}
