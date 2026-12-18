using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace LiveTheme;

public class AppSettings
{
    public List<string> Library { get; set; } = new();
    public string? Current { get; set; }
    public bool WallpaperEnabled { get; set; }
    public int Monitor { get; set; }
    public string Fit { get; set; } = "fill";
    public bool Sound { get; set; }
    public int Volume { get; set; } = 30;
    public bool PauseOnFullscreen { get; set; } = true;
    public bool AutoStart { get; set; }
    public bool TaskbarAccent { get; set; }

    // Резерв исходной темы Windows (для кнопки «Вернуть как было»)
    public int? OriginalAccent { get; set; }
    public bool? OriginalDark { get; set; }
    public bool? OriginalTaskbar { get; set; }

    public static string DataDir
    {
        get
        {
            var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LiveTheme");
            Directory.CreateDirectory(d);
            return d;
        }
    }

    static string FilePath => Path.Combine(DataDir, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch { }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}

public static class Autostart
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, true) ?? Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled)
            key.SetValue("LiveTheme", $"\"{Environment.ProcessPath}\" --minimized");
        else
            key.DeleteValue("LiveTheme", false);
    }
}
