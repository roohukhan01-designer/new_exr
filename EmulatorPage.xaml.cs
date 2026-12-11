using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LiteEmu;

public partial class EmulatorPage : UserControl
{
    readonly System.Windows.Threading.DispatcherTimer timer =
        new() { Interval = TimeSpan.FromSeconds(1) };
    VncClient? client;
    RunningVm? active;
    WriteableBitmap? bitmap;
    bool leftDown, rightDown;
    DateTime nextReconnect = DateTime.MinValue;
    KeyBind? heldBind;
    string? heldMappedKey;
    int frames, prevPid;
    TimeSpan prevCpu;
    DateTime prevT;

    public EmulatorPage()
    {
        InitializeComponent();
        OverlayBox.IsChecked = Config.Current.ShowOverlay;
        RefreshMacros();
        timer.Tick += (_, _) => { RefreshInstances(); UpdateStats(); };
        Loaded += (_, _) => { RefreshInstances(); timer.Start(); if (client == null && VmBox.SelectedItem is RunningVm selected) _ = ConnectTo(selected); };
        Unloaded += (_, _) => { timer.Stop(); playCts?.Cancel(); Disconnect(); };
    }

    // ----- macros: record mouse / touch / mapped keys, play them again -----
    bool recording, playing;
    System.Diagnostics.Stopwatch? macroSw;
    List<MacroStep> recSteps = new();
    CancellationTokenSource? playCts;
    int lastX, lastY;

    // All pointer events go through here, so they can be recorded.
    void Ptr(int x, int y, byte buttons)
    {
        if (recording && macroSw != null && recSteps.Count < 20000)
        {
            if (recSteps.Count == 0 || recSteps[^1].X != x || recSteps[^1].Y != y || recSteps[^1].B != buttons)
                recSteps.Add(new MacroStep { T = (int)macroSw.ElapsedMilliseconds, X = x, Y = y, B = buttons });
        }
        if (client != null) _ = client.SendPointerAsync(x, y, buttons);
    }

    void RefreshMacros(Macro? select = null)
    {
        MacroBox.ItemsSource = null;
        MacroBox.ItemsSource = Config.Current.Macros;
        if (select != null) MacroBox.SelectedItem = select;
        else if (Config.Current.Macros.Count > 0) MacroBox.SelectedIndex = 0;
    }

    void MacroRec_Click(object sender, RoutedEventArgs e)
    {
        if (playing) return;
        if (!recording)
        {
            if (client == null) { MacroInfo.Text = "Connect to the Android display first."; return; }
            recSteps = new List<MacroStep>();
            macroSw = System.Diagnostics.Stopwatch.StartNew();
            recording = true;
            MacroRecBtn.Content = "⏹  Stop and save";
            MacroPlayBtn.IsEnabled = false;
            MacroInfo.Text = "Recording... use the screen as normal.";
            return;
        }

        recording = false;
        MacroRecBtn.Content = "⏺  Record macro";
        MacroPlayBtn.IsEnabled = true;
        if (recSteps.Count == 0) { MacroInfo.Text = "Nothing was recorded."; return; }

        var t0 = recSteps[0].T;
        foreach (var st in recSteps) st.T -= t0;
        var last = recSteps[^1];
        if (last.B != 0)   // always end with a release
            recSteps.Add(new MacroStep { T = last.T + 50, X = last.X, Y = last.Y, B = 0 });

        int num = Config.Current.Macros.Count + 1;
        while (Config.Current.Macros.Any(m => m.Name == "Macro " + num)) num++;
        var macro = new Macro { Name = "Macro " + num, Steps = recSteps };
        Config.Current.Macros.Add(macro);
        Config.Save();
        RefreshMacros(macro);
        MacroInfo.Text = $"Saved '{macro.Name}' ({recSteps.Count} steps, {recSteps[^1].T / 1000.0:0.0} s).";
    }

