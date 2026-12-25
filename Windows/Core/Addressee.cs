namespace Kitte.Core;

/// <summary>Always-on listening: is this speech meant for Kitte?
///
/// The microphone stays open, but speech only becomes a request when:
/// - it starts with the wake word ("קייט" / "Kitte"), or
/// - the user is already talking with it (engaged: a task is running, it
///   asked something, or it answered a few seconds ago), or
/// - it clearly reads as an instruction to the computer (an imperative like
///   "תפתח" / "open" together with something on the screen or an app).
/// During a call (another app holds the microphone) only the wake word counts.
/// Fillers, very short words and phrases aimed at other people are ignored;
/// "תודה" / "זהו" ends the conversation.</summary>
public sealed record AddressContext
{
    /// <summary>In a conversation with the assistant right now.</summary>
    public bool Engaged { get; init; }
    /// <summary>Another app is using the microphone (Teams, Zoom, Meet…).</summary>
    public bool InCall { get; init; }
    /// <summary>The assistant asked a question or wants a yes/no.</summary>
    public bool AwaitingAnswer { get; init; }
    /// <summary>Names of running apps (lower-cased), to recognise "open Notes".</summary>
    public ValueList<string> AppNames { get; init; }
    /// <summary>The pending answer is an approval: only a clear yes or no settles it.</summary>
    public bool AwaitingYesNo { get; init; }
    /// <summary>Kitte finished (or answered) a task a moment ago: "תמשיך" goes on with it.</summary>
    public bool AfterTask { get; init; }
    /// <summary>Kitte is in the middle of a task: "wait" is for it, like "stop".</summary>
    public bool Working { get; init; }
    /// <summary>The user just turned listening on by hand: what they say next is for Kitte.</summary>
    public bool JustCalled { get; init; }

    public AddressContext(bool engaged = false, bool inCall = false, bool awaitingAnswer = false, IReadOnlyList<string>? appNames = null, bool awaitingYesNo = false, bool afterTask = false, bool working = false, bool justCalled = false)
    {
        JustCalled = justCalled;
        Working = working;
        AwaitingYesNo = awaitingYesNo;
        AfterTask = afterTask;
        Engaged = engaged;
        InCall = inCall;
        AwaitingAnswer = awaitingAnswer;
        AppNames = (appNames ?? []).ToValueList();
    }
}

/// <summary>Written out, the words stand between quote marks, as in Swift: that is what the log leaves out.</summary>
public abstract record AddressVerdict
{
    /// <summary>Meant for the assistant; the text without the wake word ("" = only the wake word).</summary>
    public sealed record Addressed(string Value) : AddressVerdict { public override string ToString() => $"addressed({Quoted.Of(Value)})"; }
    /// <summary>Might be: ask before acting.</summary>
    public sealed record Maybe(string Value) : AddressVerdict { public override string ToString() => $"maybe({Quoted.Of(Value)})"; }
    public sealed record Ignore(string Reason) : AddressVerdict { public override string ToString() => $"ignore(reason: {Quoted.Of(Reason)})"; }
    /// <summary>"תודה", "זהו": stop listening for follow-ups.</summary>
    public sealed record EndConversation : AddressVerdict { public static readonly EndConversation It = new(); public override string ToString() => "endConversation"; }
}

public static class Addressee
{
    /// <summary>Ways speech recognition writes the name (Hebrew and English).</summary>
    internal static readonly string[] WakeWords =
    [
        "היי קייט", "הי קייט", "היי קיט", "קייט", "קיט", "קייט,",
        // How the Hebrew recognizer writes the name: "קייט" comes out as "כעת".
        "היי כעת", "הי כעת", "כעת", "היי קיץ", "קיץ",
        "hey kite", "hi kite", "hey kate", "kite", "kate",
        // As it is written.
        "hey kitte", "hi kitte", "kitte", "hey kitty", "hi kitty",
    ];

    /// <summary>How the programs of `IsChatApp` begin.</summary>
    private static readonly string[] ChatApps =
    [
        "claude", "chatgpt", "codex", "whatsapp", "phoneexperiencehost", "telegram", "unigram",
        "slack", "teams", "ms-teams", "msteams", "discord", "signal",
    ];

