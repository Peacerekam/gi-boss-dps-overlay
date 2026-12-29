using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;

namespace GiBossDps;

/// <summary>
/// Gets new versions from the GitHub releases. Only replaces the exe when the user asks for it: a restart in the middle of a fight
/// would lose it. Sends nothing but the request itself.
/// </summary>
static class Updater
{
    public const string Page = "https://github.com/Peacerekam/gi-boss-dps-overlay/releases/latest";
#if UPDATE_TEST   // a local server instead of GitHub; not in normal builds, see CLAUDE.md
    static readonly string Api = Environment.GetEnvironmentVariable("GIBOSSDPS_TEST_FEED") + "/latest.json", Files = Environment.GetEnvironmentVariable("GIBOSSDPS_TEST_FEED")!;
#else
    const string Api = "https://api.github.com/repos/Peacerekam/gi-boss-dps-overlay/releases/latest";
    const string Files = "https://github.com/Peacerekam/gi-boss-dps-overlay/releases/download";
#endif
    const string Asset = "GiBossDps.exe";   // every release needs a file with this name

    public sealed record Release(Version Version, string Tag, long Size, string Sha256);

    static readonly string Exe = Environment.ProcessPath!, Old = Exe + ".old", New = Exe + ".new";
    static readonly HttpClient Http = Client();

    public static readonly Version Current = Short(typeof(Updater).Assembly.GetName().Version!);

    /// <summary>False for builds that are more than the one exe.</summary>
    public static bool Possible => !File.Exists(Path.ChangeExtension(Exe, ".dll"));

    /// <summary>The exe has been replaced: start it once this one has closed.</summary>
    public static bool RestartDue { get; private set; }

    static Version Short(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));

    static HttpClient Client()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };   // for the whole download
        c.DefaultRequestHeaders.UserAgent.ParseAdd("gi-boss-dps-overlay");   // GitHub refuses requests without one
        return c;
    }

    /// <summary>The newest release, or null if this is it.</summary>
    public static async Task<Release?> Check()
    {
        using var doc = JsonDocument.Parse(await Http.GetStringAsync(Api).WaitAsync(TimeSpan.FromSeconds(20)));
        string tag = doc.RootElement.GetProperty("tag_name").GetString() ?? "";
        if (!Version.TryParse(tag.TrimStart('v'), out var v) || Short(v) <= Current) return null;
        foreach (var a in doc.RootElement.GetProperty("assets").EnumerateArray())
            if (a.GetProperty("name").GetString() == Asset && a.GetProperty("digest").GetString() is string d && d.StartsWith("sha256:"))
                return new(Short(v), tag, a.GetProperty("size").GetInt64(), d[7..]);
        return null;   // the exe is still being uploaded
    }

    /// <summary>Downloads the release and puts it in the place of this exe. If anything goes wrong, this version stays.</summary>
    /// <param name="progress">Gets the number of bytes so far.</param>
    public static async Task Install(Release r, IProgress<long> progress)
    {
        try
        {
            using (var answer = await Http.GetAsync($"{Files}/{r.Tag}/{Asset}", HttpCompletionOption.ResponseHeadersRead))
            {
                answer.EnsureSuccessStatusCode();
                using var from = await answer.Content.ReadAsStreamAsync();
                using var to = File.Create(New);
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[1 << 17];
                long done = 0;
                for (int n; (n = await from.ReadAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(30))) > 0;)
                {
                    if ((done += n) > r.Size) break;
                    hash.AppendData(buffer, 0, n);
                    await to.WriteAsync(buffer.AsMemory(0, n));
                    progress.Report(done);
                }
                if (done != r.Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(r.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The download is incomplete or damaged.");
            }
            // Windows lets a running exe be renamed, but not overwritten.
            File.Move(Exe, Old, true);
            try { File.Move(New, Exe); }
            catch { File.Move(Old, Exe); throw; }
            RestartDue = true;
        }
        finally { try { File.Delete(New); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    }

    public static void Restart()
    {
        var start = new ProcessStartInfo(Exe) { UseShellExecute = false };
        foreach (string a in Environment.GetCommandLineArgs().Skip(1)) start.ArgumentList.Add(a);
        Process.Start(start);
    }

    /// <summary>After an update: removes the old exe and the files it had unpacked (about 170 MB per version).</summary>
    public static async Task CleanUp()
    {
        if (!Possible || !File.Exists(Old)) return;
        for (int i = 0; i < 20 && File.Exists(Old); i++)   // until the old version has closed
        {
            try { File.Delete(Old); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { await Task.Delay(500); }
        }
        // <temp>\.net\GiBossDps\<one folder per version>
        var mine = new DirectoryInfo(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory));
        if (File.Exists(Old) || mine.Parent is not { Name: "GiBossDps" } all) return;
        foreach (var d in all.GetDirectories().Where(d => d.Name != mine.Name))
        {
            // Renaming fails as a whole if another copy of the app is running from there, deleting would leave half of it.
            try { string gone = d.FullName + ".old"; if (d.Extension != ".old") d.MoveTo(gone); Directory.Delete(gone, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
