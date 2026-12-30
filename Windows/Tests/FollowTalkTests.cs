namespace Kitte.Tests;

/// <summary>Working along with what the user says to others, while they say it.</summary>
public sealed class FollowTalkTests
{
    /// <summary>A brain that writes its steps early, as the real one does.</summary>
    internal sealed class Brain(params ModelTurn[] turns) : IEarlyModelSession
    {
        private readonly Queue<ModelTurn> turns = new(turns);
        public List<TurnInput> Inputs = [];
        public Action<int>? OnSend;
        public int ImageCount => 0;
        public Task<ModelTurn> Send(TurnInput input, CancellationToken cancel = default) => Send(input, _ => { }, cancel);
        public Task<ModelTurn> Send(TurnInput input, Action<EarlyPart> early, CancellationToken cancel = default)
        {
            Inputs.Add(input);
            OnSend?.Invoke(Inputs.Count);
            var turn = turns.TryDequeue(out var next) ? next : EndTurn("-");
            foreach (var c in turn.ToolCalls) early(new EarlyPart.Call(c));
            return Task.FromResult(turn);
        }
        public List<string> Heard => [.. Inputs.Select(i => i.UserText.Where(t => t.Starts("[Heard]")).Joined("|"))];
    }

    private static ToolCall Follow(bool on = true) => Tool(KitteTools.FollowTalk, Obj(("on", on)));
    private static ToolCall Click(double x) => At("left_click", x, 50);
    private static AgentLoop Make(IModelSession brain, FakeDelegate? @delegate = null, FakeInput? input = null) =>
        new(brain, new FakeScreen(), input ?? new FakeInput(), @delegate ?? new FakeDelegate(), new SafetyPolicy(), QuickWithLooks);
    private static async Task Until(Func<bool> ok) { for (var i = 0; i < 200 && !ok(); i++) await MainActor.Sleep(0.02); }
    private static Task<AgentOutcome> Start(AgentLoop l, string words) => MainActor.Start(() => l.Run(words));
    private static IEnumerable<string> Texts(TurnInput i) => i.UserText.Concat(i.ToolResults.SelectMany(r => r.Content).OfType<ResultContent.Text>().Select(t => t.Value));

    [Test] public void NewWordsGoOnBeforeTheSentenceEnds()
    {
        var f = new TalkFeed();
        var t = DateTime.UtcNow;
        f.Hear("השמש מחממת את", t);
        Same(f.Take(t), null);
        f.Hear("השמש מחממת את הים והמים עולים למעלה אל", t);
        Same(f.Take(t), "השמש מחממת את הים והמים עולים למעלה");
        f.Hear("השמש מחממת את הים והמים עולים למעלה אל השמיים", t);
        Same(f.Take(t), null);
        Same(f.Take(t.AddSeconds(1)), "אל השמיים");
        f.End("השמש מחממת את הים והמים עולים למעלה אל השמיים", t);
        Same(f.Take(t.AddSeconds(1)), null);
        // The next sentence is new from its first word.
        f.End("יורד גשם", t);
        Same(f.Take(t), "יורד גשם");
    }

    [Test] public void TheTalkGoesOnFromTheMiddleOfTheSentenceThatAsked()
    {
        var f = new TalkFeed();
        var t = DateTime.UtcNow;
        f.GoOn("תצייר מה שאני אומר אז הנה הבית", known: "תצייר מה שאני אומר", at: t);
        Same(f.Take(t.AddSeconds(1)), "אז הנה הבית");
    }

    [Test] public void AskedInPlainWords()
    {
        foreach (var (text, yes) in new[]
        {
            ("תפתח לוח ציור ותצייר תוך כדי שאני מדבר", true), ("תמחיש את זה בזמן שאני מסביר לצופים", true), ("תרשום נקודות במקביל לזה שאני מדבר", true),
            ("draw what I say while I'm talking", true), ("take notes as I speak", true),
            ("תצייר לי בית", false), ("תפתח את המייל בזמן שהקובץ יורד", false), ("open it while the file loads", false), ("תכתוב לדנה שאני מדבר איתה מחר", false),
        }) Expect(FollowTalk.Asks(text) == yes, text);
    }

    [Test] public void OnlyAPlainStopStops()
    {
        foreach (var (text, yes) in new[] { ("עצור", true), ("קייט תעצור", true), ("די מגניב", false), ("ואז האוטו עצור ליד הבית", false), ("רגע אני שותה מים", false), ("stop", true) })
            Expect(FollowTalk.IsStop(text) == yes, text);
    }