    /// <summary>Apps where speech is often dictated to a person or to another AI.</summary>
    public static bool IsChatApp(string? appId) => appId?.Lower() is { } id && ChatApps.Any(id.Starts);

    /// <summary>Imperatives and request verbs that go to a computer helper.</summary>
    internal static readonly HashSet<string> CommandWords =
    [
        // Hebrew imperatives (masc./fem., with and without ת)
        "תפתח", "תפתחי", "פתח", "פתחי", "תסגור", "תסגרי", "סגור", "סגרי", "תלחץ", "תלחצי", "לחץ", "לחצי",
        "תחפש", "תחפשי", "חפש", "חפשי", "תכתוב", "תכתבי", "כתוב", "כתבי", "תקליד", "תקלידי", "הקלד",
        "תגלול", "תגללי", "גלול", "תעבור", "תעברי", "עבור", "תראה", "תראי", "הראה", "תציג", "תציגי", "הצג",
        "תמצא", "תמצאי", "מצא", "תבדוק", "תבדקי", "בדוק", "תשמור", "תשמרי", "שמור", "תעתיק", "תעתיקי", "העתק",
        "תדביק", "תדביקי", "הדבק", "תמחק", "תמחקי", "מחק", "תשלח", "תשלחי", "שלח", "תוריד", "תורידי", "הורד",
        "תעלה", "תעלי", "תגדיל", "תגדילי", "הגדל", "תקטין", "תקטיני", "הקטן", "תסמן", "תסמני", "סמן",
        "תחשב", "תחשבי", "חשב", "תנגן", "תנגני", "נגן", "תעצור", "תעצרי", "תפעיל", "תפעילי", "הפעל",
        "תכבה", "תכבי", "כבה", "תדליק", "תדליקי", "תרשום", "תרשמי", "תקרא", "תקראי", "תסביר", "תסבירי", "הסבר",
        "תתרגם", "תתרגמי", "תרגם", "תסדר", "תסדרי", "תמלא", "תמלאי", "תצייר", "תציירי", "צייר", "תקבע", "תקבעי",
        "תזיז", "תזיזי", "תגרור", "תגררי", "תחזור", "תחזרי", "תוסיף", "תוסיפי", "הוסף", "תשנה", "תשני", "שנה",
        "תכנס", "תכנסי", "תיכנס", "תיכנסי", "היכנס", "תצא", "תצאי", "תתחיל", "תתחילי", "תמשיך", "תמשיכי", "תעשה", "תעשי",
        "תקצר", "תקצרי", "תנסח", "תנסחי", "תענה", "תעני",
        // English
        "shorten", "rewrite", "open", "close", "click", "search", "type", "scroll", "show", "find", "check", "save", "copy", "paste",
        "delete", "send", "download", "upload", "zoom", "play", "pause", "go", "switch", "select", "fill", "read",
        "explain", "translate", "draw", "move", "drag", "calculate", "launch", "start", "continue", "undo",
        "write", "create", "add", "remove", "press", "turn", "quit", "compare", "summarize", "book", "schedule", "mark", "highlight", "rename", "print",
    ];

    /// <summary>Words that open with ת but are not a request ("תודה", "תמיד", nouns).</summary>
    internal static readonly HashSet<string> NotVerbs =
    [
        "תודה", "תמיד", "תמונה", "תמונות", "תשובה", "תשובות", "תוצאה", "תוצאות", "תאריך", "תוכנית", "תכנית", "תוכנה",
        "תפריט", "תיקייה", "תוכן", "תקציר", "תרגום", "תהליך", "תינוק", "תינוקת", "תחנה", "תקופה", "תקשורת", "תכלס",
        "תאמין", "תאמיני", "תשמע", "תשמעי", "תקשיב", "תקשיבי", "תגיד", "תגידי", "תבין", "תביני", "תחשוב", "תחשבי",
        "תיכף", "תכף", "תור", "תורה", "תפוז", "תפוח", "תפקיד", "תשלום", "תנאי", "תחום", "תמורה", "תלמיד", "תלמידה",
        "תאכל", "תאכלי", "תשתה", "תשתי", "תלך", "תלכי", "תבוא", "תבואי", "תביא", "תביאי", "תישן", "תישני", "תרגע", "תירגע",
    ];

