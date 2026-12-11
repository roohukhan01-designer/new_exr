using System.Text.RegularExpressions;
using System.Windows.Threading;

namespace LiteEmu;

// Key mapping profiles: one set of keys for each game.
// The live keys are always in Config.Current.Keys (KeyMap reads them from there).
public static class Profiles
{
    public static event Action? Changed;

    static DispatcherTimer? timer;
    static bool busy;

    public static List<KeyBind> Copy(IEnumerable<KeyBind> src) =>
        src.Select(k => new KeyBind { Key = k.Key, X = k.X, Y = k.Y }).ToList();

    // Save the live keys into the active profile.
    public static void Sync()
    {
        var c = Config.Current;
        c.Profiles[c.ActiveProfile] = Copy(c.Keys);
    }

    public static void Ensure()
    {
        var c = Config.Current;
        if (string.IsNullOrWhiteSpace(c.ActiveProfile)) c.ActiveProfile = "Default";
        if (!c.Profiles.ContainsKey(c.ActiveProfile)) Sync();
    }

    public static void Persist()
    {
        Sync();
        Config.Save();
    }

    public static void SwitchTo(string name)
    {
        var c = Config.Current;
        Sync();
        c.ActiveProfile = name;
        c.Keys = c.Profiles.TryGetValue(name, out var list) ? Copy(list) : new List<KeyBind>();
        Config.Save();
        Changed?.Invoke();
    }

    // ----- auto switch: change profile when a known game is in front -----

    public static void StartAuto()
    {
        if (timer != null) return;
        timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += async (_, _) => await AutoTick();
        timer.Start();
    }

    // Package name of the Android app that is in front now (or "" if unknown).
    public static async Task<string> FrontPackage()
    {
        var s = Adb.CurrentSerial();
        if (s == "" || !Adb.Ready) return "";
        var o = await Adb.Run($"-s {s} shell dumpsys window | grep mCurrentFocus", 8000);
        var m = Regex.Match(o, @"mCurrentFocus=.*?\s([A-Za-z0-9_.]+)/");
        return m.Success ? m.Groups[1].Value : "";
    }

    static async Task AutoTick()
    {
        var c = Config.Current;
        if (busy || !c.AutoProfile || !c.KeyMapEnabled || Vm.Running.Count == 0) return;
        busy = true;
        try
        {
            var pkg = await FrontPackage();
            if (pkg == "") return;
            var hit = c.ProfileApps.FirstOrDefault(p => p.Value == pkg && c.Profiles.ContainsKey(p.Key)).Key;
            if (hit != null && hit != c.ActiveProfile)
            {
                Log.Write($"Key profile changed to '{hit}' ({pkg}).");
                SwitchTo(hit);
            }
        }
        catch (Exception ex) { Log.Write("Auto profile error: " + ex.Message); }
        finally { busy = false; }
    }
}
