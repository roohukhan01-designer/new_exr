using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using System.Windows;

namespace LiteEmu;

public class RunningVm
{
    public Process Proc { get; set; } = null!;
    public Instance Inst { get; set; } = null!;
    public int MonPort { get; set; }
    public int VncDisplay { get; set; }
    public bool InstallMode { get; set; }
    public bool UsedWHPX { get; set; }
    public bool Stopping { get; set; }
    public string BootStatus { get; set; } = "Starting QEMU";
    public DateTime Started { get; set; } = DateTime.Now;
}

public static class Vm
{
    public static readonly Dictionary<Instance, RunningVm> Running = new();
    static int nextMonPort = 14440;
    static int nextVncDisplay = 90;

    public static bool IsRunning(Instance i) =>
        Running.TryGetValue(i, out var r) && !r.Proc.HasExited;

    static string BuildArgs(Instance i, int mon, int vncDisplay, bool install, bool loadSnap)
    {
        var c = Config.Current;
        var sb = new StringBuilder();
        sb.Append(c.Accel == "tcg" ? "-accel tcg,thread=multi " : "-accel whpx,kernel-irqchip=off ");
        sb.Append("-cpu qemu64,+ssse3,+sse4.1,+sse4.2,+popcnt ");
        sb.Append($"-m {i.RamMb} -smp {i.Cpus} ");
        sb.Append($"-drive file=\"{i.DiskPath}\",if=virtio,cache=writeback ");
        sb.Append(c.Gpu == "virtio" ? "-device virtio-vga " : "-vga std ");
        sb.Append($"-display none -vnc 127.0.0.1:{vncDisplay} ");
        sb.Append("-device qemu-xhci -device usb-tablet ");
        if (c.Sound)
            sb.Append("-audiodev dsound,id=snd0 -device intel-hda -device hda-duplex,audiodev=snd0 ");
        sb.Append($"-netdev user,id=n0,hostfwd=tcp:127.0.0.1:{i.AdbPort}-:5555 -device e1000,netdev=n0 ");
        sb.Append($"-monitor tcp:127.0.0.1:{mon},server,nowait ");
        sb.Append($"-name \"{i.Name}\" ");
        if (install) sb.Append($"-cdrom \"{c.IsoPath}\" -boot d ");
        else sb.Append("-boot c ");
        if (loadSnap) sb.Append("-loadvm quick ");
        return sb.ToString();
    }

