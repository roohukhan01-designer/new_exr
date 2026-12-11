using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace LiteEmu;

public partial class HomePage : UserControl
{
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    Instance? Cur => List.SelectedItem as Instance;

    public HomePage()
    {
        InitializeComponent();
        if (Config.Current.Instances.Count == 0)
        {
            Config.Current.Instances.Add(MakeInstance("Android 1"));
            Config.Save();
        }
        List.ItemsSource = Config.Current.Instances;
        List.SelectedIndex = 0;
        timer.Tick += (_, _) => RefreshStatus();
        Loaded += (_, _) => timer.Start();
        Unloaded += (_, _) => timer.Stop();
    }

    static string Safe(string n) => string.Concat(n.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_'));

    static Instance MakeInstance(string name)
    {
        var all = Config.Current.Instances;
        var i = new Instance { Name = name };
        i.AdbPort = all.Count == 0 ? 5555 : all.Max(x => x.AdbPort) + 1;
        i.DiskPath = Path.Combine(Config.DisksDir, Safe(name) + ".qcow2");
        Instance.ApplyPreset(i, "Balanced");
        return i;
    }

    static int P(string s, int def, int min, int max) =>
        int.TryParse(s, out var v) ? Math.Clamp(v, min, max) : def;

    void Fill()
    {
        var i = Cur;
        if (i == null) return;
        NameBox.Text = i.Name;
        CpuBox.Text = i.Cpus.ToString();
        RamBox.Text = i.RamMb.ToString();
        PortBox.Text = i.AdbPort.ToString();
        SnapBox.IsChecked = i.UseSnapshot;
        ResBox.IsChecked = i.ApplyRes;
        WBox.Text = i.Width.ToString();
        HBox.Text = i.Height.ToString();
        DpiBox.Text = i.Density.ToString();
    }

    void Collect()
    {
        var i = Cur;
        if (i == null) return;
        var oldName = i.Name;
        i.Name = string.IsNullOrWhiteSpace(NameBox.Text) ? oldName : NameBox.Text.Trim();
        i.Cpus = P(CpuBox.Text, i.Cpus, 1, 16);
        i.RamMb = P(RamBox.Text, i.RamMb, 512, 32768);
        i.AdbPort = P(PortBox.Text, i.AdbPort, 1024, 65000);
        i.UseSnapshot = SnapBox.IsChecked == true;
        i.ApplyRes = ResBox.IsChecked == true;
        i.Width = P(WBox.Text, i.Width, 320, 3840);
        i.Height = P(HBox.Text, i.Height, 240, 2160);
        i.Density = P(DpiBox.Text, i.Density, 72, 640);
        Config.Save();
        if (oldName != i.Name)
        {
            var idx = List.SelectedIndex;
            List.ItemsSource = null;
            List.ItemsSource = Config.Current.Instances;
            List.SelectedIndex = idx;
        }
    }

    void List_Changed(object sender, SelectionChangedEventArgs e)
    {
        Fill();
        RefreshStatus();
    }

    void RefreshStatus()
    {
        var i = Cur;
        if (i == null) { TitleText.Text = "No instance"; StatusText.Text = ""; return; }
        TitleText.Text = i.Name;
        bool run = Vm.IsRunning(i);
        var runningVm = run && Vm.Running.TryGetValue(i, out var currentVm) ? currentVm : null;
        StatusText.Text = run ? "● " + (runningVm?.BootStatus ?? "Running") : "○ Stopped" + (i.UseSnapshot && i.SnapshotReady ? "     ·     fast start is ready" : "");
        StartBtn.IsEnabled = !run;
        StopBtn.IsEnabled = run;
        DiskText.Text = "Disk: " + i.DiskPath + (File.Exists(i.DiskPath) ? "   (found)" : "   (not created yet)");
        ProblemText.Text = string.Join("\n", Tools.Problems());
    }

    void New_Click(object sender, RoutedEventArgs e)
    {
        var n = MakeInstance("Android " + (Config.Current.Instances.Count + 1));
        Config.Current.Instances.Add(n);
        Config.Save();
        List.ItemsSource = null;
        List.ItemsSource = Config.Current.Instances;
        List.SelectedItem = n;
    }

    bool cloning;

    async void Clone_Click(object sender, RoutedEventArgs e)
    {
        var src = Cur;
        if (src == null || cloning) return;
        if (Vm.IsRunning(src)) { MessageBox.Show("Stop this instance first, then clone it."); return; }

        var all = Config.Current.Instances;
        string name = src.Name + " copy";
        for (int k = 2; all.Any(x => x.Name == name) || File.Exists(Path.Combine(Config.DisksDir, Safe(name) + ".qcow2")); k++)
            name = src.Name + " copy " + k;

        var n = MakeInstance(name);
        n.Cpus = src.Cpus; n.RamMb = src.RamMb; n.Preset = src.Preset;
        n.ApplyRes = src.ApplyRes; n.Width = src.Width; n.Height = src.Height; n.Density = src.Density;
        n.UseSnapshot = src.UseSnapshot;
        n.SnapshotReady = false;   // the clone starts normally, then saves its own snapshot on Stop

        if (File.Exists(src.DiskPath))
        {
            cloning = true;
            CloneBtn.IsEnabled = false;
            Log.Write("Cloning '" + src.Name + "' (copying the disk, this can take a minute)...");
            try
            {
                Directory.CreateDirectory(Config.DisksDir);
                await Task.Run(() => File.Copy(src.DiskPath, n.DiskPath, false));
            }
            catch (Exception ex)
            {
                Log.Write("Clone failed: " + ex.Message);
                try { if (File.Exists(n.DiskPath)) File.Delete(n.DiskPath); } catch { }
                cloning = false;
                CloneBtn.IsEnabled = true;
                return;
            }
            cloning = false;
            CloneBtn.IsEnabled = true;
        }

        all.Add(n);
        Config.Save();
        List.ItemsSource = null;
        List.ItemsSource = all;
        List.SelectedItem = n;
        Log.Write("Clone ready: " + n.Name);
    }

    void Delete_Click(object sender, RoutedEventArgs e)
    {
        var i = Cur;
        if (i == null) return;
        if (Vm.IsRunning(i)) { MessageBox.Show("Stop this instance first."); return; }
        var r = MessageBox.Show("Delete '" + i.Name + "'?\n\nYes = delete and also remove the disk file\nNo = delete but keep the disk file",
            "Delete", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
        if (r == MessageBoxResult.Cancel) return;
        if (r == MessageBoxResult.Yes)
        {
            try { if (File.Exists(i.DiskPath)) File.Delete(i.DiskPath); } catch { }
        }
        Config.Current.Instances.Remove(i);
        Config.Save();
        List.ItemsSource = null;
        List.ItemsSource = Config.Current.Instances;
        if (Config.Current.Instances.Count > 0) List.SelectedIndex = 0;
        RefreshStatus();
    }

    void Preset_Click(object sender, RoutedEventArgs e)
    {
        var i = Cur;
        if (i == null || sender is not Button b || b.Tag is not string p) return;
        Instance.ApplyPreset(i, p);
        Config.Save();
        Fill();
        Log.Write("Preset: " + p);
    }

    void Save_Click(object sender, RoutedEventArgs e)
    {
        Collect();
        Fill();
        Log.Write("Instance settings saved.");
    }

    void Start_Click(object sender, RoutedEventArgs e)
    {
        var i = Cur;
        if (i == null) return;
        Collect();
        var err = Tools.CheckStart(i, false);
        if (err != null) { MessageBox.Show(err, "LiteEmu"); return; }
        Vm.Start(i, false);
        RefreshStatus();
    }

    async void Stop_Click(object sender, RoutedEventArgs e)
    {
        var i = Cur;
        if (i == null) return;
        StopBtn.IsEnabled = false;
        await Vm.Stop(i);
        RefreshStatus();
    }

    void Kill_Click(object sender, RoutedEventArgs e)
    {
        var i = Cur;
        if (i == null) return;
        Vm.Kill(i);
    }

    async void CreateDisk_Click(object sender, RoutedEventArgs e)
    {
        var i = Cur;
        if (i == null) return;
        Collect();
        var img = Config.Current.QemuImgPath;
        if (!File.Exists(img))
        {
            MessageBox.Show("qemu-img not found. Go to Settings and press Install QEMU or Auto-detect.");
            return;
        }
        if (File.Exists(i.DiskPath))
        {
            MessageBox.Show("The disk already exists.");
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(i.DiskPath)!);
        Log.Write("Creating disk (16 GB, grows only when used)...");
        var o = await Exec.RunAsync(img, $"create -f qcow2 \"{i.DiskPath}\" 16G");
        Log.Write(o);
        RefreshStatus();
    }

    void Install_Click(object sender, RoutedEventArgs e)
    {
        var i = Cur;
        if (i == null) return;
        Collect();
        var err = Tools.CheckStart(i, true);
        if (err != null) { MessageBox.Show(err, "LiteEmu"); return; }
        MessageBox.Show(
            "The Android installer will open.\n\n" +
            "1) Choose 'Installation' (install to hard disk).\n" +
            "2) Pick the disk (vda). Choose 'Do not use GPT'.\n" +
            "3) In the partition tool: New > Primary > Bootable > Write > Quit.\n" +
            "4) Pick the new partition and format it as ext4.\n" +
            "5) Say Yes to GRUB, and Yes to /system read-write.\n" +
            "6) Choose Reboot, then press 'Force stop' here.\n" +
            "7) Press Start.\n\n" +
            "After Android starts: Settings > About > tap Build number 7 times, then turn on USB debugging.",
            "Install Android", MessageBoxButton.OK, MessageBoxImage.Information);
        Vm.Start(i, true);
        RefreshStatus();
    }
}