    /// <summary>A Hebrew second-person verb opening the sentence ("תארגני", "תזמין",
    /// "ותכין"): a request by its form, without listing every verb. Verbs a
    /// person says to another person in the room ("תביא", "תלך") are left out.</summary>
    internal static bool IsRequestVerb(string w) =>
        w.Length is >= 4 and <= 8 && w.StartsWith('ת') && !NotVerbs.Contains(w) && w.All(Text.IsHebrew);

    private static readonly string[] TellOpeners =
    [
        "תגיד לי כש", "תגידי לי כש", "תגיד לי ברגע ש", "תודיע לי כש", "תודיעי לי כש", "תודיע לי ברגע ש", "תעדכן אותי כש", "תעדכני אותי כש", "תעדכן אותי ברגע ש",
        "tell me when", "tell me once", "let me know when", "notify me when",
    ];
    private static readonly string[] TellOfAPerson =
    [
        "תגיד לי כשאתה", "תגידי לי כשאת", "תודיע לי כשאתה", "תודיעי לי כשאת", "תעדכן אותי כשאתה", "תעדכני אותי כשאת", "tell me when you", "let me know when you",
    ];
    private static readonly HashSet<string> Homeward = ["הביתה", "לשם", "לפה", "לכאן", "אליי", "אלי"];

    /// <summary>"תגיד לי כש…": telling later, when something happens on the screen.
    /// (People ask each other too: "תגיד לי כשאתה מגיע".)</summary>
    internal static bool AsksToBeTold(string n)
    {
        // "תגיד לי כשתגיע": to a person. ("כשתגיע הודעה" is not.)
        var w = n.Words();
        var i = Array.FindIndex(w, x => x.Starts("כשת"));
        if (i >= 0 && (i == w.Length - 1 || Homeward.Contains(w[i + 1]))) return false;
        return Contains(n, TellOpeners) && !Contains(n, TellOfAPerson);
    }

    /// <summary>How a short correction to Kitte starts ("לא, ההוא", "דווקא השני").</summary>
    internal static readonly string[] CorrectionOpeners =
    [
        "לא", "רגע", "דווקא", "בעצם", "עכשיו", "ועכשיו", "ואז", "אחר כך", "ההוא", "ההיא", "השני", "השנייה", "הבא", "הקודם", "עוד", "פחות", "יותר", "שוב", "גם",
        "no", "wait", "actually", "the other", "next", "again", "more", "less",
    ];

    /// <summary>Infinitives of things Kitte does ("לבדוק", "לחפש").</summary>
    internal static readonly HashSet<string> Infinitives =
    [
        "לבדוק", "לחפש", "לפתוח", "לסגור", "לכתוב", "לשלוח", "לעשות", "למצוא", "לקרוא", "להראות", "להציג", "לסכם",
        "לחקור", "לסדר", "למחוק", "לשמור", "לתרגם", "להוריד", "להעלות", "לחשב", "לנגן", "לגלול", "ללחוץ", "להיכנס", "להכנס",
    ];
    /// <summary>Words before an infinitive that make it a request ("רוצה לבדוק").</summary>
    internal static readonly HashSet<string> WantWords = ["רוצה", "צריך", "צריכה", "אשמח", "תוכל", "תוכלי", "אפשר", "לך", "לכי", "רגע", "בבקשה", "תנסה", "תנסי"];

    /// <summary>"אני רוצה ש…", "תעזור לי": wanting something done.</summary>
    internal static readonly string[] DesireOpeners =
    [
        "אני רוצה ש", "אני רוצה ל", "אני צריך ש", "אני צריכה ש", "אני צריך ל", "אני צריכה ל", "בא לי ל",
        "תעזור לי", "תעזרי לי", "תן לי", "תני לי", "i want you to", "i need you to", "help me",
    ];

