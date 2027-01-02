using System.Text.RegularExpressions;

namespace WinNotch.Core;

/// <summary>Finds the code to type in messages such as "Your WhatsApp code is 123-456".</summary>
public static partial class LoginCode
{
    // Only messages that talk about a code. A number on its own can be a price, a year or a phone number.
    [GeneratedRegex(@"\b(codes?|otp|passcode|one[- ]time|verification|verify|2fa|pin|c[oó]digo|codice|kode|код)\b|验证码|認証|कोड|ओटीपी", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Word();

    // 4 to 8 digits, also as 123-456 or 123 456, with at most a short prefix as in G-123456.
    [GeneratedRegex(@"(?<![\p{L}\d.,:/+#$€£₹*@-])(?<!\d{3} )(?:[A-Z]{1,3}-)?(?<code>\d{3}[- ]\d{3}|\d{4,8})(?![\p{L}\d%/*@]|[.,:-]\d| \d{3})", RegexOptions.CultureInvariant)]
    private static partial Regex Number();

    // "ending in 1234", "INR 2500", "Order 48213": numbers that are something else.
    [GeneratedRegex(@"(ending( in| with)?|a/c|acct|account|card|order|invoice|ticket|rs\.?|inr|usd|eur|gbp|call|phone|zip|pin ?code|postal code)[ :#]*(no\.?|number)?[ :#]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Other();

    /// <summary>The digits alone, or null when there is no code in it.</summary>
    public static string? Find(string text)
    {
        var words = Word().Matches(text);
        if (words.Count == 0) return null;
        string? best = null;
        var nearest = int.MaxValue;
        foreach (Match m in Number().Matches(text))
        {
            if (Other().IsMatch(text[..m.Index])) continue;
            foreach (Match w in words)
            {
                var gap = w.Index < m.Index ? m.Index - w.Index - w.Length : w.Index - m.Index - m.Length;
                if (gap < 80 && gap < nearest) (nearest, best) = (gap, m.Groups["code"].Value);
            }
        }
        return best is null ? null : string.Concat(best.Where(char.IsAsciiDigit));
    }
}