    async void MacroPlay_Click(object sender, RoutedEventArgs e)
    {
        if (playing) { playCts?.Cancel(); return; }
        if (recording) return;
        if (MacroBox.SelectedItem is not Macro m || m.Steps.Count == 0) { MacroInfo.Text = "Record or choose a macro first."; return; }
        if (client == null) { MacroInfo.Text = "Connect to the Android display first."; return; }
        if (!int.TryParse(LoopBox.Text, out var loops) || loops < 0) loops = 1;

        playing = true;
        MacroPlayBtn.Content = "■  Stop";
        MacroRecBtn.IsEnabled = false;
        playCts = new CancellationTokenSource();
        var token = playCts.Token;
        try
        {
            for (int n = 1; loops == 0 || n <= loops; n++)
            {
                MacroInfo.Text = loops == 0 ? $"Playing... run {n}" : $"Playing... run {n} of {loops}";
                var sw = System.Diagnostics.Stopwatch.StartNew();
                foreach (var st in m.Steps)
                {
                    var wait = st.T - (int)sw.ElapsedMilliseconds;
                    if (wait > 0) await Task.Delay(wait, token);
                    token.ThrowIfCancellationRequested();
                    var c = client;
                    if (c == null) throw new OperationCanceledException();
                    lastX = st.X; lastY = st.Y;
                    await c.SendPointerAsync(st.X, st.Y, st.B);
                }
                await Task.Delay(150, token);
            }
            MacroInfo.Text = "Done.";
        }
        catch (OperationCanceledException) { MacroInfo.Text = "Stopped."; }
        catch (Exception ex) { MacroInfo.Text = "Macro error: " + ex.Message; }
        finally
        {
            try { if (client != null) _ = client.SendPointerAsync(lastX, lastY, 0); } catch { }
            playing = false;
            MacroPlayBtn.Content = "▶  Play";
            MacroRecBtn.IsEnabled = true;
        }
    }

    void MacroDelete_Click(object sender, RoutedEventArgs e)
    {
        if (playing || recording || MacroBox.SelectedItem is not Macro m) return;
        Config.Current.Macros.Remove(m);
        Config.Save();
        RefreshMacros();
        MacroInfo.Text = "Deleted.";
    }

    void Overlay_Click(object sender, RoutedEventArgs e)
    {
        Config.Current.ShowOverlay = OverlayBox.IsChecked == true;
        Config.Save();
        UpdateStats();
    }

    // FPS = how many times the Android screen changed in the last second.
    // CPU and RAM = the emulator process (QEMU) for the instance you see.
    void UpdateStats()
    {
        int fps = frames;
        frames = 0;
        if (!Config.Current.ShowOverlay || active == null || Screen.Source == null)
        {
            Overlay.Visibility = Visibility.Collapsed;
            prevPid = 0;
            return;
        }
        double pct = 0, ram = 0;
        try
        {
            var p = active.Proc;
            if (!p.HasExited)
            {
                p.Refresh();
                var now = DateTime.UtcNow;
                var cpu = p.TotalProcessorTime;
                if (prevPid == p.Id)
                {
                    var dt = (now - prevT).TotalMilliseconds;
                    if (dt > 0) pct = (cpu - prevCpu).TotalMilliseconds / (dt * Environment.ProcessorCount) * 100;
                }
                prevPid = p.Id; prevCpu = cpu; prevT = now;
                ram = p.WorkingSet64 / 1048576.0;
            }
        }
        catch { }
        pct = Math.Clamp(pct, 0, 100);
        FpsRun.Text = $"FPS {fps}";
        FpsRun.Foreground = fps >= 24 ? (Brush)FindResource("Good") : fps >= 12 ? Brushes.Orange : (Brush)FindResource("Bad");
        CpuRun.Text = $"   CPU {pct:0}%";
        RamRun.Text = $"   RAM {ram:0} MB";
        Overlay.Visibility = Visibility.Visible;
    }

    void RefreshInstances()
    {
        var current = VmBox.SelectedItem as RunningVm;
        var running = Vm.Running.Values.Where(v =>
        {
            try { return !v.Proc.HasExited; } catch { return false; }
        }).ToList();

        if (client == null && VmBox.SelectedItem is RunningVm selectedVm && DateTime.Now >= nextReconnect)
            _ = ConnectTo(selectedVm);

        if (running.Count != VmBox.Items.Count ||
            running.Where((v, i) => i >= VmBox.Items.Count || !ReferenceEquals(VmBox.Items[i], v)).Any())
        {
            VmBox.ItemsSource = running;
            if (current != null && running.Contains(current)) VmBox.SelectedItem = current;
            else if (running.Count > 0) VmBox.SelectedIndex = 0;
            else
            {
                Disconnect();
                Screen.Source = null;
                EmptyText.Visibility = Visibility.Visible;
                StatusText.Text = "No Android instance is running.";
            }
        }
    }

