using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Pier;

/// <summary>
/// How often each app, command and settings page is opened from Launchpad, so that search can show the usual ones first. Kept in uses.json on
/// this PC. What was typed, files and window titles are never written down.
/// </summary>
internal static class Learn
{
    public sealed class Use { public double Score { get; set; } public DateTime Day { get; set; } }
    private const int Most = 300; private const double HalfLife = 30; // days until a use counts half
    private static Dictionary<string, Use>? _all; private static bool _unread; /* another program held the file: it isn't replaced in this session */ private static string FilePath => Path.Combine(Settings.Dir, "uses.json");
    private static Dictionary<string, Use> All
    {
        get
        {
            if (_all != null) return _all;
            try { if (File.Exists(FilePath)) _all = JsonSerializer.Deserialize<Dictionary<string, Use>>(Settings.ReadAll(FilePath)); } catch (JsonException) { } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _unread = true; }
            _all = (_all ?? new()).Where(u => u.Value != null && double.IsFinite(u.Value.Score)).GroupBy(u => Catalog.Current(u.Key)).ToDictionary(g => g.Key, g => g.MaxBy(u => u.Value.Score).Value); return _all;
        }
    }
    internal static double Faded(double score, double days) => score * Math.Pow(0.5, Math.Max(0, days) / HalfLife);
    /// <summary>What past use adds to a result's score: after one use it passes a slightly better match, after about five a clearly better one. What doesn't match is never shown.</summary>
    internal static double Bonus(double score) => Math.Min(40, 14 * Math.Log2(1 + Math.Max(0, score)));

    public static bool Any => All.Count > 0;
    public static double Bonus(Settings s, string? key) => s.LearnSearch && key != null && All.TryGetValue(key, out var u) ? Bonus(Faded(u.Score, (DateTime.Today - u.Day).TotalDays)) : 0;
    public static void Used(Settings s, string? key)
    {
        if (!s.LearnSearch || string.IsNullOrEmpty(key)) return; var all = All; double was = all.TryGetValue(key, out var u) ? Faded(u.Score, (DateTime.Today - u.Day).TotalDays) : 0;
        all[key] = new Use { Score = Math.Round(was + 1, 3), Day = DateTime.Today };
        if (all.Count > Most) foreach (var k in all.OrderBy(x => Faded(x.Value.Score, (DateTime.Today - x.Value.Day).TotalDays)).Take(all.Count - Most).Select(x => x.Key).ToList()) all.Remove(k);
        if (_unread) return; try { Directory.CreateDirectory(Settings.Dir); File.WriteAllText(FilePath + ".tmp", JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true })); File.Move(FilePath + ".tmp", FilePath, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
    public static bool Forget() { try { File.Delete(FilePath); _all = new(); _unread = false; return true; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; } }
}
