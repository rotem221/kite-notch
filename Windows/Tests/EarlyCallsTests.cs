namespace Kitte.Tests;

/// <summary>The calls are read out of a reply while it is written.</summary>
public sealed partial class EarlyCallsTests
{
    private static (List<JSONValue> Calls, List<int> AtEnd, string? Words) Read(string text, int piece = 1)
    {
        var s = new CallStream();
        var found = new List<JSONValue>();
        var at = new List<int>();
        for (var i = 0; i < text.Length; i += piece)
            foreach (var c in s.Feed(text[i..Math.Min(text.Length, i + piece)]))
            {
                found.Add(c);
                at.Add(i);
            }
        return (found, at, s.Words);
    }

    [Test] public void EachCallAsSoonAsItIsWhole()
    {
        const string text = "ממלא את הטופס\n```json\n{\"calls\": [{\"tool\":\"type\",\"text\":\"a } ] \\\" { ש\"}, {\"tool\":\"left_click\",\"coordinate\":[1, 2]},\n{\"tool\":\"card\",\"x\":{\"y\":[{}]}}]}\n```";
        foreach (var piece in new[] { 1, 3, 7, 1000 })
        {
            var r = Read(text, piece);
            Same(r.Words, "ממלא את הטופס");
            Same(r.Calls.Count, 3);
            Same(r.Calls[0]["text"]?.StringValue, "a } ] \" { ש");
            Same(r.Calls[1]["coordinate"]?.ArrayValue?.Count, 2);
            if (piece == 1) Expect(r.AtEnd[0] < r.AtEnd[1] && r.AtEnd[2] < text.Length - 5);
        }
    }

    [Test] public void OtherShapesWaitForTheEnd()
    {
        Expect(Read("```json\n[{\"tool\":\"screenshot\"}]\n```").Calls.Count == 0);
        Expect(Read("```json\n{\"tool\":\"screenshot\"}\n```").Calls.Count == 0);
        Expect(Read("סיימתי. {\"calls\": [{\"tool\":\"screenshot\"}]}").Calls.Count == 0);
        Expect(Read("```json\n{\"calls\": [{\"tool\":\"screenshot\"").Calls.Count == 0);
        // Broken JSON: nothing after it either.
        Expect(Read("```json\n{\"calls\": [{\"tool\":}, {\"tool\":\"screenshot\"}]}").Calls.Count == 0);
        // A second block is not read.
        Same(Read("```json\n{\"calls\": [{\"tool\":\"a\"}]}\n```\n```json\n{\"calls\": [{\"tool\":\"b\"}]}\n```").Calls.Count, 1);
    }
}

/// <summary>Replies as Claude Code streams them.</summary>
internal sealed class StreamingRunner(params IReadOnlyList<JSONValue>[] replies) : IClaudeCodeRunner
{
    private readonly Queue<IReadOnlyList<JSONValue>> replies = new(replies);
    public List<string> Sent = [];
    public Task<IReadOnlyList<JSONValue>> Exchange(string line, CancellationToken cancel = default)
    {
        Sent.Add(line);
        return Task.FromResult(replies.Dequeue());
    }

    public static List<JSONValue> Pieces(string text) =>
    [
        Obj(("type", "stream_event"), ("event", Obj(("type", "message_start")))),
        Obj(("type", "stream_event"), ("event", Obj(("type", "content_block_start"), ("content_block", Obj(("type", "text")))))),
        .. text.Select(c => Obj(("type", "stream_event"), ("event", Obj(("type", "content_block_delta"), ("delta", Obj(("type", "text_delta"), ("text", c.ToString()))))))),
    ];

    public static List<JSONValue> Reply(string text) =>
    [
        .. Pieces(text),
        Obj(("type", "system"), ("subtype", "init")),
        Obj(("type", "assistant"), ("message", Obj(("model", "claude-opus-5-5"), ("content", [Obj(("type", "thinking"), ("thinking", "")), Obj(("type", "text"), ("text", text))])))),
        Obj(("type", "result"), ("subtype", "success"), ("is_error", false), ("result", text), ("usage", Obj(("input_tokens", 10), ("output_tokens", 5)))),
    ];
}

