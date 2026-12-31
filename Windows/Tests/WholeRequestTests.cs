namespace Kitte.Tests;

/// <summary>A long spoken request starts on its first words; Kitte still does, and
/// remembers, all of it.</summary>
public sealed class WholeRequestTests
{
    private sealed class SwitchingSession(params ModelTurn[] turns) : IModelSession
    {
        private readonly Queue<ModelTurn> turns = new(turns);
        public List<string> Log = [];
        public List<TurnInput> Inputs = [];
        public int ImageCount => 0;
        public Task<ModelTurn> Send(TurnInput input, CancellationToken cancel = default)
        {
            Inputs.Add(input);
            Log.Add("send");
            return Task.FromResult(turns.TryDequeue(out var next) ? next : EndTurn("(no more turns)"));
        }
        public void Use(string model, string effort) => Log.Add($"{model} {effort}");
    }

    private const string First = "תיכנס ל-Outlook שלי תפתח אותו";
    private const string Whole = "תיכנס ל-Outlook שלי תפתח אותו תעבור על המיילים מהיום תשים דגל על מה שצריך טיפול ותוסיף משימות";
    private static ModelTurn Click(string id) => ToolTurn(At("left_click", 10, 10, id));
    private static AgentLoop Loop(IModelSession session, FakeInput? input = null) => new(session, new FakeScreen(), input ?? new FakeInput(), new FakeDelegate(), new SafetyPolicy(), Quick);
    private static AgentOutcome Done(string text) => new AgentOutcome.Completed(text);
    private static Action<InputOperation> Once(Action work)
    {
        var said = false;
        return _ => { if (!said) { said = true; work(); } };
    }

    [Test] public async Task TheLookBackIsOverTheWholeSentence()
    {
        var session = new SwitchingSession(Click("a"), Click("b"), Click("c"), Click("d"), EndTurn("סיימתי"), EndTurn("="));
        var input = new FakeInput();
        var l = Loop(session, input);
        input.OnPerform = Once(() => l.Note(SpeechIntent.Finished(Whole), said: Whole));
        Same(await l.Run(SpeechIntent.EarlyTask(First)), Done("סיימתי"));
        var back = session.Inputs[^1].UserText.Joined("");
        Expect(back.Has("look back") && back.Has(Whole));
    }

    [Test] public async Task ASilentReplyInTheMiddleDoesNotEndTheWork()
    {
        var session = new SwitchingSession(Click("a"), EndTurn("-"), Click("b"), EndTurn("סיימתי"), EndTurn("="));
        Same(await Loop(session).Run(Whole), Done("סיימתי"));
        Expect(session.Inputs[2].UserText.Joined("").Has("in the middle of a task"));
    }

    [Test] public async Task WordsForSomeoneElseStillEndQuietly()
    {
        var atOnce = new SwitchingSession(EndTurn("-"));
        Same(await Loop(atOnce).Run("דני בוא הנה רגע"), Done(""));
        Same(atOnce.Inputs.Count, 1);
        // Called by its name, nobody is met with silence.
        var named = Loop(new SwitchingSession(EndTurn("-"), Click("a"), EndTurn("פתחתי")));
        named.Called = true;
        Same(await named.Run("תפתח את זה"), Done("פתחתי"));
        // Nor somebody who says it again; and a second "-" is taken for what it is.
        var again = new SwitchingSession(EndTurn("-"), EndTurn("-"), EndTurn("-"), EndTurn("סיימתי"));
        var same = Loop(again);
        await same.Run("תפתח את זה");
        Same(again.Inputs.Count, 1);
        await same.Run("תפתח את זה");
        Same(again.Inputs.Count, 3);
        // Other words, to other people, are no second try.
        var room = new SwitchingSession(EndTurn("-"), EndTurn("-"), EndTurn("-"));
        var talk = Loop(room);
        await talk.Run("דנה תביאי לי מים מהמטבח");
        await talk.Run("יוסי מתי הפגישה של מחר");
        Same(room.Inputs.Count, 2);
        var afterAStep = new SwitchingSession(Click("a"), EndTurn("-"), EndTurn("-"));
        Same(await Loop(afterAStep).Run("דני תפתח רגע"), Done(""));
        Same(afterAStep.Inputs.Count, 3);
    }

    [Test] public async Task AStrongerBrainTakesOverBeforeTheNextCall()
    {
        var session = new SwitchingSession(Click("a"), Click("b"), EndTurn("-"));
        var input = new FakeInput();
        var l = Loop(session, input);
        input.OnPerform = Once(() => l.Use("strong", "medium"));
        await l.Run(First);
        Same(session.Log.Take(3), ["send", "strong medium", "send"]);
        Same(session.Log.Count(x => x.Starts("strong")), 1);
    }

    [Test] public void TheFullRequestAsksForTheStrongBrain()
    {
        Same(RequestTier.Classify(First), RequestTier.Quick);
        Expect(RequestTier.Classify(Whole).Rank() > RequestTier.Quick.Rank());
        Same(RequestTier.Classify(Whole), RequestTier.Deep);
    }

    [Test] public void TheFlagsFollowTheModel()
    {
        Same<IReadOnlyList<string>>(ClaudeCodeProcess.Switched(["-p", "--model", "a", "--effort", "low"], "b", "medium"), ["-p", "--model", "b", "--effort", "medium"]);
        Same<IReadOnlyList<string>>(ClaudeCodeProcess.Switched(["-p"], "b", ""), ["-p", "--model", "b"]);
    }

    [Test] public void ShortTermMemoryKeepsAllOfIt()
    {
        var m = new ShortTermMemory();
        m.Begin(First);
        m.Said(Whole);
        m.End(ShortTermOutcome.Done, lastStep: null, reply: "סיימתי");
        Expect(m.Recap()?.Has(Whole) == true);
        m.Said("אחר"); // nothing runs: nothing changes
        Same(m.Entries[^1].Request, Whole);
    }

    [Test] public void NamesOnTheScreenAreToldToTheRecognizer()
    {
        static UIElement E(string s, string role = "text") => new(role, s, CGRect.Zero);
        var names = ScreenNames.Pick(new UISnapshot("Outlook", "", elements: [
            E("IT Alert: דיסק מלא בשרת"), E("תיקייה Backup Reports"), E("IT ALERT"), E("a long line of plain english words that is not a name"), E("Edge", "dock item"), E("2026-12-23"),
        ]));
        Same<IReadOnlyList<string>>(names, ["IT Alert", "Backup Reports"]);
    }

    [Test] public void ALoneFenceIsNotShown()
    {
        Same(ClaudeCodeSession.StripMarkup("```\n"), "");
        Same(ClaudeCodeSession.StripMarkup("```json"), "");
        Same(ClaudeCodeSession.StripMarkup("```\nls\n```"), "```\nls\n```");
        Same(ClaudeCodeSession.StripMarkup("```\n```json\n``````"), "");
        // Many in a row with words after them took minutes.
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Expect(ClaudeCodeSession.StripMarkup(new string('`', 400) + " words").EndsWith("words", StringComparison.Ordinal));
        Expect(clock.Elapsed.TotalSeconds < 2);
    }

    [Test] public void ChatsWhereSpeechIsDictated()
    {
        Expect(Addressee.IsChatApp("claude.exe"));
        Expect(Addressee.IsChatApp("whatsapp.exe"));
        Expect(!Addressee.IsChatApp("outlook.exe"));
        Expect(!Addressee.IsChatApp(null));
    }
}
