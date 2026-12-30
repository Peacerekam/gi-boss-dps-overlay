using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace GiBossDps;

/// <summary>The app itself: live DPS, past runs and every setting. The in-game overlay is optional and switched on from here.</summary>
sealed class MainWindow : Window
{
    sealed record Run(string Id, string Date, string Boss, string Level, string Result, string Time, string Dealt, string Dps, string Hp);

    readonly Config _cfg; readonly Live _live; readonly Overlay _overlay;
    readonly DpsPanel _panel = new(alwaysFull: true);
    readonly GamePreview _preview = new() { Margin = new(0, 0, 0, 8) };
    readonly StackPanel _previewBox = new();
    readonly TextBlock _previewHint = Hint("");
    readonly ComboBox _look = new() { MinWidth = 130 };
    readonly TextBlock _fixedHint = Hint("Place, size, opacity and fading out are only for the Panel look, which can be chosen on the Live tab.");
    readonly List<UIElement> _forPanel = new(), _forGame = new();   // settings that only one kind of look has
    readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new(0, 8, 0, 8) };
    readonly CheckBox _show = new() { Content = "Show overlay in game", VerticalAlignment = VerticalAlignment.Center };
    readonly List<Button> _move = new();   // one per tab that has it
    readonly ListView _runs = new() { SelectionMode = SelectionMode.Single };
    readonly RunDetails _details; bool _detailsDue;
    readonly TextBlock _noRuns = new() { Text = "No runs yet. Each attempt is added here when it ends.", TextWrapping = TextWrapping.Wrap, Margin = new(0, 8, 0, 0) };
    readonly Button _clear = new() { Content = "Clear runs", HorizontalAlignment = HorizontalAlignment.Right };
    readonly StackPanel _confirm = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Visibility = Visibility.Collapsed };
    readonly TextBlock _confirmText = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 8, 0) };
    readonly ComboBox _language = new() { MinWidth = 180, HorizontalAlignment = HorizontalAlignment.Left };
    readonly TextBlock _languageInfo = Hint("");
    Button _addLanguage = null!;   // set with the settings page
    readonly ComboBox _boss = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly TextBox _hp = new() { MinWidth = 130 };
    readonly TextBlock _hpInfo = Hint("");
    DateTime _runsRead; double _saveAt = double.NaN;
    BossDb? _listed; int _listedOthers;
    readonly UpdateBar _updates;
    readonly TextBlock _updateInfo = Hint("");
    readonly Stopwatch _clock = Stopwatch.StartNew();

    public MainWindow(Config cfg, Live live, Overlay overlay)
    {
        _cfg = cfg; _live = live; _overlay = overlay;
        _updates = new(Shell, Close);
        _details = new(cfg, SaveSoon, close: () => _runs.SelectedItem = null) { Visibility = Visibility.Collapsed };
        Title = "GI Boss DPS Overlay"; MinWidth = 500; MinHeight = 420; Width = cfg.WindowWidth; Height = cfg.WindowHeight;
#pragma warning disable WPF0001   // the built-in Windows 11 look is still marked as experimental
        ThemeMode = ThemeMode.Dark;
#pragma warning restore WPF0001
        if (cfg.WindowLeft is double x && cfg.WindowTop is double y && OnScreen(x, y)) { Left = x; Top = y; }
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var tabs = new TabControl { Margin = new(12) };
        foreach (var (name, page) in new[] { ("Live", LivePage()), ("Runs", RunsPage()), ("Settings", SettingsPage()) })
            tabs.Items.Add(new TabItem { Header = name, Content = page });
        // The theme's own selected tab is barely darker than the rest.
        tabs.Resources.Add(typeof(TabItem), XamlReader.Parse(TabStyle));
        var toTray = new Button { Content = "Minimize to tray", HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new(12) };
        toTray.Click += (_, _) => Hide();
        var root = new Grid(); root.Children.Add(tabs); root.Children.Add(toTray);
        var all = new DockPanel(); DockPanel.SetDock(_updates, Dock.Top); all.Children.Add(_updates); all.Children.Add(root);
        Content = all;

        overlay.Preview = () => IsActive;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) => Refresh(); timer.Start();
        Refresh();
        _ = System.Threading.Tasks.Task.Run(Updater.CleanUp);