/// <summary>A session tells each call once, as it comes.</summary>
public sealed partial class EarlyCallsTests
{
    private static async Task<(ModelTurn Turn, List<EarlyPart> Parts, List<string> Sent)> Run(params IReadOnlyList<JSONValue>[] replies)
    {
        var runner = new StreamingRunner(replies);
        var s = new ClaudeCodeSession(ProviderConfig.ClaudeCodeDefault, [], runner);
        var parts = new List<EarlyPart>();
        var turn = await s.Send(new TurnInput(userText: ["x"]), parts.Add);
        return (turn, parts, runner.Sent);
    }
    private static string Block(params string[] keys) => "```json\n{\"calls\": [" + keys.Select(k => $"{{\"tool\":\"key\",\"text\":\"{k}\"}}").Joined(",") + "]}\n```";
    private static List<string> Keys(IEnumerable<ToolCall> calls) => [.. calls.Select(c => c.Input["text"]?.StringValue ?? "?")];

    [Test] public async Task ToldOnceAndInTheTurnWithTheSameIds()
    {
        var (turn, parts, _) = await Run(StreamingRunner.Reply("שומר\n" + Block("a", "b")));
        Same<IReadOnlyList<EarlyPart>>(parts, [new EarlyPart.Words("שומר"), new EarlyPart.Call(turn.ToolCalls[0]), new EarlyPart.Call(turn.ToolCalls[1])]);
        Same(Keys(turn.ToolCalls), ["a", "b"]);
        Same(turn.Text, ["שומר"]);
        Same(turn.StopReason, StopReason.ToolUse.It);
    }

    [Test] public async Task AReplyWrittenAgainRunsNothingTwice()
    {
        // Broke off after "a" (a retry inside Claude Code), then came whole.
        var cut = StreamingRunner.Pieces(Block("a", "b")[..50]);
        List<JSONValue> again = [.. cut, .. StreamingRunner.Reply(Block("a", "b"))], different = [.. cut, .. StreamingRunner.Reply(Block("c", "d"))];
        var (turn, parts, _) = await Run(again);
        Same(parts.Count, 1);
        Same(Keys(turn.ToolCalls), ["a", "b"]);
        // Came back different: only what was already done counts.
        var (other, _, _) = await Run(different);
        Same(Keys(other.ToolCalls), ["a"]);
    }

    [Test] public async Task AnUnreadableRestIsAskedForWithoutTheDoneOnes()
    {
        const string bad = "```json\n{\"calls\": [{\"tool\":\"key\",\"text\":\"a\"}, {\"tool\":\"key\",,}]}\n```";
        var (turn, parts, sent) = await Run(StreamingRunner.Reply(bad), StreamingRunner.Reply(Block("b")));
        Expect(sent.Count == 2 && sent[1].Has("first 1 action was already carried out"));
        Same(parts.Count, 2);
        Same(Keys(turn.ToolCalls), ["a", "b"]);
        Same(turn.ToolCalls.Select(c => c.Id).Distinct().Count(), 2);
    }

    [Test] public async Task AFinalAnswerTellsNothingEarly()
    {
        var (turn, parts, _) = await Run(StreamingRunner.Reply("סיימתי"));
        Expect(parts.Count == 0 && turn.ToolCalls.Count == 0 && turn.StopReason == StopReason.EndTurn.It);
    }

    /// <summary>The process dies after it began to answer: no silent second run.</summary>
    [Test] public async Task NoRestartOnceItWasAnswering()
    {
        var dir = Path.Combine(Path.GetTempPath(), "kite-early-" + Guid.NewGuid());
        var p = FakeBrain.Quick("dies while answering", dir);
        try
        {
            await p.Exchange("{}");
            var events = 0;
            var failed = false;
            try { await p.Exchange("{}", _ => events++); }
            catch (Exception) { failed = true; }
            Expect(failed);
            Same(events, 1);
        }
        finally
        {
            p.Close();
            // (Windows may still hold it; it is in the temporary folder.)
            try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    }
}

/// <summary>A model that writes its reply slowly: the script runs while it "writes".</summary>
internal sealed class SlowWriter(Func<Action<EarlyPart>, CancellationToken, Task<ModelTurn>> script) : IEarlyModelSession
{
    public int ImageCount => 0;
    public List<TurnInput> Inputs = [];
    public Task<ModelTurn> Send(TurnInput input, CancellationToken cancel = default) => Send(input, _ => { }, cancel);
    public Task<ModelTurn> Send(TurnInput input, Action<EarlyPart> early, CancellationToken cancel = default)
    {
        Inputs.Add(input);
        return Inputs.Count == 1 ? script(early, cancel) : Task.FromResult(EndTurn("סיימתי"));
    }
}

/// <summary>The hands work while the brain still writes.</summary>
public sealed partial class EarlyCallsTests
{
    private readonly FakeInput input = new();
    private readonly FakeDelegate @delegate = new();
    private readonly ToolCall a = Key("a", "1"), b = Key("b", "2"), c = Key("c", "3");

