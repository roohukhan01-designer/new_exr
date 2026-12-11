using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Threading;

namespace LiteEmu;

public static class KeyMap
{
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    static readonly HashSet<int> down = new();
    static DispatcherTimer? timer;

    public static void Start()
    {
        timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        timer.Tick += (_, _) => Poll();
        timer.Start();
    }

    static void Poll()
    {
        var c = Config.Current;
        if (!c.KeyMapEnabled || c.Keys.Count == 0 || Vm.Running.Count == 0) return;

        GetWindowThreadProcessId(GetForegroundWindow(), out var pid);
        RunningVm? target = null;
        foreach (var v in Vm.Running.Values.ToList())
        {
            try { if (!v.Proc.HasExited && v.Proc.Id == (int)pid) { target = v; break; } }
            catch { }
        }
        if (target == null) { down.Clear(); return; }

        foreach (var k in c.Keys.ToList())
        {
            if (!Enum.TryParse<Key>(k.Key, out var wk)) continue;
            int vk = KeyInterop.VirtualKeyFromKey(wk);
            bool pressed = (GetAsyncKeyState(vk) & 0x8000) != 0;
            if (pressed && down.Add(vk))
                Adb.Tap("127.0.0.1:" + target.Inst.AdbPort, k.X, k.Y);
            else if (!pressed)
                down.Remove(vk);
        }
    }
}
