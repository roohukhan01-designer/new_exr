using System.IO.Compression;

namespace LiteEmu;

public static class Tools
{
    static string Find(string exe, params string?[] dirs)
    {
        foreach (var d in dirs)
        {
            if (string.IsNullOrEmpty(d)) continue;
            var p = Path.Combine(d, exe);
            if (File.Exists(p)) return p;
        }
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var d in path.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var p = Path.Combine(d.Trim(), exe);
                if (File.Exists(p)) return p;
            }
            catch { }
        }
        return "";
    }

    public static void AutoDetect()
    {
        var c = Config.Current;
        var qdirs = new[] { @"C:\Program Files\qemu", @"C:\Program Files (x86)\qemu" };
        if (!File.Exists(c.QemuPath)) c.QemuPath = Find("qemu-system-x86_64.exe", qdirs);
        if (!File.Exists(c.QemuImgPath)) c.QemuImgPath = Find("qemu-img.exe", qdirs);
        if (!File.Exists(c.AdbPath))
        {
            var sdk = Environment.GetEnvironmentVariable("ANDROID_HOME");
            c.AdbPath = Find("adb.exe",
                Path.Combine(Config.ToolsDir, "platform-tools"),
                sdk == null ? null : Path.Combine(sdk, "platform-tools"));
        }
        Config.Save();
    }

    public static List<string> Problems()
    {
        var c = Config.Current;
        var l = new List<string>();
        if (!File.Exists(c.QemuPath)) l.Add("QEMU not found. Open Settings and press Install QEMU.");
        if (!File.Exists(c.AdbPath)) l.Add("ADB not found. Open Settings and press Download ADB.");
        return l;
    }

    public static string Status()
    {
        var c = Config.Current;
        string Mark(bool ok) => ok ? "✔" : "✖";
        return
            $"{Mark(File.Exists(c.QemuPath))}  QEMU\n" +
            $"{Mark(File.Exists(c.QemuImgPath))}  qemu-img\n" +
            $"{Mark(File.Exists(c.AdbPath))}  ADB\n" +
            $"{Mark(File.Exists(c.IsoPath))}  Android ISO (needed one time, to install Android)";
    }

    public static string? CheckStart(Instance i, bool install)
    {
        var c = Config.Current;
        if (!File.Exists(c.QemuPath))
            return "QEMU is not found. Go to Settings and press Install QEMU or Auto-detect.";
        if (!File.Exists(i.DiskPath))
            return "Disk not found. Press '1  Create disk' first.";
        if (install && !File.Exists(c.IsoPath))
            return "Android ISO is not set. Go to Settings and choose the ISO file.";
        return null;
    }

    public static async Task<bool> DownloadAdb()
    {
        try
        {
            Directory.CreateDirectory(Config.ToolsDir);
            var zip = Path.Combine(Config.ToolsDir, "platform-tools.zip");
            Log.Write("Downloading ADB (about 10 MB)...");
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            var bytes = await http.GetByteArrayAsync(
                "https://dl.google.com/android/repository/platform-tools-latest-windows.zip");
            await File.WriteAllBytesAsync(zip, bytes);
            ZipFile.ExtractToDirectory(zip, Config.ToolsDir, true);
            File.Delete(zip);
            Config.Current.AdbPath = Path.Combine(Config.ToolsDir, "platform-tools", "adb.exe");
            Config.Save();
            Log.Write("ADB is ready.");
            return true;
        }
        catch (Exception ex)
        {
            Log.Write("ADB download failed: " + ex.Message);
            return false;
        }
    }
}