    private AgentLoop Loop(SlowWriter s, SafetyPolicy? policy = null) => new(s, new FakeScreen(), input, @delegate, policy ?? new SafetyPolicy(), QuickWithLooks);
    private async Task FirstDone() { for (var i = 0; i < 200 && input.Ops.Count == 0; i++) await MainActor.Sleep(0.005); }
    private static EarlyPart Told(ToolCall c) => new EarlyPart.Call(c);

    [Test] public async Task TheFirstActionDoesNotWaitForTheRest()
    {
        var s = new SlowWriter(async (tell, _) =>
        {
            tell(new EarlyPart.Words("שומר"));
            tell(Told(a));
            await FirstDone();
            Same(input.Ops.Count, 1); // while it is still writing
            return new ModelTurn(text: ["שומר"], toolCalls: [a, b], stopReason: StopReason.ToolUse.It);
        });
        Same<AgentOutcome>(await Loop(s).Run("תשמור"), new AgentOutcome.Completed("סיימתי"));
        Same(input.Ops.Count, 2);
        Same(@delegate.Events.Count(e => e is AgentEvent.AssistantText { Value: "שומר" }), 1);
        Same(s.Inputs[1].ToolResults.Select(r => r.ToolUseID), ["1", "2"]);
        // One fresh look, on the last result.
        Expect(HasImage(s.Inputs[1].ToolResults[^1]) && !HasImage(s.Inputs[1].ToolResults[0]));
    }

    [Test] public async Task ADeniedActionStopsTheOnesAfterIt()
    {
        @delegate.Decisions = [new ConfirmationDecision.Deny(null)];
        var risky = Key("alt+F4", "1");
        var s = new SlowWriter((tell, _) =>
        {
            tell(Told(risky));
            tell(Told(b));
            return Task.FromResult(ToolTurn(risky, b));
        });
        await Loop(s, new SafetyPolicy(everydayWithoutAsking: false)).Run("close it");
        Same(@delegate.Confirmations.Count, 1);
        Expect(input.Ops.Count == 0);
        Same(s.Inputs[1].ToolResults.Select(r => r.IsError), [true, true]);
    }

    [Test] public async Task StopWhileItWrites()
    {
        AgentLoop? l = null;
        var s = new SlowWriter(async (tell, _) =>
        {
            tell(Told(a));
            await FirstDone();
            l?.Stop();
            tell(Told(b));
            return ToolTurn(a, b, c);
        });
        l = Loop(s);
        Same(await l.Run("go"), AgentOutcome.Stopped.It);
        Same(input.Ops.Count, 1);
    }

    [Test] public async Task ACancelledRunLeavesNothingRunning()
    {
        var s = new SlowWriter(async (tell, cancel) =>
        {
            tell(Told(a));
            await FirstDone();
            await MainActor.Sleep(5, cancel);
            tell(Told(b));
            return ToolTurn(a, b);
        });
        var l = Loop(s);
        using var cancel = new CancellationTokenSource();
        var run = MainActor.Start(() => l.Run("go", cancel: cancel.Token));
        await FirstDone();
        l.Stop();
        cancel.Cancel();
        Same(await run, AgentOutcome.Stopped.It);
        await MainActor.Sleep(0.05);
        Same(input.Ops.Count, 1);
    }

    [Test] public async Task WhatTheUserSaysHoldsTheRest()
    {
        AgentLoop? l = null;
        var s = new SlowWriter(async (tell, _) =>
        {
            tell(Told(a));
            await FirstDone();
            l?.Interject("לא, תבטל");
            tell(Told(b));
            return ToolTurn(a, b);
        });
        l = Loop(s);
        await l.Run("go");
        Same(input.Ops.Count, 1);
        Expect(s.Inputs[1].ToolResults[^1].IsError);
        Expect(s.Inputs[1].UserText.Any(t => t.Has("לא, תבטל")));
    }

