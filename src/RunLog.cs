using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.VisualBasic.FileIO;

namespace StygianDps;

/// <summary>Past attempts: a row each in runs.csv, and the course of each fight in a file of its own in the folder "runs".</summary>
static class RunLog
{
    public static readonly string CsvFile = Path.Combine(AppContext.BaseDirectory, "runs.csv");
    static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "runs");
    const string DateFormat = "yyyy-MM-dd HH:mm:ss";

    public static void Add(FightTracker k, Boss? b, DateTime when)
    {
        if (k.DealtFraction <= 0) return;   // reset before doing any damage
        string date = when.ToString(DateFormat, CultureInfo.InvariantCulture);
        string Hp(double share) => b is not { MaxHp: > 0 } ? "" : (b.Approx ? "~" : "") + Num.Int(share * b.MaxHp);
        try
        {
            // First, so that it is there once the new row shows up.
            Directory.CreateDirectory(Folder);
            File.WriteAllLines(TimelineFile(date)!, k.Points().Select(p => $"{Num.Dec(p.T, 2)};{Num.Dec(p.Frac * 100, 2)};{(p.Slot > 0 ? p.Slot : "")}").Prepend("Time [s];Boss HP [%];Character"), new UTF8Encoding(true));
            if (!File.Exists(CsvFile)) File.WriteAllText(CsvFile, "Date;Boss;Level;Result;Time [s];Damage dealt [%];Max HP;Average DPS\r\n", new UTF8Encoding(true));
            File.AppendAllText(CsvFile, $"{date};{b?.Name ?? "?"};{b?.Level};{k.State};{k.Elapsed:0};{Num.Dec(k.DealtFraction * 100)};{Hp(1)};{Hp(k.AverageRate)}\r\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* open in Excel: skip this row rather than crash mid-run */ }
    }

    static string? TimelineFile(string date) =>
        DateTime.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? Path.Combine(Folder, d.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture) + ".csv") : null;

    /// <summary>The course of a fight, or null for runs from before it was saved.</summary>
    /// <param name="date">As in runs.csv.</param>
    public static Timeline? Load(string date) => TimelineFile(date) is string f && File.Exists(f) ? Read(f) : null;

    public static Timeline? Read(string file)
    {
        var points = new List<(double, double, int)>();
        try
        {
            foreach (string line in File.ReadLines(file).Skip(1))
            {
                var c = line.Split(';');
                if (c.Length >= 2 && Number(c[0]) is double t && Number(c[1]) is double hp) points.Add((t, hp / 100, c.Length > 2 && int.TryParse(c[2], out int slot) && slot is > 0 and < 5 ? slot : 0));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        return points.Count > 1 ? new(points) : null;
    }

    /// <summary>Reads a number written by <see cref="Num"/>, or null.</summary>
    public static double? Number(string s) =>
        double.TryParse(s.Replace(" ", "").Replace(',', '.'), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out double v) ? v : null;

    /// <summary>Goes to the Recycle Bin, so it can be undone. The next attempt starts a new file.</summary>
    public static void Clear()
    {
        if (File.Exists(CsvFile)) FileSystem.DeleteFile(CsvFile, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
        if (Directory.Exists(Folder)) FileSystem.DeleteDirectory(Folder, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
    }
}
