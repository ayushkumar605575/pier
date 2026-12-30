using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace Pier;

/// <summary>
/// Tells whether a copied text looks like a password or an access key, so that the clipboard history leaves it out even if the program it came from didn't
/// mark it as secret. Without Windows calls. It knows the forms of the usual keys, and random-looking or typical passwords of one word. It can't know every
/// password: one made of ordinary words looks like any other text.
/// </summary>
internal static class Secrets
{
    private const RegexOptions How = RegexOptions.CultureInvariant; private static readonly TimeSpan Most = TimeSpan.FromMilliseconds(100); private const int Longest = 100_000;
    /// <summary>Keys with a form of their own: cloud services, code hosts, payment, chat, signed tokens, private keys, addresses with a password in them.</summary>
    private static readonly Regex Known = new(string.Join("|",
        @"\b(?:AKIA|ASIA)[0-9A-Z]{16}\b", @"\bgh[pousr]_[A-Za-z0-9]{30,}", @"\bgithub_pat_[A-Za-z0-9_]{30,}", @"\bgl(?:pat|dt|rt)-[A-Za-z0-9_-]{20,}", @"\bxox[abeoprs]-[A-Za-z0-9-]{10,}", @"\bsk-[A-Za-z0-9_-]{20,}", @"\b[srw](?:k|hsec)_(?:live|test)_[A-Za-z0-9]{16,}|\bwhsec_[A-Za-z0-9]{24,}",
        @"\bAIza[0-9A-Za-z_-]{35}", @"\bya29\.[0-9A-Za-z_-]{20,}", @"\bGOCSPX-[0-9A-Za-z_-]{20,}", @"\beyJ[A-Za-z0-9_-]{10,}\.eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}", @"\bnpm_[A-Za-z0-9]{36}\b", @"\bpypi-[A-Za-z0-9_-]{40,}", @"\bSG\.[A-Za-z0-9_-]{16,}\.[A-Za-z0-9_-]{16,}", @"\bhf_[A-Za-z0-9]{30,}",
        @"\b(?:dop|doo)_v1_[a-f0-9]{64}\b", @"\bshp(?:at|ca|pa|ss)_[a-fA-F0-9]{32}\b", @"\bAGE-SECRET-KEY-1[0-9A-Z]{50,}", @"-----BEGIN (?:[A-Z]+ ){0,3}PRIVATE KEY", @"\bAccountKey=[A-Za-z0-9+/=]{40,}", @"\botpauth://", @"\b[a-z][a-z0-9+.-]{1,20}://[^\s:/@]{1,80}:[^\s@/]{3,}@[^\s]"), How, Most);
    /// <summary>"password: ..." in a line or two.</summary>
    private static readonly Regex Named = new(@"(?:pass(?:word|wort|phrase)?|passwd|pwd|pw|kennwort|contraseña|clave|mot de passe|mdp|secret|token|api[ _-]?key|access[ _-]?key|密码|パスワード|पासवर्ड)[""']?\s*(?:[:=]|\bis\b)\s*[""']?([^\s""',;]{6,})", How | RegexOptions.IgnoreCase, Most);
    private const string Signs = "!@#$%^&*?+~";

    public static bool Looks(string? text)
    {
        if (text == null) return false; string s = text.Trim(); if (s.Length < 8) return false;
        try
        {
            if (Known.IsMatch(s.Length > Longest ? s[..Longest] : s)) return true;
            if (s.Length <= 300 && s.Count(c => c == '\n') <= 4) foreach (Match m in Named.Matches(s)) if (Word(m.Groups[1].Value, true)) return true;
            return Word(s, false);
        }
        catch (RegexMatchTimeoutException) { return false; }
    }
    /// <summary>A single word as password managers make them, or as people do to satisfy a website.</summary>
    /// <param name="named">The text itself calls it a password.</param>
    private static bool Word(string s, bool named)
    {
        if (s.Length < (named ? 6 : 8) || s.Length > 128 || s.Any(c => c <= ' ' || c > '~')) return false; // one word, of the signs that every keyboard has
        if (s.Contains("://") || s.Contains('\\') || Regex.IsMatch(s, @"^[\w.+-]+@[\w-]+(\.[\w-]+)+$", How, Most) || Regex.IsMatch(s, @"^(?:\.{0,2}/|~/|www\.)|^[\w-]+(?:\.[\w-]+)+(?:/|$)|^[\w.-]+\.[A-Za-z]{2,4}[0-9]?$", How, Most)) return false; // an address, a path or the name of a file
        if (s.Contains('=') || s.Contains('<') || s.Contains('"') || s.Contains('\'') || s.Contains('`') || s.Contains(';') || s.Contains('(') && s.Contains(')') || s.Contains('[') && s.Contains(']') || s.Contains('{') && s.Contains('}')) return false; // a piece of code or a formula
        bool low = s.Any(char.IsLower), up = s.Any(char.IsUpper), digit = s.Any(char.IsDigit); int signs = s.Count(c => !char.IsLetterOrDigit(c) && c is not ('-' or '_' or '.' or ',' or '/' or ':')); int kinds = (low ? 1 : 0) + (up ? 1 : 0) + (digit ? 1 : 0) + (signs > 0 ? 1 : 0);
        if (named) return kinds >= 2 && (digit || signs > 0);
        if (kinds < 3 || !digit && signs == 0) return false; if (kinds == 4 && s.Length <= 40 && s[0] is not ('#' or '@' or '$') && s.IndexOfAny(Signs.ToCharArray(), 1) > 0) return true; // "Summer2024!"
        return s.Length >= 10 && Turns(s) >= 0.45 * s.Length && s.Count(c => !char.IsLetter(c)) >= 2;
    }
    /// <summary>How often the kind of sign changes from one to the next. In names it seldom does; a capital letter at the start of a word doesn't count.</summary>
    private static int Turns(string s)
    {
        int n = 0; for (int i = 1; i < s.Length; i++) { int a = Kind(s[i - 1]), b = Kind(s[i]); if (a != b && !(a == 1 && b == 0)) n++; } return n;
        static int Kind(char c) => char.IsLower(c) ? 0 : char.IsUpper(c) ? 1 : char.IsDigit(c) ? 2 : 3;
    }
}
