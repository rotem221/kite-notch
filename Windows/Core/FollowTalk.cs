using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Kitte.Core;

/// <summary>The words the user says while Kitte works along with their talk: what
/// is new since the brain last heard goes on in small pieces, before the
/// sentence ends.</summary>
public sealed class TalkFeed
{
    /// <summary>Finished sentences the brain did not hear yet.</summary>
    private readonly List<string> waiting = [];
    private List<string> current = [];
    /// <summary>How many of the current words went on already.</summary>
    private int sent;
    private DateTime changed = DateTime.MinValue;

    /// <summary>New words that go on without waiting for a breath: while the hands are
    /// at work, and (fewer) while nothing is being done.</summary>
    internal int Enough = 7;
    internal int EnoughIdle = Pace.Quick ? 4 : 7;
    internal const double Breath = 0.45;

    private static List<string> Split(string text)
    {
        var plain = new StringBuilder(text.Length);
        foreach (var r in text.EnumerateRunes())
            if (Rune.GetUnicodeCategory(r) != UnicodeCategory.Format) plain.Append(r.ToString());
        return [.. plain.ToString().Words()];
    }

    /// <summary>The sentence so far (it grows, and its last word may still change).</summary>
    public void Hear(string text, DateTime? at = null)
    {
        var words = Split(text);
        if (words.SequenceEqual(current)) return;
        // Heard again from an earlier place: only what is new goes on.
        if (words.Count < sent) sent = words.Zip(current).TakeWhile(p => p.First == p.Second).Count();
        current = words;
        changed = at ?? DateTime.UtcNow;
    }

    /// <summary>The sentence being said now, of which the brain has the first words.</summary>
    public void GoOn(string text, string known, DateTime? at = null)
    {
        current = Split(text);
        sent = Math.Min(current.Count, Split(known).Count);
        changed = at ?? DateTime.UtcNow;
    }

    /// <summary>The sentence is over.</summary>
    public void End(string text, DateTime? at = null)
    {
        Hear(text, at);
        waiting.AddRange(current.Skip(sent));
        current = [];
        sent = 0;
    }

    /// <summary>What the brain heard of the sentence being said, and the finished
    /// sentences it did not hear.</summary>
    internal string HeardNow => current.Take(sent).Joined(" ");
    internal string Unheard => waiting.Joined(" ");

    /// <summary>How many of the current words can go on now; null while it is too early.</summary>
    internal int? Ready(DateTime? at = null, bool idle = false)
    {
        var quiet = ((at ?? DateTime.UtcNow) - changed).TotalSeconds >= Breath;
        // The last word is often still being recognised.
        var ready = Math.Max(0, current.Count - sent - (quiet ? 0 : 1));
        var count = waiting.Count + ready;
        return count >= (idle ? Math.Min(Enough, EnoughIdle) : Enough) || count > 0 && (quiet || current.Count == 0) ? ready : null;
    }

    /// <summary>The new words, once there are enough of them or the speaker takes a breath.</summary>
    public string? Take(DateTime? at = null, bool idle = false)
    {
        if (Ready(at, idle) is not { } ready) return null;
        var words = waiting.Concat(current.Skip(sent).Take(ready)).Joined(" ");
        waiting.Clear();
        sent += ready;
        return words;
    }
}

/// <summary>An approval that waits in the middle of a talk: which of the words answer it.</summary>
public sealed class TalkQuestion
{
    public abstract record Said
    {
        /// <summary>Said to the others.</summary>
        public sealed record Talk : Said;
        public sealed record Answer(bool Yes, string Before) : Said;
        /// <summary>Something else said to Kitte by its name: a correction.</summary>
        public sealed record ToKitte : Said;
    }

    /// <summary>What was said of the sentence under way before the question was seen.</summary>
    private string before = "";
    /// <summary>Nobody reads a question and answers it sooner; the recognizer is that late.</summary>
    internal const double Glance = 0.7;

    /// <summary>`asked`: when the approval came up; null while none waits.</summary>
    public Said Read(string text, bool whole, DateTime? asked, DateTime? at = null)
    {
        try
        {
            if (asked is not { } shown || ((at ?? DateTime.UtcNow) - shown).TotalSeconds < Glance) { before = text; return new Said.Talk(); }
            if (FollowTalk.Answer(text, before) is { } a) return new Said.Answer(a.Yes, a.Talk);
            return FollowTalk.CallsKitte(text) ? new Said.ToKitte() : new Said.Talk();
        }
        finally { if (whole) before = ""; }
    }
}

