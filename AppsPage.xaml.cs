using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace LiteEmu;

public partial class AppsPage : UserControl
{
    List<(string Serial, string State)> devs = new();
    List<string> allPkgs = new();

    public AppsPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await RefreshDevices();
    }

    async Task RefreshDevices()
    {
        devs = await Adb.Devices();
        DevList.ItemsSource = devs.Select(d => d.Serial + "    [" + d.State + "]").ToList();
        var idx = devs.FindIndex(d => d.Serial == Adb.Serial);
        if (idx < 0 && devs.Count > 0) idx = 0;
        if (idx >= 0) DevList.SelectedIndex = idx;
        else Adb.Serial = "";
    }

    void Dev_Changed(object sender, SelectionChangedEventArgs e)
    {
        var i = DevList.SelectedIndex;
        if (i >= 0 && i < devs.Count) Adb.Serial = devs[i].Serial;
    }

    async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        await RefreshDevices();
        await LoadApps();
    }

    async void Connect_Click(object sender, RoutedEventArgs e)
    {
        if (Vm.Running.Count == 0) { Log.Write("No emulator is running."); return; }
        foreach (var rv in Vm.Running.Values.ToList())
            Log.Write(await Adb.Run("connect 127.0.0.1:" + rv.Inst.AdbPort, 10000));
        await RefreshDevices();
    }

    async void ConnectIp_Click(object sender, RoutedEventArgs e)
    {
        Log.Write(await Adb.Run("connect " + IpBox.Text.Trim(), 10000));
        await RefreshDevices();
    }

    async void Disc_Click(object sender, RoutedEventArgs e)
    {
        Log.Write(await Adb.Run("disconnect", 10000));
        await RefreshDevices();
    }

    async void Key_Click(object sender, RoutedEventArgs e)
    {
        var s = Adb.Need();
        if (s == "" || sender is not Button b) return;
        await Adb.Run($"-s {s} shell input keyevent {b.Tag}", 10000);
    }

    async void Shot_Click(object sender, RoutedEventArgs e)
    {
        var s = Adb.Need();
        if (s == "") return;
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "LiteEmu");
        Directory.CreateDirectory(dir);
        var f = Path.Combine(dir, DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png");
        await Adb.Run($"-s {s} shell screencap -p /sdcard/liteemu.png");
        await Adb.Run($"-s {s} pull /sdcard/liteemu.png \"{f}\"");
        if (File.Exists(f))
        {
            Log.Write("Screenshot saved: " + f);
            try { Process.Start("explorer.exe", $"/select,\"{f}\""); } catch { }
        }
        else Log.Write("Screenshot failed.");
    }

    // ----- screen recorder (adb screenrecord, max 3 minutes per video) -----
    Task<string>? recTask;
    string recSerial = "";

    async void Record_Click(object sender, RoutedEventArgs e)
    {
        if (recTask == null)
        {
            var s = Adb.Need();
            if (s == "") return;
            recSerial = s;
            await Adb.Run($"-s {s} shell rm -f /sdcard/liteemu_rec.mp4", 8000);
            recTask = Adb.Run($"-s {s} shell screenrecord --time-limit 180 /sdcard/liteemu_rec.mp4", 200000);
            RecBtn.Content = "⏹  Stop recording";
            Log.Write("Recording started (max 3 minutes). Press Stop recording to save.");
            return;
        }

        RecBtn.IsEnabled = false;
        var task = recTask;
        recTask = null;
        try
        {
            if (!task.IsCompleted)
            {
                // Ctrl+C on the device, so the video file is closed correctly.
                await Adb.Run($"-s {recSerial} shell pkill -INT screenrecord", 8000);
                await Task.WhenAny(task, Task.Delay(10000));
            }
            var output = task.IsCompleted ? task.Result.Trim() : "";

            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "LiteEmu");
            Directory.CreateDirectory(dir);
            var f = Path.Combine(dir, DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".mp4");
            await Adb.Run($"-s {recSerial} pull /sdcard/liteemu_rec.mp4 \"{f}\"", 120000);
            await Adb.Run($"-s {recSerial} shell rm -f /sdcard/liteemu_rec.mp4", 8000);

            if (File.Exists(f) && new FileInfo(f).Length > 0)
            {
                Log.Write("Recording saved: " + f);
                try { Process.Start("explorer.exe", $"/select,\"{f}\""); } catch { }
            }
            else
            {
                try { if (File.Exists(f)) File.Delete(f); } catch { }
                Log.Write("Recording failed." + (output != "" ? " Android said: " + output : ""));
            }
        }
        finally
        {
            RecBtn.Content = "🎥  Record screen";
            RecBtn.IsEnabled = true;
        }
    }

    async void Push_Click(object sender, RoutedEventArgs e)
    {
        var s = Adb.Need();
        if (s == "") return;
        var d = new OpenFileDialog { Multiselect = true };
        if (d.ShowDialog() != true) return;
        foreach (var f in d.FileNames)
        {
            Log.Write("Sending " + Path.GetFileName(f) + " ...");
            Log.Write(await Adb.Run($"-s {s} push \"{f}\" /sdcard/Download/", 300000));
        }
    }

    async void Reboot_Click(object sender, RoutedEventArgs e)
    {
        var s = Adb.Need();
        if (s == "") return;
        Log.Write("Rebooting Android...");
        await Adb.Run($"-s {s} reboot", 10000);
    }

    async void Shell_Click(object sender, RoutedEventArgs e) => await RunShell();

    async void Shell_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) await RunShell();
    }

    async Task RunShell()
    {
        var s = Adb.Need();
        if (s == "" || string.IsNullOrWhiteSpace(ShellBox.Text)) return;
        Log.Write("$ " + ShellBox.Text);
        Log.Write(await Adb.Run($"-s {s} shell {ShellBox.Text}", 30000));
    }

    // ----- APK install -----
    async Task InstallFiles(IEnumerable<string> files)
    {
        var s = Adb.Need();
        if (s == "") return;
        foreach (var f in files.Where(f => f.EndsWith(".apk", StringComparison.OrdinalIgnoreCase)))
        {
            var name = Path.GetFileName(f);
            Log.Write("Installing " + name + " ...");
            var o = await Adb.Run($"-s {s} install -r \"{f}\"", 300000);
            Log.Write(o.Contains("Success") ? "✔ Installed " + name : "✖ " + o);
        }
        await LoadApps();
    }

    async void Install_Click(object sender, RoutedEventArgs e)
    {
        var d = new OpenFileDialog { Filter = "APK files|*.apk", Multiselect = true };
        if (d.ShowDialog() == true) await InstallFiles(d.FileNames);
    }

    async void Page_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files) await InstallFiles(files);
    }

    // ----- installed apps -----
    async Task LoadApps()
    {
        var s = Adb.CurrentSerial();
        if (s == "") return;
        var o = await Adb.Run($"-s {s} shell pm list packages -3", 20000);
        allPkgs = o.Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.StartsWith("package:"))
            .Select(l => l.Substring(8))
            .OrderBy(x => x)
            .ToList();
        ApplyFilter();
    }

    void ApplyFilter()
    {
        if (AppList == null || FilterBox == null) return;
        var f = FilterBox.Text.Trim().ToLower();
        AppList.ItemsSource = allPkgs.Where(p => f == "" || p.ToLower().Contains(f)).ToList();
    }

    void Filter_Changed(object sender, TextChangedEventArgs e) => ApplyFilter();
    async void LoadApps_Click(object sender, RoutedEventArgs e) => await LoadApps();

    string? Pkg()
    {
        if (AppList.SelectedItem is string p) return p;
        Log.Write("Select an app in the list first.");
        return null;
    }

    async void Launch_Click(object sender, RoutedEventArgs e)
    {
        var s = Adb.Need(); var p = Pkg();
        if (s == "" || p == null) return;
        await Adb.Run($"-s {s} shell monkey -p {p} -c android.intent.category.LAUNCHER 1", 15000);
    }

    async void Clear_Click(object sender, RoutedEventArgs e)
    {
        var s = Adb.Need(); var p = Pkg();
        if (s == "" || p == null) return;
        Log.Write(await Adb.Run($"-s {s} shell pm clear {p}", 15000));
    }

    async void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        var s = Adb.Need(); var p = Pkg();
        if (s == "" || p == null) return;
        if (MessageBox.Show("Uninstall " + p + "?", "Uninstall", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        Log.Write(await Adb.Run($"-s {s} uninstall {p}", 60000));
        await LoadApps();
    }
}