    /// <summary>Things on the screen and in apps.</summary>
    internal static readonly HashSet<string> ScreenWords =
    [
        "מסך", "במסך", "המסך", "פה", "כאן", "חלון", "החלון", "בחלון", "אתר", "האתר", "באתר", "דף", "הדף", "בדף",
        "כפתור", "הכפתור", "קובץ", "הקובץ", "קבצים", "תיקייה", "התיקייה", "טאב", "הטאב", "לשונית", "כרום", "בכרום",
        "ספארי", "בספארי", "גוגל", "בגוגל", "יוטיוב", "ביוטיוב", "מייל", "המייל", "במייל", "הודעה", "ההודעה",
        "מחשבון", "המחשבון", "במחשבון", "פתקים", "בפתקים", "הגדרות", "בהגדרות", "תמונה", "התמונה", "סרטון", "הסרטון",
        "מצגת", "אפליקציה", "אפליקציות", "תוכנה", "פתק", "תזכורת", "יומן", "ביומן", "וואטסאפ", "ספוטיפיי", "מוזיקה", "שיר",
        "מפה", "מפות", "וורד", "אקסל", "גרף", "אינטרנט", "באינטרנט", "ברשת", "מחקר", "סקירה", "פייסבוק", "בפייסבוק",
        "שדה", "השדה", "תפריט", "התפריט", "קישור", "הקישור", "טקסט", "הטקסט", "מסמך", "המסמך", "טבלה", "הטבלה",
        "screen", "window", "tab", "page", "site", "website", "button", "file", "folder", "link", "menu", "field",
        "chrome", "safari", "google", "youtube", "email", "mail", "document", "calculator", "notes", "settings",
        "app", "tabs", "files", "photo", "picture", "image", "video", "music", "song", "calendar", "reminder", "message", "messages", "text", "table",
        "spreadsheet", "presentation", "slide", "browser", "outlook", "excel", "whatsapp", "spotify", "maps", "desktop", "downloads", "volume",
        // Of Windows. ("אדג'" loses its mark on the way here. "צייר", the program,
        // is also "draw": see `NamesPaint`.)
        "אאוטלוק", "אקספלורר", "אדג", "notepad", "explorer", "edge", "taskbar", "paint",
    ];

    /// <summary>The same in more than one word, on Windows.</summary>
    internal static readonly string[] ScreenPhrases =
    [
        "פנקס רשימות", "פנקס הרשימות", "סייר הקבצים", "שורת המשימות", "סל המיחזור", "סל המחזור", "תפריט התחל", "תפריט ההתחלה", "מנהל המשימות", "שולחן העבודה",
        "file explorer", "recycle bin", "start menu", "task manager", "sticky notes", "snipping tool",
    ];

    /// <summary>"סל המיחזור", also after one or two letters: "בסל המיחזור", "שבשורת המשימות".</summary>
    private static bool HasScreenPhrase(string n)
    {
        var padded = "  " + n + " ";
        return ScreenPhrases.Any(p =>
        {
            var at = padded.At(p);
            for (var back = 0; back < 2 && at > 0 && padded[at - 1] != ' '; back++) { if (!"הבלמכוש".Has(padded[(at - 1)..at])) return false; at--; }
            return at > 0 && padded[at - 1] == ' ';
        });
    }

    /// <summary>"צייר" is a drawing program and also "draw": after "את" or another verb
    /// ("תפתח את צייר"), or with a prefix ("בצייר"), it is the program.</summary>
    private static bool NamesPaint(IReadOnlyList<string> stems)
    {
        for (var i = 0; i < stems.Count; i++)
        {
            if (stems[i] is "הצייר" or "בצייר" or "מצייר") return stems[i] != "מצייר" || i > 0 && CommandWords.Contains(stems[i - 1]);
            if (stems[i] == "צייר" && i > 0 && (stems[i - 1] == "את" || CommandWords.Contains(stems[i - 1]))) return true;
        }
        return false;
    }