    void Vm_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && VmBox.SelectedItem is RunningVm selected && !ReferenceEquals(selected, active))
            _ = ConnectTo(selected);
    }

    void Connect_Click(object sender, RoutedEventArgs e)
    {
        RefreshInstances();
        if (VmBox.SelectedItem is RunningVm selected) _ = ConnectTo(selected);
        else StatusText.Text = "Start an Android instance first.";
    }

    async Task ConnectTo(RunningVm vm)
    {
        Disconnect();
        active = vm;
        EmptyText.Visibility = Visibility.Visible;
        EmptyText.Text = "Connecting to Android display…";
        StatusText.Text = "Connecting to QEMU VNC display…";
        var next = new VncClient();
        client = next;
        next.Disconnected += reason => Dispatcher.BeginInvoke(() =>
        {
            if (!ReferenceEquals(client, next)) return;
            StatusText.Text = "Display disconnected: " + reason;
            EmptyText.Text = "Display connection lost. LiteEmu will retry automatically…";
            EmptyText.Visibility = Visibility.Visible;
            next.Dispose();
            client = null;
            active = null;
            nextReconnect = DateTime.Now.AddSeconds(5);
        });
        next.FramebufferUpdated += (w, h, pixels) => Dispatcher.BeginInvoke(() =>
        {
            if (!ReferenceEquals(client, next)) return;
            frames++;
            if (bitmap == null || bitmap.PixelWidth != w || bitmap.PixelHeight != h)
            {
                bitmap = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgra32, null);
                Screen.Source = bitmap;
            }
            bitmap.WritePixels(new Int32Rect(0, 0, w, h), pixels, w * 4, 0);
            EmptyText.Visibility = Visibility.Collapsed;
            StatusText.Text = $"{vm.Inst.Name}  ·  {w} × {h}  ·  connected";
        });
        try
        {
            await next.ConnectAsync(5900 + vm.VncDisplay);
            if (!ReferenceEquals(client, next)) return;
            Screen.Focus();
            Log.Write("Embedded Android display connected for " + vm.Inst.Name + ".");
        }
        catch (Exception ex)
        {
            if (!ReferenceEquals(client, next)) return;
            StatusText.Text = "Display connection failed: " + ex.Message;
            EmptyText.Text = "The Android display is not available yet. Check the QEMU log below.";
            EmptyText.Visibility = Visibility.Visible;
            Log.Write("VNC connect failed: " + ex.Message);
            next.Dispose();
            client = null;
            active = null;
            nextReconnect = DateTime.Now.AddSeconds(5);
        }
    }

    void Disconnect()
    {
        if (client != null && heldBind != null) Ptr(heldBind.X, heldBind.Y, 0);
        heldBind = null;
        heldMappedKey = null;
        client?.Dispose();
        client = null;
        active = null;
        bitmap = null;
        leftDown = rightDown = false;
    }

    (int X, int Y)? ScreenPoint(MouseEventArgs e)
    {
        if (client == null || bitmap == null) return null;
        var p = e.GetPosition(Screen);
        double scale = Math.Min(Screen.ActualWidth / bitmap.PixelWidth,
                                Screen.ActualHeight / bitmap.PixelHeight);
        if (scale <= 0) return null;
        double ox = (Screen.ActualWidth - bitmap.PixelWidth * scale) / 2;
        double oy = (Screen.ActualHeight - bitmap.PixelHeight * scale) / 2;
        int x = (int)((p.X - ox) / scale);
        int y = (int)((p.Y - oy) / scale);
        if (x < 0 || y < 0 || x >= bitmap.PixelWidth || y >= bitmap.PixelHeight) return null;
        return (x, y);
    }

    void SendPointer(MouseEventArgs e)
    {
        var p = ScreenPoint(e);
        if (p == null || client == null) return;
        byte buttons = (byte)(((leftDown || heldBind != null) ? 1 : 0) | (rightDown ? 4 : 0));
        Ptr(p.Value.X, p.Value.Y, buttons);
    }

    void Screen_MouseDown(object sender, MouseButtonEventArgs e)
    {
        Screen.Focus();
        leftDown = true;
        Mouse.Capture(Screen);
        SendPointer(e);
        e.Handled = true;
    }

    void Screen_MouseUp(object sender, MouseButtonEventArgs e)
    {
        leftDown = false;
        SendPointer(e);
        Mouse.Capture(null);
        e.Handled = true;
    }

    void Screen_RightDown(object sender, MouseButtonEventArgs e)
    {
        Screen.Focus();
        rightDown = true;
        Mouse.Capture(Screen);
        SendPointer(e);
        e.Handled = true;
    }

    void Screen_RightUp(object sender, MouseButtonEventArgs e)
    {
        rightDown = false;
        SendPointer(e);
        Mouse.Capture(null);
        e.Handled = true;
    }

    void Screen_MouseMove(object sender, MouseEventArgs e)
    {
        if ((leftDown || rightDown) && heldBind == null) SendPointer(e);
    }

    static uint KeySym(Key key)
    {
        int k = (int)key;
        if (k >= (int)Key.A && k <= (int)Key.Z) return (uint)('a' + k - (int)Key.A);
        if (k >= (int)Key.D0 && k <= (int)Key.D9) return (uint)('0' + k - (int)Key.D0);
        if (k >= (int)Key.NumPad0 && k <= (int)Key.NumPad9) return (uint)('0' + k - (int)Key.NumPad0);
        if (k >= (int)Key.F1 && k <= (int)Key.F12) return (uint)(0xffbe + k - (int)Key.F1);
        return key switch
        {
            Key.Enter => 0xff0d, Key.Escape => 0xff1b, Key.Back => 0xff08,
            Key.Tab => 0xff09, Key.Space => 0x20,
            Key.Left => 0xff51, Key.Up => 0xff52, Key.Right => 0xff53, Key.Down => 0xff54,
            Key.Home => 0xff50, Key.End => 0xff57, Key.PageUp => 0xff55, Key.PageDown => 0xff56,
            Key.Insert => 0xff63, Key.Delete => 0xffff,
            Key.LeftShift => 0xffe1, Key.RightShift => 0xffe2,
            Key.LeftCtrl => 0xffe3, Key.RightCtrl => 0xffe4,
            Key.LeftAlt => 0xffe9, Key.RightAlt => 0xffea,
            Key.CapsLock => 0xffe5, Key.LWin => 0xffeb, Key.RWin => 0xffec,
            Key.PrintScreen => 0xff61, Key.Pause => 0xff13,
            Key.OemComma => 0x2c, Key.OemPeriod => 0x2e, Key.OemMinus => 0x2d,
            Key.OemPlus => 0x3d, Key.Oem1 => 0x3b, Key.Oem2 => 0x2f,
            Key.Oem3 => 0x60, Key.Oem4 => 0x5b, Key.Oem5 => 0x5c,
            Key.Oem6 => 0x5d, Key.Oem7 => 0x27, Key.Oem102 => 0x5c,
            _ => 0
        };
    }

    void Screen_KeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var name = key.ToString();
        var bind = Config.Current.Keys.FirstOrDefault(k =>
            string.Equals(k.Key, name, StringComparison.OrdinalIgnoreCase));
        if (Config.Current.KeyMapEnabled && bind != null)
        {
            if (client != null && heldBind == null)
            {
                heldBind = bind;
                heldMappedKey = name;
                Ptr(bind.X, bind.Y, (byte)(1 | (rightDown ? 4 : 0)));
            }
            e.Handled = true;
            return;
        }

        uint sym = KeySym(key);
        if (sym != 0 && client != null) _ = client.SendKeyAsync(sym, true);
        e.Handled = true;
    }

    void Screen_KeyUp(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var name = key.ToString();
        if (heldBind != null && string.Equals(heldMappedKey, name, StringComparison.OrdinalIgnoreCase))
        {
            if (client != null) Ptr(heldBind.X, heldBind.Y, (byte)((leftDown ? 1 : 0) | (rightDown ? 4 : 0)));
            heldBind = null;
            heldMappedKey = null;
            e.Handled = true;
            return;
        }

        bool mapped = Config.Current.KeyMapEnabled && Config.Current.Keys.Any(k =>
            string.Equals(k.Key, name, StringComparison.OrdinalIgnoreCase));
        if (!mapped)
        {
            uint sym = KeySym(key);
            if (sym != 0 && client != null) _ = client.SendKeyAsync(sym, false);
        }
        e.Handled = true;
    }

    void Screen_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (client == null) return;
        if (heldBind != null) Ptr(heldBind.X, heldBind.Y, 0);
        heldBind = null;
        heldMappedKey = null;
        foreach (var key in new[] { 0xffe1u, 0xffe2u, 0xffe3u, 0xffe4u, 0xffe9u, 0xffeau })
            _ = client.SendKeyAsync(key, false);
    }
}
