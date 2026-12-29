using System.Threading.Channels;

namespace Kitte.Tests;

/// <summary>Plays Codex: answers what it is asked, and tells the events of each turn.</summary>
internal sealed class FakeCodex : ICodexWire
{
    public bool IsRunning { get; private set; } = true;
    private readonly Channel<string> feed = Channel.CreateUnbounded<string>();
    public ChannelReader<string> Lines => feed.Reader;
    public List<JSONValue> Got { get; } = [];
    /// <summary>What each turn does, in order.</summary>
    public Queue<JSONValue[]> Turns { get; init; } = new();
    public JSONValue Account { get; set; } = JSONValue.Object(("type", "apiKey"));
    private int threads, turns;

    public static FakeCodex With(params JSONValue[][] turns) => new() { Turns = new(turns) };

    public void Say(JSONValue message) => feed.Writer.TryWrite(message.EncodedString());
    public void Stop() { IsRunning = false; feed.Writer.TryComplete(); }
    public List<JSONValue> Asked(string method) => [.. Got.Where(m => m["method"]?.StringValue == method).Select(m => m["params"]).OfType<JSONValue>()];

    public void Write(string line)
    {
        var m = JSONValue.Parse(line);
        Got.Add(m);
        if (m["id"] is not { } id || m["method"]?.StringValue is not { } method) return;
        var answer = method switch
        {
            "config/read" => JSONValue.Parse("""{"config":{"mcp_servers":{"shop":{"command":"x"}}}}"""),
            "account/read" => JSONValue.Object(("account", Account), ("requiresOpenaiAuth", true)),
            "model/list" => JSONValue.Parse("""{"data":[{"id":"big","displayName":"Big","isDefault":true},{"id":"gpt-terra","displayName":"Terra"},{"id":"old","hidden":true},{"id":"words","inputModalities":["text"]}]}"""),
            "thread/start" => JSONValue.Object(("thread", JSONValue.Object(("id", "t" + (++threads).Plain()))), ("model", m["params"]?["model"] ?? "big")),
            "turn/start" => JSONValue.Object(("turn", JSONValue.Object(("id", "turn" + (++turns).Plain())))),
            _ => JSONValue.Object(),
        };
        Say(JSONValue.Object(("id", id), ("result", answer)));
        if (method == "turn/start" && Turns.TryDequeue(out var turn)) foreach (var e in turn) Say(e);
    }

    /// <summary>An event of the first thread; <paramref name="params"/> is JSON.</summary>
    public static JSONValue Event(string method, string @params = "{}") => Event(method, JSONValue.Parse(@params));
    public static JSONValue Event(string method, JSONValue @params) =>
        JSONValue.Object(("method", method), ("params", JSONValue.Object(@params.ObjectValue!.Append(KeyValuePair.Create<string, JSONValue>("threadId", "t1")))));

    public static readonly JSONValue End = Event("turn/completed", """{"turn":{"id":"turn1","status":"completed"}}""");
    public static JSONValue Delta(string text) => Event("item/agentMessage/delta", JSONValue.Object(("delta", text)));
    public static JSONValue[] Reply(params string[] pieces) =>
    [
        Event("item/started", """{"item":{"type":"agentMessage","id":"m"}}"""),
        .. pieces.Select(Delta),
        Event("item/completed", JSONValue.Object(("item", JSONValue.Object(("type", "agentMessage"), ("id", "m"), ("text", pieces.Joined()))))),
        Event("thread/tokenUsage/updated", """{"tokenUsage":{"last":{"inputTokens":100,"cachedInputTokens":80,"outputTokens":7}}}"""),
    ];
    /// <summary>A whole turn that says this.</summary>
    public static JSONValue[] Whole(params string[] pieces) => [.. Reply(pieces), End];
}

public sealed class CodexTests
{
    private static CodexServer Server(FakeCodex codex) => new(() => codex, () => "sk-test");

    private static ClaudeCodeSession Session(CodexServer server, string model = "")
    {
        var config = ProviderConfig.CodexDefault with { Model = model };
        return new ClaudeCodeSession(config, [], new CodexRunner(config, "SYSTEM", server: server), brand: "Codex");
    }

