using System.Globalization;
using System.Text;

namespace Kitte.Core;

/// <summary>Acting while the user is still talking, with a turn-based model.
///
/// Speech recognition gives a growing partial transcript. Once it has enough
/// words and the speaker pauses briefly, the task starts on what was said so
/// far; later words reach the model as notes while it works ("still
/// speaking", then "finished speaking, full request"), without cancelling
/// the step it is on.</summary>
public static class SpeechIntent
{
    /// <summary>Words that leave a sentence hanging: wait for the rest.</summary>
    internal static readonly HashSet<string> Dangling =
    [
        "ו", "אז", "ואז", "של", "את", "עם", "על", "אל", "גם", "או", "כי", "אם", "לתוך", "בתוך", "ל", "ב", "ה", "ש",
        "and", "then", "to", "the", "a", "an", "with", "of", "on", "in", "into", "or", "for", "at", "from", "my", "your",
        // What comes next limits what was said ("all of them except…").
        "חוץ", "אבל", "אלא", "רק", "בתנאי", "except", "but", "unless", "only", "if",
        // Arithmetic left open ("שלוש כפול…"): wait for the other number.
        "כפול", "חלקי", "ועוד", "פלוס", "פחות", "מינוס", "בחזקת", "x", "×", "times", "plus", "minus", "divided", "by", "over",
    ];

    public static string Normalized(string text)
    {
        // Speech recognition puts direction marks (RLM) before Hebrew text:
        // drop them with the other invisible format characters.
        var b = new StringBuilder(text.Length);
        foreach (var r in text.Lower().EnumerateRunes())
        {
            if (Rune.GetUnicodeCategory(r) == UnicodeCategory.Format) continue;
            if (Rune.IsPunctuation(r)) b.Append(' '); else b.Append(r.ToString());
        }
        return b.ToString().Words().Joined(" ");
    }

    /// <summary>A sign that belongs to the letter before it (a vowel point, an accent).</summary>
    internal static bool IsMark(char c) => char.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;

    /// <summary>Letters and numbers stay, with their vowel points; everything else becomes a space.</summary>
    internal static string LettersOnly(string text)
    {
        var b = new StringBuilder(text.Length);
        var kept = false;
        foreach (var r in text.EnumerateRunes())
        {
            kept = Rune.IsLetter(r) || Rune.IsNumber(r) || kept && r.IsBmp && IsMark((char)r.Value);
            b.Append(kept ? r.ToString() : " ");
        }
        return b.ToString();
    }

    public static IReadOnlyList<string> Words(string text) => Normalized(text).Words();

    /// <summary>A partial transcript that can be acted on before the user finishes:
    /// at least <paramref name="minWords"/> words, not a yes/no/stop/goodbye, and not ending
    /// on a word that leaves the sentence hanging.</summary>
    public static bool IsActionable(string partial, int minWords = 3)
    {
        var w = Words(partial);
        if (w.Count < minWords || w.Count == 0 || Dangling.Contains(w[^1])) return false;
        return SmallTalk.Kind(partial) is null && !VoiceCommands.IsStop(partial) && VoiceCommands.Confirmation(partial) is null && !VoiceCommands.IsEndConversation(partial);
    }

    /// <summary>The same request said again, word for word or nearly so.</summary>
    public static bool IsAgain(string a, string b)
    {
        // (By the words that say something: "את זה" is in many sentences.)
        static HashSet<string> Telling(string t) { var w = Words(t); var kept = w.Where(x => !FirstStep.Light.Contains(x)).ToHashSet(); return kept.Count == 0 ? [.. w] : kept; }
        HashSet<string> x = Telling(a), y = Telling(b);
        return x.Count > 0 && y.Count > 0 && (double)x.Intersect(y).Count() / Math.Max(x.Count, y.Count) > 0.5;
    }

    /// <summary>True when <paramref name="now"/> says more than <paramref name="sent"/> (more or different words).</summary>
    public static bool HasNews(string sent, string now)
    {
        IReadOnlyList<string> a = Words(sent), b = Words(now);
        return b.Count > 0 && !a.SequenceEqual(b);
    }

    private static readonly HashSet<string> AnswerOpeners =
    [
        "מה", "מי", "איך", "למה", "מתי", "כמה", "איפה", "האם", "איזה", "איזו", "אילו", "מאיפה", "לאן", "כיצד", "מדוע", "מהו", "מהי",
        "what", "who", "how", "why", "when", "where", "which", "is", "are", "can", "does", "do",
    ];
    private static readonly string[] Askers =
    [
        "תסביר", "תסבירי", "תגיד לי", "תגידי לי", "תראה לי", "תראי לי", "תסכם", "תסכמי", "תחשב", "תחשבי", "תבדוק", "תבדקי", "תמצא", "תמצאי",
        "תספר", "תספרי", "תתרגם", "תתרגמי", "explain", "tell me", "show me", "summarize", "calculate", "find", "check", "translate",
    ];

    /// <summary>A question, or a request to see or know something: its answer belongs
    /// on the screen. Work orders ("open…", "send…") end silently.</summary>
    public static bool WantsAnswer(string text)
    {
        var t = Normalized(text);
        if (t.Has("?")) return true;
        if (AnswerOpeners.Contains(t.Split(' ')[0])) return true;
        return Askers.Any(a => t.Starts(a) || t.Has(" " + a));
    }

    /// <summary>Hebrew letters, points and signs.</summary>
    internal static bool IsHebrewText(string text) => text.Any(c => c is >= '\u0590' and <= '\u05FF');

    public static string LanguageHint(string text) => IsHebrewText(text) ? " Write every reply and note in Hebrew." : "";

    /// <summary>The first message of a task that started mid-sentence.</summary>
    public static string EarlyTask(string text) =>
        $"[Spoken request. The user is still talking; this is what they said so far]: {text}\n"
        + "Start on the clear first step right away. The rest of the request may arrive while you work; adjust to it when it does. If what they said so far is not yet a clear request (\"אתה יכול להמשיך\", \"תקשיב\"), do not ask and do not answer: use the wait action (2 seconds), with no words, and the rest will arrive. Speech recognition can mishear words: go by the most likely meaning."
        + LanguageHint(text);

    internal static bool IsEarlyTask(string message) => message.Starts("[Spoken request. The user is still talking");

    public static string StillSpeaking(string text) =>
        "[The user is still speaking: act, but write nothing to them before they finish. Everything they said so far]: " + text + LanguageHint(text);

    public static string Finished(string text) =>
        "[The user finished speaking. Their full request — carry it out now; anything you replied before was said before they had finished, so do not just acknowledge it or say you are done]: " + text + LanguageHint(text);
}
