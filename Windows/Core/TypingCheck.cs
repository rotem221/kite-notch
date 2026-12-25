using System.Globalization;
using System.Text;

namespace Kitte.Core;

/// <summary>Did typed text reach the field that has the keyboard? A field that shows
/// something else means the keys went elsewhere (or the app dropped them), and
/// the brain should take another way instead of typing again.</summary>
public static class TypingCheck
{
    /// <summary>Letters and digits only: apps reformat dates, times and spaces.</summary>
    internal static string Plain(string s)
    {
        var b = new StringBuilder(s.Length);
        foreach (var r in s.Lower().EnumerateRunes())
            if (Rune.GetUnicodeCategory(r) is <= UnicodeCategory.OtherLetter or UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark
                or UnicodeCategory.DecimalDigitNumber or UnicodeCategory.LetterNumber or UnicodeCategory.OtherNumber) b.Append(r);
        return b.ToString();
    }

    /// <summary>True: the field does not hold the text. False: it does. Null: cannot tell.</summary>
    public static bool? Missed(string typed, string? fieldValue)
    {
        if (fieldValue is null || typed.AsSpan().IndexOfAny("\n\r\v\f\u0085\u2028\u2029\t") >= 0
            || fieldValue.Has("\uFFFC")) return null; // (a name turned into a chip)
        var want = Plain(typed);
        if (want.CharCount() < 2) return null;
        return !Plain(fieldValue).Has(want.Last(12));
    }
}
