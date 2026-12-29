using System;

namespace StygianDps;

/// <summary>A part of the game screen, in "reference pixels": a 2560x1440 game window.</summary>
readonly record struct Region(int X, int Y, int W, int H)
{
    /// <summary>Boss name, HP bar and timer. Read many times per second.</summary>
    public static readonly Region Hud = new(860, 16, 840, 232);
    /// <summary>Results screen: title and the list of official clear times. Only read after a fight.</summary>
    public static readonly Region Results = new(700, 250, 1200, 820);

    /// <summary>Everything the pipeline ever looks at.</summary>
    public static readonly Region All = new(700, 0, 1200, 1080);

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
