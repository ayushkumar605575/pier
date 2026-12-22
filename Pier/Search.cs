using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace Pier;

/// <summary>One line in the search results.</summary>
internal sealed record Found(string Section, string Title, string Detail, string Glyph, AppEntry? App, string? Path, Action? Run);

/// <summary>Search over apps, open windows, Windows settings and file names. All on this PC; what is typed is never stored.</summary>
internal static class Search
{
    public static List<Found> Run(App app, string q, FileNames? files)
    {
        var all = new List<Found>();
        if (Calculator.Answer(q) is { } sum) all.Add(new("Calculator", sum, q, "\uE8EF", null, null, null));
        IEnumerable<(T Item, int Score)> Best<T>(IEnumerable<T> from, Func<T, int> score, int max) => from.Select(x => (x, s: score(x))).Where(x => x.s > 0).OrderByDescending(x => x.s).Take(max).Select(x => (x.x, x.s));

        all.AddRange(Best(Catalog.Apps, a => Score(a.Name, q), 6).Select(x => new Found("Apps", x.Item.Name, "", "", x.Item, null, x.Item.Launch)));
        all.AddRange(Best(app.Tracker.Windows.Select(w => (Win: w, Title: w.Title)), w => Score(w.Title, q) is var s && s >= 50 ? s : 0, 4).Select(x => new Found("Open windows", x.Item.Title, x.Item.Win.App.Name, "", x.Item.Win.App, null, () => app.Restore(x.Item.Win))));
        all.AddRange(Best(Pages, p => Math.Max(Score(L.T(p.Title), q), Math.Max(Score(p.Title, q), p.Words.Split(' ').Max(w => w.StartsWith(q, StringComparison.OrdinalIgnoreCase) && q.Length > 1 ? 70 : 0))), 4).Select(x => new Found("Settings", L.T(x.Item.Title), "", "\uE713", null, null, () => Shell.Open("ms-settings:" + x.Item.Page))));
        var commands = Actions.CornerActions.Where(a => a is not ("launchpad" or "start")).Concat(new[] { "mute", "micmute" }).Concat(Actions.Names.Keys.Where(k => k.StartsWith("snap:"))).Select(a => (Name: Actions.Names[a], Do: (Action)(() => Actions.Run(a)))).Concat(new (string Name, Action Do)[] { (Theme.Dark ? "Switch Windows to light" : "Switch Windows to dark", Actions.ToggleDark), ("Sleep", () => Native.SetSuspendState(false, false, false)), ("Pier settings", app.ShowSettings) }).Concat(Profiles.All().Where(p => p != app.Settings.Profile).Select(p => (Name: L.T("Profile: {0}", p), Do: (Action)(() => Profiles.Switch(app, p)))));
        all.AddRange(Best(commands, c => Math.Max(Score(L.T(c.Name), q), Score(c.Name, q)) is var s && s >= 50 ? s : 0, 3).Select(x => new Found("Commands", L.T(x.Item.Name), "", "\uE756", null, null, x.Item.Do)));
        if (files != null && q.Length > 1) all.AddRange(files.Find(q, 7).Select(f => new Found("Files", System.IO.Path.GetFileName(f.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? f[..^4] : f), f.StartsWith(FileNames.Recent, StringComparison.OrdinalIgnoreCase) ? L.T("Recent") : System.IO.Path.GetDirectoryName(f) ?? "", "", null, f, () => Shell.Open(f))));
        return all;
    }

