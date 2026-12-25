using System.Text.Json.Nodes;

namespace Kitte.Tests;

internal sealed class Marked(TextSelection? now) : IElementProvider
{
    public TextSelection? Now = now;
    public int FullReads { get; private set; }
    public Task<UISnapshot?> Snapshot()
    {
        FullReads++;
        return Task.FromResult<UISnapshot?>(new UISnapshot("Notepad", "Notes"));
    }
    public Task<TextSelection?> Selection() => Task.FromResult(Now);

    public static Marked Text(string text, bool editable = true) => new(TextSelection.From(text, editable));

    public static (AgentLoop Loop, FakeSession Session, FakeInput Input, FakeDelegate Delegate) MakeLoop(IReadOnlyList<ModelTurn> turns, Marked marked, FakeDelegate? @delegate = null)
    {
        var session = new FakeSession(turns);
        var input = new FakeInput();
        @delegate ??= new FakeDelegate();
        return (new AgentLoop(session, new FakeScreen(), input, @delegate, new SafetyPolicy(), QuickWithLooks) { Elements = marked }, session, input, @delegate);
    }

    public static ModelTurn Replace(string text, bool? last = true) =>
        ToolTurn(Tool(KitteTools.ReplaceSelection, last is { } l ? Obj(("text", text), ("last", l)) : Obj(("text", text))));

    /// <summary>The app took the paste: nothing is selected any more.</summary>
    public Action<InputOperation> Takes => op => { if (op is InputOperation.Paste) Now = null; };
}

/// <summary>The guide.</summary>
public sealed partial class NewToolsTests
{
    [Test] public async Task TheBrainOpensItInOneRound()
    {
        foreach (var (about, page) in new (string, Ability?)[] { ("all", null), ("tell", Ability.Tell) })
        {
            var (loop, session, input, @delegate) = Marked.MakeLoop([ToolTurn(Tool(KitteTools.ShowGuide, Obj(("about", about))))], new Marked(null));
            Same<AgentOutcome>(await loop.Run("explain how to work with you"), new AgentOutcome.Completed(""));
            Same<IReadOnlyList<Ability?>>(@delegate.Guides, [page]);
            Expect(session.Inputs.Count == 1 && input.Ops.Count == 0);
        }
    }
}

/// <summary>Selected text.</summary>
public sealed partial class NewToolsTests
{
    [Test] public async Task TheBrainGetsTheTextWithTheRequestAndOneRoundIsEnough()
    {
        var marked = Marked.Text("A very long sentence.\nAnd another.");
        var (loop, session, input, _) = Marked.MakeLoop([Marked.Replace("Short.\nTwo.")], marked);
        input.OnPerform = marked.Takes;
        Same<AgentOutcome>(await loop.Run("shorten it"), new AgentOutcome.Completed(Say("סיימתי", "Done")));
        Same(session.Inputs.Count, 1); // no second round
        var told = session.Inputs[0].UserText.Joined("\n");
        Expect(told.Has("[Selected text]") && told.Has("And another.") && told.Has("Notepad"));
        // In one go: a line break is not a Return.
        Same<IReadOnlyList<InputOperation>>(input.Ops, [new InputOperation.Paste("Short.\nTwo.")]);
        Same(marked.FullReads, 1);
    }

    [Test] public async Task TheUnsentResultGoesWithTheNextRequest()
    {
        var marked = Marked.Text("old");
        var (loop, session, input, _) = Marked.MakeLoop([Marked.Replace("new"), EndTurn("ok")], marked);
        input.OnPerform = marked.Takes;
        await loop.Run("fix");
        await loop.Run("thanks");
        Expect(session.Inputs.Count == 2 && session.Inputs[1].ToolResults.Count == 1);
    }

    [Test] public async Task NothingIsReplacedWhenTheSelectionIsNotWhatItWas()
    {
        var marked = Marked.Text("one");
        var (loop, session, input, _) = Marked.MakeLoop([Marked.Replace("x"), EndTurn("no")], marked);
        session.OnSend = _ => marked.Now = TextSelection.From("two", editable: true);
        await loop.Run("fix");
        Expect(input.Ops.Count == 0);
        Same(session.Inputs[^1].ToolResults.FirstOrDefault()?.IsError, true);
    }

