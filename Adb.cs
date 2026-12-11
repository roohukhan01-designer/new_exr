using System.Diagnostics;

namespace LiteEmu;

public static class Adb
{
    public static string Serial { get; set; } = "";
    public static bool Ready => File.Exists(Config.Current.AdbPath);

    static bool serverStarted;
    static readonly SemaphoreSlim serverGate = new(1, 1);

    static async Task EnsureServer()
    {
        await serverGate.WaitAsync();
        try
        {
            if (serverStarted) return;
            var result = await Exec.RunAsync(Config.Current.AdbPath, "start-server", 15000);
            if (result.StartsWith("Error:", StringComparison.OrdinalIgnoreCase) ||
                result.Contains("Timeout", StringComparison.OrdinalIgnoreCase))
            {
                Log.Write("ADB server could not start: " + result);
                return;
            }
            serverStarted = true;
        }
        finally
        {
            serverGate.Release();
        }
    }

    public static async Task<string> Run(string args, int timeoutMs = 60000)
    {
        if (!Ready) return "ADB not found. Open Settings and press Download ADB.";
        await EnsureServer();
        if (!serverStarted) return "ADB server did not start. Check the ADB path and try again.";
        return await Exec.RunAsync(Config.Current.AdbPath, args, timeoutMs);
    }

    public static async Task<List<(string Serial, string State)>> Devices()
    {
        var o = await Run("devices", 15000);
        var list = new List<(string Serial, string State)>();
        foreach (var line in o.Split('\n'))
        {
            var t = line.Trim();
            if (t.StartsWith("*") || t.StartsWith("List")) continue;
            var parts = t.Split(new[] { '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && (parts[1] == "device" || parts[1] == "offline" || parts[1] == "unauthorized"))
                list.Add((parts[0], parts[1]));
        }
        return list;
    }

    public static string CurrentSerial()
    {
        if (!string.IsNullOrEmpty(Serial)) return Serial;
        var rv = Vm.Running.Values.FirstOrDefault();
        return rv != null ? "127.0.0.1:" + rv.Inst.AdbPort : "";
    }

    public static string Need()
    {
        var s = CurrentSerial();
        if (s == "") Log.Write("No device. Start an instance, then press Refresh on the Apps page.");
        return s;
    }

    // ----- fast taps for key mapping (one shell stays open) -----
    static Process? tapProc;
    static string tapSerial = "";

    public static void Tap(string serial, int x, int y)
    {
        try
        {
            if (!Ready) return;
            if (tapProc == null || tapProc.HasExited || tapSerial != serial)
            {
                try { tapProc?.Kill(true); } catch { }
                var psi = new ProcessStartInfo(Config.Current.AdbPath, $"-s {serial} shell")
                {
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                tapProc = Process.Start(psi);
                tapSerial = serial;
                if (tapProc == null) return;
                tapProc.OutputDataReceived += (_, _) => { };
                tapProc.ErrorDataReceived += (_, _) => { };
                tapProc.BeginOutputReadLine();
                tapProc.BeginErrorReadLine();
            }
            tapProc.StandardInput.Write($"input tap {x} {y}\n");
            tapProc.StandardInput.Flush();
        }
        catch (Exception ex) { Log.Write("Tap error: " + ex.Message); }
    }
}
