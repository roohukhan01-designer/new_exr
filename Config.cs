using System.Text.Json;

namespace LiteEmu;

public static class Config
{
    public static string Dir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LiteEmu");
    public static string ToolsDir => Path.Combine(Dir, "tools");
    public static string DisksDir => Path.Combine(Dir, "disks");
    static string FilePath => Path.Combine(Dir, "config.json");

    public static AppConfig Current { get; private set; } = new();

    public static void Load()
    {
        try
        {
            if (File.Exists(FilePath))
                Current = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(FilePath)) ?? new AppConfig();
        }
        catch (Exception ex)
        {
            Current = new AppConfig();
            Log.Write("Could not read settings. Defaults loaded: " + ex.Message);
        }
    }

    public static bool Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp,
                JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, FilePath, true);
            return true;
        }
        catch (Exception ex)
        {
            Log.Write("Could not save settings: " + ex.Message);
            return false;
        }
    }
}

public static class Log
{
    static readonly object Gate = new();
    static string LogPath => Path.Combine(Config.Dir, "liteemu.log");
    public static event Action<string>? Line;

    public static void Write(string message)
    {
        var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}";
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Config.Dir);
                File.AppendAllText(LogPath, line + Environment.NewLine);
            }
        }
        catch { }
        try { Line?.Invoke(line); } catch { }
    }
}
