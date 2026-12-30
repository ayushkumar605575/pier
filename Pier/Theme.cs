using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace Pier;

/// <summary>Colours, plus optional user themes: themes\NAME\theme.json and themes\NAME\icons\APP.png.</summary>
public static class Theme
{
    private static string? _folder;
    private static Dictionary<string, string> _icons = new(StringComparer.OrdinalIgnoreCase);
    public static bool Dark { get; private set; }

    public static string? IconOverride(string name) => _icons.GetValueOrDefault(name);

    public static IEnumerable<string> Available()
    {
        try { return Directory.Exists(Settings.ThemesDir) ? Directory.GetDirectories(Settings.ThemesDir).Select(d => Path.GetFileName(d)!).ToList() : Enumerable.Empty<string>(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Enumerable.Empty<string>(); }
    }

    public static void Apply(Settings s)
    {
        Dark = s.Appearance switch { "dark" => true, "light" => false, _ => SystemIsDark() };
        var c = Dark
            ? new Dictionary<string, string> { ["DockFill"] = "#C826282C", ["DockEdge"] = "#40FFFFFF", ["BarFill"] = "#FF1D1F22", ["Text"] = "#FFF2F2F2", ["SubText"] = "#FFA8ABB0", ["Panel"] = "#FF2A2C30", ["Hover"] = "#26FFFFFF", ["Accent"] = "#FF4C9BFF" }
            : new Dictionary<string, string> { ["DockFill"] = "#D0F4F5F7", ["DockEdge"] = "#50FFFFFF", ["BarFill"] = "#FFF1F2F4", ["Text"] = "#FF1B1C1E", ["SubText"] = "#FF5F6368", ["Panel"] = "#FFFFFFFF", ["Hover"] = "#18000000", ["Accent"] = "#FF0A66D8" };
        foreach (var (k, dark, light) in new[] { ("Page", "#FF1F2124", "#FFF3F4F6"), ("Card", "#FF2A2C30", "#FFFFFFFF"), ("Line", "#1FFFFFFF", "#1A000000"), ("Track", "#FF45484E", "#FFDDE0E4"), ("Off", "#FF5E626A", "#FF9A9FA8") }) c[k] = Dark ? dark : light;
        Looks.Colour(s, c, Dark); _folder = null; _icons = new(StringComparer.OrdinalIgnoreCase);
        // Compare against real folder names so a hand-edited setting can't point outside themes\.
        if (s.Theme.Length > 0 && Available().Contains(s.Theme))
        {
            _folder = Path.Combine(Settings.ThemesDir, s.Theme);
            try
            {
                string json = Path.Combine(_folder, "theme.json"), icons = Path.Combine(_folder, "icons");
                if (File.Exists(json))
                    foreach (var kv in JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(json)) ?? new())
                        if (kv.Value is { Length: > 0 } v && c.ContainsKey(kv.Key) && v.All(x => x == '#' || char.IsAsciiLetterOrDigit(x))) c[kv.Key] = v; // only #AARRGGBB or a name: WPF also takes the address of a colour profile, and would open it
                if (Directory.Exists(icons)) foreach (var f in Directory.GetFiles(icons, "*.png")) _icons[Path.GetFileNameWithoutExtension(f)] = f;
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        }
        if (c["DockFill"].Length == 9 && c["DockFill"][0] == '#') c["DockFill"] = "#" + ((int)((Glass.For(s) ? s.DockOpacity : Math.Max(0.8, s.DockOpacity)) * 255)).ToString("X2") + c["DockFill"][3..];
        if (Glass.For(s) && c["BarFill"].StartsWith("#FF")) c["BarFill"] = "#90" + c["BarFill"][3..];
        if (s.Accent == "windows") { using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM"); if (k?.GetValue("AccentColor") is int v) c["Accent"] = $"#FF{v & 0xFF:X2}{v >> 8 & 0xFF:X2}{v >> 16 & 0xFF:X2}"; }
        else if (s.Accent.StartsWith('#')) c["Accent"] = s.Accent;
        c["Tile"] = Dark ? "#FF2B2C2F" : "#FFFFFFFF";
        foreach (var kv in c)
        {
            Color col;
            try { col = (Color)ColorConverter.ConvertFromString(kv.Value); } catch (Exception e) when (e is FormatException or NotSupportedException) { continue; }
            if (Application.Current.Resources[kv.Key] is SolidColorBrush had && had.Color == col) continue; // each new brush makes every window look up all its colours again
            var b = new SolidColorBrush(col); b.Freeze();
            Application.Current.Resources[kv.Key] = b;
        }
    }

    internal static bool SystemIsDark()
    {
        using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
    }
}

public static class Startup
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static bool Enabled
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(Key); return k?.GetValue("Pier") != null; }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(Key);
            if (value) k.SetValue("Pier", $"\"{Environment.ProcessPath}\""); else k.DeleteValue("Pier", false);
        }
    }
}