    private const string Click = "לוחץ.\n```json\n{\"calls\": [{\"tool\": \"left_click\", \"coordinate\": [10, 20]}]}\n```";

    private static async Task Until(Func<bool> holds)
    {
        for (var i = 0; i < 100 && !holds(); i++) await Task.Delay(10);
    }

    [Test] public async Task ATurnBecomesActionsAsTheyAreWritten()
    {
        var codex = FakeCodex.With(FakeCodex.Whole(Click[..70], Click[70..]));
        var session = Session(Server(codex));
        var early = new List<ToolCall>();
        var turn = await session.Send(new TurnInput(userText: ["תלחץ"], images: [new ImagePayload("QUJD", "image/png", 5, 5)]), p => { if (p is EarlyPart.Call(var c)) early.Add(c); });
        Same(turn.Text, ["לוחץ."]);
        Same(turn.ToolCalls.Select(c => c.Name), ["left_click"]);
        Same(early.Count, 1);
        Same(turn.Usage, new Usage(20, 7, 80));
        Same(turn.Model, "big");
        var input = Require(codex.Asked("turn/start")[0]["input"]?.ArrayValue);
        Same(input.Select(i => i["type"]?.StringValue), ["text", "image"]);
        Expect(input[^1]["url"]?.StringValue == "data:image/png;base64,QUJD" && input[^1]["detail"]?.StringValue == "original");
    }

    [Test] public async Task CodexStartsWithoutToolsOfItsOwn()
    {
        var codex = FakeCodex.With(FakeCodex.Whole("שלום"));
        await Session(Server(codex)).Send(new TurnInput(userText: ["היי"]));
        var start = codex.Asked("thread/start")[0];
        Expect(start["baseInstructions"]?.StringValue == "SYSTEM" && start["ephemeral"]?.BoolValue == true && start["sandbox"]?.StringValue == "read-only");
        Expect(start["approvalPolicy"]?.StringValue == "never" && start["environments"]?.ArrayValue?.Count == 0 && start["dynamicTools"]?.ArrayValue?.Count == 0);
        Expect(start["config"]?["mcp_servers"]?["shop"]?["enabled"]?.BoolValue == false && start["config"]?["web_search"]?.StringValue == "disabled");
        Expect(start["model"] is null);
        foreach (var web in new[] { false, true }) Expect(CodexServer.Arguments(web).Contains("features.shell_tool=false"));
    }

    [Test] public async Task RequestsToBeAllowedSomethingAreRefused()
    {
        var asks = JSONValue.Parse("""{"id":77,"method":"item/commandExecution/requestApproval","params":{"threadId":"t1"}}""");
        var codex = FakeCodex.With([asks, .. FakeCodex.Whole("שלום")]);
        await Session(Server(codex)).Send(new TurnInput(userText: ["היי"]));
        Expect(codex.Got.Any(m => m["id"]?.IntValue == 77 && m["error"] is not null && m["result"] is null));
    }

    [Test] public async Task AToolOfItsOwnStopsTheTurn()
    {
        var codex = FakeCodex.With([FakeCodex.Event("item/started", """{"item":{"type":"commandExecution","command":"ls"}}""")]);
        var session = Session(Server(codex));
        Expect(await Thrown.By(() => session.Send(new TurnInput(userText: ["היי"]))) is ProviderError);
        await Until(() => codex.Asked("turn/interrupt").Count > 0);
        Same(codex.Asked("turn/interrupt").FirstOrDefault()?["turnId"]?.StringValue, "turn1");
    }

    [Test] public async Task StoppingInterruptsAndTheConversationGoesOn()
    {
        var codex = FakeCodex.With([], FakeCodex.Whole("ממשיך"));
        var session = Session(Server(codex));
        using var stop = new CancellationTokenSource();
        var first = session.Send(new TurnInput(userText: ["משימה"]), stop.Token);
        await Until(() => codex.Asked("turn/start").Count > 0);
        await stop.CancelAsync();
        Expect(await Thrown.By(() => first) is OperationCanceledException);
        Same((await session.Send(new TurnInput(userText: ["תמשיך"]))).Text, ["ממשיך"]);
        Same(codex.Asked("turn/interrupt").Count, 1);
        Same(codex.Asked("thread/start").Count, 1);
    }