    /// <summary>How well a name fits what was typed; 0 is no match. "vsc" finds Visual Studio Code, and one typo is forgiven.</summary>
    public static int Score(string name, string q)
    {
        const StringComparison C = StringComparison.CurrentCultureIgnoreCase; if (q.Length == 0 || name.Length == 0) return 0;
        if (name.Equals(q, C)) return 110; if (name.StartsWith(q, C)) return 100;
        var words = name.Split(new[] { ' ', '-', '_', '.', '(', ')' }, StringSplitOptions.RemoveEmptyEntries);
        if (words.Any(w => w.StartsWith(q, C))) return 85;
        if (q.Length > 1 && string.Concat(words.Select(w => w[0])).StartsWith(q, C)) return 75;
        if (name.Contains(q, C)) return 60;
        var parts = q.Split(' ', StringSplitOptions.RemoveEmptyEntries); if (parts.Length > 1 && parts.All(p => name.Contains(p, C))) return 55;
        return q.Length >= 4 && words.Any(w => w.Length >= q.Length - 1 && OneTypo(w[..Math.Min(w.Length, q.Length)], q) | (w.Length > q.Length && OneTypo(w[..(q.Length + 1)], q)) | OneTypo(w[..Math.Min(w.Length, q.Length - 1)], q)) ? 30 : 0;
    }
    /// <summary>True if one wrong, missing, extra or swapped letter separates two words.</summary>
    private static bool OneTypo(string a, string b)
    {
        a = a.ToLower(CultureInfo.CurrentCulture); b = b.ToLower(CultureInfo.CurrentCulture); int i = 0; while (i < a.Length && i < b.Length && a[i] == b[i]) i++; if (i == 0) return false; // the first letter must be right
        string x = a[i..], y = b[i..]; if (x.Length == 0 || y.Length == 0) return x.Length + y.Length <= 1;
        return x[1..] == y[1..] || x[1..] == y || x == y[1..] || x.Length > 1 && y.Length > 1 && x[0] == y[1] && x[1] == y[0] && x[2..] == y[2..];
    }

    private static readonly (string Title, string Page, string Words)[] Pages =
    {
        ("Display", "display", "screen resolution scale hdr monitor brightness"), ("Night light", "nightlight", "blue warm"), ("Sound", "sound", "audio volume speaker microphone"), ("Notifications", "notifications", "alerts banner"), ("Focus", "quiethours", "disturb"),
        ("Power and battery", "powersleep", "sleep energy saver"), ("Storage", "storagesense", "disk space cleanup"), ("Multitasking", "multitasking", "snap desktops"), ("Clipboard", "clipboard", "copy paste history"), ("About this PC", "about", "version name specs ram processor"),
        ("Bluetooth", "bluetooth", "headphones pair device"), ("Printers and scanners", "printers", "print"), ("Mouse", "mousetouchpad", "pointer scroll"), ("Touchpad", "devices-touchpad", "gestures"), ("Keyboard settings", "keyboard", "keys repeat"),
        ("Network and internet", "network-status", "connection ip"), ("Wi-Fi networks", "network-wifi", "wireless wifi"), ("VPN", "network-vpn", "vpn"), ("Mobile hotspot", "network-mobilehotspot", "tether"), ("Airplane mode", "network-airplanemode", "flight"),
        ("Background", "personalization-background", "wallpaper desktop picture"), ("Colours", "colors", "colors accent dark light"), ("Lock screen", "lockscreen", "screensaver"), ("Taskbar", "taskbar", "tray"), ("Fonts", "fonts", "typeface"),
        ("Installed apps", "appsfeatures", "uninstall remove program"), ("Default apps", "defaultapps", "browser open with"), ("Startup apps", "startupapps", "boot autostart"), ("Accounts", "yourinfo", "user profile"), ("Sign-in options", "signinoptions", "password pin fingerprint hello face"),
        ("Date and time", "dateandtime", "clock timezone"), ("Language and region", "regionlanguage", "input locale"), ("Accessibility", "easeofaccess", "narrator magnifier contrast"), ("Privacy and security", "privacy", "permissions"), ("Microphone access", "privacy-microphone", "mic permission"), ("Camera access", "privacy-webcam", "webcam permission"), ("Windows Update", "windowsupdate", "patch"), ("Troubleshoot", "troubleshoot", "fix problem")
    };
}

/// <summary>Names of files in the user's own folders. Built when a search starts, kept in memory only, gone when Launchpad closes.</summary>
internal sealed class FileNames
{
    public static readonly string Recent = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
    private const int Most = 40000; private readonly List<string> _recent = new(), _all = new(); internal int Count => _all.Count;

