using System.Threading.Channels;

namespace Kitte.Tests;

/// <summary>Brains that die, hang, are out of reach or refuse. (The made-up ones: <see cref="FakeBrain"/>.)</summary>
public sealed class BrainFailureTests
{
    [Test] public async Task MainActorStaysFreeWhileTheBrainStarts()
    {
        var folder = FakeBrain.NewFolder();
        var p = FakeBrain.Quick("slow", folder);
        var worst = 0.0;
        var beat = Job.Start(async cancel =>
        {
            var last = DateTime.UtcNow;
            while (!cancel.IsCancellationRequested)
            {
                await MainActor.Sleep(0.02, CancellationToken.None);
                worst = Math.Max(worst, (DateTime.UtcNow - last).TotalSeconds);
                last = DateTime.UtcNow;
            }
        });
        await Task.Delay(200);
        await p.Exchange(ClaudeCodeSession.TextLine(new string('a', 600_000))); // one screenshot
        await Task.Delay(100);
        beat.Cancel();
        p.Stop();
        Expect(worst < 1, $"main actor blocked for {worst} s");
        FakeBrain.Drop(folder);
    }

    /// <summary>(On the Mac a program of its own does this, because the signal would end the
    /// tests. Here Kitte not dying means that the tests go on.)</summary>
    [Test] public async Task BrainThatExitsBeforeReadingDoesNotKillKitte()
    {
        var folder = FakeBrain.NewFolder();
        var p = FakeBrain.Quick("dying", folder);
        Expect(await Thrown.By(() => p.Exchange(ClaudeCodeSession.TextLine(new string('a', 600_000)))) is ProviderError.BadResponse);
        FakeBrain.Drop(folder);
    }

    [Test] public async Task ExitInTheMiddleOfATaskKeepsTheConversation()
    {
        var folder = FakeBrain.NewFolder();
        var p = FakeBrain.Quick("exits at its second line", folder);
        await p.Exchange(ClaudeCodeSession.TextLine("open the made-up report and mail it"));
        var id = p.SessionID;
        var failed = await Thrown.By(() => p.Exchange(ClaudeCodeSession.TextLine("Results:\n- left_click: done")));
        p.Stop();
        var starts = FakeBrain.Lines(folder, "starts").Joined("\n");
        Expect(failed is not null || starts.Has("--resume " + id), "answered without the conversation: " + starts);
        FakeBrain.Drop(folder);
    }

    /// <summary>Without a network Claude Code tries again for minutes: the person is told.</summary>
    [Test] public async Task ABrainOutOfReachIsSaid()
    {
        var folder = FakeBrain.NewFolder();
        using var session = new ClaudeCodeSession(ProviderConfig.CodexDefault, [], FakeBrain.Quick("out of reach", folder), brand: "Claude");
        var told = new List<EarlyPart>();
        await session.Send(new TurnInput(userText: ["x"]), told.Add);
        Same(told, [new EarlyPart.Trouble(BrainTrouble.Offline), new EarlyPart.Trouble(BrainTrouble.Busy), new EarlyPart.Trouble(null)]);
        Same(WorkState.Now(running: true, trouble: BrainTrouble.Offline), new WorkState.Trouble(BrainTrouble.Offline));
        Same(WorkState.Now(running: true, paused: true, trouble: BrainTrouble.Offline), WorkState.Now(running: true, paused: true));
        FakeBrain.Drop(folder);
    }

    [Test] public void AModelTheAccountLacksIsSaidPlainly()
    {
        var problem = ClaudeCodeSession.Problem("There's an issue with the selected model (x). It may not exist or you may not have access to it.");
        Expect(problem is ProviderError.Plain && !problem.Message.Has("selected model"));
    }

    private static ClaudeCodeSession CodexSession(CodexServer s) =>
        new(ProviderConfig.CodexDefault, [], new CodexRunner(ProviderConfig.CodexDefault, "S", server: s), brand: "Codex");

    private static CodexServer Saying(List<FakeCodex> made, string word) => new(() =>
    {
        var c = FakeCodex.With(FakeCodex.Whole(word), FakeCodex.Whole(word));
        made.Add(c);
        return c;
    }, () => "sk-test");

    [Test] public async Task AskingAgainAfterCodexExitedWorks()
    {
        var made = new List<FakeCodex>();
        var session = CodexSession(Saying(made, "one"));
        await session.Send(new TurnInput(userText: ["first"]));
        made[0].Stop(); // Codex exits while nothing runs (an update, a crash)
        await Task.Delay(100);
        Same((await session.Send(new TurnInput(userText: ["second"]))).Text, ["one"]);
        Same((await session.Send(new TurnInput(userText: ["third"]))).Text, ["one"]);
    }

    /// <summary>Answers "config/read" with an error the first time only.</summary>
    private sealed class Hiccup(int failures) : ICodexWire
    {
        private readonly FakeCodex inner = new();
        private int left = failures;
        public bool IsRunning => inner.IsRunning;
        public ChannelReader<string> Lines => inner.Lines;
        public void Stop() => inner.Stop();
        public void Write(string line)
        {
            var m = JSONValue.Parse(line);
            if (m["method"]?.StringValue == "config/read" && left > 0 && m["id"] is { } id)
            {
                left--;
                inner.Say(JSONValue.Object(("id", id), ("error", JSONValue.Parse("""{"code":-32603,"message":"failed to load configuration"}"""))));
                return;
            }
            inner.Write(line);
        }
    }

    [Test] public async Task OneFailedStartIsNotForever()
    {
        var starts = 0;
        var server = new CodexServer(() => new Hiccup(++starts == 1 ? 1 : 0), () => "sk-test");
        var seen = new List<BrainStatus>();
        for (var i = 0; i < 4; i++) seen.Add(await server.Status());
        Same(seen, [BrainStatus.Unknown, BrainStatus.Ready, BrainStatus.Ready, BrainStatus.Ready]);
        Same(starts, 2);
    }

