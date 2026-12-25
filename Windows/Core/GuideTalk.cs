namespace Kitte.Core;

/// <summary>(Swift's <c>GuideTalk.Move</c>; in C# that name is the method's.)</summary>
public enum GuideTalkMove { Next, Back, Again, Close }

/// <summary>What the user says to open the guide, and while it runs.</summary>
public static class GuideTalk
{
    public abstract record Request
    {
        public sealed record All : Request { public static readonly All It = new(); }
        public sealed record One(Ability Value) : Request;
    }

    /// <summary>Words that ask about this one.</summary>
    internal static HashSet<string> Words(this Ability a) => AbilityWords[a];

    private static readonly Dictionary<Ability, HashSet<string>> AbilityWords = new()
    {
        [Ability.Talk] = ["לשאול", "שאלות", "לדבר", "לענות", "ask", "asking", "questions", "talk"],
        [Ability.Text] = ["טקסט", "טקסטים", "מסומן", "לסמן", "לתרגם", "לקצר", "text", "selected", "selecting", "select", "translate"],
        [Ability.Work] = ["לעבוד", "משימות", "עבודות", "tasks", "jobs", "work"],
        [Ability.Tell] = ["לעקוב", "להודיע", "עדכונים", "כשמשהו", "קורה", "watching", "notify", "alerts"],
        [Ability.Teach] = ["ללמד", "ללמוד", "להראות", "teach", "learn", "demonstrate"],
        [Ability.Follow] = ["להסביר", "לצייר", "במקביל", "בזמן", "תוך", "כדי", "שמדברים", "explain", "explaining", "draw", "drawing", "while", "talking"],
        [Ability.Approve] = ["אישור", "אישורים", "לאשר", "לעצור", "בטיחות", "approve", "approval", "approvals", "stop", "safety"],
    };

    // ("תן לי דוגמאות" and "open the guide" are not here: they may be about
    // the answer or the page the user has. The brain can tell, and opens it.)
    internal static readonly string[] Openers =
    [
        "מה אתה יודע לעשות", "מה את יודעת לעשות", "מה אתה יכול לעשות", "מה את יכולה לעשות", "מה קייט יודע לעשות", "מה kite יודע לעשות", "מה קייט יכול לעשות",
        "מה אפשר לבקש ממך", "מה אני יכול לבקש ממך", "מה אני יכולה לבקש ממך", "מה אפשר לעשות איתך", "מה אפשר לעשות עם קייט", "מה היכולות שלך",
        "איך משתמשים בך", "איך להשתמש בך", "איך עובדים איתך", "איך לעבוד איתך", "איך משתמשים בקייט", "איך להשתמש בקייט",
        "תן לי הדרכה", "תני לי הדרכה", "תעשה לי הדרכה", "תראה לי הדרכה", "תתחיל הדרכה", "תתחיל את ההדרכה", "תריץ את ההדרכה", "רוצה הדרכה", "אפשר הדרכה", "תדריך אותי",
        "תראה לי מה אתה יודע", "תלמד אותי להשתמש בך",
        "what can you do", "what are you able to do", "what can i ask you", "what can kite do", "show me what you can do", "how do i use you", "how to use you", "how do i use kite", "how to use kite",
        "give me a tour", "teach me to use you", "teach me how to use you",
    ];
    /// <summary>The longest first, so that none is cut by a shorter one inside it.</summary>
    private static readonly string[] LongestFirst = [.. Openers.OrderByDescending(o => o.Length)];

    internal static readonly HashSet<string> Around =
    [
        "את", "לי", "לנו", "אני", "אתה", "בבקשה", "קצת", "קצרה", "קצר", "עכשיו", "שלך", "שלי", "עליך", "בך", "איתך", "על", "של", "עם", "איך", "להשתמש", "כאן", "פה", "בכלל", "הכל", "הכול", "לעשות", "אפשר", "דוגמאות", "דוגמה",
        "תגיד", "תגידי", "תראה", "תסביר", "ומה", "וגם", "כמה", "קייט", "בקייט", "הדרכה", "ההדרכה", "עוד", "לבקש", "ממך",
        "please", "me", "with", "some", "a", "an", "the", "of", "for", "to", "how", "you", "kite", "kitte", "about", "and", "your", "now", "short", "quick", "tell", "show", "here", "all", "on", "what", "can", "do", "things", "i", "use", "examples", "examples",
    ];

    private static string[] Said(string text) => SpeechIntent.LettersOnly(SpeechIntent.Normalized(Addressee.AfterWakeWord(text) ?? text)).Words();

    /// <summary>The words so far may turn out to be this: wait for the end of the
    /// sentence before acting.</summary>
    public static bool Maybe(string text)
    {
        var w = Said(text);
        var n = " " + w.Joined(" ") + " ";
        return w.Length <= 10 && Openers.Any(o => n.Has(" " + o + " "));
    }

    /// <summary>"מה אתה יודע לעשות?", "תן לי הדרכה על טקסט מסומן". Not "מה אתה יכול
    /// לעשות עם הקובץ הזה?": what is left over is about something else.</summary>
    public static Request? Asks(string text)
    {
        if (!Maybe(text)) return null;
        var n = " " + Said(text).Joined(" ") + " ";
        foreach (var o in LongestFirst) n = n.With(" " + o + " ", "  ");
        var left = n.Words().Where(w => !Around.Contains(w) && !Addressee.Fillers.Contains(w)).ToList();
        if (left.Count == 0) return Request.All.It;
        // A prefix: "בטקסט", "ואישורים".
        static string Bare(string w) => w.CharCount() > 3 && "בלהומכש".Has(w[..1]) ? w[1..] : w;
        foreach (var a in Abilities.All)
            if (left.All(w => a.Words().Contains(w) || a.Words().Contains(Bare(w)))) return new Request.One(a);
        return null;
    }

    internal static readonly IReadOnlyList<(HashSet<string> Words, GuideTalkMove Move)> Moves =
    [
        (["הבא", "הבאה", "הלאה", "קדימה", "תמשיך", "תמשיכי", "המשך", "דלג", "תדלג", "next", "continue", "skip", "forward"], GuideTalkMove.Next),
        (["אחורה", "הקודם", "הקודמת", "תחזור", "חזור", "חזרה", "back", "previous"], GuideTalkMove.Back),
        (["שוב", "again", "repeat"], GuideTalkMove.Again),
        (["סגור", "תסגור", "תסגרי", "לסגור", "די", "מספיק", "עצור", "תעצור", "תפסיק", "הבנתי", "תודה", "סיימנו", "סיימתי", "זהו", "close", "stop", "enough", "thanks", "done", "quit", "exit"], GuideTalkMove.Close),
    ];

    private static readonly HashSet<string> Beside = ["את", "זה", "ההדרכה", "לשלב", "השלב", "רבה", "עכשיו", "בבקשה", "פעם", "עוד", "go", "it", "the", "guide", "tour", "one", "step", "please", "thank", "you", "got"];

    /// <summary>While the guide runs. Anything else said is a request like any other.</summary>
    public static GuideTalkMove? Move(string text)
    {
        var w = Said(text);
        if (w.Length is 0 or > 4) return null;
        var whole = w.Joined(" ");
        if (whole is "עוד פעם" or "one more time") return GuideTalkMove.Again;
        if (whole is "got it" or "thank you") return GuideTalkMove.Close;
        foreach (var (set, move) in Moves)
            if (w.Any(set.Contains) && w.All(x => set.Contains(x) || Beside.Contains(x) || Addressee.Fillers.Contains(x))) return move;
        return null;
    }
}
