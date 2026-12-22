using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Pier;

/// <summary>Interface text. English is the key; lang\XX.json next to the program, or in the settings folder, holds the translation.</summary>
public static class L
{
    private static Dictionary<string, string> _t = new();
    private static IEnumerable<string> Folders() => new[] { Path.Combine(AppContext.BaseDirectory, "lang"), Path.Combine(Settings.Dir, "lang") }.Where(Directory.Exists);

    public static (string, string)[] Choices()
    {
        var codes = Folders().SelectMany(d => Directory.GetFiles(d, "*.json")).Select(f => Path.GetFileNameWithoutExtension(f)!).Append("en").Distinct().OrderBy(c => c);
        static string Name(string c) { try { var n = CultureInfo.GetCultureInfo(c).NativeName; return char.ToUpper(n[0]) + n[1..]; } catch (CultureNotFoundException) { return c; } }
        return new[] { ("", "Match Windows") }.Concat(codes.Select(c => (c, Name(c)))).ToArray();
    }

    public static void Load(string code)
    {
        _t = new(); var ui = CultureInfo.InstalledUICulture;
        foreach (var c in code.Length > 0 ? new[] { code } : new[] { ui.TwoLetterISOLanguageName, ui.Name })
            foreach (var d in Folders())
                try
                {
                    var f = Directory.GetFiles(d, "*.json").FirstOrDefault(x => Path.GetFileNameWithoutExtension(x).Equals(c, StringComparison.OrdinalIgnoreCase)); // only names that exist in the folder
                    if (f != null) foreach (var kv in JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(f)) ?? new()) if (!string.IsNullOrEmpty(kv.Value)) _t[kv.Key] = kv.Value;
                }
                catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
    }
    public static string T(string s) => _t.TryGetValue(s, out var t) ? t : s;
    public static string T(string s, object a) => T(s).Replace("{0}", a.ToString());
}
