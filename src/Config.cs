using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GiBossDps;

/// <summary>Panel: a box that can be placed anywhere. Game: looks like a part of the game's own HUD, so its place and size are fixed.
/// GameGraph: the same with the DPS graph.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<OverlayLook>))]
enum OverlayLook { Panel, Game, GameGraph }

sealed class Config
{
    /// <summary>Exact window titles to attach to.</summary>
    public string[] WindowTitles { get; set; } = { "Genshin Impact", "原神" };
    /// <summary>Text language of the game, as in <see cref="GameLanguage.Code"/>. Empty: whatever the game is set to.</summary>
    public string GameLanguage { get; set; } = "";
    public OverlayLook Look { get; set; } = OverlayLook.Panel;
    [JsonIgnore] public bool InGameLook => Look != OverlayLook.Panel;
    /// <summary>Overlay position inside the game window, in 1440p-reference pixels.</summary>
    public double X { get; set; } = 60;
    public double Y { get; set; } = 480;
    public double Size { get; set; } = 1.35;
    public double Opacity { get; set; } = 0.88;
    /// <summary>Seconds without any change after which the panel fades out. 0: never.</summary>
    public double FadeSeconds { get; set; } = 30;
    /// <summary>How long the in-game look stays after a fight that has no results screen, in seconds.</summary>
    public double ResultSeconds { get; set; } = 10;
    public int CaptureFps { get; set; } = 20;
    public bool ShowOverlay { get; set; } = true;
    public bool Hotkeys { get; set; } = true;
    /// <summary>Look for a new version on GitHub when the app starts.</summary>
    public bool CheckForUpdates { get; set; } = true;
    /// <summary>Seconds over which the chart of a past run averages the DPS.</summary>
    public double ChartSeconds { get; set; } = 10;
    /// <summary>App window. No position means centred.</summary>
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double WindowWidth { get; set; } = 610;
    public double WindowHeight { get; set; } = 600;
    /// <summary>Hide the overlay from OBS / screenshots (Windows display affinity).</summary>
    public bool HideFromRecordings { get; set; } = false;
    /// <summary>Manual max HP, e.g. { "Some Boss@110": 12345678 }, wins over everything else.</summary>
    public Dictionary<string, double> HpOverrides { get; set; } = new();

    static string FilePath => Path.Combine(DataFolder.Root, "config.json");
    static readonly JsonSerializerOptions Opts = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static Config Load()
    {
        if (File.Exists(FilePath)) return JsonSerializer.Deserialize<Config>(File.ReadAllText(FilePath), Opts) ?? new();
        var c = new Config(); c.Save(); return c;
    }
    public void Save() => File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Opts));
}
