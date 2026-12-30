namespace Kitte.Core;

/// <summary>The quicker start and the shorter pauses, together, so that the two ways can
/// be compared on the same sentences.</summary>
public static class Pace
{
    public static bool Quick { get; set; } = true;
    /// <summary>The shown cursor sets out for the next place while the screen settles after this step.</summary>
    public static bool HeadsOn { get; set; } = true;
    /// <summary>How long the parts of a step took: numbers only, for the log.</summary>
    public static Action<string>? Note { get; set; }
}

/// <summary>Is there something to do in the words said so far? Starting on "אני רוצה
/// שתעשה לי" only makes the brain answer "wait", and those seconds are lost;
/// "תפתח את הפתקים" can be done while the rest is still being said.</summary>
public static class FirstStep
{
    public enum Clarity
    {
        /// <summary>An action and what it is about.</summary>
        Clear,
        /// <summary>Only the way in: calling, wanting, an action with nothing after it yet.</summary>
        Opening,
        /// <summary>Neither (a question, a description).</summary>
        Unknown,
    }

    /// <summary>Verbs that say nothing yet about what to do.</summary>
    internal static readonly HashSet<string> General =
    [
        "תעשה", "תעשי", "תתחיל", "תתחילי", "תראה", "תראי", "תסתכל", "תסתכלי", "תעזור", "תעזרי", "תנסה", "תנסי", "תוכל", "תוכלי", "תמשיך", "תמשיכי",
        "תרצה", "תצטרך", "תצטרכי", "לעשות", "go", "start", "continue",
    ];
    /// <summary>Words after an action that do not say what it is about.</summary>
    internal static readonly HashSet<string> Light =
    [
        .. SpeechIntent.Dangling,
        "לי", "לנו", "רגע", "שנייה", "שניה", "בבקשה", "עכשיו", "פשוט", "קצת", "משהו", "כל", "איזה", "איזו", "אותו", "אותה", "אותם", "אם", "אפשר", "אני", "אתה", "רוצה", "צריך", "צריכה", "יש", "אה", "אמ", "שם", "פה", "כאן", "אז", "ואז", "אחרי",
        "me", "us", "please", "now", "just", "something", "some", "it's", "i", "you", "want", "need", "um", "uh", "all", "there", "here", "then",
    ];
    /// <summary>Said on the way to a request.</summary>
    internal static readonly HashSet<string> Ways =
    [
        "תקשיב", "תקשיבי", "תשמע", "תשמעי", "שומע", "שומעת", "תגיד", "תגידי", "אני", "אתה", "את", "רוצה", "צריך", "צריכה", "יש", "לי", "טוב", "אוקיי", "אוקי", "בסדר",
        "עכשיו", "קייט", "היי", "okay", "ok", "so", "hey", "listen", "i", "want", "need", "you", "well", "now",
    ];

    private static List<string> Stems(string text) => [.. SpeechIntent.Words(text).Select(w =>
        // "ותפתח", "שתפתח": the action inside.
        w.CharCount() > 4 && (w[0] is 'ו' or 'ש') && w[1] == 'ת' ? w[1..] : w)];

    /// <summary>Actions whose first word of content is mostly all there is to know
    /// ("open the notes"); "change the amount" still needs to say of what.</summary>
    internal static readonly HashSet<string> Opens =
    [
        "תפתח", "תפתחי", "פתח", "פתחי", "לפתוח", "תסגור", "תסגרי", "סגור", "לסגור", "תגלול", "תגללי", "גלול", "לגלול", "תיכנס", "תיכנסי", "תכנס", "תכנסי", "היכנס", "להיכנס", "להכנס",
        "תחזור", "תחזרי", "תסכם", "תסכמי", "לסכם", "תתרגם", "תתרגמי", "לתרגם", "open", "close", "scroll", "launch", "play", "summarize", "translate", "quit",
    ];