    /// <summary>Questions about what is on the screen.</summary>
    internal static readonly string[] ScreenQuestions =
    [
        "מה כתוב", "מה רואים", "מה יש פה", "מה יש כאן", "מה זה פה", "מה זה כאן", "איפה זה", "איפה יש", "איפה אני",
        "איך עושים", "איך אני", "מה המחיר", "מה השעה", "what's on", "what is on", "where is", "how do i", "what does", "what time",
    ];

    /// <summary>Polite request openings.</summary>
    internal static readonly string[] RequestOpeners = ["אפשר ל", "תוכל ל", "תוכלי ל", "בוא נ", "בואי נ", "can you", "could you", "please", "בבקשה"];

    /// <summary>Phrases aimed at someone else (a call, people in the room).</summary>
    internal static readonly string[] OtherPersonCues =
    [
        "אני בשיחה", "אחזור אליך", "אחזור אלייך", "שנייה אני", "רגע אני מדבר", "תגיד לו", "תגידי לה", "תגיד לה", "תגידי לו",
        "אמרתי לך", "שמעת אותי", "תראה איזה", "תראי איזה", "תסתכל איזה", "תסתכלי איזה", "מה שלומך", "מה איתך", "אוהב אותך", "אוהבת אותך", "נדבר אחר כך", "ביי ביי",
        "i'll call you", "talk later", "love you", "how are you", "are you there", "i'm on a call",
    ];

    internal static readonly HashSet<string> Fillers =
    [
        "אה", "אהה", "אמ", "אממ", "אממם", "הממ", "הא", "נו", "טוב", "אוקיי", "אוקי", "יאללה", "וואו", "חחח", "כן", "לא", "אז", "רגע", "שנייה",
        "uh", "um", "hmm", "ok", "okay", "yeah", "yes", "no", "so", "wow", "right",
    ];

    internal static readonly string[] EndPhrases =
    [
        "תודה רבה", "תודה", "זהו זה", "זהו", "זה הכל", "זה הכול", "סיימנו", "אפשר להפסיק", "ביי", "להתראות",
        "thanks", "thank you", "that's all", "that is all", "bye", "goodbye", "we're done",
    ];

    // Wake word

    /// <summary>The text after the wake word, when it opens the utterance (within the
    /// first three words). null when there is no wake word.</summary>
    public static string? AfterWakeWord(string text)
    {
        var words = SpeechIntent.Normalized(text).Words();
        for (var size = 3; size >= 1; size--)
            for (var start = 0; start <= Math.Min(2, words.Length - size); start++)
                if (WakeWords.Contains(words[start..(start + size)].Joined(" "))) return words[(start + size)..].Joined(" ");
        return null;
    }

    // Scoring

    internal static bool Contains(string n, IReadOnlyList<string> any)
    {
        var padded = " " + n + " ";
        return any.Any(p => padded.Has(" " + p));
    }

    private static readonly HashSet<string> ForMe = ["לי", "לנו"];
    private static readonly HashSet<string> ForMeOrIt = ["לי", "לנו", "את"];
    private static readonly HashSet<string> Callers = ["שומע", "תשמע", "תקשיב", "קייט", "kite", "kitte"];
    private static readonly HashSet<string> Directions = ["למטה", "למעלה", "ימינה", "שמאלה"];

    private static bool IsScreenWord(string w) => ScreenWords.Contains(w) || w.Length > 3 && "הבלמכ".Has(w[..1]) && ScreenWords.Contains(w[1..]);

    /// <summary>"שתבדוק", "שתחפש": what they want done.</summary>
    private static bool IsWished(string w) => w.CharCount() >= 5 && w.Starts("שת") && IsRequestVerb(w[1..]);