    /// <summary>A program that cannot be started at all is told as well, and not forever.</summary>
    [Test] public async Task CodexThatIsNotThereIsSaid()
    {
        var starts = 0;
        var server = new CodexServer(() => ++starts == 1 ? throw new ProviderError.Plain("not here") : FakeCodex.With(FakeCodex.Whole("one")), () => "sk-test");
        var session = CodexSession(server);
        Same((await Thrown.By(() => session.Send(new TurnInput(userText: ["x"]))))?.Message, "not here");
        Same((await session.Send(new TurnInput(userText: ["x"]))).Text, ["one"]);
    }

    [Test] public void ClaudeUsageLimitIsSaidPlainly()
    {
        try
        {
            ClaudeCodeSession.ParseEvents([JSONValue.Parse("""{"type":"result","subtype":"success","is_error":true,"result":"You've hit your limit · resets 3pm"}""")]);
            Fail("no error");
        }
        catch (ProviderError e) { Expect(!e.Message.Has("You've hit") && e.Message.Has("3pm"), e.Message); }
    }

    [Test] public async Task OneShotTimeLimitHolds()
    {
        var folder = FakeBrain.NewFolder();
        var (exe, first) = FakeBrain.Of("never ends");
        var t = DateTime.UtcNow;
        await OneShotProcess.Run(exe, first, folder, BrainProgram.OwnEnvironment(), timeout: 1);
        var took = (DateTime.UtcNow - t).TotalSeconds;
        Expect(took < 3, $"took {took} s");
        FakeBrain.Drop(folder);
    }

    /// <summary>Never answers "thread/start".</summary>
    private sealed class Mute : ICodexWire
    {
        private readonly FakeCodex inner = new();
        public bool IsRunning => inner.IsRunning;
        public ChannelReader<string> Lines => inner.Lines;
        public void Stop() => inner.Stop();
        public void Write(string line) { if (JSONValue.Parse(line)["method"]?.StringValue != "thread/start") inner.Write(line); }
    }

    [Test] public async Task StopWhileCodexStartsIsImmediate()
    {
        var session = CodexSession(new CodexServer(() => new Mute(), () => "sk-test"));
        using var stop = new CancellationTokenSource();
        var t = session.Send(new TurnInput(userText: ["x"]), stop.Token);
        await Task.Delay(300);
        var at = DateTime.UtcNow;
        await stop.CancelAsync();
        Expect(await Thrown.By(() => t) is OperationCanceledException);
        var took = (DateTime.UtcNow - at).TotalSeconds;
        Expect(took < 3, $"stop took {took} s");
    }

    /// <summary>A new Codex conversation is told what the lost one was about.</summary>
    [Test] public async Task ANewThreadKnowsTheConversation()
    {
        var made = new List<FakeCodex>();
        var session = CodexSession(Saying(made, "one"));
        await session.Send(new TurnInput(userText: ["open the made-up report"]));
        made[0].Stop();
        await Task.Delay(100);
        await session.Send(new TurnInput(userText: ["go on"]));
        var sent = made[1].Asked("turn/start").Select(p => p.EncodedString()).Joined();
        Expect(sent.Has("open the made-up report") && sent.Has("go on"));
    }

    /// <summary>Neither can be resumed: the fresh session is told as well.</summary>
    [Test] public async Task ASessionThatCannotBeResumedIsToldTheTask()
    {
        var folder = FakeBrain.NewFolder();
        var p = FakeBrain.Quick("cannot be resumed", folder);
        var session = new ClaudeCodeSession(ProviderConfig.CodexDefault, [], p);
        await session.Send(new TurnInput(userText: ["open the made-up report"]));
        await session.Send(new TurnInput(userText: ["go on"]));
        p.Stop();
        var heard = FakeBrain.Lines(folder, "heard");
        Expect(heard.Length == 2 && heard[1].Has("open the made-up report") && heard[1].Has("go on"));
        FakeBrain.Drop(folder);
    }

    private sealed class Told(params string?[] replies) : IClaudeCodeRunner
    {
        private readonly Queue<string?> left = new(replies);
        public Func<string?> SoFar { get; private set; } = () => null;
        public void CarryOn(Func<string?> from) => SoFar = from;
        public Task<IReadOnlyList<JSONValue>> Exchange(string line, CancellationToken cancel = default) =>
            left.Dequeue() is { } t ? Task.FromResult(FakeClaudeRunner.Reply(t)) : throw new ProviderError.BadResponse("died");
    }

    [Test] public async Task WhatIsToldAgainIsWhole()
    {
        var runner = new Told("Clicking.\n```json\n{\"calls\":[{\"tool\":\"left_click\",\"coordinate\":[1,2]}]}\n```", "Done", null);
        var session = new ClaudeCodeSession(ProviderConfig.CodexDefault, [], runner);
        var turn = await session.Send(new TurnInput(userText: ["the made-up task"]));
        await session.Send(new TurnInput(toolResults: [ToolResult.Text(turn.ToolCalls[0], "OK")]));
        await Thrown.By(() => session.Send(new TurnInput(userText: ["one more thing"]))); // no answer came
        var told = runner.SoFar() ?? "";
        foreach (var part in new[] { "the made-up task", "did: left_click", "left_click: OK", "Done", "one more thing" }) Expect(told.Has(part), part);
    }

    [Test] public void AFullConversationIsNotAUsedUpPlan() =>
        Expect(!ClaudeCodeSession.Problem("Context limit reached").Message.Has(Say("נגמר השימוש", "run out")));
}
