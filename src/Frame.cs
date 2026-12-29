using System;

namespace StygianDps;

/// <summary>A part of the game screen, in "reference pixels": a 2560x1440 game window.</summary>
readonly record struct Region(int X, int Y, int W, int H)
{
    /// <summary>Boss name, HP bar and timer. Read many times per second.</summary>
    public static readonly Region Hud = new(780, 16, 920, 232);
    /// <summary>Results screen: title and the list of official clear times. Only read after a fight.</summary>
    public static readonly Region Results = new(700, 250, 1200, 820);

    public static readonly Region Name = new(970, 18, 620, 48);
    /// <summary>A shield icon pushes "Lv. 110" to the left, so this covers both positions.</summary>
    public static readonly Region Level = new(868, 96, 144, 36);
    public static readonly Region Bar = new(1000, 98, 550, 32);
    /// <summary>Some bosses, e.g. in the open world, have a wider bar, with the level further left.</summary>
    public static readonly Region WideLevel = new(784, 96, 172, 36), WideBar = new(952, 98, 656, 32);
    public static readonly Region Timer = new(1238, 188, 146, 54);

    /// <summary>What must stay uncovered, because our own overlay is part of the screenshots.</summary>
    public static readonly (string What, Region Area)[] Needed =
    {
        ("boss name", Name), ("boss level", WideLevel), ("boss level", Level), ("HP bar", WideBar), ("timer", Timer),
        ("results screen", new(870, 270, 820, 430)), ("results screen", new(820, 640, 1040, 370))   // title, list of times
    };

    /// <summary>Where damage numbers appear. Only read to find out an unknown max HP.</summary>
    public static readonly Region Field = new(330, 130, 1900, 1110);

    /// <summary>The round close button of the map and other full-screen menus.</summary>
    public static readonly Region Close = new(2418, 24, 80, 80);

    /// <summary>The key numbers of the four party members, at the right edge.</summary>
    public static readonly Region Party = new(2474, 340, 44, 420);

    /// <summary>Everything the pipeline ever looks at.</summary>
    public static readonly Region All = new(330, 0, 2200, 1240);

    /// <summary>Same, for parts of the HUD that stay at the left edge of a wide window, like the list of objectives.</summary>
    public (int X, int Y, int W, int H) InLeft(int clientW, int clientH) => In(clientW, clientH) with { X = (int)Math.Round(X * Math.Min(clientH / 1440.0, clientW / 2560.0)) };

    /// <summary>Genshin scales its UI with window height and keeps it centred; windows narrower than 16:9 scale by width.</summary>
    public (int X, int Y, int W, int H) In(int clientW, int clientH)
    {
        double s = Math.Min(clientH / 1440.0, clientW / 2560.0);
        return ((int)Math.Round(clientW / 2.0 + (X - 1280) * s), (int)Math.Round(Y * s), (int)Math.Round(W * s), (int)Math.Round(H * s));
    }
}

/// <summary>BGRA pixels of one region. Coordinates used on it are reference pixels relative to that region.</summary>
sealed class Frame
{
    public readonly int Width, Height;
    public readonly double Scale;
    public readonly byte[] Data;

    public Frame(int width, int height, Region region)
    {
        Width = width; Height = height;
        Scale = (double)width / region.W;
        Data = new byte[width * height * 4];
    }

    /// <summary>Copies a region out of a larger image whose top-left corner is at (ox, oy) on a screen of the given size.</summary>
    public static Frame Cut(byte[] image, int stride, int ox, int oy, int screenW, int screenH, Region region)
    {
        var (x, y, w, h) = region.In(screenW, screenH);
        var f = new Frame(w, h, region);
        for (int r = 0; r < h; r++) Buffer.BlockCopy(image, ((y - oy + r) * stride + x - ox) * 4, f.Data, r * w * 4, w * 4);
        return f;
    }
}
