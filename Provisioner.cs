using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace LiteEmu;

public enum StepState { Waiting, Running, Done, Skipped, Failed }

public sealed class ProvisionStep
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public string Detail { get; init; } = "";
    public StepState State { get; set; } = StepState.Waiting;
    public string Note { get; set; } = "";
}

/// <summary>Downloads and prepares everything LiteEmu needs, with progress, like an emulator installer.</summary>
public static class Provisioner
{
    // Official sources. Verify these URLs on your own network before shipping.
    public const string AdbUrl = "https://dl.google.com/android/repository/platform-tools-latest-windows.zip";
    public const string QemuListUrl = "https://qemu.weilnetz.de/w64/";
    public const string QemuBaseUrl = "https://qemu.weilnetz.de/w64/";
    public const string IsoUrl = "https://sourceforge.net/projects/android-x86/files/Release%209.0/android-x86_64-9.0-r2.iso/download";
    public const string IsoPage = "https://www.android-x86.org/download.html";

    public static string QemuDir => Path.Combine(Config.ToolsDir, "qemu");
    public static string IsoDir => Path.Combine(Config.Dir, "images");

    public static List<ProvisionStep> Plan() => new()
    {
        new() { Id = "adb",  Title = "Android tools (ADB)", Detail = "About 10 MB from Google" },
        new() { Id = "qemu", Title = "Virtual machine engine (QEMU)", Detail = "About 200 MB, installed privately for LiteEmu" },
        new() { Id = "iso",  Title = "Android system image", Detail = "About 900 MB, Android-x86 9.0" },
        new() { Id = "disk", Title = "Create virtual disk", Detail = "Space for apps and games" },
        new() { Id = "whpx", Title = "Check hardware acceleration", Detail = "Needs Windows Hypervisor Platform for fast mode" },
    };

    public static bool Need(string id)
    {
        var c = Config.Current;
        return id switch
        {
            "adb" => !File.Exists(c.AdbPath),
            "qemu" => !File.Exists(c.QemuPath) || !File.Exists(c.QemuImgPath),
            "iso" => !File.Exists(c.IsoPath) && !AnyInstanceHasDisk(),
            "disk" => !AnyInstanceHasDisk(),
            _ => true
        };
    }

    static bool AnyInstanceHasDisk() => Config.Current.Instances.Any(i => File.Exists(i.DiskPath));

    /// <summary>Runs every missing step. progress reports (stepId, 0..1 or -1 for unknown, text).</summary>
    public static async Task RunAsync(List<ProvisionStep> steps, Action<ProvisionStep, double, string> progress, CancellationToken ct)
    {
        foreach (var s in steps)
        {
            ct.ThrowIfCancellationRequested();
            if (!Need(s.Id)) { s.State = StepState.Skipped; s.Note = "Already ready"; progress(s, 1, s.Note); continue; }
            s.State = StepState.Running; progress(s, -1, "Starting…");
            try
            {
                bool ok = s.Id switch
                {
                    "adb" => await GetAdb(s, progress, ct),
                    "qemu" => await GetQemu(s, progress, ct),
                    "iso" => await GetIso(s, progress, ct),
                    "disk" => await MakeDisk(s, progress),
                    "whpx" => CheckWhpx(s),
                    _ => true
                };
                s.State = ok ? StepState.Done : StepState.Failed;
            }
            catch (OperationCanceledException) { s.State = StepState.Failed; s.Note = "Cancelled"; throw; }
            catch (Exception ex)
            {
                s.State = StepState.Failed; s.Note = ex.Message;
                Log.Write($"Setup step '{s.Id}' failed: {ex.Message}");
            }
            progress(s, 1, s.Note);
        }
    }