    public static FileNames Read(CancellationToken stop)
    {
        var f = new FileNames(); var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 6, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
        try { f._recent.AddRange(new DirectoryInfo(Recent).EnumerateFiles("*.lnk").OrderByDescending(x => x.LastWriteTimeUtc).Take(150).Select(x => x.FullName)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), System.IO.Path.Combine(home, "Downloads"), Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), Environment.GetFolderPath(Environment.SpecialFolder.MyVideos) }.Distinct().Where(Directory.Exists))
            try
            {
                foreach (var p in new FileSystemEnumerable<string>(root, (ref FileSystemEntry e) => e.ToFullPath(), options) { ShouldRecursePredicate = (ref FileSystemEntry e) => !e.FileName.StartsWith(".") && !e.FileName.SequenceEqual("node_modules") && !e.FileName.SequenceEqual("__pycache__") })
                { if (stop.IsCancellationRequested || f._all.Count >= Most) return f; f._all.Add(p); }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return f;
    }

    public List<string> Find(string q, int max)
    {
        var parts = q.Split(' ', StringSplitOptions.RemoveEmptyEntries); if (parts.Length == 0) return new();
        bool Fits(string path) { var n = System.IO.Path.GetFileName(path.AsSpan()); foreach (var p in parts) if (!n.Contains(p, StringComparison.CurrentCultureIgnoreCase)) return false; return true; }
        var recent = _recent.Where(Fits).Take(3).ToList(); var names = recent.Select(r => System.IO.Path.GetFileName(r)[..^4]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return recent.Concat(_all.Where(p => Fits(p) && !names.Contains(System.IO.Path.GetFileName(p))).OrderByDescending(p => System.IO.Path.GetFileName(p).StartsWith(parts[0], StringComparison.CurrentCultureIgnoreCase)).ThenBy(p => p.Length)).Take(max).ToList();
    }
}

/// <summary>Sums, percentages and unit conversions: "12*(3+4)", "15% of 240", "5 km to miles".</summary>
internal static class Calculator
{
    private static readonly Dictionary<string, (string Kind, double Factor)> Units = Table();
    private static Dictionary<string, (string, double)> Table()
    {
        var t = new Dictionary<string, (string, double)>(StringComparer.OrdinalIgnoreCase); void Add(string kind, double f, string names) { foreach (var n in names.Split(' ')) t[n] = (kind, f); }
        Add("m", 1, "m metre metres meter meters"); Add("m", 1000, "km kilometre kilometres kilometer kilometers"); Add("m", 0.01, "cm centimetres centimeters"); Add("m", 0.001, "mm"); Add("m", 1609.344, "mi mile miles"); Add("m", 0.9144, "yd yard yards"); Add("m", 0.3048, "ft foot feet"); Add("m", 0.0254, "in inch inches");
        Add("kg", 1, "kg kilo kilos kilogram kilograms"); Add("kg", 0.001, "g gram grams"); Add("kg", 1e-6, "mg"); Add("kg", 1000, "t tonne tonnes"); Add("kg", 0.45359237, "lb lbs pound pounds"); Add("kg", 0.028349523125, "oz ounce ounces");
        Add("l", 1, "l litre litres liter liters"); Add("l", 0.001, "ml"); Add("l", 3.785411784, "gal gallon gallons"); Add("l", 0.2365882365, "cup cups");
        Add("s", 1, "s sec second seconds"); Add("s", 60, "min minute minutes"); Add("s", 3600, "h hr hour hours"); Add("s", 86400, "day days"); Add("s", 604800, "week weeks");
        Add("b", 1, "b byte bytes"); Add("b", 1e3, "kb"); Add("b", 1e6, "mb"); Add("b", 1e9, "gb"); Add("b", 1e12, "tb"); Add("b", 1024, "kib"); Add("b", 1048576, "mib"); Add("b", 1073741824, "gib"); Add("b", 1099511627776, "tib");
        Add("v", 1, "kmh km/h kph"); Add("v", 1.609344, "mph"); Add("v", 3.6, "m/s"); Add("temp", 0, "c celsius °c"); Add("temp", 1, "f fahrenheit °f"); Add("temp", 2, "k kelvin"); return t;
    }