#if !UPDATE_TEST
        if (!live.OtherWindow)   // not for tests on recordings
#endif
            if (cfg.CheckForUpdates) Dispatcher.BeginInvoke(CheckForUpdates);   // not directly: before the app runs, the answer would arrive on another thread
        Closing += (_, _) =>
        {
            var r = RestoreBounds;   // the normal size, also when closed while minimized
            if (!r.IsEmpty) (cfg.WindowLeft, cfg.WindowTop, cfg.WindowWidth, cfg.WindowHeight) = (r.Left, r.Top, r.Width, r.Height);
            cfg.Save();
        };
    }

    async void CheckForUpdates() { _updateInfo.Text = "Checking…"; _updateInfo.Text = await _updates.Check(); }

    // The page inherits the tab's own text settings, so what is only for the tab goes on the inner border.
    const string TabStyle = """
        <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="TabItem">
          <Setter Property="Foreground" Value="White"/>
          <Setter Property="Template"><Setter.Value>
            <ControlTemplate TargetType="TabItem">
              <Border x:Name="Back" CornerRadius="6" Padding="14,6" Margin="0,0,6,0" Background="#14FFFFFF" TextElement.Foreground="#C9CDD8">
                <ContentPresenter ContentSource="Header"/>
              </Border>
              <ControlTemplate.Triggers>
                <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Back" Property="Background" Value="#33FFFFFF"/></Trigger>
                <Trigger Property="IsSelected" Value="True">
                  <Setter TargetName="Back" Property="Background" Value="#FFCE8C"/>
                  <Setter TargetName="Back" Property="TextElement.Foreground" Value="#1B1E2A"/>
                  <Setter TargetName="Back" Property="TextElement.FontWeight" Value="SemiBold"/>
                </Trigger>
              </ControlTemplate.Triggers>
            </ControlTemplate>
          </Setter.Value></Setter>
        </Style>
        """;

    static bool OnScreen(double x, double y) =>
        x > SystemParameters.VirtualScreenLeft - 50 && x < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 100 &&
        y > SystemParameters.VirtualScreenTop - 10 && y < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 50;

    public void BringBack()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        if (ShowActivated) Activate();
    }

    UIElement LivePage()
    {
        OnToggle(_show, on => { if (on == _cfg.ShowOverlay) return; _cfg.ShowOverlay = on; if (!on && _overlay.Moving) _overlay.ToggleMove(); SaveSoon(); });
        var place = new StackPanel { Orientation = Orientation.Horizontal };
        var reset = ResetPosition(); reset.Margin = new(8, 0, 0, 0);
        place.Children.Add(MoveButton()); place.Children.Add(reset);
        var row = new DockPanel(); DockPanel.SetDock(place, Dock.Right); row.Children.Add(place); row.Children.Add(_show);
        var bottom = new StackPanel(); bottom.Children.Add(_status); bottom.Children.Add(LookPicker()); bottom.Children.Add(row);
        var page = new DockPanel { Margin = new(0, 12, 0, 0) };
        DockPanel.SetDock(bottom, Dock.Bottom); page.Children.Add(bottom);
        _previewBox.Children.Add(_previewHint); _previewBox.Children.Add(_preview);
        DockPanel.SetDock(_previewBox, Dock.Top); page.Children.Add(_previewBox);
        page.Children.Add(new Viewbox { Child = _panel, VerticalAlignment = VerticalAlignment.Top });   // grows with the window
        return page;
    }

    UIElement LookPicker()
    {
        _look.Items.Add("Panel"); _look.Items.Add("In-game"); _look.Items.Add("In-game + Graph");   // same order as OverlayLook
        _look.SelectedIndex = (int)_cfg.Look;
        AutomationProperties.SetName(_look, "Overlay look");
        _look.SelectionChanged += (_, _) =>
        {
            if (_overlay.Moving) _overlay.ToggleMove();
            _cfg.Look = (OverlayLook)_look.SelectedIndex; SaveSoon(); Refresh();
        };
        var hint = Hint("Panel can be placed anywhere. The in-game looks blend in with the game's HUD, so their place and size are fixed."); hint.Margin = new(10, 0, 0, 0); hint.VerticalAlignment = VerticalAlignment.Center;
        var label = new TextBlock { Text = "Overlay look", VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 10, 0) };
        var row = new DockPanel { Margin = new(0, 0, 0, 8) };
        foreach (var e in new UIElement[] { label, _look, hint }) row.Children.Add(e);
        return row;
    }

    Button MoveButton()
    {
        var b = new Button { MinWidth = 120 };
        b.Click += (_, _) => _overlay.ToggleMove();
        _move.Add(b);
        return b;
    }

    Button ResetPosition()
    {
        var b = Button("Reset position", () =>
        {
            if (_overlay.Moving) _overlay.ToggleMove();
            var d = new Config(); (_cfg.X, _cfg.Y) = (d.X, d.Y); SaveSoon();
        });
        _forPanel.Add(b);
        return b;
    }

    static Button Button(string text, Action click)
    {
        var b = new Button { Content = text };
        b.Click += (_, _) => click();
        return b;
    }

    UIElement RunsPage()
    {
        Table.Columns(_runs, ("Date", "Date"), ("Boss", "Boss"), ("Lv.", "Level"), ("Time", "Time"), ("Average DPS", "Dps"), ("Result", "Result"), ("Dealt", "Dealt"));
        AutomationProperties.SetName(_runs, "Runs");
        var open = new Button { Content = "Open runs.csv", Margin = new(0, 0, 8, 0) };
        open.Click += (_, _) => Shell(RunLog.CsvFile); open.SetBinding(IsEnabledProperty, new Binding("IsEnabled") { Source = _clear });
        var folder = new Button { Content = "Open folder" };
        folder.Click += (_, _) => Shell(DataFolder.Root);
        var yes = new Button { Content = "Clear", Margin = new(0, 0, 8, 0) };
        yes.Click += (_, _) => { AskClear(false); ClearRuns(); };
        var no = new Button { Content = "Cancel" };
        no.Click += (_, _) => AskClear(false);
        _clear.Click += (_, _) => AskClear(true);
        foreach (var e in new UIElement[] { _confirmText, yes, no }) _confirm.Children.Add(e);
        var files = new StackPanel { Orientation = Orientation.Horizontal }; files.Children.Add(open); files.Children.Add(folder);
        var row = new DockPanel { Margin = new(0, 8, 0, 0) }; DockPanel.SetDock(_clear, Dock.Right); foreach (var e in new UIElement[] { files, _clear, _confirm }) row.Children.Add(e);
        var page = new DockPanel { Margin = new(0, 12, 0, 0) };
        DockPanel.SetDock(row, Dock.Bottom); DockPanel.SetDock(_noRuns, Dock.Top);
        page.Children.Add(row); page.Children.Add(_noRuns);
        // Opening the details moves the list, which must not happen while text is being selected with the mouse.
        _runs.SelectionChanged += (_, _) => { if (Mouse.LeftButton == MouseButtonState.Pressed) _detailsDue = true; else ShowDetails(); };
        var both = new Grid();
        both.RowDefinitions.Add(new()); both.RowDefinitions.Add(new() { Height = GridLength.Auto });
        both.SizeChanged += (_, e) => _details.Fit(e.NewSize.Height);
        Grid.SetRow(_details, 1);
        both.Children.Add(_runs); both.Children.Add(_details);
        page.Children.Add(both);
        return page;
    }

    void ShowDetails()
    {
        _detailsDue = false;
        var r = _runs.SelectedItem as Run;
        _details.Visibility = r != null ? Visibility.Visible : Visibility.Collapsed;
        if (r == null) return;
        _details.Show(RunLog.Load(r.Id), r.Hp);
        Dispatcher.BeginInvoke(() => _runs.ScrollIntoView(r), DispatcherPriority.Loaded);   // the list has just become shorter
    }

    void AskClear(bool ask)
    {
        _confirmText.Text = $"Clear all {_runs.Items.Count} runs?";
        _confirm.Visibility = ask ? Visibility.Visible : Visibility.Collapsed;
        _clear.Visibility = ask ? Visibility.Collapsed : Visibility.Visible;
    }

    static void ClearRuns()
    {
        try { RunLog.Clear(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException)
        { MessageBox.Show("The runs could not be cleared. Is runs.csv or a file in the runs folder open in another program?\n\n" + e.Message, "GI Boss DPS Overlay"); }
    }

    UIElement SettingsPage()
    {
        var p = new StackPanel { Margin = new(0, 4, 12, 0) };
        p.Children.Add(Head("Overlay"));
        var sizeRow = Slide("Size", 0.6, 2.5, 0.05, _cfg.Size, v => $"{Num.Dec(v * 100, 0)} %", v => _cfg.Size = v, out var size);
        var opacityRow = Slide("Opacity", 0.3, 1, 0.01, _cfg.Opacity, v => $"{Num.Dec(v * 100, 0)} %", v => _cfg.Opacity = v, out var opacity);
        p.Children.Add(_fixedHint); p.Children.Add(sizeRow); p.Children.Add(opacityRow);
        const double never = 125;   // one step past the longest time
        var fadeRow = Slide("Fade out when idle for", 5, never, 5, _cfg.FadeSeconds > 0 ? _cfg.FadeSeconds : never, v => v >= never ? "never" : $"{v:0} s", v => _cfg.FadeSeconds = v >= never ? 0 : v, out _);
        var resultRow = Slide("Stay after a fight for", 0, 60, 5, _cfg.ResultSeconds, v => v == 0 ? "off" : $"{v:0} s", v => _cfg.ResultSeconds = v, out _);
        _forGame.Add(resultRow);
        p.Children.Add(fadeRow); p.Children.Add(resultRow);
        p.Children.Add(Hint("Stay after a fight is for the In-game looks outside Stygian Onslaught, where the game has no results screen."));
        p.Children.Add(Check("Hide the overlay from recordings and screenshots", _cfg.HideFromRecordings, v => _cfg.HideFromRecordings = v));
        var look = new WrapPanel();
        var resetLook = Button("Reset size and opacity", () => { var d = new Config(); size.Value = d.Size; opacity.Value = d.Opacity; });
        _forPanel.AddRange(new[] { sizeRow, opacityRow, fadeRow, resetLook });
        foreach (var b in new[] { MoveButton(), ResetPosition(), resetLook })
        { b.Margin = new(0, 6, 8, 0); look.Children.Add(b); }
        p.Children.Add(look);

        p.Children.Add(Head("Boss max HP"));
        p.Children.Add(Hint("Found automatically. Other bosses are added to the list once you fight them."));
        AutomationProperties.SetName(_boss, "Boss"); AutomationProperties.SetName(_hp, "Max HP");
        _boss.SelectionChanged += (_, _) => ShowHp();
        p.Children.Add(_boss);
        var save = new Button { Content = "Save", Margin = new(8, 0, 0, 0) }; save.Click += (_, _) => SaveHp(_hp.Text);
        var use = new Button { Content = "Use default", Margin = new(8, 0, 0, 0) }; use.Click += (_, _) => SaveHp(null);
        var row = new WrapPanel { Margin = new(0, 6, 0, 0) }; foreach (var e in new UIElement[] { _hp, save, use }) row.Children.Add(e);
        p.Children.Add(row); p.Children.Add(_hpInfo);

        p.Children.Add(Head("Reading the game"));
        p.Children.Add(new TextBlock { Text = "Game language", Margin = new(0, 2, 0, 2) });
        AutomationProperties.SetName(_language, "Game language");
        _language.Items.Add("Same as the game");
        foreach (var l in GameLanguage.All) _language.Items.Add(l.Name);
        _language.SelectedIndex = Array.IndexOf(GameLanguage.All, GameLanguage.Find(_cfg.GameLanguage)) + 1;
        _language.SelectionChanged += (_, _) => { _cfg.GameLanguage = _language.SelectedIndex > 0 ? GameLanguage.All[_language.SelectedIndex - 1].Code : ""; SaveSoon(); };
        _addLanguage = Button("Open Windows language settings", () => Shell("ms-settings:regionlanguage")); _addLanguage.HorizontalAlignment = HorizontalAlignment.Left;
        p.Children.Add(_language); p.Children.Add(_languageInfo); p.Children.Add(_addLanguage);
        p.Children.Add(Slide("Screenshots per second", 5, 60, 1, _cfg.CaptureFps, v => $"{v:0}", v => _cfg.CaptureFps = (int)v, out _));
        var titles = new TextBox { Text = string.Join("; ", _cfg.WindowTitles), Margin = new(0, 2, 0, 0) };
        AutomationProperties.SetName(titles, "Game window title");
        titles.LostFocus += (_, _) =>
        {
            var t = titles.Text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            _cfg.WindowTitles = t.Length > 0 ? t : new Config().WindowTitles;
            titles.Text = string.Join("; ", _cfg.WindowTitles); SaveSoon();
        };
        p.Children.Add(new TextBlock { Text = "Game window title", Margin = new(0, 8, 0, 2) }); p.Children.Add(titles);
        p.Children.Add(Hint("Separate several titles with a semicolon. Leave empty for the default."));

        p.Children.Add(Head("Keyboard shortcuts"));
        p.Children.Add(Check("Use keyboard shortcuts", _cfg.Hotkeys, v => _cfg.Hotkeys = v));
        p.Children.Add(Hint("Ctrl+Alt+M  move the overlay\nCtrl+Alt+H  show or hide the overlay\nCtrl+Alt+Q  close the app"));

        p.Children.Add(Head("Updates"));
        p.Children.Add(Check("Check for a new version when the app starts", _cfg.CheckForUpdates, v => _cfg.CheckForUpdates = v));
        p.Children.Add(Hint($"This is version {Updater.Current}. New versions come from GitHub and are only installed when you click Update now."));
        var check = Button("Check now", CheckForUpdates); check.HorizontalAlignment = HorizontalAlignment.Left;
        p.Children.Add(check); p.Children.Add(_updateInfo);
        return new ScrollViewer { Content = p, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    void ShowLanguage()
    {
        var l = _live.Language;
        _languageInfo.Text = (_cfg.GameLanguage == "" ? $"The game is set to {l.Name}. " : "")
            + (_live.Unreadable ? $"Windows cannot read {l.Name} yet. Add it as a language in the Windows settings, then restart this app. Your Windows can stay in its own language."
            : l.Code == "TH" ? "Windows cannot read Thai, so only bosses with an English name are recognized."
            : l != GameLanguage.English ? "Bosses are shown with their English names." : "");
        _languageInfo.Visibility = _languageInfo.Text != "" ? Visibility.Visible : Visibility.Collapsed;
        _addLanguage.Visibility = _live.Unreadable ? Visibility.Visible : Visibility.Collapsed;
    }

    void Refresh()
    {
        if (_detailsDue && Mouse.LeftButton == MouseButtonState.Released) ShowDetails();
        if (_clock.Elapsed.TotalSeconds > _saveAt) { _saveAt = double.NaN; _cfg.Save(); }
        if (!IsVisible || WindowState == WindowState.Minimized || _live.Latest is not { } s) return;

        _panel.Update(s, s.Error ?? "");
        ShowLanguage();
        _show.IsChecked = _cfg.ShowOverlay;
        bool game = _cfg.InGameLook;
        _previewBox.Visibility = _fixedHint.Visibility = game ? Visibility.Visible : Visibility.Collapsed;
        if (game) { _preview.Update(s, _cfg.Look == OverlayLook.GameGraph); _previewHint.Text = s.State == FightState.Idle ? "Overlay in game, with example numbers" : "Overlay in game"; if (!GameFont.Found) _previewHint.Text += ". Genshin's own font was not found, so a similar one is used."; }
        void Enable(UIElement e, bool on) { e.IsEnabled = on; if (e is Grid) e.Opacity = on ? 1 : 0.4; }   // the theme does not grey out sliders
        foreach (var e in _forPanel) Enable(e, !game);
        foreach (var e in _forGame) Enable(e, game);
        foreach (var b in _move) { b.Content = _overlay.Moving ? "Done moving" : "Move overlay"; b.IsEnabled = !game && (s.GameFound || _overlay.Moving); }
        (_status.Text, _status.Foreground) =
            !s.GameFound ? ("Waiting for Genshin Impact. Run it in borderless or windowed mode.", DpsPanel.Gold) :
            _overlay.Moving ? ("Drag the overlay in the game, then click Done moving.", DpsPanel.Gold) :
            _overlay.InTheWayOf != "" ? ($"The overlay is in the way of: {_overlay.InTheWayOf}. Please move it.", DpsPanel.Red) :
            !s.Reading ? ("Paused: something is in front of the boss HP bar.", DpsPanel.Gold) :
            ("Reading the game.", DpsPanel.Green);

        if (_live.Db is { } db && (db != _listed || _live.Others.Count != _listedOthers)) ListBosses(db);
        var changed = File.GetLastWriteTimeUtc(RunLog.CsvFile);
        if (changed != _runsRead) { _runsRead = changed; ReadRuns(); }
    }

    void ReadRuns()
    {
        var rows = new List<Run>();
        try
        {
            using var f = new StreamReader(new FileStream(RunLog.CsvFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), Encoding.UTF8);
            f.ReadLine();
            while (f.ReadLine() is string line)
            {
                var c = line.Split(';');
                if (c.Length >= 8) rows.Add(new(c[0], c[0].Length >= 16 ? c[0][5..16] : c[0], c[1], c[2], c[3], c[4] + " s", c[5] + " %", c[7], c[6]));
            }
        }
        catch (IOException) { }   // not there yet, or being written: the next change is picked up again
        rows.Reverse();
        var picked = (_runs.SelectedItem as Run)?.Id;
        _runs.ItemsSource = rows;
        _runs.SelectedItem = rows.FirstOrDefault(r => r.Id == picked);   // stays open when a new run is added
        _clear.IsEnabled = rows.Count > 0;
        AskClear(false);
        _noRuns.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _runs.Visibility = rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        Table.Resize(_runs);
    }

    void ListBosses(BossDb db)
    {
        string? keep = Picked?.Key;
        _listed = db; _listedOthers = _live.Others.Count;
        var list = db.Bosses.OrderByDescending(b => b.Level).ThenBy(b => b.Name).Concat(_live.Others.OrderBy(b => b.Name).ThenBy(b => b.Level)).ToList();
        _boss.ItemsSource = list.Select(b => $"{b.Name}  Lv. {b.Level}").ToList();
        _boss.Tag = list;
        _boss.SelectedIndex = Math.Max(0, list.FindIndex(b => b.Key == keep));
        ShowHp();
    }

    Boss? Picked => _boss.Tag is List<Boss> l && _boss.SelectedIndex >= 0 && _boss.SelectedIndex < l.Count ? l[_boss.SelectedIndex] : null;

    void ShowHp()
    {
        if (Picked is not { } b || _listed == null) return;
        if (b.Other)
        {
            b = _live.Others.FirstOrDefault(o => o.Key == b.Key) ?? b;   // may have been measured since
            _hp.Text = b.MaxHp > 0 ? Num.Int(b.MaxHp) : "";
            _hpInfo.Text = _cfg.HpOverrides.ContainsKey(b.Key) ? "Using your value." : b.MaxHp == 0 ? "Not known yet." :
                b.Approx ? "Not certain yet. It is checked against your damage numbers during a fight." :
                b.Unconfirmed ? "From the game data." : "From the game data, confirmed by your damage numbers.";
            return;
        }
        double std = _listed.DefaultHp(b);
        _hp.Text = b.MaxHp > 0 ? Num.Int(b.MaxHp) : "";
        _hpInfo.Text = b.MaxHp != std ? "Using your value." + (std > 0 ? $" The default is {Num.Int(std)}." : "") :
            std > 0 ? "Using the default value." : "Not known for Menacing this season, so DPS is shown in % of boss HP. Enter the max HP here to see numbers.";
    }

    /// <param name="text">The new max HP, or null to go back to the default.</param>
    void SaveHp(string? text)
    {
        if (Picked is not { } b) return;
        // The capture thread reads the old dictionary, so replace it instead of changing it.
        var all = new Dictionary<string, double>(_cfg.HpOverrides);
        if (text == null) all.Remove(b.Key);
        else
        {
            string digits = new(text.Where(c => !char.IsWhiteSpace(c)).ToArray());
            if (!double.TryParse(digits.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double hp) || hp < 1)
            { _hpInfo.Text = "Enter a number, for example 20 201 856."; return; }
            all[b.Key] = Math.Round(hp);
        }
        _cfg.HpOverrides = all; _cfg.Save();
        _live.ReloadBosses();
    }

    void SaveSoon() => _saveAt = _clock.Elapsed.TotalSeconds + 0.7;   // sliders change many times per second

    static void Shell(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or FileNotFoundException) { MessageBox.Show(e.Message, "GI Boss DPS Overlay"); }
    }

    static TextBlock Head(string t) => new() { Text = t, FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new(0, 16, 0, 6) };
    static TextBlock Hint(string t) => new() { Text = t, FontSize = 12, Foreground = DpsPanel.Dim, TextWrapping = TextWrapping.Wrap, Margin = new(0, 2, 0, 6) };

    CheckBox Check(string text, bool on, Action<bool> set)
    {
        var c = new CheckBox { Content = text, IsChecked = on };
        OnToggle(c, v => { set(v); _overlay.ApplySettings(); SaveSoon(); });
        return c;
    }

    // Not Click: screen readers toggle a checkbox without clicking it.
    static void OnToggle(CheckBox c, Action<bool> set)
    {
        c.Checked += (_, _) => set(true);
        c.Unchecked += (_, _) => set(false);
    }

    UIElement Slide(string text, double min, double max, double step, double value, Func<double, string> show, Action<double> set, out Slider slider)
    {
        var g = new Grid { Margin = new(0, 2, 0, 2) };
        foreach (var w in new[] { new GridLength(150), new GridLength(1, GridUnitType.Star), new GridLength(52) }) g.ColumnDefinitions.Add(new() { Width = w });
        var label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
        var s = new Slider { Minimum = min, Maximum = max, TickFrequency = step, SmallChange = step, LargeChange = step * 5, IsSnapToTickEnabled = true, Value = value, VerticalAlignment = VerticalAlignment.Center };
        var v = new TextBlock { Text = show(value), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        AutomationProperties.SetName(s, text);
        slider = s;
        s.ValueChanged += (_, e) => { double r = Math.Round(e.NewValue, 3); set(r); v.Text = show(r); SaveSoon(); };
        Grid.SetColumn(s, 1); Grid.SetColumn(v, 2);
        g.Children.Add(label); g.Children.Add(s); g.Children.Add(v);
        return g;
    }
}
