using System.Globalization;
using System.Text;

namespace Kitte.Core.Support;

/// <summary>What Swift's <c>String</c> does and C#'s does otherwise: length and
/// cutting by whole characters (an emoji, a letter with its vowel points), and
/// comparing letter by letter.</summary>
public static class Text
{
    /// <summary>How many characters a person would count.</summary>
    public static int CharCount(this string s)
    {
        var plain = true;
        foreach (var c in s) if (c >= 0x300 && !(c >= 0x5D0 && c <= 0x5EA)) { plain = false; break; }
        // ("\r\n" is one character.)
        if (plain) return s.Contains("\r\n", StringComparison.Ordinal) ? new StringInfo(s).LengthInTextElements : s.Length;
        return new StringInfo(s).LengthInTextElements;
    }

    /// <summary>The first <paramref name="n"/> characters, none of them cut in the middle.</summary>
    public static string First(this string s, int n)
    {
        if (n <= 0) return "";
        if (s.Length <= n) return s;
        var at = 0;
        for (var i = 0; i < n && at < s.Length; i++) at += StringInfo.GetNextTextElementLength(s, at);
        return s[..at];
    }

    /// <summary>The last <paramref name="n"/> characters.</summary>
    public static string Last(this string s, int n)
    {
        if (n <= 0) return "";
        if (s.Length <= n) return s;
        var starts = StringInfo.ParseCombiningCharacters(s);
        return starts.Length <= n ? s : s[starts[^n]..];
    }

    public static bool Has(this string s, string part) => s.Contains(part, StringComparison.Ordinal);
    public static bool Starts(this string s, string part) => s.StartsWith(part, StringComparison.Ordinal);
    public static bool Ends(this string s, string part) => s.EndsWith(part, StringComparison.Ordinal);
    public static int At(this string s, string part) => s.IndexOf(part, StringComparison.Ordinal);
    public static string With(this string s, string old, string now) => s.Replace(old, now, StringComparison.Ordinal);
    public static string Lower(this string s) => s.ToLowerInvariant();
    public static string Upper(this string s) => s.ToUpperInvariant();
    /// <summary>The words between spaces and line breaks, none of them empty.</summary>
    public static string[] Words(this string s) => s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
    /// <summary>The parts, empty ones too (Swift's <c>components(separatedBy:)</c>).</summary>
    public static string[] Parts(this string s, string by) => s.Split(by, StringSplitOptions.None);
    public static string Joined(this IEnumerable<string> parts, string by = "") => string.Join(by, parts);

    public static bool IsHebrew(char c) => c is >= '\u05D0' and <= '\u05EA';
    public static bool HasHebrew(this string s) { foreach (var c in s) if (IsHebrew(c)) return true; return false; }

    /// <summary>Lower case, and letters without their accents and vowel points.</summary>
    public static string Folded(this string s)
    {
        var b = new StringBuilder(s.Length);
        foreach (var c in s.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) b.Append(c);
        return b.ToString().Normalize(NormalizationForm.FormC).ToLowerInvariant();
    }

    /// <summary>A number the way code writes it ("1.5"), whatever the PC's language.</summary>
    public static string Plain(this double n, string? format = null) => n.ToString(format, CultureInfo.InvariantCulture);
    public static string Plain(this int n) => n.ToString(CultureInfo.InvariantCulture);
    /// <summary>A number from text, or nothing (Swift's <c>Double(text)</c>).</summary>
    public static double? Number(this string s) =>
        s.Length > 0 && !char.IsWhiteSpace(s[0]) && !char.IsWhiteSpace(s[^1])
        && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : null;
    public static int? Whole(this string s) => int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) ? n : null;
}

/// <summary>A result or what went wrong (Swift's <c>Result</c>).</summary>
public readonly record struct Outcome<T, TError>
{
    public bool Ok { get; private init; }
    public T? Value { get; private init; }
    public TError? Error { get; private init; }
    public static Outcome<T, TError> Success(T value) => new() { Ok = true, Value = value };
    public static Outcome<T, TError> Failure(TError error) => new() { Error = error };
}