    private static readonly HashSet<string> GoingOn = ["של", "עם", "על", "אל", "בתוך", "לתוך", "of", "with", "from", "in", "on", "for", "to", "named", "called", "לא", "no", "רגע", "wait",
        "חוץ", "אבל", "אלא", "רק", "בתנאי", "אם", "except", "but", "unless", "only", "if"];
    private static readonly HashSet<string> ThenWords = ["and", "then", "אז", "אחרי"];
    private static readonly HashSet<string> NoInfinitives = ["להיות", "לפני", "לכאן", "לשם", "למה", "למעלה", "למטה", "לגבי", "לאחר"];
    private static readonly HashSet<string> Wishes = ["צריך", "צריכה", "רוצה", "need", "want"];

    public static Clarity ClarityOf(string text) => Read(text).Clarity;

    /// <summary>In the middle of a flow of words: is what was said enough to begin with?
    /// <paramref name="next"/> is the word just heard: "של", "with" say that the thing itself
    /// is still being told.
    /// <paramref name="given"/>: how many of the words were already passed on; then what counts
    /// is an action that says something after them.</summary>
    public static bool Ready(string settled, string? next, int given = 0)
    {
        var r = Read(settled, given);
        if (r.Clarity != Clarity.Clear) return false;
        var n = next is null ? null : SpeechIntent.Normalized(next);
        if (n is not null && GoingOn.Contains(n)) return false;
        if (r.Content >= 2) return true;
        // One word is enough only when the sentence turned to something else
        // ("open the notes and…"); "open the edit… form" is still being told.
        if (r.Opens && r.GoesOn) return true;
        if (!r.Opens || n is null) return false;
        return n.Starts("ו") || ThenWords.Contains(n) || Addressee.CommandWords.Contains(n) || Addressee.IsRequestVerb(n);
    }

    /// <summary>The last action said, and how many words tell what it is about.</summary>
    private static (Clarity Clarity, int Content, bool Opens, bool GoesOn) Read(string text, int given = 0)
    {
        var w = Stems(text);
        if (w.Count == 0) return (Clarity.Opening, 0, false, false);
        bool Acts(int i)
        {
            var x = w[i];
            // ("מה כתוב כאן": what is written, not "write".)
            if (General.Contains(x) || i > 0 && x == "כתוב") return false;
            if (Addressee.CommandWords.Contains(x) || Addressee.IsRequestVerb(x)) return true;
            // "רוצה לשנות", "אפשר לפתוח": by its form too, not only the listed ones.
            var doing = Addressee.Infinitives.Contains(x) || x.CharCount() >= 4 && x.Starts("ל") && !NoInfinitives.Contains(x);
            return doing && w.Skip(Math.Max(0, i - 2)).Take(i - Math.Max(0, i - 2)).Any(b => Addressee.WantWords.Contains(b) || General.Contains(b) || b is "יכול" or "יכולה");
        }
        var acts = Enumerable.Range(0, w.Count).Select(Acts).ToList();
        var best = (Content: 0, Opens: false, GoesOn: false);
        for (var i = 0; i < w.Count; i++)
        {
            if (!acts[i]) continue;
            var after = Enumerable.Range(i + 1, w.Count - i - 1).TakeWhile(j => !acts[j]).Where(j => !Light.Contains(w[j]) && !General.Contains(w[j])).ToList();
            if (after.Count == 0 || after[^1] < given || after.Count <= best.Content) continue;
            best = (after.Count, Opens.Contains(w[i]), acts.Skip(after[^1] + 1).Any(a => a));
        }
        if (best.Content > 0 && !SpeechIntent.Dangling.Contains(w[^1])) return (Clarity.Clear, best.Content, best.Opens, best.GoesOn);
        if (acts.Contains(true) || w.Any(General.Contains)) return (Clarity.Opening, best.Content, best.Opens, false);
        // No action at all: a question is a request of its own, but not "what I need from you is".
        if (w.Any(Wishes.Contains)) return (Clarity.Opening, 0, false, false);
        if (SpeechIntent.WantsAnswer(text)) return (Clarity.Unknown, 0, false, false);
        return (w.Take(3).Any(Ways.Contains) ? Clarity.Opening : Clarity.Unknown, 0, false, false);
    }
}