/// <summary>Working along with what the user says to others (viewers of a
/// stream, a class, a meeting): in any app, with the mouse and the keyboard,
/// while they talk.</summary>
public static partial class FollowTalk
{
    [GeneratedRegex(@"(תוך כדי|בזמן|במקביל לזה|במקביל למה|יחד עם מה|לפי מה|כל מה|את מה) ש(אני|אנחנו) (רק )?(מדבר|מסביר|מספר|מציג|מרצה|אומר|אדבר|אסביר|אספר)", RegexOptions.CultureInvariant)]
    private static partial Regex WhileITalk();
    [GeneratedRegex(@"תוך כדי (ה)?(דיבור|הסבר|הרצאה|שיחה|שידור)", RegexOptions.CultureInvariant)]
    private static partial Regex DuringTheTalk();
    [GeneratedRegex(@"ש?אני (מדבר|מסביר|מספר|מציג)(ת)? (תצייר|תשרטט|תכתוב|תוסיפ|תמחיש|תרשמ)", RegexOptions.CultureInvariant)]
    private static partial Regex ITalkYouDraw();
    [GeneratedRegex(@"\b(while|as) (i|we)( am| m| are| re)? (talk|speak|explain|present|say|tell|go)", RegexOptions.CultureInvariant)]
    private static partial Regex InEnglish();

    /// <summary>"…while I talk": plain enough to begin without the brain saying so.</summary>
    public static bool Asks(string text)
    {
        var t = SpeechIntent.Normalized(text);
        return WhileITalk().IsMatch(t) || DuringTheTalk().IsMatch(t) || ITalkYouDraw().IsMatch(t) || InEnglish().IsMatch(t);
    }

    private static readonly string[] Fillers = ["בבקשה", "please", "רגע", "עכשיו", "now"];
    private static readonly string[] Names = ["קייט", "קיט", "kite", "kitte"];

    /// <summary>"Stop", and nothing but it: to an audience the same word is part of a story.</summary>
    public static bool IsStop(string text)
    {
        var w = VoiceCommands.Words(text);
        static bool Only(IReadOnlyCollection<string> w, IReadOnlySet<string> words)
        {
            var said = w.Where(x => !Fillers.Contains(x)).ToList();
            return said.Count > 0 && said.Count <= 2 && w.Count <= 3 && said.All(words.Contains);
        }
        // To Kitte by its name, also at the end of a sentence. (The recognizer
        // often writes the name as another word, so nothing else may stand beside it.)
        if (Addressee.AfterWakeWord(text) is { } named && Only(VoiceCommands.Words(named), VoiceCommands.StopWords)) return true;
        var i = w.FindLastIndex(x => Names.Contains(x));
        if (i >= 0 && Only([.. w.Skip(i + 1)], VoiceCommands.HoldWords)) return true;
        return w.Count > 0 && w.Count <= 2 && w.All(VoiceCommands.HoldWords.Contains);
    }

    /// <summary>A yes or a no to an approval, said while Kitte works along with a talk:
    /// the sentence is that and nothing more, by name ("Kitte, yes") or without
    /// it. `after`: what was already said of the sentence when the question came
    /// up, which answers nothing. `Talk`: the words of it that belong to the talk.</summary>
    public static (bool Yes, string Talk)? Answer(string text, string after = "")
    {
        string[] said = text.Words(), fresh = Rest(text, after).Words();
        if (fresh.Length == 0) return null;
        var old = said.Take(said.Length - fresh.Length).ToArray();
        if (Settles(fresh.Joined(" "), named: false) is { } plain) return (plain, old.Joined(" "));
        // By its name, also at the end of a sentence said to the others.
        var i = Array.FindLastIndex(fresh, x => VoiceCommands.Words(x).Any(Names.Contains));
        if (i >= 0 && Settles(fresh.Skip(i + 1).Joined(" "), named: true) is { } called)
        {
            var greeting = i > 0 && Greetings.Contains(VoiceCommands.Words(fresh[i - 1]).FirstOrDefault() ?? "");
            return (called, old.Concat(fresh.Take(greeting ? i - 1 : i)).Joined(" "));
        }
        // The name as the recognizer often writes it ("כעת כן").
        if (Addressee.AfterWakeWord(fresh.Joined(" ")) is { } rest && Settles(rest, named: false) is { } yes) return (yes, old.Joined(" "));
        return null;
    }

    /// <summary>Said to Kitte by its name, and not a word that only sounds like it.</summary>
    internal static bool CallsKitte(string text) =>
        Addressee.AfterWakeWord(text) is not null && VoiceCommands.Words(text).Take(3).Any(x => Names.Contains(x) || x == "kitty");

