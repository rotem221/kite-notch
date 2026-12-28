namespace Kitte.Core;

/// <summary>(Swift's <c>SmallTalk.Kind</c>; in C# that name is the method's.)</summary>
public enum SmallTalkKind { HearingCheck, Greeting, Thanks }

/// <summary>Short conversational lines that need no model and no screen work:
/// "do you hear me?", "hi", "thanks". Answered at once, in a few words.</summary>
public static class SmallTalk
{
    internal static readonly string[] HearingPhrases =
    [
        "שומע אותי", "שומעת אותי", "אתה שומע", "את שומעת", "שומע אותנו", "אתה איתי", "את איתי", "אתה שם", "את שם", "את שמה",
        "יש מישהו", "אתה מקשיב", "את מקשיבה", "מקשיב לי", "מקשיבה לי", "בדיקה בדיקה", "בודק בודק",
        "can you hear me", "do you hear me", "can you hear us", "are you there", "you there", "are you listening", "hear me",
        "testing testing", "mic check",
    ];
    /// <summary>Words that come with the question without changing it ("hello hello, can you hear me or not?").</summary>
    internal static readonly HashSet<string> AroundHearing =
    [
        .. HearingPhrases.SelectMany(p => p.Split(' ')),
        "היי", "הי", "הלו", "אהלן", "שלום", "קייט", "קיט", "כעת", "קיץ", "תגיד", "תגידי", "נו", "אז", "טוב", "רגע", "בכלל", "עכשיו", "או", "לא", "כן",
        "פה", "כאן", "היום", "האם", "עדיין", "כבר", "טוב", "בסדר", "אחד", "שתיים", "אחת", "ניסיון", "בדיקה",
        "hi", "hey", "hello", "kite", "kitte", "kate", "so", "ok", "okay", "now", "or", "not", "yet", "still", "even", "there", "one", "two", "well", "at", "all",
    ];
    /// <summary>About somebody else hearing: talk between people.</summary>
    internal static readonly HashSet<string> OthersHearing = ["הוא", "היא", "הם", "הן", "he", "she", "they", "nobody", "who"];

    internal static bool AsksIfHeard(string norm, IReadOnlyList<string> w)
    {
        if (w.Count > 9 || w.Any(OthersHearing.Contains)) return false;
        foreach (var phrase in HearingPhrases)
        {
            if (!norm.Has(phrase)) continue;
            // The phrase and at most two more words ("אתה שומע אותי עכשיו?").
            if (w.Count <= 6 && w.Count <= phrase.Split(' ').Length + 2) return true;
            // Longer, when nothing else is asked. One word may be anything
            // (the name, misheard), but not a request.
            var more = w.Where(x => !AroundHearing.Contains(x)).ToList();
            if (more.Count <= 1 && !more.Any(x => Addressee.CommandWords.Contains(x) || Addressee.IsRequestVerb(x))) return true;
        }
        return false;
    }

    internal static readonly HashSet<string> GreetingWords =
    [
        "היי", "הי", "שלום", "אהלן", "הלו", "בוקר", "טוב", "ערב", "צהריים", "צהרים", "לילה", "מה", "נשמע", "קורה", "שלומך",
        "hello", "hi", "hey", "good", "morning", "evening", "afternoon", "yo", "there",
    ];
    internal static readonly HashSet<string> GreetingHeads = ["היי", "הי", "שלום", "אהלן", "הלו", "בוקר", "ערב", "צהריים", "צהרים", "נשמע", "קורה", "שלומך", "hello", "hi", "hey", "good", "yo"];
    internal static readonly HashSet<string> ThanksWords = ["תודה", "רבה", "תודה רבה", "אחלה", "מעולה", "יופי", "סבבה", "thanks", "thank", "you", "great", "cool", "nice"];
    internal static readonly HashSet<string> ThanksHeads = ["תודה", "thanks", "thank"];

    public static SmallTalkKind? Kind(string text)
    {
        var norm = SpeechIntent.Normalized(text);
        var w = SpeechIntent.Words(text);
        if (w.Count == 0) return null;
        if (AsksIfHeard(norm, w)) return SmallTalkKind.HearingCheck;
        if (w.Count <= 4 && w.All(GreetingWords.Contains) && w.Any(GreetingHeads.Contains)) return SmallTalkKind.Greeting;
        if (w.Count <= 3 && w.All(ThanksWords.Contains) && w.Any(ThanksHeads.Contains)) return SmallTalkKind.Thanks;
        return null;
    }

    /// <summary>The short reply, in the language of the question.</summary>
    public static string? Reply(string text)
    {
        var hebrew = SpeechIntent.IsHebrewText(text);
        return Kind(text) switch
        {
            SmallTalkKind.HearingCheck => hebrew ? "כן, שומע אותך 👂" : "Yes, I hear you 👂",
            SmallTalkKind.Greeting => hebrew ? "היי! מה לעשות?" : "Hi! What can I do?",
            SmallTalkKind.Thanks => hebrew ? "בכיף 🙂" : "Anytime 🙂",
            _ => null,
        };
    }
}

/// <summary>Follows one spoken utterance as its words come in, and says what to do
/// at each pause and at the end: answer small talk at once, start the task
/// mid-sentence, pass on more words, or hand over the final text.
///
/// Small talk at the start of an utterance ("do you hear me? open the
/// calculator") is answered and set aside; the rest is treated as a request.</summary>
public sealed class UtteranceTracker(bool quick)
{
    public UtteranceTracker() : this(Pace.Quick) { }

