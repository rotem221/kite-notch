namespace Kitte.Core;

/// <summary>To whom something was said (Swift's <c>RoomTalk.Side</c>).</summary>
public enum RoomTalkSide { Kitte, Others, Unclear }

/// <summary>What was said near the PC in the last minutes and to whom, so a sentence
/// is read as part of the talk it belongs to: on the phone or with someone in
/// the room, "תבדוק את זה" is most likely not for Kitte, and "קייט, …" or a
/// request about the screen still is. Kept in memory only, for a few minutes.</summary>
public sealed class RoomTalk
{
    public sealed record Line(string Text, DateTime At, RoomTalkSide Side);

    private readonly List<Line> lines = [];
    public IReadOnlyList<Line> Lines => lines;
    internal const double Keep = 180;
    /// <summary>This long after the last words to someone else, the talk with them is over.</summary>
    internal const double TalkLasts = 90;

    public void Add(string text, RoomTalkSide side, DateTime? at = null)
    {
        var now = at ?? DateTime.UtcNow;
        var t = text.Trim();
        if (t.Length == 0) return;
        lines.RemoveAll(l => (now - l.At).TotalSeconds > Keep);
        // The same words, now known better (judged after they were heard).
        if (lines.FindLastIndex(l => l.Text == t) is var i and >= 0) lines[i] = lines[i] with { Side = side }; else lines.Add(new(t, now, side));
        if (lines.Count > 10) lines.RemoveRange(0, lines.Count - 10);
    }

    /// <summary>The user is in a conversation with someone else: they said a real
    /// sentence to them, and nothing to Kitte since.</summary>
    public bool WithOthers(DateTime? now = null)
    {
        var t = now ?? DateTime.UtcNow;
        for (var i = lines.Count - 1; i >= 0; i--)
        {
            if ((t - lines[i].At).TotalSeconds > TalkLasts || lines[i].Side == RoomTalkSide.Kitte) return false;
            if (lines[i].Side == RoomTalkSide.Others && lines[i].Text.Words().Length >= 3) return true;
        }
        return false;
    }

    /// <summary>The last lines, for the brain that decides who a sentence is for.</summary>
    public string Described(DateTime? now = null, string except = "")
    {
        var t = now ?? DateTime.UtcNow;
        return lines.Where(l => (t - l.At).TotalSeconds <= Keep && l.Text != except).TakeLast(6).Select(l =>
        {
            var who = l.Side switch { RoomTalkSide.Kitte => "to Kitte", RoomTalkSide.Others => "to someone else", _ => "unclear to whom" };
            return $"- {(int)Math.Max(0, (t - l.At).TotalSeconds)} s ago, {who}: {l.Text.Last(200)}";
        }).Joined("\n");
    }
}

/// <summary>The question "is this sentence for Kitte?" as the fast brain gets it.</summary>
public sealed record AddresseeQuestion
{
    public enum Answer { Kitte, Other, Unsure }

    public string Sentence { get; init; }
    /// <summary>The last exchange with Kitte, oldest first ("User: …" / "Kitte: …").</summary>
    public ValueList<string> WithKitte { get; init; }
    public double? SecondsSinceKitte { get; init; }
    public string Room { get; init; }
    /// <summary>What Kitte is doing: null when idle.</summary>
    public string? WorkingOn { get; init; }
    /// <summary>The question Kitte is waiting on.</summary>
    public string? KitteAsked { get; init; }
    public string Front { get; init; }
    /// <summary>Another app uses the microphone (a call).</summary>
    public bool InCall { get; init; }

    public AddresseeQuestion(string sentence, IReadOnlyList<string>? withKitte = null, double? secondsSinceKitte = null, string room = "", string? workingOn = null,
                             string? kitteAsked = null, string front = "?", bool inCall = false)
    {
        Sentence = sentence;
        WithKitte = (withKitte ?? []).ToValueList();
        SecondsSinceKitte = secondsSinceKitte;
        Room = room;
        WorkingOn = workingOn;
        KitteAsked = kitteAsked;
        Front = front;
        InCall = inCall;
    }

    public const string System = """
        You decide whether a sentence the user said out loud is meant for Kitte (said aloud "קייט" or "Kite"), their voice assistant that works on this PC, or for someone else: a person in the room, a phone or video call, themselves, or another app they dictate into (a message, a chat with another AI).

        The microphone is always open, so much of what is heard is the user's talk with other people, often on the phone, where only the user's side is heard. Speech recognition mishears words: judge the intent.

        For Kitte: something Kitte can do or answer on this PC or the web (open, find, write, send, move, mark, draw, explain what is on the screen, look something up, shorten, translate or answer a text they selected, tell them when something on the screen happens, watch how they do something to learn it), an answer to what Kitte just asked, or a correction, "go on", "wait", "stop" or a follow-up about what it just did. Also for Kitte, when they are not on a call and nothing was just said to someone else: asking in any words whether it hears, is there or is listening, or why it does not answer; an assistant that seems silent is asked just that. The user often turns to Kitte in the middle of a talk with others, without its name ("רגע… תפתח לי את המייל"): a clear request for something on the computer is for Kitte then too, also when it comes after a few words to someone else.
        The user also dictates long messages to other AIs that write code or manage projects, often about Kitte itself, right after using Kitte. For someone else, whatever app is in front: words that judge how Kitte just worked ("it works well now", "it was slow"), and requests about logs, code, tests, versions, builds, fixes, changes to an app or a project, or a report on them, unless they ask to open or find such a thing on the screen.
        For someone else: a story, an opinion, feelings, plans or arrangements between people, questions about people or their day, support given to a customer or colleague about their computer, talk about what "he", "she" or "they" did, answers to something nobody asked in Kitte's conversation, chatter that goes on from the lines said to someone else. A verb in the second person is not enough: people ask each other to do things too. Ask: could Kitte do this now, here, and does it fit what was said just before?

        Reply with one word only: KITE, OTHER or UNSURE.
        """;

    public string Prompt
    {
        get
        {
            List<string> p = [];
            if (WithKitte.Count > 0)
            {
                var ago = SecondsSinceKitte is { } s ? $" (the last of it {(s < 90 ? $"{(int)s} s" : $"{(int)(s / 60)} min")} ago)" : "";
                p.Add($"Recent conversation with Kitte{ago}:\n" + WithKitte.Joined("\n"));
            }
            else p.Add("No recent conversation with Kitte.");
            if (Room.Length > 0) p.Add("Heard just before:\n" + Room);
            if (InCall) p.Add("Another app is using the microphone: the user is probably on a call.");
            if (KitteAsked is not null) p.Add("Kitte is waiting for an answer to: " + KitteAsked.First(300));
            p.Add($"Kitte is {(WorkingOn is null ? "idle" : "working on: " + WorkingOn.First(200))}. App in front: {Front}.");
            p.Add("The sentence: " + Sentence);
            return p.Joined("\n\n");
        }
    }

    public static Answer Parse(string? reply)
    {
        var r = (reply ?? "").Upper();
        return r.Has("KITE") ? Answer.Kitte : r.Has("OTHER") ? Answer.Other : Answer.Unsure;
    }
}
