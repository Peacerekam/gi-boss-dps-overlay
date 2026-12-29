using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using Microsoft.Win32;

namespace GiBossDps;

/// <summary>
/// The font of the game's HUD. It may not be distributed, so it comes from the game's own files. Without them, a similar font
/// that is part of Windows takes its place.
/// </summary>
static class GameFont
{
    static readonly FontFamily? Own = FromGame();
    public static bool Found => Own != null;

    static readonly FontFamily Similar = new()
    {
        // Candara is smaller. The line metrics are those of the game's font, so everything stays in its place.
        FamilyMaps = { new FontFamilyMap { Target = "Candara, Segoe UI", Scale = 1.2 } }, Baseline = 0.916, LineSpacing = 1.217
    };

    public static void Use(FrameworkElement e)
    {
        TextElement.SetFontFamily(e, Own ?? Similar);
        if (Own == null) { TextElement.SetFontWeight(e, FontWeights.Bold); Typography.SetNumeralStyle(e, FontNumeralStyle.Lining); }
    }

    static FontFamily? FromGame()
    {
        // A copy, because a font stays open while it is used, which could get in the way of a game update.
        string copy = Path.Combine(DataFolder.Cache, "game-font.ttf");
        try
        {
            if (Installs().Select(FontFile).FirstOrDefault(f => f != null) is string file && (!File.Exists(copy) || new FileInfo(copy).Length != new FileInfo(file).Length))
            {
                Directory.CreateDirectory(DataFolder.Cache);
                File.Copy(file, copy + ".new", true);
                File.Move(copy + ".new", copy, true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException) { }   // an older copy will do
        try
        {
            // Found by file, because the name of the font is different in every game file.
            return File.Exists(copy) ? Fonts.GetFontFamilies(new Uri(copy)).FirstOrDefault(f =>
                f.GetTypefaces().Any(t => t.TryGetGlyphTypeface(out var g) && "aZ09%:".All(c => g.CharacterToGlyphMap.ContainsKey(c)))) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }

    static string? FontFile(string install) => new[] { "GenshinImpact_Data", "YuanShen_Data" }
        .Select(data => Path.Combine(install, data, "StreamingAssets", "MiHoYoSDKRes", "HttpServerResources", "font", "zh-cn.ttf")).FirstOrDefault(File.Exists);

    /// <summary>Where the launchers say the game is. The game itself is not asked.</summary>
    static IEnumerable<string> Installs()
    {
        foreach (string launcher in new[] { @"Software\Cognosphere\HYP", @"Software\miHoYo\HYP" })
        {
            using var key = Registry.CurrentUser.OpenSubKey(launcher);
            if (key != null) foreach (string path in Paths(key)) yield return path;
        }
        foreach (string name in new[] { "Genshin Impact", "原神" })   // the launcher before HoYoPlay
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + name);
            if (key?.GetValue("InstallPath") is string { Length: > 0 } path) yield return Path.Combine(path, name + " game");
        }

        static IEnumerable<string> Paths(RegistryKey key)
        {
            if (key.Name.Contains("hk4e") && key.GetValue("GameInstallPath") is string { Length: > 0 } path) yield return path;
            foreach (string name in key.GetSubKeyNames())
            {
                using var sub = key.OpenSubKey(name);
                if (sub != null) foreach (string p in Paths(sub)) yield return p;
            }
        }
    }
}
