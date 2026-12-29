using System;
using System.IO;
using System.Linq;

namespace GiBossDps;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        string? Opt(string n) { int i = Array.IndexOf(args, n); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        if (Opt("--replay") is string file)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            Replay.Run(file, int.Parse(Opt("--height") ?? "1440"), double.Parse(Opt("--start") ?? "0", System.Globalization.CultureInfo.InvariantCulture), Opt("--csv"), DataFolder.Cache, args.Contains("--save"), Opt("--language")).GetAwaiter().GetResult();
            return 0;
        }

        if (Opt("--rotations") != null)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            foreach (string f in args.SkipWhile(a => a != "--rotations").Skip(1))
                if (RunLog.Read(f) is { } run) Console.WriteLine($"{Path.GetFileNameWithoutExtension(f)}\n  {Rotations.Find(run)}\n  {Rotations.Find(run.WithoutSwaps())}");
            return 0;
        }

        string? window = Opt("--window");   // attach to any window, e.g. a video player showing a recording
        using var once = new System.Threading.Mutex(true, "GiBossDpsOverlay" + window, out bool first);
        // Starting it again brings back the window, e.g. when it was minimized to a tray icon that Windows keeps out of sight.
        using var show = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.AutoReset, "GiBossDpsOverlayShow" + window);
        if (!first) { Native.AllowSetForegroundWindow(-1); show.Set(); return 1; }
        var cfg = Config.Load();
        var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnMainWindowClose };
        var live = new Live(cfg, DataFolder.Cache, window);
        var overlay = new Overlay(cfg, live);
        var main = new MainWindow(cfg, live, overlay) { ShowActivated = window == null };   // test windows must not take the focus
        app.MainWindow = main;
        main.Show();
        System.Threading.ThreadPool.RegisterWaitForSingleObject(show, (_, _) => app.Dispatcher.BeginInvoke(main.BringBack), null, -1, false);

        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("Open", null, (_, _) => main.BringBack());
        menu.Items.Add("Exit", null, (_, _) => main.Close());
        using var tray = new System.Windows.Forms.NotifyIcon { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!), Text = "GI Boss DPS Overlay", Visible = true, ContextMenuStrip = menu };
        tray.DoubleClick += (_, _) => main.BringBack();
        int code = app.Run();
        if (Updater.RestartDue) { tray.Visible = false; once.Dispose(); Updater.Restart(); }   // the new version must not take this one for a running copy
        return code;
    }
}