    /// <summary>An approval in a talk: a yes or a no by itself settles it, as anywhere else.</summary>
    [Test] public void APlainYesOrNoAnswersInATalk()
    {
        foreach (var (text, yes) in new[] {
            ("כן", true), ("כן.", true), ("קייט, כן", true), ("קייט כן", true), ("היי קייט כן", true), ("כעת כן", true), ("כן קייט", true), ("כן, תשלח", true), ("קייט אוקיי", true), ("אני מאשר", true),
            ("yes", true), ("Kitte, yes", true), ("Hey Kitte yes", true), ("yes please", true), ("Kitte, go ahead", true),
            ("לא", false), ("קייט, לא", false), ("לא תודה", false), ("אל תשלח", false), ("no", false), ("Kitte, no", false), ("don’t send it", false) })
        {
            Expect(FollowTalk.Answer(text)?.Yes == yes, text);
            var q = new TalkQuestion();
            Expect(q.Read(text, whole: true, asked: DateTime.UtcNow.AddSeconds(-3)) == new TalkQuestion.Said.Answer(yes, ""), text);
            Expect(q.Read(text, whole: true, asked: null) is TalkQuestion.Said.Talk, text);
        }
    }

    [Test] public void WordsToOthersAnswerNothing()
    {
        foreach (var t in new[] { "כן אמא", "כן, ואז הגשם יורד", "אוקיי", "בסדר", "קדימה", "אז זה לא ככה", "לא נכון", "okay", "sure", "yes and then the rain falls", "it is not like that", "כן אבל לדנה", "הים כעת עולה", "קיץ", "" })
            Expect(new TalkQuestion().Read(t, whole: true, asked: DateTime.UtcNow.AddSeconds(-3)) is TalkQuestion.Said.Talk, t);
    }

    [Test] public void OnlyWhatIsSaidAfterTheQuestionAnswersIt()
    {
        var asked = DateTime.UtcNow;
        var q = new TalkQuestion();
        // The sentence under way when it came up is the talk's; what follows it answers.
        Expect(q.Read("והמים עולים למעלה", whole: false, asked: null, at: asked) is TalkQuestion.Said.Talk);
        Expect(q.Read("והמים עולים למעלה אל העננים", whole: false, asked: asked, at: asked.AddSeconds(0.4)) is TalkQuestion.Said.Talk);
        Expect(q.Read("והמים עולים למעלה אל העננים כן", whole: true, asked: asked, at: asked.AddSeconds(3)) == new TalkQuestion.Said.Answer(true, "והמים עולים למעלה אל העננים"));
        // A yes that was already in the air approves nothing, and the next one does.
        Expect(q.Read("כן", whole: false, asked: asked, at: asked.AddSeconds(0.3)) is TalkQuestion.Said.Talk);
        Expect(q.Read("כן", whole: true, asked: asked, at: asked.AddSeconds(2)) is TalkQuestion.Said.Talk);
        Expect(q.Read("כן", whole: true, asked: asked, at: asked.AddSeconds(5)) == new TalkQuestion.Said.Answer(true, ""));
        // By name at the end of a sentence to others.
        Expect(q.Read("אז ככה זה נראה קייט כן", whole: true, asked: asked, at: asked.AddSeconds(9)) == new TalkQuestion.Said.Answer(true, "אז ככה זה נראה"));
        // Something else by name is a correction.
        Expect(q.Read("קייט, תשלח את זה לדנה במקום", whole: true, asked: asked, at: asked.AddSeconds(12)) is TalkQuestion.Said.ToKitte);
    }

    [Test] public async Task WordsReachTheBrainWhileTheHandsStillWork()
    {
        var brain = new Brain(ToolTurn(Follow()), ToolTurn(Click(10), Click(20), Click(30)), ToolTurn(Click(40)), ToolTurn(Follow(false)), EndTurn("סיימתי"));
        var @delegate = new FakeDelegate();
        var input = new FakeInput();
        var l = Make(brain, @delegate, input);
        var given = 0;
        // The second piece is said while the first of three steps is carried out.
        input.OnPerform = _ => { if (++given == 1) l.Heard("והגשם יורד על ההרים"); };
        var slow = Start(l, "תראה להם על הלוח");
        await Until(() => l.Following && brain.Inputs.Count == 2);
        l.Heard("השמש מחממת את הים");
        await Until(() => brain.Inputs.Count >= 4);
        l.Heard("קייט סיימתי");
        Same<AgentOutcome>(await slow, new AgentOutcome.Completed("סיימתי"));
        Expect(brain.Heard.Any(h => h.Has("והגשם יורד")));
        Same(input.Ops.Count, 4);
        Expect(!l.Following);
        Expect(@delegate.Events.Count(e => e is AgentEvent.Following { Value: true }) == 1 && @delegate.Events.Contains(new AgentEvent.Following(false)));
    }