    [Test] public async Task AnAnswerWrittenAgainDoesNotActTwice()
    {
        var codex = FakeCodex.With([
            FakeCodex.Event("item/started", """{"item":{"type":"agentMessage"}}"""), FakeCodex.Delta(Click),
            FakeCodex.Event("error", """{"willRetry":true,"error":{"message":"dropped"}}"""), .. FakeCodex.Whole(Click)]);
        var early = 0;
        var turn = await Session(Server(codex)).Send(new TurnInput(userText: ["תלחץ"]), p => { if (p is EarlyPart.Call) early++; });
        Expect(early == 1 && turn.ToolCalls.Count == 1);
    }

    /// <summary>The events, told of one turn.</summary>
    private static JSONValue[] Of(string turn, params JSONValue[] events) =>
        [.. events.Select(e => JSONValue.Object(("method", e["method"]!), ("params", JSONValue.Object(e["params"]!.ObjectValue!.Append(KeyValuePair.Create<string, JSONValue>("turnId", turn))))))];
    private static JSONValue Over(string turn, string status = "completed") =>
        FakeCodex.Event("turn/completed", JSONValue.Object(("turn", JSONValue.Object(("id", turn), ("status", status)))));

    /// <summary>Codex now and then does not begin an answer for most of a minute.</summary>
    [Test] public async Task AnAnswerThatDoesNotBeginIsAskedOfAnotherModel()
    {
        // The first turn only takes the message; its late words come after it was left.
        var codex = FakeCodex.With(
            Of("turn1", FakeCodex.Event("item/started", """{"item":{"type":"userMessage","id":"u"}}""")),
            [.. Of("turn1", [.. FakeCodex.Reply(Click), Over("turn1", "interrupted")]), .. Of("turn2", [.. FakeCodex.Reply(Click), Over("turn2")])],
            Of("turn3", [.. FakeCodex.Reply("נשמר."), Over("turn3")]));
        var runner = new CodexRunner(ProviderConfig.CodexDefault, "SYSTEM", server: Server(codex)) { StuckAfter = 0.2 };
        var session = new ClaudeCodeSession(ProviderConfig.CodexDefault, [], runner, brand: "Codex");
        var early = 0;
        var turn = await session.Send(new TurnInput(userText: ["תלחץ על שמירה"]), p => { if (p is EarlyPart.Call) early++; });
        Same(turn.ToolCalls.Count, 1);
        Same(early, 1);
        Same(turn.Model, "gpt-terra");
        Same(codex.Asked("turn/interrupt").Count, 1);
        Same(codex.Asked("thread/start").Count, 1);
        // The same conversation goes on with the one that answers.
        runner.StuckAfter = 60;
        await session.Send(new TurnInput(toolResults: [.. turn.ToolCalls.Select(c => ToolResult.Text(c, "OK"))]));
        Same(codex.Asked("turn/start").Select(m => m["model"]?.StringValue ?? "-").Joined(" "), "- gpt-terra gpt-terra");
    }

    /// <summary>Thinking is a sign: whoever thinks is left alone, also when the wait
    /// ends just behind it.</summary>
    [Test] public async Task AModelThatThinksIsNotLeft()
    {
        var codex = FakeCodex.With([FakeCodex.Event("item/started", """{"item":{"type":"reasoning","id":"r"}}"""), FakeCodex.Event("slow"), .. FakeCodex.Whole("שלום")]);
        Same((await Session(Server(codex)).Send(new TurnInput(userText: ["היי"]))).Text, ["שלום"]);
        Same(codex.Asked("turn/interrupt").Count, 0);
    }

    /// <summary>An answer that has begun is not asked again: nothing is done twice.</summary>
    [Test] public async Task AnAnswerThatBeginsAtTheLastMomentIsKept()
    {
        var codex = FakeCodex.With([.. FakeCodex.Reply(Click), FakeCodex.Event("slow"), FakeCodex.End]);
        var early = 0;
        var turn = await Session(Server(codex)).Send(new TurnInput(userText: ["תלחץ"]), p => { if (p is EarlyPart.Call) early++; });
        Expect(turn.ToolCalls.Count == 1 && early == 1);
        Same(codex.Asked("turn/interrupt").Count, 0);
    }

