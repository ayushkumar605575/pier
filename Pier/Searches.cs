using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Pier;

/// <summary>A search of the user's own: a short word, and the address of a site with a blank for what is typed after the word.</summary>
public sealed class WebSearch { public string Word { get; set; } = ""; public string Name { get; set; } = ""; public string Address { get; set; } = ""; }

/// <summary>"yt cats" in Launchpad opens that search in the user's browser. Pier itself sends nothing; the words reach the site, because they are in the address. Without Windows calls, except Open.</summary>
internal static class Searches
{
    /// <summary>Where the words go, and the word to look for on the site when its address is taken over.</summary>
    internal const string Blank = "{}", Sample = "pier";

    /// <summary>One word of at most twelve letters and digits that no command of Launchpad begins with.</summary>
    internal static bool Word(string w) => Regex.IsMatch(w, @"^\p{L}[\p{L}\p{M}\p{N}]{0,11}$") && !Search.Reserved(w);
    /// <summary>The page for these words, or null if the address isn't one. Whatever is typed is only a part of the path or of what follows it, never of the name of the site.</summary>
    internal static Uri? Page(string address, string words)
    {
        if (address.Length > 2000 || !address.Contains(Blank) || !Web(address.Replace(Blank, "x"), out var x) || !Web(address.Replace(Blank, "y"), out var y) || x.Authority != y.Authority) return null;
        return Web(address.Replace(Blank, Uri.EscapeDataString(words)), out var to) && to.Authority == x.Authority ? to : null;
        static bool Web(string a, out Uri to) => Uri.TryCreate(a, UriKind.Absolute, out to!) && (to.Scheme == Uri.UriSchemeHttps || to.Scheme == Uri.UriSchemeHttp) && to.UserInfo.Length == 0 && to.Host.Length > 0;
    }
    /// <summary>An address as it was copied from the browser after searching for the sample word, or from the browser's own list of searches (%s), with the blank in it. Null if there is no place for one.</summary>
    internal static string? Taken(string pasted)
    {
        string a = pasted.Trim().Replace("%7B%7D", Blank, StringComparison.OrdinalIgnoreCase).Replace("%s", Blank);
        if (!a.Contains(Blank)) { int at = a.LastIndexOf(Sample, StringComparison.OrdinalIgnoreCase); if (at < 0) return null; a = a[..at] + Blank + a[(at + Sample.Length)..]; }
        return Page(a, "x") == null ? null : a;
    }
    /// <summary>The result for "yt cats", or the site itself for "yt". Without a key, so nothing of it is counted or kept.</summary>
    internal static Found? Typed(List<WebSearch> all, string q)
    {
        if (all.Count == 0) return null; var parts = q.Trim().Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries); if (parts.Length == 0 || all.Find(s => s.Word.Equals(parts[0], StringComparison.CurrentCultureIgnoreCase)) is not { } s) return null;
        string words = parts.Length > 1 ? parts[1] : ""; if (Page(s.Address, words) is not { } to) return null; if (words.Length == 0) to = new Uri(to, "/");
        return new("Commands", words.Length == 0 ? s.Name : $"{s.Name}: {words}", L.T("{0}, in your browser", to.Host), "\uE721", null, null, () => Shell.Open(to.AbsoluteUri));
    }
}