    /// <summary>Written out, the words stand between quote marks, as in Swift: that is what the log leaves out.</summary>
    public abstract record Step
    {
        public sealed record None : Step { public static readonly None It = new(); public override string ToString() => "none"; }
        /// <summary>Answer on screen right away; nothing goes to the model.</summary>
        public sealed record SmallTalk(string Value) : Step { public override string ToString() => $"smallTalk({Quoted.Of(Value)})"; }
        /// <summary>Start working on these words now (the user is still talking).</summary>
        public sealed record StartTask(string Value) : Step { public override string ToString() => $"startTask({Quoted.Of(Value)})"; }
        /// <summary>More of the same request: pass on everything said so far.</summary>
        public sealed record StillSpeaking(string Value) : Step { public override string ToString() => $"stillSpeaking({Quoted.Of(Value)})"; }
        /// <summary>The utterance ended after the task started: the full request.</summary>
        public sealed record Finished(string Value) : Step { public override string ToString() => $"finished({Quoted.Of(Value)})"; }
        /// <summary>The utterance ended and nothing was started yet: handle it like typed text.</summary>
        public sealed record Complete(string Value) : Step { public override string ToString() => $"complete({Quoted.Of(Value)})"; }
    }

    /// <summary>Words (whitespace tokens) already answered as small talk.</summary>
    private int consumed;
    /// <summary>What the model already has of the request part.</summary>
    public string? Sent { get; private set; }

    /// <summary>Are these words enough to begin with? By what they say (<see cref="FirstStep"/>),
    /// not only by how many they are.</summary>
    private bool Enough(string r, int minWords, bool pause, string? next = null)
    {
        if (!quick || minWords >= 100) return SpeechIntent.IsActionable(r, minWords);
        return FirstStep.ClarityOf(r) switch
        {
            FirstStep.Clarity.Clear => SpeechIntent.IsActionable(r, pause ? 2 : 3) && (pause || FirstStep.Ready(r, next)),
            // (Never held back for good: a long way in may hold a request that was not recognized.)
            FirstStep.Clarity.Opening => SpeechIntent.IsActionable(r, pause ? 6 : 9),
            _ => SpeechIntent.IsActionable(r, pause ? 3 : 5),
        };
    }

    internal string Rest(string text) => text.Words().Skip(consumed).Joined(" ");

    /// <summary>At a pause in the middle of the utterance.</summary>
    public Step Pause(string text, int minWords = 3)
    {
        var r = Rest(text);
        var words = SpeechIntent.Words(r);
        if (words.Count == 0) return Step.None.It;
        if (Sent is { } sent)
        {
            // (Older words, from a judgment that came back late, are no news.)
            if (!SpeechIntent.HasNews(sent, r) || SpeechIntent.Words(sent).Take(words.Count).SequenceEqual(words)) return Step.None.It;
            Sent = r;
            return new Step.StillSpeaking(r);
        }
        if (SmallTalk.Reply(r) is { } reply)
        {
            consumed = text.Words().Length;
            return new Step.SmallTalk(reply);
        }
        if (!Enough(r, minWords, pause: true)) return Step.None.It;
        Sent = r;
        return new Step.StartTask(r);
    }

    /// <summary>In the middle of a flow of words, with no pause: a clear request starts
    /// now, and what is added goes to the model every few words. The newest
    /// word is left out, since the recognizer may still change it.
    /// <paramref name="waited"/>: the brain has nothing to do until more is said, so what it can
    /// begin with goes to it at once.</summary>
    public Step Flow(string text, int minWords = 4, int newWords = 6, bool waited = false)
    {
        var all = text.Words();
        var next = all.Length > 0 ? all[^1] : null;
        var r = Rest(all.SkipLast(1).Joined(" "));
        if (Sent is { } sent)
        {
            int had = SpeechIntent.Words(sent).Count, more = SpeechIntent.Words(r).Count - had;
            if (more < newWords && !(waited && more > 0 && FirstStep.Ready(r, next, given: had))) return Step.None.It;
            Sent = r;
            return new Step.StillSpeaking(r);
        }
        // Small talk is answered at a pause or at the end, not here.
        if (SmallTalk.Reply(r) is not null || !Enough(r, minWords, pause: false, next)) return Step.None.It;
        Sent = r;
        return new Step.StartTask(r);
    }

    /// <summary>The model has part of the request, and more has been said since.</summary>
    public bool HasUnsent(string text) => Sent is { } sent && SpeechIntent.HasNews(sent, Rest(text));

    /// <summary>When the utterance ends. Resets the tracker.</summary>
    public Step End(string text)
    {
        var r = Rest(text);
        var had = Sent;
        consumed = 0;
        Sent = null;
        if (had is not null) return SpeechIntent.HasNews(had, r) ? new Step.Finished(r) : Step.None.It;
        if (SpeechIntent.Words(r).Count == 0) return Step.None.It;
        return SmallTalk.Reply(r) is { } reply ? new Step.SmallTalk(reply) : new Step.Complete(r);
    }
}

/// <summary>A text between quote marks, with none inside it: whoever hides what is quoted hides all of it.</summary>
internal static class Quoted
{
    public static string Of(string text) => "\"" + text.With("\"", "'") + "\"";
}
