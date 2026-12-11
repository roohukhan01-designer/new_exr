using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace LiteEmu;

public sealed class ManualSetup : Window
{
    readonly TextBox qemu = new();
    readonly TextBox image = new();
    readonly TextBox adb = new();
    readonly TextBox iso = new();
    readonly TextBlock status = new();

    public ManualSetup()
    {
        Title = "Choose files manually";
        Width = 720;
        Height = 610;
        MinWidth = 620;
        MinHeight = 540;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.FromRgb(20, 22, 27));
        Foreground = Brushes.White;
        ResizeMode = ResizeMode.CanResize;

        var root = new Grid { Margin = new Thickness(28) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Content = root;

        var heading = new StackPanel { Margin = new Thickness(0, 0, 0, 18) };
        heading.Children.Add(new TextBlock { Text = "Choose files manually", FontSize = 27, FontWeight = FontWeights.SemiBold });
        heading.Children.Add(new TextBlock
        {
            Text = "Let's check the Android engine files before you start.",
            Foreground = new SolidColorBrush(Color.FromRgb(150, 160, 176)),
            Margin = new Thickness(0, 6, 0, 0), FontSize = 13
        });
        root.Children.Add(heading);

        var body = new StackPanel();
        Grid.SetRow(body, 1);
        root.Children.Add(body);

        AddPath(body, "QEMU emulator  ·  qemu-system-x86_64.exe", qemu, "exe");
        AddPath(body, "Virtual disk tool  ·  qemu-img.exe", image, "exe");
        AddPath(body, "Android Debug Bridge  ·  adb.exe", adb, "exe");
        AddPath(body, "Android installation image  ·  .iso (needed only for first install)", iso, "iso");

        status.Text = "You can continue without an ISO and add it later in Settings.";
        status.TextWrapping = TextWrapping.Wrap;
        status.Foreground = new SolidColorBrush(Color.FromRgb(150, 160, 176));
        status.Margin = new Thickness(0, 12, 0, 0);
        body.Children.Add(status);

        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);
        var detect = MakeButton("Auto-detect", false);
        detect.Click += (_, _) => Detect();
        footer.Children.Add(detect);
        var later = MakeButton("Set up later", false);
        later.Margin = new Thickness(8, 0, 0, 0);
        later.Click += (_, _) => CompleteLater();
        footer.Children.Add(later);
        var save = MakeButton("Save and continue", true);
        save.Margin = new Thickness(8, 0, 0, 0);
        save.Click += (_, _) => SaveAndClose();
        footer.Children.Add(save);

        qemu.Text = Config.Current.QemuPath;
        image.Text = Config.Current.QemuImgPath;
        adb.Text = Config.Current.AdbPath;
        iso.Text = Config.Current.IsoPath;
        Detect();
    }

    static Button MakeButton(string text, bool accent) => new()
    {
        Content = text, Padding = new Thickness(16, 10, 16, 10), MinWidth = 112,
        Background = new SolidColorBrush(accent ? Color.FromRgb(79, 140, 255) : Color.FromRgb(37, 42, 52)),
        Foreground = Brushes.White, BorderThickness = new Thickness(0), Cursor = System.Windows.Input.Cursors.Hand
    };

    static void AddPath(Panel parent, string label, TextBox box, string kind)
    {
        var group = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        group.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(190, 198, 211)), Margin = new Thickness(0, 0, 0, 5) });
        var row = new DockPanel();
        var browse = MakeButton("Browse", false);
        browse.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(browse, Dock.Right);
        browse.Click += (_, _) =>
        {
            var dialog = new OpenFileDialog { Filter = kind == "iso" ? "Android ISO (*.iso)|*.iso|All files (*.*)|*.*" : "Executable (*.exe)|*.exe|All files (*.*)|*.*" };
            if (dialog.ShowDialog() == true) box.Text = dialog.FileName;
        };
        row.Children.Add(browse);
        box.Padding = new Thickness(9, 7, 9, 7);
        box.Background = new SolidColorBrush(Color.FromRgb(14, 16, 20));
        box.Foreground = Brushes.White;
        box.BorderBrush = new SolidColorBrush(Color.FromRgb(55, 62, 75));
        row.Children.Add(box);
        group.Children.Add(row);
        parent.Children.Add(group);
    }

    void Detect()
    {
        Tools.AutoDetect();
        qemu.Text = Config.Current.QemuPath;
        image.Text = Config.Current.QemuImgPath;
        adb.Text = Config.Current.AdbPath;
        iso.Text = Config.Current.IsoPath;
        var missing = new List<string>();
        if (!File.Exists(qemu.Text)) missing.Add("QEMU");
        if (!File.Exists(image.Text)) missing.Add("qemu-img");
        if (!File.Exists(adb.Text)) missing.Add("ADB");
        status.Text = missing.Count == 0
            ? "Core tools found. Choose an Android ISO now or add one later in Settings."
            : "Not found yet: " + string.Join(", ", missing) + ". Browse to existing files or install them later from Settings.";
    }

    void CompleteLater()
    {
        Config.Current.SetupCompleted = true;
        Config.Save();
        DialogResult = false;
        Close();
    }

    void SaveAndClose()
    {
        Config.Current.QemuPath = qemu.Text.Trim();
        Config.Current.QemuImgPath = image.Text.Trim();
        Config.Current.AdbPath = adb.Text.Trim();
        Config.Current.IsoPath = iso.Text.Trim();
        Config.Current.SetupCompleted = true;
        Config.Save();
        DialogResult = true;
        Close();
    }
}