    public static string? Answer(string q)
    {
        if (q.Length is < 2 or > 200) return null; bool comma = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator == ","; string s = comma ? q.Replace(',', '.') : q.Replace(",", "");
        var m = Regex.Match(s, @"^\s*(.+?)\s*([a-z°/]+)\s+(?:to|in|as|=)\s+([a-z°/]+)\s*$", RegexOptions.IgnoreCase);
        if (m.Success && Units.TryGetValue(m.Groups[2].Value, out var a) && Units.TryGetValue(m.Groups[3].Value, out var b) && a.Kind == b.Kind && Evaluate(m.Groups[1].Value) is double v)
        {
            double r = a.Kind != "temp" ? v * a.Factor / b.Factor : FromKelvin(b.Factor, a.Factor switch { 0 => v + 273.15, 1 => (v - 32) * 5 / 9 + 273.15, _ => v }); return Text(r, a.Kind == "temp" ? 2 : 6) + " " + m.Groups[3].Value;
        }
        if (!Regex.IsMatch(s, @"[-+*/^%×÷(]") || Regex.IsMatch(s, @"^\s*-?[\d.]+\s*$") || !s.Any(char.IsDigit)) return null;
        return Evaluate(s) is double x ? Text(x, 10) : null;
    }
    private static double FromKelvin(double kind, double k) => kind switch { 0 => k - 273.15, 1 => (k - 273.15) * 9 / 5 + 32, _ => k };
    private static string Text(double v, int digits) { v = v == 0 ? 0 : v; return Math.Abs(v) is >= 1e15 or (< 1e-6 and > 0) ? v.ToString("G10", CultureInfo.CurrentCulture) : Math.Round(v, digits).ToString("0." + new string('#', digits), CultureInfo.CurrentCulture); }

    private static double? Evaluate(string s)
    {
        s = Regex.Replace(s, @"%\s*of\b", "/100*", RegexOptions.IgnoreCase).Replace('×', '*').Replace('÷', '/').Replace(" ", ""); int i = 0; bool bad = false, percent = false;
        double Sum()
        {
            double v = Product(); percent = false;
            while (!bad && i < s.Length && s[i] is '+' or '-' && i < s.Length) { char c = s[i++]; double r = Product(); if (percent) r *= v; percent = false; v = c == '+' ? v + r : v - r; } // 200 + 10% is 220
            return v;
        }
        double Product() { double v = Sign(); while (!bad && i < s.Length && s[i] is '*' or '/' && i < s.Length) { char c = s[i++]; double r = Sign(); percent = false; v = c == '*' ? v * r : v / r; } return v; }
        double Sign() { if (i < s.Length && s[i] == '-') { i++; return -Sign(); } if (i < s.Length && s[i] == '+') { i++; return Sign(); } double v = Value(); if (i < s.Length && s[i] == '^') { i++; v = Math.Pow(v, Sign()); } return v; }
        double Value()
        {
            double v; percent = false; if (i >= s.Length) { bad = true; return 0; }
            if (s[i] == '(') { i++; v = Sum(); if (i < s.Length && s[i] == ')') i++; else bad = true; }
            else if (char.IsLetter(s[i]))
            {
                int k = i; while (i < s.Length && char.IsLetter(s[i])) i++; string n = s[k..i].ToLowerInvariant(); if (n == "pi") v = Math.PI; else if (n == "e") v = Math.E;
                else if (i < s.Length && s[i] == '(') { double x = Value(); v = n switch { "sqrt" => Math.Sqrt(x), "sin" => Math.Sin(x * Math.PI / 180), "cos" => Math.Cos(x * Math.PI / 180), "tan" => Math.Tan(x * Math.PI / 180), "ln" => Math.Log(x), "log" => Math.Log10(x), "abs" => Math.Abs(x), "round" => Math.Round(x), _ => double.NaN }; } else { bad = true; return 0; }
            }
            else { int k = i; while (i < s.Length && (char.IsAsciiDigit(s[i]) || s[i] == '.')) i++; if (!double.TryParse(s.AsSpan(k, i - k), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out v)) { bad = true; return 0; } }
            while (i < s.Length && s[i] == '%') { i++; v /= 100; percent = true; }
            return v;
        }
        double result = Sum(); return bad || i < s.Length || !double.IsFinite(result) ? null : result;
    }
}