    /// <summary>How much the words read like an instruction to the computer.</summary>
    public static int Score(string text, IReadOnlyList<string>? appNames = null)
    {
        var n = SpeechIntent.Normalized(text);
        var words = n.Words();
        // "ו־"/"ש־" prefixes: "ותפתח" counts as "תפתח".
        var stems = words.Select(w => w.CharCount() > 3 && w[0] is 'ו' or 'ש' ? w[1..] : w).ToList();
        var s = 0;
        if (stems.Take(3).Any(CommandWords.Contains)) s += 2;
        else if (stems.Any(CommandWords.Contains)) s += 1;
        else if (stems.Take(2).ToList().FindIndex(IsRequestVerb) is var i and >= 0)
        {
            // An unlisted verb by its form; "לי", "לנו" or "את" after it make it a request.
            s += 1;
            if (i + 1 < stems.Count && ForMeOrIt.Contains(stems[i + 1])) s += 1;
        }
        if (Contains(n, DesireOpeners)) s += 1;
        if (AsksToBeTold(n) || s < 2 && (TeachingTalk.Begins(text) is not null || GuideTalk.Asks(text) is not null)) s += 2;
        // "שתבדוק", "שתחפש לי", "שאתה תצא": you doing something, anywhere in
        // the sentence (a long request often opens with other words).
        if (stems.Any(w => w == "שאתה" || IsWished(w)) || words.Any(IsWished)) s += 1;
        // "רוצה לבדוק", "תוכל לחפש", "לך רגע לעשות מחקר": an action wanted.
        for (var k = 0; k < stems.Count; k++)
        {
            if (!Infinitives.Contains(stems[k])) continue;
            bool wanted = stems.Skip(Math.Max(0, k - 3)).Take(Math.Min(k, 3)).Any(WantWords.Contains), forMe = k + 1 < stems.Count && ForMe.Contains(stems[k + 1]);
            if (wanted || forMe) { s += wanted && forMe ? 2 : 1; break; }
        }
        // "הכרום", "בספארי", "לאתר": a one-letter prefix before a screen word.
        if (stems.Any(IsScreenWord) || HasScreenPhrase(n) || NamesPaint(stems)) s += 1;
        if ((appNames ?? []).Any(a => a.CharCount() > 2 && n.Has(a))) s += 1;
        if (Contains(n, ScreenQuestions)) s += 2;
        if (Contains(n, RequestOpeners)) s += 1;
        if (SmallTalk.Kind(text) == SmallTalkKind.HearingCheck) s += 3;
        // "שומע, …", "תקשיב, …" at the start: calling the helper.
        if (stems.Count > 0 && Callers.Contains(stems[0]) && words.Length >= 3) s += 1;
        // "למטה", "למעלה": a direction on the screen ("תגלול למטה" is often
        // heard as "תגיד לו למטה").
        if (stems.Any(Directions.Contains)) s += 1;
        if (Contains(n, OtherPersonCues)) s -= 3;
        // "דני דני תראה": a name called twice is someone in the room.
        if (words.Length >= 3 && words[0] == words[1] && words[0].CharCount() >= 3 && !CommandWords.Contains(words[0])) s -= 3;
        if (words.Length <= 2) s -= 1;
        return s;
    }

    internal static bool IsEnd(string n) =>
        n.Words().Length <= 4 && EndPhrases.Any(p => n == p || n.Starts(p + " ") || n.Ends(" " + p));

    internal static bool OnlyFillers(string n)
    {
        var words = n.Words();
        return words.Length is > 0 and <= 3 && words.All(Fillers.Contains);
    }

    // Decision

    internal static readonly HashSet<string> GoOnWords = ["עוד", "הלאה", "הבא", "הבאה", "more", "next"];

    /// <summary>A short "go on": continue, resume, more, next (up to 4 words).</summary>
    public static bool IsGoOn(string text)
    {
        var w = VoiceCommands.Words(text);
        return w.Count is > 0 and <= 4 && (VoiceCommands.IsResume(text) || w.Any(GoOnWords.Contains));
    }

