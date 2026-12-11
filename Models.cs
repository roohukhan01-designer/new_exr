using System.Text.Json.Serialization;

namespace LiteEmu;

public class Instance
{
    public string Name { get; set; } = "Android 1";
    public string DiskPath { get; set; } = "";
    public int Cpus { get; set; } = 2;
    public int RamMb { get; set; } = 2048;
    public string Preset { get; set; } = "Balanced";
    public bool ApplyRes { get; set; } = false;
    public int Width { get; set; } = 1280;
    public int Height { get; set; } = 720;
    public int Density { get; set; } = 240;
    public int AdbPort { get; set; } = 5555;
    public bool UseSnapshot { get; set; } = true;
    public bool SnapshotReady { get; set; } = false;

    public static void ApplyPreset(Instance i, string preset)
    {
        switch (preset)
        {
            case "Low-end":
                i.Cpus = 2; i.RamMb = 1536; i.Width = 960; i.Height = 540; i.Density = 160; break;
            case "High":
                i.Cpus = 4; i.RamMb = 4096; i.Width = 1920; i.Height = 1080; i.Density = 320; break;
            default:
                preset = "Balanced";
                i.Cpus = 2; i.RamMb = 2048; i.Width = 1280; i.Height = 720; i.Density = 240; break;
        }
        i.Preset = preset;
    }
}

public class KeyBind
{
    public string Key { get; set; } = "W";
    public int X { get; set; }
    public int Y { get; set; }

    [JsonIgnore]
    public string Summary => $"{Key}   →   tap ({X}, {Y})";
}

public class AppConfig
{
    public bool SetupCompleted { get; set; } = false;
    public string QemuPath { get; set; } = "";
    public string QemuImgPath { get; set; } = "";
    public string AdbPath { get; set; } = "";
    public string IsoPath { get; set; } = "";
    public string Accel { get; set; } = "whpx";   // whpx or tcg
    public string Gpu { get; set; } = "std";      // std or virtio
    public bool Sound { get; set; } = true;
    public bool BoostPriority { get; set; } = true;
    public bool KeyMapEnabled { get; set; } = true;
    public List<Instance> Instances { get; set; } = new();
    public List<KeyBind> Keys { get; set; } = new();   // live keys of the active profile
    public string ActiveProfile { get; set; } = "Default";
    public Dictionary<string, List<KeyBind>> Profiles { get; set; } = new();
    public Dictionary<string, string> ProfileApps { get; set; } = new();   // profile name -> Android package
    public bool AutoProfile { get; set; }
    public bool ShowOverlay { get; set; } = true;
    public List<Macro> Macros { get; set; } = new();
}

// One recorded mouse/touch event: T = milliseconds from the start, B = VNC button mask (1 = pressed).
public class MacroStep
{
    public int T { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public byte B { get; set; }
}

public class Macro
{
    public string Name { get; set; } = "Macro";
    public List<MacroStep> Steps { get; set; } = new();
}