    [Test] public async Task NothingIsAskedInTheMiddleOfATalk()
    {
        var brain = new Brain(ToolTurn(Follow()), ToolTurn(Tool(KitteTools.AskUser, Obj(("question", "באיזו אפליקציה?")))), ToolTurn(Follow(false)), EndTurn("סיימתי"));
        var l = Make(brain, new FakeDelegate { Answer = "ASKED" });
        var run = Start(l, "תראה להם");
        await Until(() => brain.Inputs.Count == 2);
        l.Heard("אז בואו נדבר על בתים");
        await run;
        var results = brain.Inputs.SelectMany(i => i.ToolResults).SelectMany(r => r.Content).OfType<ResultContent.Text>().Select(t => t.Value).ToList();
        Expect(!results.Any(r => r.Has("ASKED")) && results.Any(r => r.Has("Not asked")));
    }

    [Test] public async Task AStepThatFailsIsToldAndWhatFollowsItIsNotDone()
    {
        var brain = new Brain(ToolTurn(Follow()), ToolTurn(Click(10), Click(20)), ToolTurn(Click(30)), ToolTurn(Follow(false)), EndTurn("סיימתי"));
        var l = Make(brain, input: new FakeInput { FailNext = true });
        var run = Start(l, "תראה להם");
        await Until(() => brain.Inputs.Count == 2);
        l.Heard("השמש מחממת את הים");
        await run;
        // (At once, or right after a block that was already being written.)
        var told = brain.Inputs.Skip(2).Where(i => i.UserText.Joined("").Has("boom") || i.ToolResults.Any(r => r.IsError)).ToList();
        Expect(told.Count > 0 && told.Any(i => i.Images.Count > 0));
    }

    [Test] public async Task StoppingEndsItAtOnce()
    {
        var brain = new Brain(ToolTurn(Follow()));
        var l = Make(brain);
        var run = Start(l, "תראה להם");
        await Until(() => brain.Inputs.Count == 2);
        l.Stop();
        Same(await run, AgentOutcome.Stopped.It);
        Expect(!l.IsRunning && !l.Following);
    }

    [Test] public async Task AClickGoesOnWhileTheUserAddsWordsUnlessTheyTurnItAround()
    {
        foreach (var (more, done) in new[] { ("תפתח את המסמך הראשון ותראה לי אותו", 1), ("תפתח את המסמך הראשון לא בעצם את השני", 0) })
        {
            var brain = new FakeSession([ToolTurn(Click(10)), EndTurn("סיימתי"), EndTurn("=")]);
            var input = new FakeInput();
            var l = Make(brain, new FakeDelegate { AddingWords = true }, input);
            brain.OnSend = _ => { if (brain.Inputs.Count == 1) l.Note(SpeechIntent.StillSpeaking(more), said: more); };
            await l.Run("תפתח את המסמך הראשון");
            Same(input.Ops.Count, done, more);
        }
    }

    /// <summary>(On the Mac: <c>theNotchSaysIt</c>. There is no notch here.)</summary>
    [Test] public void TheCapsuleSaysIt()
    {
        Same(WorkState.Now(running: true, hearing: true, following: true), WorkState.Following.It);
        Same(WorkState.Now(running: true, paused: true, following: true), WorkState.Paused.It);
    }

    [Test] public void TheSentenceThatEndedTheTalkIsNoNewRequest()
    {
        Same(FollowTalk.Rest("קייט סיימתי", after: "קייט סיימתי"), "");
        Same(FollowTalk.Rest("אז זהו קייט סיימתי עכשיו תשמור את זה", after: "אז זהו קייט סיימתי"), "עכשיו תשמור את זה");
        Same(FollowTalk.Rest("תפתח מייל", after: "אז זהו קייט סיימתי"), "תפתח מייל");
    }

