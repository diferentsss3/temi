using System;
using System.Collections.Generic;
using Microsoft.Win32;
using SD = System.Drawing;

namespace LiveTheme;

public record ThemePreset(string Name, bool Dark, string Accent, string Grad1, string Grad2);

public static class ThemeService
{
    public static readonly List<ThemePreset> Presets = new()
    {
        new("Неон",      true,  "#9D4EDD", "#240046", "#9D4EDD"),
        new("Полночь",   true,  "#3A86FF", "#03045E", "#3A86FF"),
        new("Токсик",    true,  "#39FF14", "#0B1F0B", "#39FF14"),
        new("Закат",     true,  "#FF6B35", "#3D0C02", "#FF6B35"),
        new("Малина",    true,  "#E63946", "#2B0A0F", "#E63946"),
        new("Мята",      true,  "#2EC4B6", "#0B2B2B", "#2EC4B6"),
        new("Сакура",    false, "#FF70A6", "#FFD6E8", "#FF70A6"),
        new("Графит",    false, "#6C757D", "#DEE2E6", "#6C757D"),
    };

    const string Personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    const string Dwm = @"Software\Microsoft\Windows\DWM";
    const string Accent = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent";

    public static void Apply(bool dark, SD.Color accent, bool taskbar)
    {
        uint abgr = 0xFF000000u | ((uint)accent.B << 16) | ((uint)accent.G << 8) | accent.R;
        uint argb = 0xFF000000u | ((uint)accent.R << 16) | ((uint)accent.G << 8) | accent.B;

        using (var k = Registry.CurrentUser.CreateSubKey(Personalize))
        {
            k.SetValue("AppsUseLightTheme", dark ? 0 : 1, RegistryValueKind.DWord);
            k.SetValue("SystemUsesLightTheme", dark ? 0 : 1, RegistryValueKind.DWord);
            k.SetValue("ColorPrevalence", taskbar ? 1 : 0, RegistryValueKind.DWord);
            k.SetValue("EnableTransparency", 1, RegistryValueKind.DWord);
        }
        using (var k = Registry.CurrentUser.CreateSubKey(Dwm))
        {
            k.SetValue("AccentColor", unchecked((int)abgr), RegistryValueKind.DWord);
            k.SetValue("ColorizationColor", unchecked((int)argb), RegistryValueKind.DWord);
            k.SetValue("ColorizationAfterglow", unchecked((int)argb), RegistryValueKind.DWord);
            k.SetValue("ColorPrevalence", taskbar ? 1 : 0, RegistryValueKind.DWord);
        }
        using (var k = Registry.CurrentUser.CreateSubKey(Accent))
        {
            k.SetValue("AccentColorMenu", unchecked((int)abgr), RegistryValueKind.DWord);
            k.SetValue("StartColorMenu", unchecked((int)abgr), RegistryValueKind.DWord);
        }
        Native.BroadcastThemeChange();
    }

    public static bool ReadDark()
    {
        using var k = Registry.CurrentUser.OpenSubKey(Personalize);
        return (k?.GetValue("AppsUseLightTheme") as int? ?? 1) == 0;
    }

    public static bool ReadTaskbar()
    {
        using var k = Registry.CurrentUser.OpenSubKey(Personalize);
        return (k?.GetValue("ColorPrevalence") as int? ?? 0) == 1;
    }

    public static int ReadAccentRaw()
    {
        using var k = Registry.CurrentUser.OpenSubKey(Dwm);
        return k?.GetValue("AccentColor") as int? ?? unchecked((int)0xFFD77800);
    }

    public static SD.Color FromAbgr(int v) => SD.Color.FromArgb(v & 0xFF, (v >> 8) & 0xFF, (v >> 16) & 0xFF);

    /// <summary>Находит самый «живой» цвет на кадре — для акцента темы.</summary>
    public static SD.Color DominantColor(string imagePath)
    {
        using var src = new SD.Bitmap(imagePath);
        using var small = new SD.Bitmap(src, new SD.Size(64, 36));

        const int bins = 12;
        var weight = new double[bins];
        var r = new double[bins]; var g = new double[bins]; var b = new double[bins];

        for (int y = 0; y < small.Height; y++)
            for (int x = 0; x < small.Width; x++)
            {
                var c = small.GetPixel(x, y);
                float sat = c.GetSaturation(), light = c.GetBrightness();
                if (light < 0.15f || light > 0.92f) continue;
                double w = sat * (1.0 - Math.Abs(light - 0.55) * 1.2);
                if (w <= 0.02) continue;
                int bin = Math.Min(bins - 1, (int)(c.GetHue() / 360f * bins));
                weight[bin] += w; r[bin] += c.R * w; g[bin] += c.G * w; b[bin] += c.B * w;
            }

        int best = 0;
        for (int i = 1; i < bins; i++) if (weight[i] > weight[best]) best = i;
        if (weight[best] <= 0) return SD.Color.FromArgb(157, 78, 221);

        var col = SD.Color.FromArgb((int)(r[best] / weight[best]), (int)(g[best] / weight[best]), (int)(b[best] / weight[best]));
        if (col.GetBrightness() < 0.38f) // слишком тёмный — подсветим
            col = SD.Color.FromArgb(col.R + (255 - col.R) / 4, col.G + (255 - col.G) / 4, col.B + (255 - col.B) / 4);
        return col;
    }
}
