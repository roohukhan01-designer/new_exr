using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace LiteEmu;

public partial class SettingsPage : UserControl
{
    public SettingsPage()
    {
        InitializeComponent();
        Load();
        Loaded += (_, _) => StatusText.Text = Tools.Status();
    }

    void Load()
    {
        var c = Config.Current;
        QemuBox.Text = c.QemuPath;
        ImgBox.Text = c.QemuImgPath;
        AdbBox.Text = c.AdbPath;
        IsoBox.Text = c.IsoPath;
        AccelWhpx.IsChecked = c.Accel != "tcg";
        AccelTcg.IsChecked = c.Accel == "tcg";
        GpuStd.IsChecked = c.Gpu != "virtio";
        GpuVirtio.IsChecked = c.Gpu == "virtio";
        SoundBox.IsChecked = c.Sound;
        BoostBox.IsChecked = c.BoostPriority;
        StatusText.Text = Tools.Status();
    }

    void Save_Click(object sender, RoutedEventArgs e)
    {
        var c = Config.Current;
        c.QemuPath = QemuBox.Text.Trim();
        c.QemuImgPath = ImgBox.Text.Trim();
        c.AdbPath = AdbBox.Text.Trim();
        c.IsoPath = IsoBox.Text.Trim();
        c.Accel = AccelTcg.IsChecked == true ? "tcg" : "whpx";
        c.Gpu = GpuVirtio.IsChecked == true ? "virtio" : "std";
        c.Sound = SoundBox.IsChecked == true;
        c.BoostPriority = BoostBox.IsChecked == true;
        Config.Save();
        StatusText.Text = Tools.Status();
        Log.Write("Settings saved.");
    }

    void Browse_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not string tag) return;
        var d = new OpenFileDialog();
        d.Filter = tag == "iso" ? "ISO files|*.iso|All files|*.*" : "Programs|*.exe|All files|*.*";
        if (d.ShowDialog() != true) return;
        switch (tag)
        {
            case "qemu": QemuBox.Text = d.FileName; break;
            case "img": ImgBox.Text = d.FileName; break;
            case "adb": AdbBox.Text = d.FileName; break;
            case "iso": IsoBox.Text = d.FileName; break;
        }
        Save_Click(sender, e);
    }

    void AutoSetup_Click(object sender, RoutedEventArgs e)
    {
        new SetupWizard { Owner = Window.GetWindow(this) }.ShowDialog();
        Load();
    }

    void Detect_Click(object sender, RoutedEventArgs e)
    {
        Tools.AutoDetect();
        Load();
        Log.Write("Auto-detect finished.");
    }

    async void DlAdb_Click(object sender, RoutedEventArgs e)
    {
        await Tools.DownloadAdb();
        Load();
    }

    void InstQemu_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("cmd.exe",
                "/k winget install -e --id SoftwareFreedomConservancy.QEMU")
            { UseShellExecute = true });
            MessageBox.Show("A black window will install QEMU.\nWhen it finishes, come back and press Auto-detect.");
        }
        catch (Exception ex) { Log.Write("Could not start winget: " + ex.Message); }
    }

    void Whpx_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("dism.exe",
                "/online /enable-feature /featurename:HypervisorPlatform /all /norestart")
            { UseShellExecute = true, Verb = "runas" });
            MessageBox.Show("Windows will ask for admin permission.\nWhen it finishes, restart your PC.");
        }
        catch (Exception ex) { Log.Write("Cancelled or failed: " + ex.Message); }
    }

    static void Open(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    void GetX86_Click(object sender, RoutedEventArgs e) => Open("https://www.android-x86.org/download.html");
    void GetBliss_Click(object sender, RoutedEventArgs e) => Open("https://blissos.org/");
}