    /// <summary>Like <see cref="Decide"/>, but a long stretch of talk is also checked sentence
    /// by sentence from its end (the request is kept without the talk before it), so a request said
    /// in the middle of other talk (a video, people nearby) is not lost.</summary>
    public static AddressVerdict DecideWithTail(string text, AddressContext context)
    {
        var whole = Decide(text, context);
        if (text.Words().Length <= 12) return whole;
        List<string> sentences = [];
        var from = 0;
        for (var i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && text[i] is not ('.' or '?' or '!' or '\n')) continue;
            var t = text[from..Math.Min(i + 1, text.Length)].Trim();
            if (t.Length > 0) sentences.Add(t);
            from = Math.Min(i + 1, text.Length);
        }
        if (sentences.Count <= 1) return whole;
        for (var i = Math.Max(1, sentences.Count - 4); i < sentences.Count; i++)
        {
            var tail = sentences.Skip(i).Joined(" ");
            if (tail.Words().Length <= 30 && Decide(tail, context) is AddressVerdict.Addressed found) return found;
        }
        return whole;
    }

    public static AddressVerdict Decide(string text, AddressContext context)
    {
        var c = context;
        static AddressVerdict Ignore(string reason) => new AddressVerdict.Ignore(reason);
        AddressVerdict mine = new AddressVerdict.Addressed(text);

        if (AfterWakeWord(text) is { } rest) return new AddressVerdict.Addressed(rest);
        var n = SpeechIntent.Normalized(text);
        if (n.Length == 0) return Ignore("empty");
        // No name is ever required. During a call the talk is
        // for the other person, so only a clearly worded request gets a
        // "for me?" bubble; it never starts on its own.
        if (c.InCall && !c.AwaitingAnswer)
        {
            if (Contains(n, OtherPersonCues)) return Ignore("talking to someone else");
            var called = Score(text, c.AppNames);
            return called >= 3 ? new AddressVerdict.Maybe(text) : Ignore($"in a call (score {called})");
        }
        if (c.AwaitingAnswer && VoiceCommands.Confirmation(text) is not null) return mine;
        // Waiting for approval: a stray word from the room must not approve or
        // cancel it. Only yes/no (above), stop, or a clear new request count.
        if (c.AwaitingYesNo && !VoiceCommands.IsStop(text) && Score(text, c.AppNames) < 2) return Ignore("waiting for yes or no");
        // "שומע אותי?" outside a call: answering costs nothing, asking back is odd.
        if (!c.InCall && SmallTalk.Kind(text) == SmallTalkKind.HearingCheck) return mine;
        // They pressed the microphone and spoke: no need to guess for whom.
        // (A sound or a filler waits for the words after it.)
        if (c.JustCalled && !c.InCall && !OnlyFillers(n) && !Contains(n, OtherPersonCues))
            return IsEnd(n) ? AddressVerdict.EndConversation.It : mine;
        // "תמשיך", "עוד", "הלאה" right after Kitte answered: for Kitte.
        if ((c.Engaged || c.AfterTask) && IsGoOn(text)) return mine;
        var s = Score(text, c.AppNames);
        if (c.Engaged)
        {
            if (IsEnd(n)) return AddressVerdict.EndConversation.It;
            if (VoiceCommands.IsStop(text) || VoiceCommands.IsStopWatching(text) || c.Working && VoiceCommands.IsWait(text)) return mine;
            if (OnlyFillers(n) && !c.AwaitingAnswer) return Ignore("filler");
            if (Contains(n, OtherPersonCues)) return Ignore("talking to someone else");
            // In a conversation the bar is lower, but room talk still is not an
            // instruction: it must read like a request, or be a short follow-up
            // ("ועכשיו את השני", "תגדיל").
            var words = n.Words().Length;
            // A short follow-up needs little; a longer sentence must read like a
            // request (it would change the running task).
            var correction = CorrectionOpeners.Any(o => n == o || n.Starts(o + " "));
            // An answer is short or about the work; a long sentence with nothing of
            // a request, while Kitte waits, may be for someone else (the brain reads it).
            if (c.AwaitingAnswer && (words <= 5 || s >= 1) || words <= 3 && (s >= 1 || correction) || s >= 2) return mine;
            return Ignore($"in a conversation, but not a request (score {s})");
        }
        return s >= 3 ? mine : s == 2 ? new AddressVerdict.Maybe(text) : Ignore($"not for me (score {s})");
    }
}