    public static void Start(Instance i, bool install)
    {
        if (IsRunning(i)) { Log.Write("Already running."); return; }
        var c = Config.Current;
        var mon = nextMonPort++;
        var vncDisplay = nextVncDisplay++;
        if (vncDisplay > 180) { nextVncDisplay = 90; vncDisplay = nextVncDisplay++; }
        bool snap = !install && i.UseSnapshot && i.SnapshotReady;
        var args = BuildArgs(i, mon, vncDisplay, install, snap);
        Log.Write("Starting " + i.Name + (snap ? " (fast start from snapshot)" : "") + "...");

        var qemuDirectory = Path.GetDirectoryName(Path.GetFullPath(c.QemuPath));
        var psi = new ProcessStartInfo(c.QemuPath, args)
        {
            WorkingDirectory = string.IsNullOrWhiteSpace(qemuDirectory) ? Environment.CurrentDirectory : qemuDirectory,
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true
        };
        var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var rv = new RunningVm { Proc = p, Inst = i, MonPort = mon, VncDisplay = vncDisplay, InstallMode = install, UsedWHPX = c.Accel != "tcg" };
        p.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data)) Log.Write("qemu: " + e.Data);
        };
        p.OutputDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data)) Log.Write("qemu: " + e.Data);
        };
        p.Exited += (_, _) => OnExited(rv, snap);
        try
        {
            p.Start();
            Running[i] = rv;
            p.BeginErrorReadLine();
            p.BeginOutputReadLine();
            Log.Write("QEMU process started (PID " + p.Id + ").");
        }
        catch (Exception ex)
        {
            Log.Write("Cannot start QEMU: " + ex.Message);
            return;
        }
        if (c.BoostPriority)
        {
            try { p.PriorityClass = ProcessPriorityClass.AboveNormal; } catch { }
        }
        if (!install) _ = WaitForAndroid(rv);
    }

    static void OnExited(RunningVm rv, bool usedSnapshot)
    {
        Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            Running.Remove(rv.Inst);
            int? exitCode = null;
            try { if (rv.Proc.HasExited) exitCode = rv.Proc.ExitCode; } catch { }
            Log.Write(rv.Inst.Name + " stopped" +
                (exitCode.HasValue ? " (QEMU exit code " + exitCode.Value + ")." : "."));
            var runSeconds = (DateTime.Now - rv.Started).TotalSeconds;
            if (rv.UsedWHPX && !rv.InstallMode && !rv.Stopping && runSeconds < 10)
            {
                Log.Write("QEMU stopped very early with WHPX enabled. Retrying once with the slower software accelerator (TCG) for compatibility.");
                Config.Current.Accel = "tcg";
                Config.Save();
                Start(rv.Inst, false);
                return;
            }
            if (usedSnapshot && !rv.Stopping && runSeconds < 20)
            {
                Log.Write("Snapshot could not load. Starting normally...");
                rv.Inst.SnapshotReady = false;
                Config.Save();
                Start(rv.Inst, false);
            }
        });
    }

    static async Task WaitForAndroid(RunningVm rv)
    {
        var i = rv.Inst;
        var serial = "127.0.0.1:" + i.AdbPort;
        Log.Write("Waiting for Android to start...");
        bool adbWarningShown = false;
        for (int n = 0; n < 90; n++)
        {
            await Task.Delay(3000);
            try { if (rv.Proc.HasExited) return; } catch { return; }

            if (!Adb.Ready)
            {
                rv.BootStatus = "Android starting · ADB not installed";
                if (!adbWarningShown)
                {
                    Log.Write("ADB is not installed yet. Install it in Settings; boot monitoring will keep waiting.");
                    adbWarningShown = true;
                }
                continue;
            }

            rv.BootStatus = "Android starting · waiting for ADB";
            await Adb.Run("connect " + serial, 10000);
            var b = await Adb.Run($"-s {serial} shell getprop sys.boot_completed", 10000);
            if (b.Trim() == "1")
            {
                rv.BootStatus = "Android ready";
                Log.Write("Android is ready. (" + serial + ")");
                if (string.IsNullOrEmpty(Adb.Serial)) Adb.Serial = serial;
                if (i.ApplyRes)
                {
                    await Adb.Run($"-s {serial} shell wm size {i.Width}x{i.Height}", 10000);
                    await Adb.Run($"-s {serial} shell wm density {i.Density}", 10000);
                    Log.Write($"Screen set to {i.Width}x{i.Height}, density {i.Density}.");
                }
                return;
            }
        }
        rv.BootStatus = "Boot not confirmed · check Android/ADB logs";
        Log.Write("Android did not report boot completion. Check the display and ADB connection.");
    }

    public static async Task Stop(Instance i)
    {
        if (!Running.TryGetValue(i, out var rv)) return;
        try { if (rv.Proc.HasExited) return; } catch { return; }
        rv.Stopping = true;
        try
        {
            if (!rv.InstallMode && i.UseSnapshot)
            {
                Log.Write("Saving snapshot for fast start (please wait)...");
                var r = await QemuCmd(rv.MonPort, "savevm quick", 120000);
                if (r.Contains("rror"))
                {
                    i.SnapshotReady = false;
                    Log.Write("Snapshot failed: " + r.Replace("\r", " ").Replace("\n", " ").Trim());
                }
                else
                {
                    i.SnapshotReady = true;
                    Log.Write("Snapshot saved.");
                }
                Config.Save();
            }
            await QemuCmd(rv.MonPort, "quit", 5000);
        }
        catch (Exception ex) { Log.Write("Stop: " + ex.Message); }

        try
        {
            using var cts = new CancellationTokenSource(8000);
            await rv.Proc.WaitForExitAsync(cts.Token);
        }
        catch
        {
            try { rv.Proc.Kill(true); } catch { }
        }
    }

    public static void Kill(Instance i)
    {
        if (!Running.TryGetValue(i, out var rv)) return;
        rv.Stopping = true;
        try { rv.Proc.Kill(true); } catch { }
    }

    public static async Task StopAll()
    {
        foreach (var rv in Running.Values.ToList()) await Stop(rv.Inst);
    }

    // ----- talk to the QEMU monitor -----
    static async Task<string> QemuCmd(int port, string cmd, int timeoutMs)
    {
        using var c = new TcpClient();
        await c.ConnectAsync("127.0.0.1", port);
        var s = c.GetStream();
        await ReadUntilPrompt(s, 5000);
        var data = Encoding.ASCII.GetBytes(cmd + "\r\n");
        await s.WriteAsync(data, 0, data.Length);
        return await ReadUntilPrompt(s, timeoutMs);
    }

    static async Task<string> ReadUntilPrompt(NetworkStream s, int timeoutMs)
    {
        var sb = new StringBuilder();
        var buf = new byte[4096];
        using var cts = new CancellationTokenSource(timeoutMs);
        try
        {
            while (!cts.IsCancellationRequested)
            {
                int n = await s.ReadAsync(buf, 0, buf.Length, cts.Token);
                if (n <= 0) break;
                sb.Append(Encoding.ASCII.GetString(buf, 0, n));
                if (sb.ToString().TrimEnd().EndsWith("(qemu)")) break;
            }
        }
        catch { }
        return sb.ToString();
    }
}
