using System;
using System.Collections.Generic;
using System.IO;

namespace GiBossDps;

/// <summary>
/// Where settings, runs and boss HP are kept: the folder "data" next to the exe, or in the user's AppData if the app may not
/// write there (e.g. in Program Files).
/// </summary>
static class DataFolder
{
    // Not AppContext.BaseDirectory: the standalone exe unpacks itself, and that would be the temporary folder it unpacks to.
    static readonly string Exe = Path.GetDirectoryName(Environment.ProcessPath)!;

    public static readonly string Root = Find();
    public static readonly string Cache = Path.Combine(Root, "cache");

    static string Find()
    {
        string data = Path.Combine(Exe, "data");
        try
        {
            Directory.CreateDirectory(data);
            File.Create(Path.Combine(data, $".write-test-{Environment.ProcessId}"), 1, FileOptions.DeleteOnClose).Dispose();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GiBossDps");
            Directory.CreateDirectory(data);
            return data;
        }
        return MoveOld(data) ? data : Exe;
    }

    /// <summary>Before version 0.2 everything was directly next to the exe. All or nothing, so that no runs go missing.</summary>
    static bool MoveOld(string data)
    {
        var moved = new List<(string From, string To)>();
        try
        {
            foreach (string name in new[] { "runs.csv", "runs", "config.json", "cache" })
            {
                string from = Path.Combine(Exe, name), to = Path.Combine(data, name);
                if (!Path.Exists(from) || Path.Exists(to)) continue;
                Directory.Move(from, to);   // files as well
                moved.Add((from, to));
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)   // open in Excel: try again next time
        {
            foreach (var (from, to) in moved) Directory.Move(to, from);
            return false;
        }
    }
}
