using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace LiteEmu;

public partial class PerfPage : UserControl
{
    readonly Dictionary<int, (TimeSpan cpu, DateTime t)> prev = new();
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly double hostRamMb = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1048576.0;

    public PerfPage()
    {
        InitializeComponent();
        BoostBox.IsChecked = Config.Current.BoostPriority;
        timer.Tick += (_, _) => Tick();
        Loaded += (_, _) => { timer.Start(); Tick(); };
        Unloaded += (_, _) => timer.Stop();
    }

    void Tick()
    {
        double totalCpu = 0, totalRam = 0;
        var lines = new List<string>();
        foreach (var rv in Vm.Running.Values.ToList())
        {
            try
            {
                var p = rv.Proc;
                if (p.HasExited) continue;
                p.Refresh();
                var now = DateTime.UtcNow;
                var cpu = p.TotalProcessorTime;
                double pct = 0;
                if (prev.TryGetValue(p.Id, out var old))
                {
                    var dt = (now - old.t).TotalMilliseconds;
                    if (dt > 0) pct = (cpu - old.cpu).TotalMilliseconds / (dt * Environment.ProcessorCount) * 100;
                }
                prev[p.Id] = (cpu, now);
                pct = Math.Clamp(pct, 0, 100);
                var ram = p.WorkingSet64 / 1048576.0;
                totalCpu += pct;
                totalRam += ram;
                lines.Add($"{rv.Inst.Name}     CPU {pct:0}%     RAM {ram:0} MB     PID {p.Id}");
            }
            catch { }
        }
        CpuBar.Value = Math.Min(100, totalCpu);
        CpuText.Text = $"{totalCpu:0}%";
        RamBar.Maximum = Math.Max(1, hostRamMb);
        RamBar.Value = Math.Min(totalRam, RamBar.Maximum);
        RamText.Text = $"{totalRam:0} MB of {hostRamMb:0} MB";
        VmList.ItemsSource = lines.Count > 0 ? lines : new List<string> { "No emulator is running." };
    }

    static readonly string[] Anim = { "window_animation_scale", "transition_animation_scale", "animator_duration_scale" };

    async void Tweak_Click(object sender, RoutedEventArgs e)
    {
        var s = Adb.Need();
        if (s == "") return;
        foreach (var k in Anim) await Adb.Run($"-s {s} shell settings put global {k} 0", 10000);
        await Adb.Run($"-s {s} shell am kill-all", 10000);
        Log.Write("Speed tweaks ON: animations off, background apps closed.");
    }

    async void Undo_Click(object sender, RoutedEventArgs e)
    {
        var s = Adb.Need();
        if (s == "") return;
        foreach (var k in Anim) await Adb.Run($"-s {s} shell settings put global {k} 1", 10000);
        Log.Write("Tweaks undone: animations back to normal.");
    }

    async void KillBg_Click(object sender, RoutedEventArgs e)
    {
        var s = Adb.Need();
        if (s == "") return;
        await Adb.Run($"-s {s} shell am kill-all", 10000);
        Log.Write("Background apps closed.");
    }

    void Boost_Click(object sender, RoutedEventArgs e)
    {
        bool on = BoostBox.IsChecked == true;
        Config.Current.BoostPriority = on;
        Config.Save();
        foreach (var rv in Vm.Running.Values.ToList())
        {
            try { rv.Proc.PriorityClass = on ? ProcessPriorityClass.AboveNormal : ProcessPriorityClass.Normal; }
            catch { }
        }
    }
}
