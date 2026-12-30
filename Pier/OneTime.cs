using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Pier;

/// <summary>
/// Finds the sign-in code in a notification, so that one click can copy it. Without Windows calls. It would rather find nothing than the wrong number: the
/// text must speak of a code, the number must stand close to that word, and amounts, times, dates, phone, account and order numbers don't count.
/// Nothing is kept or written down here.
/// </summary>
internal static class OneTime
{
    private const RegexOptions How = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant; private static readonly TimeSpan Most = TimeSpan.FromMilliseconds(50); // the text comes from another program
    /// <summary>These can only mean a code for signing in or confirming.</summary>
    private static readonly Regex Sure = new(@"\b(?:otp|totp|2fa|passcode|one[- ]?time|(?:verification|verify|security|login|log-in|sign-?in|authentication|authori[sz]ation|access|confirmation|activation)[ -](?:code|pin|number)|verification|(?:best(?:ä|ae)tigungs|sicherheits|anmelde|verifizierungs|einmal|freigabe|zugangs)-?(?:code|pin|passwort|kennwort)|tan|c[óo]digo de (?:verificaci[óo]n|seguridad|acceso|confirmaci[óo]n|inicio)|clave (?:din[áa]mica|temporal|de un solo uso)|code (?:de|d['’])\s?(?:v[ée]rification|s[ée]curit[ée]|connexion|confirmation|validation|acc[èe]s|authentification)|code [àa] usage unique|codice (?:di|otp)|c[óo]digo de (?:verifica[çc][ãa]o|seguran[çc]a|acesso))\b|验证码|驗證碼|校验码|动态码|動態碼|动态密码|認証(?:コード|番号)|確認コード|ワンタイム|セキュリティコード|ओटीपी|सत्यापन कोड|인증번호|код подтверждения", How, Most);
    /// <summary>These may mean something else, so the number must stand right beside them.</summary>
    private static readonly Regex Maybe = new(@"\b(?:code|pin|kode|codice|c[óo]digo)\b(?![ -](?:reviews?|of|base|lines?|changes?|freeze|owners?|editor|quality|coverage)\b)|コード|कोड|код", How, Most);
    /// <summary>Other things that are called a code.</summary>
    private static readonly Regex Other = new(@"(?:promo(?:tional|tion)?|discount|coupon|voucher|gift|offer|referral|error|exit|status|zip|postal|post|area|country|dial(?:l?ing)?|source|dress|qr|bar|product|item|booking|order|tracking|branch|ifsc|swift|sort|tax|hsn|claude|vs|visual studio|rabatt|gutschein|fehler|länder|promoci[óo]n(?:al)?|descuento|error de|postleit|réduction|promotionnel)[ -]?$", How, Most);
    private static readonly Regex Number = new(@"(?<![A-Za-z0-9_.,:/+#*-])(?:[A-Z]{1,3}-(?=\d{4,8}\b))?(\d{4,8}|\d{3}[ -]\d{3}|\d{2}[ -]\d{2}[ -]\d{2}|(?=[A-Z0-9]*\d)(?=[A-Z0-9]*[A-Z])[A-Z0-9]{5,8})(?![A-Za-z0-9_%/:+*-]|[.,]\d|\s?(?:€|£|₹|\$|%|usd|eur|inr|gbp|rs\b))", RegexOptions.CultureInvariant, Most);
    /// <summary>What stands just before a number that is something else: an amount, the end of a card or account, an order, a date.</summary>
    private static readonly Regex NotAfter = new(@"(?:[€£₹$¥]|\b(?:rs\.?|inr|usd|eur|gbp|chf|amount|betrag|ending(?: in| with)?|ends (?:in|with)|xx+|a/c|acct?|account|card|karte|konto|order|bestellung|pedido|commande|invoice|rechnung|ticket|case|ref(?:erence)?|txn|room|raum|flight|version|build|port|call|tel|phone|since|in|on|at|by|until|jan\w*|feb\w*|mar\w*|apr\w*|may|june?|july?|aug\w*|sep\w*|oct\w*|nov\w*|dec\w*)(?: (?:no|nr|number|id))?)[.:#\s]*$", How, Most);

    /// <summary>The code as it should be pasted, without the space or line that only makes it easier to read. Null if there is none, or more than one that could be it.</summary>
    public static string? Find(string title, string text)
    {
        string s = title + " \n " + text; if (s.Length > 1200) s = s[..1200];
        try
        {
            var sure = Sure.Matches(s).Select(m => (m.Index, End: m.Index + m.Length, Sure: true)); var words = sure.Concat(Maybe.Matches(s).Where(m => !Other.IsMatch(s[Math.Max(0, m.Index - 24)..m.Index])).Select(m => (m.Index, End: m.Index + m.Length, Sure: false))).ToList(); if (words.Count == 0) return null;
            var all = new List<(string Code, int Far)>(); int fits = 0; string only = "";
            foreach (Match m in Number.Matches(s))
            {
                string before = s[Math.Max(0, m.Index - 24)..m.Index]; if (NotAfter.IsMatch(before) || Letters(m.Groups[1].Value) && !char.IsDigit(m.Value[^1]) && m.Value.Count(char.IsDigit) < 2 /* "WINDOW1S" */) continue;
                string code = new(m.Groups[1].Value.Where(char.IsLetterOrDigit).ToArray()); fits++; only = code; int far = int.MaxValue;
                foreach (var (at, end, certain) in words)
                {
                    int gap = m.Index >= end ? m.Index - end : at - (m.Index + m.Length); if (gap < 0) continue; string between = m.Index >= end ? s[end..m.Index] : s[(m.Index + m.Length)..at];
                    if (between.Any(c => c is '.' or '!' or '?' or ';' or '。' or '\n') && !(certain && gap < 12)) continue; if (gap > (certain ? 70 : m.Index >= end ? 14 : 30) || !certain && m.Index < end && !Belongs(between)) continue; if (Year(code) && gap > 6) continue;
                    far = Math.Min(far, gap + (certain ? 0 : 20));
                }
                if (far < int.MaxValue) all.Add((code, far));
            }
            if (all.Count == 0) return fits == 1 && !Year(only) && only.Length >= 5 && words.Any(w => w.Sure) ? only : null; // "Your verification code" as the title, and nothing but the number below it
            var best = all.OrderBy(x => x.Far).ToList(); return best.Count > 1 && best[0].Far == best[1].Far && best[0].Code != best[1].Code ? null : best[0].Code;
        }
        catch (RegexMatchTimeoutException) { return null; }
    }
    private static bool Letters(string s) => s.Any(char.IsLetter);
    private static bool Year(string s) => s.Length == 4 && s[0] is '1' or '2' && int.TryParse(s, out int y) && y is >= 1950 and < 2100;
    /// <summary>"482913 is your Google code": between the number and an uncertain word there must be something that connects them.</summary>
    private static bool Belongs(string between) => Regex.IsMatch(between, @"\b(?:is|as|ist|es|est|è|é|your|the|ihr|dein|su|tu|votre|ton|seu)\b|है|は", How, Most);
}
