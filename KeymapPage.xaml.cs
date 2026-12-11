using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace LiteEmu;

public partial class KeymapPage : UserControl
{
    public KeymapPage()
    {
        InitializeComponent();
        EnableBox.IsChecked = Config.Current.KeyMapEnabled;
        Profiles.Ensure();
        RefreshProfiles();
        RefreshList();
        Loaded += (_, _) => { Profiles.Changed += OnProfilesChanged; RefreshProfiles(); RefreshList(); };
        Unloaded += (_, _) => Profiles.Changed -= OnProfilesChanged;
    }

    // ----- profiles (logic is in Profiles.cs) -----
    bool loading;

    void RefreshProfiles()
    {
        var c = Config.Current;
        loading = true;
        ProfileList.ItemsSource = null;
        ProfileList.ItemsSource = c.Profiles.Keys.OrderBy(n => n).ToList();
        ProfileList.SelectedItem = c.ActiveProfile;
        AutoBox.IsChecked = c.AutoProfile;
        PkgText.Text = c.ProfileApps.TryGetValue(c.ActiveProfile, out var pkg)
            ? "Game for this profile: " + pkg
            : "No game linked to this profile yet.";
        loading = false;
    }

    void OnProfilesChanged()
    {
        Dispatcher.Invoke(() => { RefreshProfiles(); RefreshList(); });
    }

    void Profile_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (loading) return;
        if (ProfileList.SelectedItem is string n && n != Config.Current.ActiveProfile) Profiles.SwitchTo(n);
    }

    bool NewName(out string name)
    {
        name = ProfileNameBox.Text.Trim();
        if (name == "")
        {
            MessageBox.Show("Type a name for the new profile first.");
            return false;
        }
        if (Config.Current.Profiles.ContainsKey(name))
        {
            MessageBox.Show("A profile with this name already exists.");
            return false;
        }
        return true;
    }

    void ProfileAdd_Click(object sender, RoutedEventArgs e)
    {
        if (!NewName(out var name)) return;
        Profiles.Sync();
        Config.Current.Profiles[name] = new List<KeyBind>();
        ProfileNameBox.Text = "";
        Profiles.SwitchTo(name);
    }

    void ProfileCopy_Click(object sender, RoutedEventArgs e)
    {
        if (!NewName(out var name)) return;
        Profiles.Sync();
        Config.Current.Profiles[name] = Profiles.Copy(Config.Current.Keys);
        ProfileNameBox.Text = "";
        Profiles.SwitchTo(name);
    }

    void ProfileDelete_Click(object sender, RoutedEventArgs e)
    {
        var c = Config.Current;
        if (c.Profiles.Count <= 1)
        {
            MessageBox.Show("You need at least one profile.");
            return;
        }
        var name = c.ActiveProfile;
        if (MessageBox.Show("Delete profile '" + name + "' and its keys?", "Delete profile",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        c.Profiles.Remove(name);
        c.ProfileApps.Remove(name);
        Profiles.SwitchTo(c.Profiles.Keys.OrderBy(n => n).First());
    }

    async void LinkApp_Click(object sender, RoutedEventArgs e)
    {
        if (Adb.Need() == "") return;
        var pkg = await Profiles.FrontPackage();
        if (pkg == "")
        {
            MessageBox.Show("Could not find the app in front. Start Android and open your game first.");
            return;
        }
        Config.Current.ProfileApps[Config.Current.ActiveProfile] = pkg;
        Config.Save();
        RefreshProfiles();
    }

    void UnlinkApp_Click(object sender, RoutedEventArgs e)
    {
        Config.Current.ProfileApps.Remove(Config.Current.ActiveProfile);
        Config.Save();
        RefreshProfiles();
    }

    void Auto_Click(object sender, RoutedEventArgs e)
    {
        Config.Current.AutoProfile = AutoBox.IsChecked == true;
        Config.Save();
    }

    void RefreshList()
    {
        KeyList.ItemsSource = null;
        KeyList.ItemsSource = Config.Current.Keys;
    }

    void Enable_Click(object sender, RoutedEventArgs e)
    {
        Config.Current.KeyMapEnabled = EnableBox.IsChecked == true;
        Config.Save();
    }

    void KeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var k = e.Key == Key.System ? e.SystemKey : e.Key;
        KeyBox.Text = k.ToString();
        e.Handled = true;
    }

    void Add_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(KeyBox.Text) ||
            !int.TryParse(XBox.Text, out var x) || !int.TryParse(YBox.Text, out var y) || x < 0 || y < 0 || x > 3840 || y > 2160)
        {
            MessageBox.Show("Press a key, then choose valid screen coordinates from the screenshot (X: 0–3840, Y: 0–2160).");
            return;
        }
        var name = KeyBox.Text;
        Config.Current.Keys.RemoveAll(k => k.Key == name);
        Config.Current.Keys.Add(new KeyBind { Key = name, X = x, Y = y });
        Profiles.Persist();
        RefreshList();
    }

    void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (KeyList.SelectedItem is KeyBind kb)
        {
            Config.Current.Keys.Remove(kb);
            Profiles.Persist();
            RefreshList();
        }
    }

    async void GetShot_Click(object sender, RoutedEventArgs e)
    {
        var s = Adb.Need();
        if (s == "") return;
        var tmp = Path.Combine(Path.GetTempPath(), "liteemu_pick.png");
        try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        await Adb.Run($"-s {s} shell screencap -p /sdcard/liteemu_pick.png");
        await Adb.Run($"-s {s} pull /sdcard/liteemu_pick.png \"{tmp}\"");
        if (!File.Exists(tmp)) { Log.Write("Could not get screenshot."); return; }
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.UriSource = new Uri(tmp);
        bmp.EndInit();
        bmp.Freeze();
        Shot.Source = bmp;
        PickText.Text = $"Screen is {bmp.PixelWidth} x {bmp.PixelHeight}. Click on the picture to pick X and Y.";
    }

    void Shot_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (Shot.Source is not BitmapSource b) return;
        var p = e.GetPosition(Shot);
        double pw = b.PixelWidth, ph = b.PixelHeight;
        double scale = Math.Min(Shot.ActualWidth / pw, Shot.ActualHeight / ph);
        if (scale <= 0) return;
        double ox = (Shot.ActualWidth - pw * scale) / 2;
        double oy = (Shot.ActualHeight - ph * scale) / 2;
        int x = (int)((p.X - ox) / scale);
        int y = (int)((p.Y - oy) / scale);
        if (x < 0 || y < 0 || x >= pw || y >= ph) return;
        XBox.Text = x.ToString();
        YBox.Text = y.ToString();
    }
}
