using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace StygianDps;

/// <summary>Chart and rotations of the attempt picked on the Runs tab.</summary>
sealed class RunDetails : Border
{
    sealed record Row(string Number, string Time, string Length, string Damage, string Dealt, string Dps, string Compared);

    const double Shortest = 1, Longest = 600;

    readonly TextBlock _note = new() { FontSize = 12, Foreground = DpsPanel.Dim, TextWrapping = TextWrapping.Wrap, Margin = new(0, 6, 0, 0) };
    readonly StackPanel _windows = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    readonly RunChart _chart = new();
    readonly ListView _list = new() { SelectionMode = SelectionMode.Single };

    /// <param name="save">Called when a setting has changed.</param>
    /// <param name="close">Called when the user closes the details.</param>
    public RunDetails(Config cfg, Action save, Action close)
    {
        AutomationProperties.SetName(_chart, "DPS chart"); AutomationProperties.SetName(_list, "Rotations");
        _chart.Window = cfg.ChartSeconds;
        void Use(double s) { _chart.Window = s; if (s == cfg.ChartSeconds) return; cfg.ChartSeconds = s; save(); }
        RadioButton Choice(object content, bool on, Func<double> seconds)
        {
            var b = new RadioButton { Content = content, IsChecked = on, Margin = new(0, 0, 12, 0), MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
            b.Checked += (_, _) => Use(seconds());
            _windows.Children.Add(b);
            return b;
        }
        foreach (double s in RunChart.Windows) Choice($"Last {RunChart.Seconds(s)} s", s == cfg.ChartSeconds, () => s);

        bool own = !RunChart.Windows.Contains(cfg.ChartSeconds);
        double typed = own ? cfg.ChartSeconds : 15;
        var box = new TextBox { Text = RunChart.Seconds(typed), Width = 52, MinWidth = 0, Margin = new(5, 0, 5, 0), ToolTip = $"{Shortest} to {Longest} seconds", VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(box, "Seconds");
        var last = Choice("Last", own, () => typed); last.Margin = new(0); AutomationProperties.SetName(last, "Last, your own number of seconds");
        _windows.Children.Add(box); _windows.Children.Add(new TextBlock { Text = "s", VerticalAlignment = VerticalAlignment.Center });
        // The theme's button for clearing the text would cover all of it.
        box.GotKeyboardFocus += (_, _) => { if (Find<Button>(box) is { } clear) clear.Visibility = Visibility.Collapsed; last.IsChecked = true; };
        box.TextChanged += (_, _) =>
        {
            if (RunLog.Number(box.Text) is not (>= Shortest and <= Longest and double s)) return;
            typed = s;
            if (last.IsChecked == true) Use(s); else last.IsChecked = true;
        };
        box.LostKeyboardFocus += (_, _) => box.Text = RunChart.Seconds(typed);   // drops what could not be used
        var x = new Button { Content = "Close" }; x.Click += (_, _) => close();
        var head = new DockPanel { Margin = new(0, 0, 0, 8) }; DockPanel.SetDock(x, Dock.Right); head.Children.Add(x); head.Children.Add(_windows);
        Table.Columns(_list, ("Rotation", "Number"), ("Time", "Time"), ("Length", "Length"), ("DPS", "Dps"), ("vs. whole fight", "Compared"), ("Damage", "Damage"), ("Dealt", "Dealt"));
        _list.ItemContainerStyle = Table.LowRows();
        _list.SelectionChanged += (_, _) => _chart.Selected = _list.SelectedIndex;
        var all = new DockPanel(); DockPanel.SetDock(_note, Dock.Bottom); all.Children.Add(_note);
        foreach (var e in new UIElement[] { head, _chart }) { DockPanel.SetDock(e, Dock.Top); all.Children.Add(e); }
        all.Children.Add(_list);
        // A card of its own, so that it does not blend in with the list of runs above.
        Child = all; Margin = new(0, 12, 0, 0); Padding = new(12, 10, 12, 8); CornerRadius = new(8); BorderThickness = new(1);
        Background = new SolidColorBrush(Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF)); BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));
    }

    /// <summary>Takes only the height it needs and leaves the rest to the list of runs. In a small window, the chart shrinks.</summary>
    /// <param name="total">Height for both.</param>
    public void Fit(double total)
    {
        MaxHeight = Math.Max(205, total - 130 - Margin.Top);
        _chart.Height = Math.Clamp(MaxHeight - 215, 110, 186);
    }

    static T? Find<T>(DependencyObject parent) where T : DependencyObject =>
        Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(parent)).Select(i => VisualTreeHelper.GetChild(parent, i)).Select(c => c as T ?? Find<T>(c)).FirstOrDefault(c => c != null);

    /// <param name="hp">Max HP as in runs.csv: empty if not known, with ~ if not certain.</param>
    public void Show(Timeline? run, string hp)
    {
        _windows.Visibility = _chart.Visibility = run != null ? Visibility.Visible : Visibility.Collapsed;
        _list.Visibility = Visibility.Collapsed;
        if (run == null) { _note.Text = "There is no chart for this run, because its details were not saved."; return; }

        bool approx = hp.StartsWith('~');
        double max = RunLog.Number(hp.TrimStart('~')) ?? 0, whole = run.AverageRate;
        var r = Rotations.Find(run);
        _chart.Show(run, r, max, approx);
        string drawn = "Dashed line: average of the whole fight. ";
        if (!r.Found) { _note.Text = drawn + "No clear rotations were found in this fight."; return; }

        _note.Text = drawn + (r.Length is double l ? $"Typical rotation: {Num.Dec(l)} s. " : "") +
            (r.FromSwaps ? "Rotations are estimated from character swaps and DPS drops." : "Rotations are only a guess from DPS drops, because the character swaps could not be read.");
        _list.ItemsSource = r.All.Select((a, i) =>
        {
            double dealt = run.Dealt(a.From, a.To), rate = dealt / Math.Max(1, a.To - a.From), more = whole > 0 ? rate / whole - 1 : 0;
            return new Row($"{i + 1}", $"{Num.Dec(a.From)} – {Num.Dec(a.To)} s", Num.Dec(a.To - a.From) + " s", max > 0 ? (approx ? "~" : "") + Num.Int(dealt * max) : "–", Num.Dec(dealt * 100) + " %", RunChart.Dps(rate, max, approx), (more < 0 ? "−" : "+") + Num.Dec(Math.Abs(more) * 100, 0) + " %");
        }).ToList();
        _list.Visibility = Visibility.Visible;
        Table.Resize(_list);
    }
}
