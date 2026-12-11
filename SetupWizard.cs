using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace LiteEmu;

/// <summary>BlueStacks-style first-run installer: one click downloads and prepares everything.</summary>
public sealed class SetupWizard : Window
{
    static SolidColorBrush B(byte r, byte g, byte b) => new(Color.FromRgb(r, g, b));
    static readonly Brush Muted = B(139, 147, 163), Accent = B(79, 140, 255), Good = B(74, 222, 128), Bad = B(248, 113, 113), Card = B(28, 31, 38);

    readonly ContentControl stage = new();
    readonly List<ProvisionStep> steps = Provisioner.Plan();
    readonly Dictionary<string, (TextBlock icon, TextBlock note, ProgressBar bar)> rows = new();
    ProgressBar overall = new();
    TextBlock overallText = new();
    Button primary = new(), secondary = new();
    CancellationTokenSource? cts;
    bool running;

    public SetupWizard()
    {
        Title = "LiteEmu Setup";
        Width = 760; Height = 640; MinWidth = 680; MinHeight = 600;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = B(20, 22, 27); Foreground = B(232, 234, 240);
        FontFamily = new FontFamily("Segoe UI");
        Content = stage;
        ShowWelcome();
        Closing += (_, _) => cts?.Cancel();
    }

    static Border Hero(string title, string sub)
    {
        var g = new LinearGradientBrush(Color.FromRgb(35, 70, 150), Color.FromRgb(20, 22, 27), 90);
        var sp = new StackPanel { Margin = new Thickness(36, 34, 36, 26) };
        var logo = new Border
        {
            Width = 54, Height = 54, CornerRadius = new CornerRadius(16), Background = Accent,
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 16),
            Child = new TextBlock { Text = "L", FontSize = 32, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
        sp.Children.Add(logo);
        sp.Children.Add(new TextBlock { Text = title, FontSize = 28, FontWeight = FontWeights.Bold });
        sp.Children.Add(new TextBlock { Text = sub, FontSize = 13, Foreground = B(190, 200, 220), Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap });
        return new Border { Background = g, Child = sp };
    }

    Button Btn(string text, bool accent, RoutedEventHandler click)
    {
        var b = new Button { Content = text, MinWidth = 130, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(18, 11, 18, 11) };
        if (accent) b.Style = (Style)Application.Current.FindResource("Accent");
        b.Click += click;
        return b;
    }

    Grid Frame(UIElement hero, UIElement body, out StackPanel footer)
    {
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Children.Add(hero);
        Grid.SetRow(body, 1); grid.Children.Add(body);
        footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(36, 8, 36, 26) };
        Grid.SetRow(footer, 2); grid.Children.Add(footer);
        return grid;
    }