    [Test] public async Task AnAppThatDidNotTakeItIsNotCalledDone()
    {
        var (loop, session, _, _) = Marked.MakeLoop([Marked.Replace("x"), EndTurn("no")], Marked.Text("one"));
        await loop.Run("fix");
        Expect(session.Inputs.Count == 2 && session.Inputs[1].ToolResults[0].IsError);
    }

    [Test] public async Task TextThatCannotBeEditedIsAnsweredNotReplaced()
    {
        var (loop, session, input, _) = Marked.MakeLoop([Marked.Replace("x", last: null), EndTurn("here")], Marked.Text("a web page", editable: false));
        await loop.Run("translate");
        Expect(input.Ops.Count == 0 && session.Inputs[0].UserText.Joined("").Has("cannot be edited"));
    }

    [Test] public async Task ABlockedAppsTextIsNeverTold()
    {
        // (Also Credential Manager, which is not on the list the user can change.)
        foreach (var app in new[] { "passwords.exe", SafetyPolicy.CredentialManager })
        {
            var d = new FakeDelegate { Context = new RiskContext(app, "Passwords") };
            var (loop, session, _, _) = Marked.MakeLoop([EndTurn("ok")], Marked.Text("private words"), d);
            loop.Policy.BlockedApps = ["passwords.exe"];
            await loop.Run("shorten");
            Expect(!session.Inputs[0].UserText.Joined("").Has("private words"), app);
        }
    }

    [Test] public async Task WithoutASelectionTheMessageIsAsBefore()
    {
        var (loop, session, _, _) = Marked.MakeLoop([EndTurn("ok")], new Marked(null));
        await loop.Run("hello");
        Expect(!session.Inputs[0].UserText.Joined("").Has("Selected text"));
    }

    [Test] public void EmptyAndVeryLongSelections()
    {
        Expect(TextSelection.From(" \n", editable: true) is null);
        Expect(TextSelection.From("\uFFFC", editable: true) is null);
        var @long = TextSelection.From(new string('a', TextSelection.Longest + 1), editable: true);
        Expect(@long?.Cut == true && @long.Text.CharCount() == TextSelection.Longest);
        Expect(@long?.Described("X").Has("only its beginning") == true);
    }
}

/// <summary>"Tell me when…".</summary>
public sealed partial class NewToolsTests
{
    private static LumaGrid Grid(int v) => new(2, 1, [0, (byte)v]);
    private static LumaGrid Moving(int i) => new(2, 1, [(byte)(i * 37 % 251), (byte)(i * 91 % 251)]);
    private static readonly DateTime t0 = DateTime.UnixEpoch.AddSeconds(1_000_000);

    [Test] public void NothingNewIsNeverAsked()
    {
        var p = new WatchPace(Grid(0));
        Same(Enumerable.Range(0, 500).Count(i => p.Look(Grid(i % 3), t0.AddSeconds(i * 2))), 0);
    }

    [Test] public void AChangeAtRestIsAskedWithinSeconds()
    {
        var p = new WatchPace(Grid(0));
        var asked = -1;
        for (var i = 0; i < 10 && asked < 0; i++) if (p.Look(Grid(100), t0.AddSeconds(i * 2))) asked = i;
        Expect(asked is >= 0 and <= 2);
    }

    [Test] public void APlaceThatNeverRestsIsAskedLessAndLess()
    {
        var p = new WatchPace(Grid(0));
        var asks = 0;
        for (var i = 0; i < 3600; i++) // two hours, always moving
        {
            var (g, now) = (Moving(i), t0.AddSeconds(i * 2));
            if (p.Look(g, now)) { p.Asked(g, now); asks++; }
        }
        Expect(asks is > 20 and < 90, $"{asks}");
    }

    [Test] public void ABlinkingCaretIsAskedOnce()
    {
        var p = new WatchPace(Grid(0));
        var asks = 0;
        for (var i = 0; i < 600; i++)
            if (p.Look(Grid(i % 2 == 0 ? 0 : 60), t0.AddSeconds(i * 2))) { p.Asked(Grid(60), t0.AddSeconds(i * 2)); asks++; }
        Expect(asks <= 1);
    }