    private static readonly string[] Greetings = ["היי", "הי", "hey", "hi"];
    /// <summary>"Okay" and "sure" are said to people all the time: without the name only
    /// a plain yes counts.</summary>
    private static readonly HashSet<string> PlainYes = ["כן", "מאשר", "מאשרת", "מאושר", "תאשר", "תאשרי", "yes", "yeah", "yep", "yup", "approve", "approved", "confirm", "confirmed"];
    private static readonly HashSet<string> PlainNo = ["לא", "אל", "דחה", "תדחה", "תדחי", "בטל", "תבטל", "תבטלי", "no", "nope", "not", "don't", "dont", "deny", "denied", "reject", "cancel"];
    private static readonly HashSet<string> BesideNo = ["תודה", "תאשר", "תאשרי", "thanks", "thank", "approve"];

    private static bool? Settles(string text, bool named)
    {
        var w = VoiceCommands.Words(text);
        if (VoiceCommands.Confirmation(text) == true) return named || w.Any(PlainYes.Contains) ? true : null;
        if (w.Count > 4 || !w.Any(PlainNo.Contains) || !w.All(x => PlainNo.Contains(x) || VoiceCommands.BesideYes.Contains(x) || BesideNo.Contains(x))) return null;
        return false;
    }

    internal static readonly string How = $"""
    From now on you hear what the user says while they say it, in small pieces ("[Heard]: …"), until you call {KitteTools.FollowTalk} with "on": false.
    - They talk to other people (viewers, a class, a meeting). Their words are the material you work from, not questions or requests to you, whatever they sound like: never ask, never answer, write no words. Pieces come in the middle of a sentence and may be misheard: go by what they most likely mean.
    - Act on each piece at once, in the app, with the mouse and the keyboard: the heart of it first, details as they tell more. Do not wait for the end of the story, and do not redo what is there. Show what they mean, between the lines: short labels, never their sentences.
    - Your steps are carried out while you already hear the next words, and your next block comes right after them. So keep a block to one idea (up to about 10 steps), with no wait and no screenshot in it, and place things by what you know is there: you get a look at the screen every few blocks. Take the shortest way (a tool's letter key rather than its button, a label written right in its shape). Good to know: in some pages a letter key does nothing (the tool did not change, a drag only marked an area). Your hands are free: go on in whatever way you saw work there, and remember it for the rest of the talk. Give each thing its own place, with room around it, and the next one beside it.
    - Work in the app itself, not with your own cards or drawings over it, unless they ask for one.
    - Only what belongs to the subject is material. When their words go elsewhere (a phone call, someone who came in, a message they dictate, another AI they give work to, what they think of you), reply only "-" and touch nothing until they are back at it. A piece marked "they are in another app now" was said over that app: unless it plainly goes on with the subject, leave it, and never pull them out of that app.
    - Told to wait: do nothing until they go on.
    - A piece that adds nothing (greetings, chatter, half a thought): reply only "-", and the next words come.
    - When they turn to you (by your name, or a plain instruction about this work or this PC), do that, first of all.
    - When they say to you that they are done, look once, add what was said and is still missing (a shape without its label), then call {KitteTools.FollowTalk} with "on": false and end as usual.
    """.With("\r\n", "\n");

    internal static string Heard(string words, string? app = null) =>
        $"[Heard]: {words}" + (app is null ? "" : $" (they are in another app now: {app})");

    /// <summary>What was said in this sentence after the talk ended: the words
    /// before it were part of the talk, and are no new request.</summary>
    public static string Rest(string of, string after)
    {
        string[] old = after.Words(), now = of.Words();
        // Another sentence altogether.
        if (now.Length < old.Length && now.FirstOrDefault() != old.FirstOrDefault()) return of;
        return now.Skip(old.Length).Joined(" ");
    }
    internal const string Quiet = "[Kitte]: Nothing new was said. This is how it looks now: put right what came out wrong (overlapping, out of place, a label that is cut), and what was said and is still missing. If it is fine, reply only \"-\".";
    /// <summary>The microphone went off, or everyone left: the work does not stay open for ever.</summary>
    internal const double LongSilence = 300;
    internal static string Left(string words) => $"[Kitte]: You no longer listen along. Said just before that, and not told to you: “{words}”. If it asks something of you, do it before you end; if it belongs to the talk, only what is still missing.";
    internal const string Silent = "[Kitte]: Nothing was said for five minutes, so you no longer listen along. Put right what is missing and end as usual.";
    internal const string Glance = "[Kitte]: This is how it looks now, while your last block is still being carried out: what is missing from that one is on its way, so do not do it again. What is missing from the blocks before it did not work: do it now, in another way (a tool's button rather than its key).";
    internal const string InHand = "In hand: being carried out now, before your next steps.";
}