    /// <summary>The user went to another app while steps were written ahead: it gets
    /// neither the clicks nor the keys, and the brain is told.</summary>
    [Test] public async Task AnotherAppTheUserWentToIsLeftAlone()
    {
        var all = new CGRect(0, 0, 2000, 2000);
        var brain = new Brain(ToolTurn(Follow()), ToolTurn(Click(10)), ToolTurn(Click(20), Typing("x")), EndTurn("-"), ToolTurn(Follow(false)), EndTurn("סיימתי"));
        var input = new FakeInput();
        var @delegate = new FakeDelegate { Context = new RiskContext("chrome.exe", "Chrome"), Owners = [new WindowOwner(all, "chrome.exe", "Chrome")] };
        var l = Make(brain, @delegate, input);
        // They go to another app during the first click.
        input.OnPerform = _ =>
        {
            @delegate.Context = new RiskContext("claude.exe", "Claude");
            @delegate.Owners = [new WindowOwner(all, "claude.exe", "Claude")];
        };
        var run = Start(l, "תראה להם");
        await Until(() => brain.Inputs.Count == 2);
        l.Heard("השמש מחממת את הים");
        await Until(() => input.Ops.Count == 1);
        l.Heard("תבדוק בבקשה את הקוד");
        await Until(() => brain.Inputs.Count >= 4);
        l.Heard("קייט סיימתי");
        await Until(() => !l.IsRunning);
        l.Stop();
        await run;
        Same(input.Ops.Count, 1);
        Expect(brain.Heard.Any(h => h.Has("they are in another app now: Claude")));
        Expect(brain.Inputs.Any(i => Texts(i).Joined("").Has("the user went to another app")));
    }

    /// <summary>Quick, but what opens something is given its moment.</summary>
    [Test] public void TheHandsDoNotLinger()
    {
        static double Brief(string name, JSONValue input) => ScreenSettling.Brief(ComputerAction.Parse(name, input)).Idle;
        static double Press(string key) => Brief("key", Obj(("text", key)));
        Expect(Press("r") < 0.1 && Press("escape") < 0.1 && Brief("type", Obj(("text", "שמש"))) < 0.1);
        Expect(Press("return") > 0.15 && Press("ctrl+l") > 0.15 && Brief("left_click", Obj(("coordinate", [1, 1]))) > 0.15);
    }

    /// <summary>While they talk the picture comes with the next words, with no turn of
    /// its own; once they are quiet the brain looks once more.</summary>
    [Test] public async Task NoLookOfItsOwnWhileTheyTalk()
    {
        var brain = new Brain([ToolTurn(Follow()), .. Enumerable.Range(1, 12).Select(i => ToolTurn(Click(i * 10)))]);
        var l = Make(brain);
        var run = Start(l, "תראה להם");
        await Until(() => brain.Inputs.Count == 2);
        var said = "";
        for (var i = 1; i <= 16; i++)
        {
            said += $" מילה{i}";
            l.Hear(said);
            await MainActor.Sleep(0.08);
        }
        var during = brain.Inputs.Skip(2).ToList();
        Expect(!during.Any(i => i.UserText.Contains(FollowTalk.Quiet)));
        Expect(during.Any(i => i.Images.Count > 0 && i.UserText.Any(t => t.Starts("[Heard]"))));
        await Until(() => brain.Inputs.Any(i => i.UserText.Contains(FollowTalk.Quiet)));
        Expect(brain.Inputs.Any(i => i.UserText.Contains(FollowTalk.Quiet)));
        l.Stop();
        await run;
    }

    /// <summary>When it is time to look and the hands are still at work, the words do
    /// not wait for them: a picture of the work as it stands goes along.</summary>
    [Test] public async Task TheLookDoesNotStopTheTalk()
    {
        var block = Enumerable.Range(1, 6).Select(i => Click(i * 10)).ToArray();
        var brain = new Brain([ToolTurn(Follow()), .. Enumerable.Range(1, 12).Select(_ => ToolTurn(block))]);
        var input = new FakeInput { Takes = 0.12 };
        var l = Make(brain, new FakeDelegate(), input);
        int? opsAtGlance = null;
        brain.OnSend = _ => { if (opsAtGlance is null && brain.Inputs[^1].UserText.Contains(FollowTalk.Glance)) opsAtGlance = input.Ops.Count; };
        var run = Start(l, "תראה להם");
        await Until(() => brain.Inputs.Count == 2);
        var said = "";
        for (var i = 1; i <= 60 && opsAtGlance is null; i++) { said += $" מילה{i}"; l.Hear(said); await MainActor.Sleep(0.06); }
        var seen = brain.Inputs.FirstOrDefault(i => i.UserText.Contains(FollowTalk.Glance));
        Expect(seen?.Images.Count == 1 && seen.UserText.Any(t => t.Starts("[Heard]")));
        Expect((opsAtGlance ?? 0) % 6 != 0, "the hands were in the middle of a block");
        l.Stop();
        await run;
    }

