using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace GiBossDps;

/// <summary>The line at the top of the app window that offers a new version. Hidden while there is none.</summary>
sealed class UpdateBar : Border
{
    readonly TextBlock _text = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    readonly Button _update = new() { Content = "Update now", Margin = new(8, 0, 0, 0) };
    readonly Button _news = new() { Content = "What's new", Margin = new(8, 0, 0, 0) };
    readonly Button _later = new() { Content = "Later", Margin = new(8, 0, 0, 0) };
    readonly ProgressBar _bar = new() { Height = 6, Margin = new(0, 6, 4, 0), Visibility = Visibility.Collapsed };
    readonly Action _close;
    Updater.Release? _release;

    /// <param name="open">Opens a web page.</param>
    /// <param name="close">Closes the app, so that the new version can start.</param>
    public UpdateBar(Action<string> open, Action close)
    {
        _close = close;
        Visibility = Visibility.Collapsed;
        Background = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xCE, 0x8C)); CornerRadius = new(6); Padding = new(12, 8, 8, 8); Margin = new(12, 12, 12, 0);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var b in new[] { _update, _news, _later }) buttons.Children.Add(b);
        var row = new DockPanel(); DockPanel.SetDock(buttons, Dock.Right); row.Children.Add(buttons);
        System.Windows.Automation.AutomationProperties.SetName(_bar, "Download progress");
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; left.Children.Add(_text); left.Children.Add(_bar); row.Children.Add(left);
        Child = row;
        _update.Click += async (_, _) => await Install();
        _news.Click += (_, _) => open(Updater.Page);
        _later.Click += (_, _) => Visibility = Visibility.Collapsed;
    }

    /// <returns>What came out of it, for the Settings tab.</returns>
    public async Task<string> Check()
    {
        if (!Updater.Possible) return "This build can't update itself.";
        if (!_update.IsEnabled) return "Downloading the new version.";
        try { _release = await Updater.Check(); }
        catch (Exception) { return "Could not check for updates. Is there an internet connection?"; }   // never a reason to disturb anyone
        if (_release == null) return "This is the newest version.";
        _text.Text = $"Version {_release.Version} is available.";
        Visibility = Visibility.Visible;
        return _text.Text;
    }

    async Task Install()
    {
        _update.IsEnabled = _later.IsEnabled = false;
        try
        {
            _bar.Maximum = _release!.Size; _bar.Visibility = Visibility.Visible;
            Show(0);
            await Updater.Install(_release, new Progress<long>(Show));
            _close();
        }
        catch (Exception e)
        {
            _text.Text = $"The update did not work: {e.Message} You can get it from \"What's new\" instead.";
            _update.IsEnabled = _later.IsEnabled = true;
            _bar.Visibility = Visibility.Collapsed;
        }

        void Show(long bytes)
        {
            if (_update.IsEnabled) return;   // a late report, after an error message
            _bar.Value = bytes;
            _text.Text = $"Downloading version {_release!.Version}: {Mb(bytes)} of {Mb(_release.Size)} MB";
        }
        static string Mb(long bytes) => Num.Dec(bytes / 1048576.0);   // as Windows and GitHub count them
    }
}