    /// <summary>"תעביר את זה… תשאיר את זה כאן": the reply to the first words must not act.</summary>
    [Test] public async Task WordsAddedWhileItWroteCancelWhatItWrote()
    {
        AgentLoop? l = null;
        var look = Call("wait", Obj(("duration", 0)), "0");
        var s = new SlowWriter((tell, _) =>
        {
            l?.Note(SpeechIntent.StillSpeaking("תעביר את זה, לא, תשאיר כאן"));
            tell(Told(look));
            tell(Told(a));
            tell(Told(b));
            return Task.FromResult(ToolTurn(look, a, b));
        });
        l = Loop(s);
        await l.Run("תעביר את זה");
        Expect(input.Ops.Count == 0);
        Same(s.Inputs[1].ToolResults.Select(r => r.IsError), [false, true, true]);
        Expect(s.Inputs[1].UserText.Any(t => t.Has("תשאיר כאן")));
    }

    [Test] public async Task ItLetsTheUserFinishTheSentence()
    {
        @delegate.AddingWords = true;
        var s = new SlowWriter((tell, _) =>
        {
            tell(Told(a));
            return Task.FromResult(ToolTurn(a));
        });
        var l = Loop(s);
        var run = MainActor.Start(() => l.Run("תעביר את זה"));
        await MainActor.Sleep(0.2);
        Expect(input.Ops.Count == 0);
        // Nothing new came of it: the step is carried out.
        @delegate.AddingWords = false;
        await run;
        Same(input.Ops.Count, 1);
    }

    [Test] public async Task ABrokenReplyTellsWhatWasDone()
    {
        var s = new SlowWriter(async (tell, _) =>
        {
            tell(Told(a));
            await FirstDone();
            throw new ProviderError.Silent(5);
        });
        var l = Loop(s);
        Same<AgentOutcome>(await l.Run("go"), new AgentOutcome.Failed(new ProviderError.Silent(5).Message));
        Same(input.Ops.Count, 1);
        // Going on later, the model hears that it was done.
        await l.Run("תמשיך");
        Same(s.Inputs[1].ToolResults.Select(r => r.ToolUseID), ["1"]);
        Expect(!s.Inputs[1].ToolResults[0].IsError);
    }
}

/// <summary>The look taken ahead is used only when it is still true.</summary>
public sealed partial class EarlyCallsTests
{
    [Test] public void OnlyWhatIsStillOnTheScreen()
    {
        var t = DateTime.UnixEpoch.AddSeconds(1000);
        bool Ok(double age, double? change, bool same = true) => EarlyLook.IsCurrent(t, same, change is { } c ? t.AddSeconds(c) : null, t.AddSeconds(age));
        Expect(Ok(0.6, -3));
        Expect(!Ok(0.6, 0.2)); // something changed since
        Expect(!Ok(0.6, -3, same: false)); // another app
        Expect(!Ok(2, -3)); // too old
        Expect(Ok(0.6, null) && !Ok(1, null));
    }

    [Test] public void ASpinnerIsNotAChangeOfTheScreen()
    {
        var log = new ChangeLog();
        DateTime menu = DateTime.UnixEpoch.AddSeconds(10), spinner = DateTime.UnixEpoch.AddSeconds(20);
        log.Add(new CGRect(0.1, 0.1, 0.2, 0.3), menu);
        log.Add(new CGRect(0.5, 0.5, 0.02, 0.03), spinner);
        Same(log.LastChange(null, EarlyLook.SmallChange), menu);
        Same(log.LastChange(null), spinner);
    }
}

/// <summary>Waiting for an app that opens.</summary>
public sealed partial class EarlyCallsTests
{
    [Test] public void DoesNotWaitForAWindowThatWillNotCome()
    {
        static bool Ready(double? t, bool window = false, bool launched = true, int? count = 0, bool fresh = false) => FrontWait.Ready(t, window, launched, count, fresh);
        Expect(Ready(0, window: true, count: null));
        Expect(!Ready(null, window: true)); // not in front
        Expect(Ready(0.7) && !Ready(0.3));
        Expect(!Ready(0.7, fresh: true) && Ready(1.3, fresh: true));
        Expect(!Ready(2, launched: false)); // still starting
        Expect(!Ready(2, count: 1) && !Ready(2, count: null)); // minimised, or no answer
    }
}

/// <summary>The hands stop at a word anywhere in the sentence.</summary>
public sealed partial class EarlyCallsTests
{
    /// <summary>The word at which the hands stop, as the sentence comes in.</summary>
    private static (string Word, VoiceCommands.Hold Hold)? HeldAt(string sentence)
    {
        var w = sentence.Split(' ');
        for (var n = 1; n <= w.Length; n++)
            if (VoiceCommands.HoldsHands(w.Take(n).Joined(" ")) is { } h) return (w[n - 1], h);
        return null;
    }