    [Test] public void TheEndIsNoticedSoonAfterALongMovement()
    {
        var p = new WatchPace(Grid(0));
        var i = 0;
        for (; i < 900; i++) if (p.Look(Moving(i), t0.AddSeconds(i * 2))) p.Asked(Moving(i), t0.AddSeconds(i * 2));
        var end = i;
        while (!p.Look(new LumaGrid(2, 1, [255, 255]), t0.AddSeconds(i * 2)) && i < end + 100) i++;
        Expect((i - end) * 2 <= 32);
    }

    [Test] public void Answers()
    {
        Same(ScreenWatch.Parse("NO"), ScreenWatch.Answer.NotYet.It);
        Same(ScreenWatch.Parse(null), ScreenWatch.Answer.NotYet.It);
        Same(ScreenWatch.Parse("I think yes"), ScreenWatch.Answer.NotYet.It);
        Same(ScreenWatch.Parse("GONE"), ScreenWatch.Answer.OutOfSight.It);
        Same(ScreenWatch.Parse("YES: ההורדה הסתיימה"), new ScreenWatch.Answer.Happened("ההורדה הסתיימה"));
    }

    [Test] public void TimeHasLimits()
    {
        var now = DateTime.UtcNow;
        Same(new ScreenWatch(1, "", "", region: null, minutes: null, now: now).Until, now.AddSeconds(7200));
        Same(new ScreenWatch(1, "", "", region: null, minutes: 99_999, now: now).Until, now.AddSeconds(36_000));
    }

    [Test] public void StopWatchingIsNotAStopOfTheTask()
    {
        Expect(VoiceCommands.IsStopWatching("תפסיק לעקוב") && !VoiceCommands.IsStop("תפסיק לעקוב"));
        Expect(VoiceCommands.IsStop("תפסיק") && !VoiceCommands.IsStopWatching("תפסיק"));
        Expect(VoiceCommands.HoldsHands("תפסיק לעקוב") is null);
    }
}

/// <summary>"Watch how I do it".</summary>
public sealed partial class NewToolsTests
{
    [Test] public void WhatOpensIt()
    {
        Same(TeachingTalk.Begins("תראה איך אני מוציא חשבונית"), "מוציא חשבונית");
        Same(TeachingTalk.Begins("קייט, תראה איך אני עושה את זה"), "");
        Same(TeachingTalk.Begins("בוא אני אראה לך איך מייצאים דוח"), "מייצאים דוח");
        Same(TeachingTalk.Begins("Watch how I do it"), "");
        Same(TeachingTalk.Begins("let me show you how to file an expense"), "to file an expense");
        foreach (var no in new[] { "תראה לי איך עושים את זה", "תראה לי את המיילים", "show me how to do it", "תפתח את המחשבון", "אמרתי לו אתמול בערב כשהיינו שם תראה איך אני" })
            Expect(TeachingTalk.Begins(no) is null, no);
    }

    [Test] public void WhatEndsIt()
    {
        foreach (var t in new[] { "סיימתי", "זהו", "זהו סיימתי", "טוב זהו", "קייט סיימתי", "that's it", "סיימתי להראות לך תודה", "I'm done" }) Same(TeachingTalk.Read(t), TeachingTalk.Done.It, t);
        foreach (var t in new[] { "בטל", "לא משנה", "never mind", "תעצור", "עצור", "עזוב לא משנה" }) Same(TeachingTalk.Read(t), TeachingTalk.Cancel.It, t);
        foreach (var t in new[] { "עכשיו לוחצים על בטל", "כאן אני בוחר את החודש הקודם", "ואז זהו הכפתור של השליחה" }) Expect(TeachingTalk.Read(t) is TeachingTalk.Explains, t);
    }

