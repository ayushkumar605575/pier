using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Pier;

/// <summary>
/// Finds files by the words in them, by asking the index that Windows Search keeps on this PC. Pier opens no file and builds no index of its own.
/// The connection is Windows' own search provider, which is local; the privacy check allows no other.
/// </summary>
internal static class Inside
{
    private const string Provider = "Provider=Search.CollatorDSO;Extended Properties='Application=Windows';";
    public const int Shortest = 3;

    /// <summary>The question in the index's language, or null if there is nothing to look for. Only letters and digits get through, so nothing typed can change its meaning.</summary>
    internal static string? Question(string q, int max)
    {
        var words = new string(q.Select(c => char.IsLetterOrDigit(c) || char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.SpacingCombiningMark ? c : ' ').ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(8).ToList();
        if (words.Sum(w => w.Length) < Shortest) return null;
        return $"SELECT TOP {max} System.ItemPathDisplay FROM SystemIndex WHERE SCOPE='file:' AND CONTAINS(System.Search.Contents, '{string.Join(" AND ", words.Select(w => $"\"{w}*\""))}') ORDER BY System.Search.Rank DESC";
    }

    /// <summary>Folders of programs and tools rather than the user's own files, as in the search for file names.</summary>
    internal static bool Skip(string path) => path.Contains("\\.") || path.Contains(@"\node_modules\", StringComparison.OrdinalIgnoreCase) || path.Contains(@"\__pycache__\", StringComparison.OrdinalIgnoreCase) || path.Contains(@"\site-packages\", StringComparison.OrdinalIgnoreCase) || path.Contains(@"\AppData\", StringComparison.OrdinalIgnoreCase);

    /// <summary>Full paths, best first. Null if Windows Search is off. Call it on another thread.</summary>
    public static List<string>? Find(string q, int max)
    {
        var found = new List<string>(); if (Question(q, max * 6) is not { } ask) return found; object? link = null, rows = null;
        static object? Call(object on, string name, BindingFlags how, params object[] args) => on.GetType().InvokeMember(name, how, null, on, args);
        try
        {
            if (Type.GetTypeFromProgID("ADODB.Connection") is not { } type || (link = Activator.CreateInstance(type)) == null) return null;
            Call(link, "CommandTimeout", BindingFlags.SetProperty, 4); Call(link, "Open", BindingFlags.InvokeMethod, Provider); rows = Call(link, "Execute", BindingFlags.InvokeMethod, ask); if (rows == null) return found;
            if (Call(rows, "EOF", BindingFlags.GetProperty) is false && Call(rows, "GetRows", BindingFlags.InvokeMethod, max * 6) is Array table) for (int i = 0; i < table.GetLength(1) && found.Count < max; i++) if (table.GetValue(0, i) is string path && path.Length > 0 && !Skip(path)) found.Add(path);
            return found;
        }
        catch (Exception e) when (e is COMException or InvalidCastException || e is TargetInvocationException { InnerException: COMException or InvalidCastException }) { return null; }
        finally
        {
            if (rows != null) Marshal.ReleaseComObject(rows);
            if (link != null) { try { Call(link, "Close", BindingFlags.InvokeMethod); } catch (Exception e) when (e is COMException or TargetInvocationException) { } Marshal.ReleaseComObject(link); }
        }
    }
}