    [Test] public void InTheMiddleOfALongSentence()
    {
        Same(HeldAt("יש לי בעיה עם הצבעים של המצגת הזאת לפני שאתה שולח אותה רגע אני רוצה לבדוק")?.Word, "רגע");
        Same(HeldAt("אני חושב שהמסמך הזה עוד לא מוכן אז תעצור ונבדוק אותו"), ("תעצור", VoiceCommands.Hold.Strong));
        Same(HeldAt("המצגת לא נראית טוב אז אל תשלח אותה עדיין"), ("תשלח", VoiceCommands.Hold.Soft));
        Same(HeldAt("המצגת לא נראית טוב אז אל לשלוח אותה עדיין"), ("לשלוח", VoiceCommands.Hold.Soft));
        Same(HeldAt("the slides look wrong so please don't send them yet")?.Hold, VoiceCommands.Hold.Soft);
        Same(HeldAt("שומע תעצור"), ("תעצור", VoiceCommands.Hold.Strong));
    }

    [Test] public void OtherWordsDoNot()
    {
        Expect(HeldAt("תפתח את הפתקים ותכתוב רשימת קניות של חלב לחם וביצים") is null);
        Expect(HeldAt("אל תשכח להוסיף גם ביצים") is null);
        Expect(HeldAt("אמרתי לו לעצור ליד הבית") is null);
        Expect(HeldAt("תפסיק להקשיב")?.Word != "להקשיב");
    }
}

/// <summary>Work starts in the flow of words.</summary>
public sealed partial class EarlyCallsTests
{
    [Test] public void OlderWordsThatComeLateAreNoNews()
    {
        var u = new UtteranceTracker();
        Same(u.Flow("תפתח את הפתקים ותכתוב פתק חדש היום"), new UtteranceTracker.Step.StartTask("תפתח את הפתקים ותכתוב פתק חדש"));
        Same(u.Pause("תפתח את הפתקים ותכתוב"), UtteranceTracker.Step.None.It);
        Expect(u.Pause("תפתח את הפתקים ותכתוב פתק חדש היום") != UtteranceTracker.Step.None.It);
    }

    /// <summary>What a sentence said without a pause gives, word by word.</summary>
    private static List<UtteranceTracker.Step> Steps(string sentence)
    {
        var u = new UtteranceTracker();
        var w = sentence.Split(' ');
        return [.. Enumerable.Range(1, w.Length).Select(n => u.Flow(w.Take(n).Joined(" "))).Where(s => s != UtteranceTracker.Step.None.It)];
    }

    [Test] public void ALongRequestStartsAtItsFirstClearWords()
    {
        var s = Steps("תפתח את הפתקים ותכתוב פתק חדש עם רשימת קניות של חלב לחם וביצים");
        Same(s.FirstOrDefault(), new UtteranceTracker.Step.StartTask("תפתח את הפתקים ותכתוב"));
        Expect(s.Skip(1).All(x => x is UtteranceTracker.Step.StillSpeaking));
        Same(s.Count, 2);
    }

    [Test] public void TheRestStillArrivesAtTheEnd()
    {
        var u = new UtteranceTracker();
        Same(u.Flow("תפתח את המחשבון ותחשב לי"), new UtteranceTracker.Step.StartTask("תפתח את המחשבון ותחשב"));
        Same(u.End("תפתח את המחשבון ותחשב לי כמה זה"), new UtteranceTracker.Step.Finished("תפתח את המחשבון ותחשב לי כמה זה"));
    }

    [Test] public void ShortOrUnclearWordsWait()
    {
        Expect(Steps("תפתח את ספארי").Count == 0);
        Expect(Steps("אתה שומע אותי").Count == 0);
        Expect(Steps("כן").Count == 0);
    }
}

/// <summary>Which words were not sent yet.</summary>
public sealed partial class EarlyCallsTests
{
    [Test] public void OnlyWhatCameAfterTheStart()
    {
        var u = new UtteranceTracker();
        Expect(!u.HasUnsent("טוב תעביר את זה"));
        Same(u.Pause("טוב תעביר את זה"), new UtteranceTracker.Step.StartTask("טוב תעביר את זה"));
        Expect(!u.HasUnsent("טוב תעביר את זה"));
        Expect(u.HasUnsent("טוב תעביר את זה תשאיר את זה כאן"));
        u.End("טוב תעביר את זה תשאיר את זה כאן");
        Expect(!u.HasUnsent("טוב תעביר את זה תשאיר את זה כאן"));
    }
}