    static HttpClient NewHttp()
    {
        var h = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true }) { Timeout = Timeout.InfiniteTimeSpan };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("LiteEmu/1.1 (+Windows)");
        return h;
    }

    /// <summary>Downloads with progress and resume support. Writes to .part then renames.</summary>
    public static async Task Download(string url, string dest, ProvisionStep step, Action<ProvisionStep, double, string> progress, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        var part = dest + ".part";
        long have = File.Exists(part) ? new FileInfo(part).Length : 0;
        using var http = NewHttp();
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (have > 0) req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(have, null);
        using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (resp.StatusCode == System.Net.HttpStatusCode.RequestedRangeNotSatisfiable) { File.Delete(part); have = 0; }
        else resp.EnsureSuccessStatusCode();
        if (have > 0 && resp.StatusCode != System.Net.HttpStatusCode.PartialContent) { have = 0; File.Delete(part); }
        var total = (resp.Content.Headers.ContentLength ?? -1) + (have > 0 ? have : 0);
        if (resp.Content.Headers.ContentLength == null) total = -1;
        if (resp.Content.Headers.ContentType?.MediaType == "text/html")
            throw new InvalidOperationException("The server returned a web page instead of a file.");

        await using (var src = await resp.Content.ReadAsStreamAsync(ct))
        await using (var fs = new FileStream(part, have > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, true))
        {
            var buf = new byte[1 << 16];
            long done = have; var sw = Stopwatch.StartNew(); long lastBytes = done; double speed = 0; var lastTick = sw.ElapsedMilliseconds;
            int n;
            while ((n = await src.ReadAsync(buf, ct)) > 0)
            {
                await fs.WriteAsync(buf.AsMemory(0, n), ct);
                done += n;
                var now = sw.ElapsedMilliseconds;
                if (now - lastTick >= 400)
                {
                    speed = (done - lastBytes) / ((now - lastTick) / 1000.0);
                    lastBytes = done; lastTick = now;
                    var txt = total > 0 ? $"{Mb(done)} of {Mb(total)} MB  ·  {speed / 1048576:0.0} MB/s" : $"{Mb(done)} MB  ·  {speed / 1048576:0.0} MB/s";
                    progress(step, total > 0 ? (double)done / total : -1, txt);
                }
            }
        }
        File.Move(part, dest, true);
    }

    static string Mb(long b) => (b / 1048576.0).ToString("0");

    static async Task<bool> GetAdb(ProvisionStep s, Action<ProvisionStep, double, string> p, CancellationToken ct)
    {
        var zip = Path.Combine(Config.ToolsDir, "platform-tools.zip");
        await Download(AdbUrl, zip, s, p, ct);
        p(s, -1, "Unpacking…");
        ZipFile.ExtractToDirectory(zip, Config.ToolsDir, true);
        File.Delete(zip);
        Config.Current.AdbPath = Path.Combine(Config.ToolsDir, "platform-tools", "adb.exe");
        Config.Save();
        return File.Exists(Config.Current.AdbPath);
    }

    static async Task<bool> GetQemu(ProvisionStep s, Action<ProvisionStep, double, string> p, CancellationToken ct)
    {
        p(s, -1, "Finding the latest version…");
        string? file = null;
        try
        {
            using var http = NewHttp();
            http.Timeout = TimeSpan.FromSeconds(30);
            var html = await http.GetStringAsync(QemuListUrl, ct);
            file = Regex.Matches(html, @"qemu-w64-setup-(\d{8})\.exe")
                        .Select(m => m.Value).Distinct().OrderBy(x => x, StringComparer.Ordinal).LastOrDefault();
        }
        catch (Exception ex) { Log.Write("Could not read QEMU download list: " + ex.Message); }

        if (file != null)
        {
            var setup = Path.Combine(Config.ToolsDir, file);
            await Download(QemuBaseUrl + file, setup, s, p, ct);
            p(s, -1, "Installing (Windows may ask for permission)…");
            Directory.CreateDirectory(QemuDir);
            // NSIS installer: /S silent, /D must be last and unquoted.
            var psi = new ProcessStartInfo(setup, $"/S /D={QemuDir}") { UseShellExecute = true, Verb = "runas" };
            using var proc = Process.Start(psi);
            if (proc != null) await proc.WaitForExitAsync(ct);
            try { File.Delete(setup); } catch { }
        }
        else
        {
            p(s, -1, "Trying Windows Package Manager…");
            var psi = new ProcessStartInfo("winget", "install -e --id SoftwareFreedomConservancy.QEMU --silent --accept-package-agreements --accept-source-agreements")
            { UseShellExecute = true, Verb = "runas" };
            using var proc = Process.Start(psi);
            if (proc != null) await proc.WaitForExitAsync(ct);
        }

        var dirs = new[] { QemuDir, @"C:\Program Files\qemu", @"C:\Program Files (x86)\qemu" };
        foreach (var d in dirs)
        {
            var q = Path.Combine(d, "qemu-system-x86_64.exe");
            var i = Path.Combine(d, "qemu-img.exe");
            if (File.Exists(q) && File.Exists(i))
            {
                Config.Current.QemuPath = q; Config.Current.QemuImgPath = i; Config.Save();
                return true;
            }
        }
        s.Note = "QEMU installer did not finish. Use Retry, or install QEMU manually.";
        return false;
    }

    static async Task<bool> GetIso(ProvisionStep s, Action<ProvisionStep, double, string> p, CancellationToken ct)
    {
        var dest = Path.Combine(IsoDir, "android-x86_64-9.0-r2.iso");
        if (!File.Exists(dest)) await Download(IsoUrl, dest, s, p, ct);
        Config.Current.IsoPath = dest; Config.Save();
        return true;
    }

    static async Task<bool> MakeDisk(ProvisionStep s, Action<ProvisionStep, double, string> p)
    {
        var c = Config.Current;
        if (!File.Exists(c.QemuImgPath)) { s.Note = "Needs QEMU first."; return false; }
        Directory.CreateDirectory(Config.DisksDir);
        var inst = c.Instances.FirstOrDefault() ?? new Instance();
        if (c.Instances.Count == 0) c.Instances.Add(inst);
        if (string.IsNullOrWhiteSpace(inst.DiskPath)) inst.DiskPath = Path.Combine(Config.DisksDir, "android1.qcow2");
        if (!File.Exists(inst.DiskPath))
        {
            p(s, -1, "Creating 16 GB virtual disk…");
            var o = await Exec.RunAsync(c.QemuImgPath, $"create -f qcow2 \"{inst.DiskPath}\" 16G", 60000);
            Log.Write("qemu-img: " + o);
        }
        Config.Save();
        return File.Exists(inst.DiskPath);
    }

    static bool CheckWhpx(ProvisionStep s)
    {
        s.Note = "If fast mode fails, enable it in Settings (needs a restart) or use TCG.";
        return true;
    }
}
