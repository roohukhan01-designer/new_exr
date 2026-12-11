using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

namespace LiteEmu;

public partial class MainWindow : Window
{
    readonly Dictionary<string, UserControl> pages = new();
    bool closingDone;
    bool fullScreen;

    public MainWindow()
    {
        InitializeComponent();
        Log.Line += s => Dispatcher.InvokeAsync(() =>
        {
            LogBox.AppendText(s + "\n");
            LogBox.ScrollToEnd();
        });
        Config.Load();
        Tools.AutoDetect();
        Profiles.Ensure();
        Profiles.StartAuto();
        Closing += MainWindow_Closing;
        Go("home");
        Log.Write("LiteEmu is ready.");
        foreach (var p in Tools.Problems()) Log.Write("! " + p);
    }

    void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.F11) return;
        fullScreen = !fullScreen;
        WindowStyle = fullScreen ? WindowStyle.None : WindowStyle.SingleBorderWindow;
        WindowState = fullScreen ? WindowState.Maximized : WindowState.Normal;
        e.Handled = true;
    }

    void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (Host == null) return;
        if (sender is RadioButton rb && rb.Tag is string key) Go(key);
    }

    void Go(string key)
    {
        if (!pages.TryGetValue(key, out var page))
        {
            switch (key)
            {
                case "home": page = new HomePage(); break;
                case "emulator": page = new EmulatorPage(); break;
                case "apps": page = new AppsPage(); break;
                case "keys": page = new KeymapPage(); break;
                case "perf": page = new PerfPage(); break;
                default: page = new SettingsPage(); break;
            }
            pages[key] = page;
        }
        Host.Content = page;
    }

    async void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        if (closingDone || Vm.Running.Count == 0) return;
        e.Cancel = true;
        var r = MessageBox.Show("An emulator is still running.\nStop it and close LiteEmu?",
            "LiteEmu", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (r != MessageBoxResult.Yes) return;
        await Vm.StopAll();
        closingDone = true;
        Close();
    }
}