    void ShowWelcome()
    {
        var body = new StackPanel { Margin = new Thickness(36, 22, 36, 0) };
        body.Children.Add(new TextBlock { Text = "What gets installed", FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) });
        foreach (var s in steps)
        {
            var row = new Border { Background = Card, CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 0, 8) };
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = s.Title, FontWeight = FontWeights.SemiBold });
            sp.Children.Add(new TextBlock { Text = Provisioner.Need(s.Id) || s.Id == "whpx" ? s.Detail : "Already installed", Foreground = Muted, FontSize = 11, Margin = new Thickness(0, 2, 0, 0) });
            row.Child = sp; body.Children.Add(row);
        }
        body.Children.Add(new TextBlock { Text = "Needs an internet connection and about 1.5 GB of free space. Android itself still has to be installed once inside the virtual machine.", Foreground = Muted, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });

        stage.Content = Frame(Hero("Welcome to LiteEmu", "Set up your Android gaming engine in one click."), body, out var footer);
        var adv = Btn("Choose files myself", false, (_, _) => { new ManualSetup { Owner = this }.ShowDialog(); });
        var skip = Btn("Skip for now", false, (_, _) => { Config.Current.SetupCompleted = true; Config.Save(); DialogResult = false; Close(); });
        primary = Btn("Install now", true, async (_, _) => await StartInstall());
        footer.Children.Add(adv); footer.Children.Add(skip); footer.Children.Add(primary);
    }

    async Task StartInstall()
    {
        foreach (var s in steps) { s.State = StepState.Waiting; s.Note = ""; }
        var body = new StackPanel { Margin = new Thickness(36, 22, 36, 0) };
        overallText = new TextBlock { Text = "Preparing…", Foreground = Muted, FontSize = 12, Margin = new Thickness(0, 0, 0, 6) };
        overall = new ProgressBar { Minimum = 0, Maximum = steps.Count, Height = 10, Margin = new Thickness(0, 0, 0, 16) };
        body.Children.Add(overallText); body.Children.Add(overall);
        rows.Clear();
        foreach (var s in steps)
        {
            var icon = new TextBlock { Text = "○", FontSize = 18, Foreground = Muted, Width = 30, VerticalAlignment = VerticalAlignment.Top };
            var note = new TextBlock { Text = s.Detail, Foreground = Muted, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
            var bar = new ProgressBar { Height = 4, Margin = new Thickness(0, 7, 0, 0), Visibility = Visibility.Collapsed, Maximum = 1 };
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = s.Title, FontWeight = FontWeights.SemiBold });
            text.Children.Add(note); text.Children.Add(bar);
            var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition());
            g.Children.Add(icon); Grid.SetColumn(text, 1); g.Children.Add(text);
            body.Children.Add(new Border { Background = Card, CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 11, 14, 11), Margin = new Thickness(0, 0, 0, 8), Child = g });
            rows[s.Id] = (icon, note, bar);
        }
        stage.Content = Frame(Hero("Setting things up", "Keep this window open. You can leave it running while it downloads."), new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, out var footer);
        secondary = Btn("Cancel", false, (_, _) => cts?.Cancel());
        footer.Children.Add(secondary);

        cts = new CancellationTokenSource(); running = true;
        try { await Provisioner.RunAsync(steps, OnProgress, cts.Token); }
        catch (OperationCanceledException) { }
        running = false;
        ShowResult();
    }

    void OnProgress(ProvisionStep s, double frac, string text)
    {
        if (!rows.TryGetValue(s.Id, out var r)) return;
        r.note.Text = string.IsNullOrWhiteSpace(text) ? s.Detail : text;
        (r.icon.Text, r.icon.Foreground) = s.State switch
        {
            StepState.Running => ("◔", Accent),
            StepState.Done => ("✔", Good),
            StepState.Skipped => ("✔", Good),
            StepState.Failed => ("✖", Bad),
            _ => ("○", Muted)
        };
        r.bar.Visibility = s.State == StepState.Running ? Visibility.Visible : Visibility.Collapsed;
        r.bar.IsIndeterminate = frac < 0;
        if (frac >= 0) r.bar.Value = frac;
        var done = steps.Count(x => x.State is StepState.Done or StepState.Skipped or StepState.Failed);
        overall.Value = done + (s.State == StepState.Running && frac > 0 ? frac : 0);
        overallText.Text = $"Step {Math.Min(done + 1, steps.Count)} of {steps.Count}  ·  {s.Title}";
    }

    void ShowResult()
    {
        var failed = steps.Where(s => s.State == StepState.Failed).ToList();
        var body = new StackPanel { Margin = new Thickness(36, 24, 36, 0) };
        if (failed.Count == 0)
        {
            body.Children.Add(new TextBlock { Text = "✔  Everything is ready", FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Good, Margin = new Thickness(0, 0, 0, 10) });
            body.Children.Add(new TextBlock { Text = "Next: open Instances and press “Install Android”. The Android installer runs once inside LiteEmu. Choose “Auto installation” and let it finish.", TextWrapping = TextWrapping.Wrap, Foreground = Muted, LineHeight = 20 });
        }
        else
        {
            body.Children.Add(new TextBlock { Text = "Some parts did not finish", FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Bad, Margin = new Thickness(0, 0, 0, 10) });
            foreach (var f in failed)
                body.Children.Add(new TextBlock { Text = $"✖  {f.Title}: {(string.IsNullOrWhiteSpace(f.Note) ? "failed (see log)" : f.Note)}", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
            body.Children.Add(new TextBlock { Text = "Press Retry. Finished steps are skipped. The log is at %AppData%\\LiteEmu\\liteemu.log.", Foreground = Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) });
        }
        var hero = Hero(failed.Count == 0 ? "You're all set" : "Almost there", failed.Count == 0 ? "LiteEmu is ready to use." : "Fix the items below and retry.");
        stage.Content = Frame(hero, body, out var footer);
        if (failed.Count > 0)
        {
            footer.Children.Add(Btn("Continue anyway", false, (_, _) => Finish(true)));
            footer.Children.Add(Btn("Retry", true, async (_, _) => await StartInstall()));
        }
        else footer.Children.Add(Btn("Open LiteEmu", true, (_, _) => Finish(true)));
    }

    void Finish(bool ok)
    {
        Tools.AutoDetect();
        Config.Current.SetupCompleted = true; Config.Save();
        DialogResult = ok; Close();
    }
}