    /// <summary>With nothing in hand a few words are enough.</summary>
    [Test] public void IdleHandsGetTheWordsSooner()
    {
        var f = new TalkFeed();
        f.Hear("השמש מחממת את הים והמים");
        Same(f.Take(), null);
        Same(f.Take(idle: true), "השמש מחממת את הים");
    }

    /// <summary>A picture that fails in the middle of the work takes no words with it.</summary>
    [Test] public async Task NoWordIsLostWhenThereIsNoPicture()
    {
        var brain = new Brain([ToolTurn(Follow()), .. Enumerable.Range(1, 30).Select(_ => ToolTurn(Click(10), Click(20), Click(30), Click(40), Click(50), Click(60)))]);
        var screen = new FakeScreen();
        var l = new AgentLoop(brain, screen, new FakeInput { Takes = 0.08 }, new FakeDelegate(), new SafetyPolicy(), QuickWithLooks);
        var run = Start(l, "תראה להם");
        await Until(() => brain.Inputs.Count == 2);
        var said = "";
        for (var i = 1; i <= 40; i++)
        {
            if (i == 4) screen.Failing = true;
            if (i == 24) screen.Failing = false;
            said += $" מילה{i}";
            l.Hear(said);
            await MainActor.Sleep(0.04);
        }
        l.Heard(said);
        await Until(() => brain.Inputs.Any(i => i.UserText.Joined("").Has("מילה40")));
        var heard = brain.Inputs.SelectMany(i => i.UserText).Joined(" ") + " ";
        var lost = Enumerable.Range(1, 40).Where(n => !new[] { " ", "”", "\"" }.Any(e => heard.Has($"מילה{n}{e}"))).ToList();
        Expect(lost.Count == 0, "lost " + string.Join(" ", lost));
        l.Stop();
        await run;
    }

    // What a review before 1.0.0 found

    private static ToolCall Drag(double x) => Call("left_click_drag", Obj(("start_coordinate", [x, 80]), ("coordinate", [x + 30, 120])));
    private static string Told(Brain b) => b.Inputs.SelectMany(Texts).Joined("\n");

    /// <summary>Kitte's notes tell what was asked before: that is no new wish to be followed.</summary>
    [Test] public async Task AnEarlierTalkInTheNotesBeginsNothing()
    {
        var brain = new Brain(EndTurn("פתחתי"));
        var l = Make(brain);
        var before = new ShortTermMemory();
        before.Begin("תפתח לוח ותצייר תוך כדי שאני מדבר");
        before.End(ShortTermOutcome.Done, lastStep: null, reply: "סיימתי");
        Same<AgentOutcome>(await l.Run("תפתח את המייל\n\n" + (before.Recap() ?? ""), said: "תפתח את המייל"), new AgentOutcome.Completed("פתחתי"));
        Expect(!l.Following);
    }

    /// <summary>"Kitte, I'm done, now send it": what comes after belongs to no talk.</summary>
    [Test] public void WhatFollowsTheEndIsNotLost()
    {
        var f = new TalkFeed();
        f.Hear("קייט סיימתי עכשיו תשלח");
        f.Take(DateTime.UtcNow.AddSeconds(1));
        f.Hear("קייט סיימתי עכשיו תשלח את זה לדנה");
        Same(FollowTalk.Rest("קייט סיימתי עכשיו תשלח את זה לדנה", after: f.HeardNow), "את זה לדנה");
        f.End("קייט סיימתי עכשיו תשלח את זה לדנה");
        Same(f.Unheard, "את זה לדנה");
    }

    private sealed class Slow : IEarlyModelSession
    {
        public List<TurnInput> Inputs = [];
        public int ImageCount => 0;
        public Action Meanwhile = () => { };
        public Task<ModelTurn> Send(TurnInput input, CancellationToken cancel = default) => Send(input, _ => { }, cancel);
        public Task<ModelTurn> Send(TurnInput input, Action<EarlyPart> early, CancellationToken cancel = default)
        {
            Inputs.Add(input);
            var c = Inputs.Count switch { 1 => Follow(), 2 => Follow(false), _ => null };
            if (Inputs.Count == 2) Meanwhile();
            if (c is null) return Task.FromResult(EndTurn("סיימתי"));
            early(new EarlyPart.Call(c));
            return Task.FromResult(ToolTurn(c));
        }
    }