    [Test] public async Task TroubleIsSaidPlainly()
    {
        var codex = FakeCodex.With([FakeCodex.Event("turn/completed", """{"turn":{"id":"turn1","status":"failed","error":{"message":"limit","codexErrorInfo":"usageLimitExceeded"}}}""")]);
        Same((await Thrown.By(() => Session(Server(codex)).Send(new TurnInput(userText: ["היי"]))))?.Message, BrainKey.Empty(ProviderKind.Codex).Message);
    }

    [Test] public async Task CodexExitingEndsTheWait()
    {
        var codex = FakeCodex.With([]);
        var task = Session(Server(codex)).Send(new TurnInput(userText: ["משימה"]));
        await Until(() => codex.Asked("turn/start").Count > 0);
        codex.Stop();
        Expect(await Thrown.By(() => task) is ProviderError);
    }

    [Test] public async Task AWaitingThreadIsUsedOnce()
    {
        var codex = FakeCodex.With(FakeCodex.Whole("א"));
        var server = Server(codex);
        server.Prewarm(new CodexServer.Role("SYSTEM", ""));
        await Until(() => codex.Asked("thread/start").Count > 0);
        await Task.Delay(50);
        await Session(server).Send(new TurnInput(userText: ["היי"]));
        Same(codex.Asked("thread/start").Count, 1);
    }

    [Test] public async Task TheAccountAndItsModels()
    {
        var codex = new FakeCodex();
        var server = Server(codex);
        Same(await server.Status(), BrainStatus.Ready);
        Same((await server.Models()).Select(m => m.Id), ["big", "gpt-terra"]);
        Same(await server.Resolve(CodexServer.QuickModel), "gpt-terra");
        Expect(await server.Resolve("") is null);
        // The key goes in before anything else is asked, once.
        Same(codex.Asked("account/login/start"), [JSONValue.Object(("type", "apiKey"), ("apiKey", "sk-test"))]);
        Expect(CodexServer.Arguments().Contains("cli_auth_credentials_store=\"ephemeral\""));
    }

    [Test] public async Task WithNoKeyNothingStarts()
    {
        var started = false;
        var server = new CodexServer(() => { started = true; return new FakeCodex(); }, () => null);
        Same(await server.Status(), BrainStatus.NoKey);
        Expect(await Thrown.By(() => Session(server).Send(new TurnInput(userText: ["היי"]))) is ProviderError);
        Expect(!started, "Codex was started");
    }

    /// <summary>Codex would go on trying a refused key for most of a minute.</summary>
    [Test] public async Task ARefusedKeyEndsAtOnce()
    {
        var codex = FakeCodex.With([FakeCodex.Event("error", """{"willRetry":true,"error":{"message":"Reconnecting... 2/5","codexErrorInfo":{"responseStreamDisconnected":{"httpStatusCode":401}}}}""")]);
        Same((await Thrown.By(() => Session(Server(codex)).Send(new TurnInput(userText: ["היי"]))))?.Message, BrainKey.Refused(ProviderKind.Codex).Message);
        Same(CodexRunner.Explained(JSONValue.Object(("message", "You exceeded your current quota, please check your plan"))).Message, BrainKey.Empty(ProviderKind.Codex).Message);
        Expect(!CodexRunner.BadKey(JSONValue.Parse("""{"codexErrorInfo":{"httpConnectionFailed":{"httpStatusCode":503}}}""")));
    }

    [Test] public void SettingsKeepTheChoice()
    {
        Same(JSONFileStore.Decode<ProviderConfig>(JSONFileStore.Encode(ProviderConfig.CodexDefault)), ProviderConfig.CodexDefault);
        Same(RequestTier.Quick.Choice(ProviderConfig.CodexDefault).Model, CodexServer.QuickModel);
        // No model chosen: the one that works a computer in half the time.
        Same(RequestTier.Standard.Choice(ProviderConfig.CodexDefault), new RequestTierChoice(CodexServer.QuickModel, "low", 1920));
        Same(RequestTier.Deep.Choice(ProviderConfig.CodexDefault), new RequestTierChoice(CodexServer.QuickModel, "medium", 1920));
        Same(RequestTier.Deep.Choice(ProviderConfig.CodexDefault with { Model = "big" }).Model, "big");
    }
}