    [Test] public void StepsAreJoined()
    {
        var d = new Demonstration("x");
        Expect(d.IsEmpty);
        d.Add(new Demonstration.Act.App("Notes"), app: "Notes");
        Expect(d.IsEmpty);
        foreach (var c in "שלוםם") d.Add(new Demonstration.Act.Typed(c.ToString()), app: "Notes");
        Expect(d.TakeBackLetter());
        d.Add(new Demonstration.Act.Click(1), app: "Notes");
        d.Add(new Demonstration.Act.Click(2), app: "Notes");
        d.SetTarget("שמור", of: 2);
        for (var i = 0; i < 5; i++) d.Add(new Demonstration.Act.Scroll("down"), app: "Notes");
        d.Add(Demonstration.Act.Hidden.It);
        d.Add(Demonstration.Act.Hidden.It);
        Expect(d.Steps.Count == 5 && !d.IsEmpty);
        var text = d.Described;
        Expect(text.Has("typed \"שלום\"") && text.Has("double-clicked \"שמור\"") && text.Has("private"));
    }

    [Test] public void ALongNumberIsNotTold()
    {
        var d = new Demonstration("x");
        d.Add(new Demonstration.Act.Typed("4580 1234 5678 9012"), app: "Edge");
        Expect(!d.Described.Has("4580"));
    }

    [Test] public void ItHasAnEnd()
    {
        var d = new Demonstration("x");
        for (var i = 0; i < 500; i++) d.Add(new Demonstration.Act.Keys($"k{i}", 1), app: "A");
        Expect(d.Steps.Count == Demonstration.MaxSteps && d.IsFull);
    }

    [Test] public void ATaughtWayIsKeptFoundAndStays()
    {
        var m = new MemoryState();
        Expect(Memory.Teach(m, "להוציא חשבונית", ["חשבונית חדשה ללקוח"], ["לפתוח את האתר", "לבחור <הלקוח>"]) is null);
        Expect(Memory.Routine("תוציא חשבונית", m)?.IsTaught == true || Memory.Routine("חשבונית חדשה ללקוח", m)?.IsTaught == true);
        Expect(Memory.Briefing("חשבונית חדשה ללקוח", m)?.Has("The user showed you") == true);
        // Kitte's own run of it does not write over the user's steps.
        Memory.RecordRun(m, "חשבונית חדשה ללקוח", ["משהו אחר"], seconds: 9, success: true);
        Expect(m.Routines.Count == 1 && m.Routines[0].Steps.Count == 2 && m.Routines[0].Runs == 1);
        // Shown again: the new one takes its place.
        Expect(Memory.Teach(m, "להוציא חשבונית", [], ["אחרת"]) is null);
        Same(m.Routines.Count, 1);
        Same<IReadOnlyList<string>>(m.Routines[0].Steps, ["אחרת"]);
        Expect(Memory.TaughtNames(m)?.Has("להוציא חשבונית") == true);
        Expect(Memory.Taught("להוציא חשבונית", m) is not null);
    }

    [Test] public void NumbersAreNotKept()
    {
        var m = new MemoryState();
        Expect(Memory.Teach(m, "לשלם", [], ["להקליד 4580123456789012"]) is not null);
        Expect(m.Routines.Count == 0);
    }

    [Test] public void OldMemoryStillOpens()
    {
        var old = new MemoryState { Routines = [new Routine("תפתח מייל", ["a"], 3)] };
        var json = JsonNode.Parse(JSONFileStore.Encode(old))!;
        var r = json["routines"]![0]!.AsObject();
        r.Remove("taught");
        r.Remove("also");
        var back = JSONFileStore.Decode<MemoryState>(json.ToJsonString());
        Expect(back.Routines.Count == 1 && !back.Routines[0].IsTaught);
    }

    [Test] public void TheUserIsWatchedAndTheTurnEnds() =>
        Same(WorkState.Now(running: true, paused: false, yielding: false, handsHeld: false, learning: true), WorkState.Learning.It);
}

/// <summary>A taught way is found in other words.</summary>
public sealed partial class NewToolsTests
{
    [Test] public void InOtherWordsButNotForSomethingElse()
    {
        var m = new MemoryState();
        Expect(Memory.Teach(m, "להוציא דוח השקיה", [], ["Open Garden", "Click Report"]) is null);
        foreach (var ask in new[] { "תוציא לי את הדוח השבועי של ההשקיה", "תוציא דוח השקיה", "אני רוצה להוציא את דוח ההשקיה" }) Expect(Memory.Likeness(m.Routines[0], ask) >= 0.5, ask);
        foreach (var ask in new[] { "תפתח את ההשקיה", "תוציא חשבונית", "מה כתוב בדוח", "תסגור את החלון" }) Expect(Memory.Likeness(m.Routines[0], ask) < 0.5, ask);
        // What Kitte learned by itself is found as before.
        m.Routines[0].Taught = null;
        Expect(Memory.Likeness(m.Routines[0], "תוציא לי את הדוח השבועי של ההשקיה") < 0.5);
    }
}