    [Test] public async Task AFinishedSentenceTheBrainMissedIsTold()
    {
        var brain = new Slow();
        var l = Make(brain);
        brain.Meanwhile = () => l.Heard("עכשיו תשלח את זה לדנה");
        await l.Run("תראה להם");
        Expect(brain.Inputs.Any(i => i.UserText.Any(t => t.Has("לדנה"))));
    }

    [Test] public void ASentenceThatOnlySoundsLikeStopGoesOn()
    {
        foreach (var t in new[] { "כעת די קר בחוץ", "כעת זה מספיק טוב", "קיץ די חם", "kate had enough" }) Expect(!FollowTalk.IsStop(t), t);
    }

    [Test] public void StopByNameIsHeardAnywhere()
    {
        foreach (var t in new[] { "קייט די", "קייט תעצור בבקשה", "ואז הגשם יורד על ההרים קייט תעצור", "Kitte, stop now" }) Expect(FollowTalk.IsStop(t), t);
    }

    /// <summary>A correction in writing: the steps written before it do not go on, and
    /// what the brain does about it is done.</summary>
    [Test] public async Task ACorrectionEndsTheStepsInHand()
    {
        var brain = new Brain(ToolTurn(Follow()), ToolTurn(Click(10), Click(20), Click(30), Click(40), Click(50), Click(60)), ToolTurn(Drag(300)), EndTurn("-"));
        var input = new FakeInput();
        var l = Make(brain, input: input);
        input.OnPerform = _ => { if (input.Ops.Count == 1) l.Interject("לא, אל תיגע בזה"); };
        var run = Start(l, "תראה להם");
        await Until(() => brain.Inputs.Count >= 4);
        // (The step under way when it came ends; then only what the brain did about it.)
        Expect(input.Ops.Count <= 3 && Told(brain).Has("אל תיגע בזה"), $"{input.Ops.Count}");
        Expect(input.Ops.Any(o => o is InputOperation.Drag), input.Ops.Select(o => o.ToString()).Joined(", "));
        l.Stop();
        await run;
    }

    /// <summary>The work still shows beside the chat they went to: no click takes them out of it.</summary>
    [Test] public async Task AClickDoesNotPullThemBack()
    {
        var brain = new Brain(ToolTurn(Follow()), ToolTurn(Click(10), Click(20)));
        var input = new FakeInput();
        var @delegate = new FakeDelegate { Context = new RiskContext("board.exe", "Board"), Owners = [new WindowOwner(new CGRect(0, 0, 2000, 2000), "board.exe", "Board")] };
        var l = Make(brain, @delegate, input);
        input.OnPerform = _ => @delegate.Context = new RiskContext("chat.exe", "Chat");
        var run = Start(l, "תראה להם");
        await Until(() => Told(brain).Has("the user is in Chat now"));
        Expect(input.Ops.Count == 1 && Told(brain).Has("the user is in Chat now"));
        l.Stop();
        await run;
    }

    [Test] public async Task OneToolsButtonMayBePressedAgainAndAgain()
    {
        var brain = new Brain(ToolTurn(Follow()), ToolTurn(Click(10), Drag(50), Click(10), Drag(100), Click(10), Drag(150)));
        var input = new FakeInput();
        var l = Make(brain, input: input);
        var run = Start(l, "תראה להם");
        await Until(() => input.Ops.Count == 6);
        Same(input.Ops.Count, 6);
        l.Stop();
        await run;
    }

    /// <summary>A step refused after the next block was already written is still told.</summary>
    [Test] public async Task ALateRefusalIsTold()
    {
        var brain = new Brain(ToolTurn(Follow()), ToolTurn(Click(10), Click(10), Click(10)), ToolTurn(Click(200)));
        var input = new FakeInput();
        var l = Make(brain, input: input);
        input.OnPerform = _ => { if (input.Ops.Count == 1) l.Heard("השמש מחממת את הים"); };
        var run = Start(l, "תראה להם");
        await Until(() => Told(brain).Has("third time"));
        Expect(Told(brain).Has("third time"));
        l.Stop();
        await run;
    }
}