/// <summary>What a review of the new features found.</summary>
public sealed partial class NewToolsTests
{
    [Test] public void AQuestionIsNotADemonstration()
    {
        foreach (var t in new[] { "תראה איך אני יכול לפנות מקום בדיסק", "תסתכל איך אני יכול לשפר את המייל", "תראה איך אני צריך לכתוב את זה", "learn how I can save money" }) Expect(TeachingTalk.Begins(t) is null, t);
    }

    [Test] public void WhatIsSaidWhileShowingDoesNotEndIt()
    {
        foreach (var t in new[] { "זהו עכשיו לוחצים על שמור", "עזוב אותו", "לא משנה לי איזה", "סיימתי עם השלב הזה", "פה עד כאן מסמנים" }) Expect(TeachingTalk.Read(t) is TeachingTalk.Explains, t);
    }

    [Test] public void AQuestionThatFailedIsAskedAgainOnAStillScreen()
    {
        static LumaGrid Full(byte v) => new(8, 8, [.. Enumerable.Repeat(v, 64)]);
        var t = DateTime.UtcNow;
        var b = Full(200);
        var p = new WatchPace(Full(10));
        double? AskedBetween(double from, double to)
        {
            for (var s = from; s < to; s += 2) if (p.Look(b, t.AddSeconds(s))) return s;
            return null;
        }
        var first = AskedBetween(2, 30);
        p.Failed(t.AddSeconds(first ?? 0));
        var again = AskedBetween((first ?? 0) + 2, 120);
        Expect(first is not null && again is not null);
        p.Asked(b, t.AddSeconds(again ?? 0));
        Expect(AskedBetween(122, 900) is null);
    }

    [Test] public async Task NothingIsPastedWhenTheSelectionChangedDuringTheApproval()
    {
        var marked = Marked.Text("one");
        var d = new FakeDelegate { OnConfirm = () => marked.Now = TextSelection.From("another paragraph", editable: true) };
        var (loop, session, input, _) = Marked.MakeLoop([Marked.Replace("4111 1111 1111 1111"), EndTurn("no")], marked, d);
        await loop.Run("fix");
        Expect(input.Ops.Count == 0 && d.Confirmations.Count == 1);
        Same(session.Inputs[^1].ToolResults.FirstOrDefault()?.IsError, true);
    }

    [Test] public void APasteOfTwoLinesDoesNotSendAChat()
    {
        var c = new RiskContext("whatsapp.exe", "WhatsApp");
        var lines = new ComputerAction.Type("a\nb");
        Expect(new SafetyPolicy().Assess(lines, c).Level != RiskLevel.None);
        Same(new SafetyPolicy().Assess(lines, c with { Pasting = true }).Level, RiskLevel.None);
    }

    [Test] public async Task ASlowAppIsGivenAMoment()
    {
        var marked = Marked.Text("one");
        var (loop, session, input, _) = Marked.MakeLoop([Marked.Replace("x")], marked);
        input.OnPerform = op =>
        {
            if (op is InputOperation.Paste) _ = MainActor.Start(async () => { await MainActor.Sleep(0.4); marked.Now = null; });
        };
        Same<AgentOutcome>(await loop.Run("fix"), new AgentOutcome.Completed(Say("סיימתי", "Done")));
        Same(session.Inputs.Count, 1);
    }

    [Test] public void TellMeWhenYouArriveIsForSomeoneElse()
    {
        foreach (var t in new[] { "תגיד לי כשתגיע", "תגיד לי כשתגיע הביתה", "תודיע לי כשתצא" }) Expect(!Addressee.AsksToBeTold(SpeechIntent.Normalized(t)), t);
        foreach (var t in new[] { "תגיד לי כשתגיע הודעה חדשה", "תגיד לי כשההורדה נגמרת" }) Expect(Addressee.AsksToBeTold(SpeechIntent.Normalized(t)), t);
    }
}
