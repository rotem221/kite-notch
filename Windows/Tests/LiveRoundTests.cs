namespace Kitte.Tests;

/// <summary>Where the time of one round of a long task goes, with the real brain on
/// drawn, made-up screens (KITTE_ROUNDS=1). Nothing on the real screen is read
/// or clicked. KITTE_ARMS: "model/effort/edge", comma separated.</summary>
[Live("KITTE_ROUNDS")]
public sealed class LiveRoundTests
{
    private static string? Env(string name) => Environment.GetEnvironmentVariable(name);
    private static readonly string[] names = ["tomato", "cucumber", "carrot", "pepper", "onion", "potato", "lettuce", "radish"];
    private static readonly string folder = Path.Combine(Path.GetTempPath(), "kite-live-round");
    private static readonly DisplayInfo display = new(1, "Main", new CGRect(0, 0, 1440, 935), scaleFactor: 2, isMain: true);
    private static ClaudeCodeProcess Claude(ProviderConfig c, string system) => new(Require(ClaudeCodeProcess.FindExecutable()), ClaudeCodeProcess.Arguments(c, system), folder);

    /// <summary>A plain file window with <paramref name="done"/> rows ticked, drawn at the given width.</summary>
    private static ImagePayload Screen(int edge, int done)
    {
        var k = edge / 1440.0;
        var on = new Canvas(edge, edge * 935 / 1440);
        on.Fill(new CGRect(0, 0, 1440 * k, 936 * k), 0x4D7399);
        on.Fill(new CGRect(200 * k, 75 * k, 1000 * k, 780 * k), 0xFFFFFF);
        void Text(string s, double x, double top, double size = 16) => on.Text(s, x * k, top * k, size * k);
        Text("Garden plan: open each row, set its amount to 12, press Save", 230, 100, 20);
        for (var i = 0; i < names.Length; i++)
        {
            Text($"{i + 1}.  {names[i]}", 240, 170 + i * 70);
            Text(i < done ? "Amount: 12   saved" : "Amount: 0", 520, 170 + i * 70);
            Text("[ Edit ]", 900, 170 + i * 70);
        }
        return on.Image();
    }

    private static string Controls(int edge, int done)
    {
        var k = edge / 1440.0;
        return "Screen elements (Garden, window \"Garden plan\"): " + names.Select((n, i) =>
            $"[row {i + 1} {n}, amount {(i < done ? "12, saved" : "0")} ({(int)(300 * k)},{(int)((180 + i * 70) * k)})] [Edit {n} ({(int)(925 * k)},{(int)((180 + i * 70) * k)})]").Joined(" ") + "\nApp in front (receives keys and typing): Garden";
    }

    /// <summary>"OK" to every step, and with the last one what is on the screen now.</summary>
    private static List<ToolResult> Answers(ModelTurn turn, IEnumerable<ResultContent> now)
    {
        List<ToolResult> results = [.. turn.ToolCalls.Select(c => new ToolResult(c.Id, c.Toolset, [new ResultContent.Text("OK")]))];
        results[^1] = results[^1] with { Content = [.. results[^1].Content, .. now] };
        return results;
    }

    [Test] public async Task WhereARoundGoes()
    {
        if (Env("KITTE_TASK") is not null) return;
        var arms = (Env("KITTE_ARMS") ?? "claude-opus-5-6/medium/1920,claude-opus-5-6/low/1920,claude-opus-5-6/low/1440,claude-sonnet-5-6/low/1920").Split(',').Select(a => a.Split('/')).ToList();
        for (var pass = 1; pass <= (Env("KITTE_PASSES")?.Whole() ?? 2); pass++)
            foreach (var arm in pass % 2 == 1 ? arms : Enumerable.Reverse(arms))
            {
                var edge = arm[2].Whole()!.Value;
                var system = SystemPrompt.Build(contextNotes: [], displays: [display], activeIndex: 0) + ClaudeCodeSession.ProtocolPrompt(KitteTools.All);
                var c = ProviderConfig.ClaudeCodeDefault with { Model = arm[0], Effort = arm[1] };
                var runner = new Stopwatch(Claude(c, system));
                using var s = new ClaudeCodeSession(c, KitteTools.All, runner);
                const string ask = "תעבור על כל השורות ברשימה: בכל שורה תלחץ Edit, תשנה את הכמות ל-12, תשמור, ותבדוק שנשמר לפני השורה הבאה.";
                var input = new TurnInput(userText: [ask + SpeechIntent.LanguageHint(ask), Controls(edge, 0)], images: [Screen(edge, 0)]);
                for (var round = 0; round < 6; round++)
                {
                    var turn = await s.Send(input, _ => { });
                    var r = runner.Last;
                    Console.WriteLine($"ROUND {arm.Joined("/")} pass {pass} #{round} server {r.Message.Plain("0.00")} thinkStart {r.Thinking.Plain("0.00")} text {r.Text.Plain("0.00")} call {r.Call.Plain("0.00")} stop {r.Stop.Plain("0.00")} result {r.Result.Plain("0.00")} "
                        + $"| calls {turn.ToolCalls.Count} in {turn.Usage?.InputTokens ?? 0} cached {turn.Usage?.CacheReadTokens ?? 0} out {turn.Usage?.OutputTokens ?? 0}");
                    if (turn.ToolCalls.IsEmpty) break;
                    var next = Math.Min(round + 1, names.Length);
                    input = new TurnInput(toolResults: Answers(turn, [new ResultContent.Image(Screen(edge, next)), new ResultContent.Text(Controls(edge, next))]));
                }
            }
    }

    /// <summary>A whole task in a made-up app, with and without the steps by name.
    /// KITTE_TASK: amounts or pictures. KITTE_NAMED: 1 or 0.</summary>
    [Test] public async Task WholeTask()
    {
        if (Env("KITTE_TASK") is not { } task) return;
        var named = Env("KITTE_NAMED") != "0";
        SystemPrompt.NamedSteps = named;
        try
        {
            IReadOnlyList<CustomToolSpec> tools = named ? KitteTools.All : [.. KitteTools.All.Where(t => t.Name is not (KitteTools.Press or KitteTools.Expect))];
            var ask = task == "amounts" ? "תעבור על כל השורות ברשימה ותשנה בכל אחת את הכמות ל-12 ותשמור" : "תעבור על כל השקופיות ובכל אחת תמרכז את התמונה לגובה דרך התפריט Arrange";
            var system = SystemPrompt.Build(contextNotes: [], displays: [PretendApp.Display], activeIndex: 0);
            var c = ProviderConfig.ClaudeCodeDefault with { Model = Env("KITTE_MODELS") ?? "claude-opus-5-6", Effort = Env("KITTE_EFFORT") ?? "medium" };
            var runner = new Stopwatch(Claude(c, system + ClaudeCodeSession.ProtocolPrompt(tools)));
            var app = new PretendApp(task == "amounts" ? PretendApp.Kind.Amounts : PretendApp.Kind.Pictures);
            IModelSession brain = new ClaudeCodeSession(c, tools, runner);
            if (Env("KITTE_LIVE_KIND") == "codex")
            {
                c = ProviderConfig.CodexDefault;
                brain = SessionFactory.Make(c, system, tools, Path.Combine(folder, "codex"));
            }
            using var ends = brain as IDisposable;
            var loop = new AgentLoop(brain, app, app, app, new SafetyPolicy(), new AgentOptions()) { Elements = app };
            var t = DateTime.UtcNow;
            var end = await loop.Run(ask);
            Console.WriteLine($"TASK {task} {(named ? "named " : "before")} {c.Model} {c.Effort} all {(DateTime.UtcNow - t).TotalSeconds.Plain("0.0")}s brain {runner.Total.Plain("0.0")}s rounds {runner.Rounds} looks {app.Captures} clicks {app.Clicks} " + $"done {app.Done} errors [{app.Errors.Joined(", ")}] | {end}".First(160));
            if (Env("KITTE_SHOW") == "1") foreach (var l in runner.Replies) Console.WriteLine("  > " + l.With("\n", " ").First(1500));
            Expect(app.Done);
            runner.Close();
        }
        finally { SystemPrompt.NamedSteps = true; }
    }

    /// <summary>Amounts that show only in the first picture, copied one by one while
    /// the conversation passes the point where it is renewed. KITTE_COPY=1.</summary>
    [Test] public async Task WhatWasReadEarlyIsStillKnown()
    {
        if (Env("KITTE_COPY") != "1") return;
        string[] items = ["tomato", "cucumber", "carrot", "pepper", "onion", "potato", "lettuce", "radish", "beet", "leek", "corn", "pumpkin", "garlic", "celery", "fennel", "turnip"];
        var amounts = items.Select(_ => Random.Shared.Next(1000, 10000).Plain()).ToList();
        static ImagePayload Page(string title, IEnumerable<string> lines)
        {
            var on = new Canvas(1920, 1246);
            foreach (var (i, l) in lines.Prepend(title).Index()) on.Text(l, 200, 70 + i * 62, 30);
            return on.Image();
        }
        var system = SystemPrompt.Build(contextNotes: [], displays: [display], activeIndex: 0) + ClaudeCodeSession.ProtocolPrompt(KitteTools.All);
        var c = ProviderConfig.ClaudeCodeDefault with { Model = "claude-opus-5-6", Effort = "medium" };
        var runner = new Stopwatch(Claude(c, system));
        using var s = new ClaudeCodeSession(c, KitteTools.All, runner);
        ImagePayload Form(int i) => i < items.Length
            ? Page("Stock form", ["", $"Item: {items[i]}", "", "Amount: [ the field has the focus ]", "", "Type the amount and press Enter. The next item then shows by itself.", "(The list is closed and cannot be opened again.)"])
            : Page("Stock form", ["", "All items are saved. Nothing is left to do."]);
        List<string> typed = [];
        var input = new TurnInput(userText: ["בתמונה הזאת יש רשימה עם כמויות. היא תיסגר מיד. תעתיק את כל הכמויות לטופס Stock form שייפתח אחריה, פריט אחרי פריט."], images: [Page("List of amounts", items.Zip(amounts, (n, a) => $"{n}: {a}"))]);
        for (var round = 1; round <= 40; round++)
        {
            var turn = await s.Send(input, _ => { });
            Console.WriteLine($"COPY round {round} {runner.Last.Result.Plain("0.0")} s calls {turn.ToolCalls.Select(t => t.Name).Joined(",")} in {turn.Usage?.InputTokens ?? 0} cached {turn.Usage?.CacheReadTokens ?? 0}");
            foreach (var n in turn.ToolCalls.Where(t => t.Name == KitteTools.Notes)) Console.WriteLine("NOTES " + (n.Input["text"]?.StringValue ?? ""));
            if (turn.ToolCalls.IsEmpty) break;
            // One amount for each look: the form moves on only then.
            if (turn.ToolCalls.FirstOrDefault(t => t.Name == "type")?.Input["text"]?.StringValue is { } text) typed.Add(text.Trim());
            // Several pictures a round, as in a real task with zooms.
            input = new TurnInput(toolResults: Answers(turn, [.. Enumerable.Range(0, 5).Select(_ => new ResultContent.Image(Form(typed.Count))), new ResultContent.Text("The form now shows the next item. (One item is entered for each look.)")]));
        }
        Console.WriteLine($"COPY right {typed.Zip(amounts).Count(p => p.First == p.Second)} of {items.Length}, typed {typed.Count}");
        Same(typed, amounts);
    }

    private struct Times() { public double Message = -1, Thinking = -1, Text = -1, Call = -1, Stop = -1, Result = -1; }

    /// <summary>Passes everything on, and notes when each part of a reply came.</summary>
    private sealed class Stopwatch(ClaudeCodeProcess inner) : IClaudeCodeRunner
    {
        public Times Last = new();
        public double Total;
        public int Rounds;
        public List<string> Replies = [];
        public void Use(string model, string effort) => inner.Use(model, effort);
        public bool KeepsPictures => inner.KeepsPictures;
        public void GetReadyToRenew() => inner.GetReadyToRenew();
        public bool Renew() { Console.WriteLine($"RENEW before round {Rounds + 1}"); return inner.Renew(); }
        public void CarryOn(Func<string?> from) => inner.CarryOn(from);
        public void Close() => inner.Close();
        public Task<IReadOnlyList<JSONValue>> Exchange(string line, CancellationToken cancel = default) => Exchange(line, _ => { }, cancel);
        public async Task<IReadOnlyList<JSONValue>> Exchange(string line, Action<JSONValue> onEvent, CancellationToken cancel = default)
        {
            var t = DateTime.UtcNow;
            var x = new Times();
            var written = "";
            double Now() => (DateTime.UtcNow - t).TotalSeconds;
            var events = await inner.Exchange(line, e =>
            {
                onEvent(e);
                if (e["type"]?.StringValue == "result") x.Result = Now();
                if (e["event"] is not { } s) return;
                switch (s["type"]?.StringValue)
                {
                    case "message_start": if (x.Message < 0) x.Message = Now(); break;
                    case "content_block_start":
                        if (x.Thinking < 0 && s["content_block"]?["type"]?.StringValue == "thinking") x.Thinking = Now();
                        break;
                    case "content_block_delta":
                        if (s["delta"]?["text"]?.StringValue is not { } piece) return;
                        if (x.Text < 0) x.Text = Now();
                        written += piece;
                        if (x.Call < 0 && written.Has("\"tool\"") && written.Has("}")) x.Call = Now();
                        break;
                    case "message_stop": x.Stop = Now(); break;
                }
            }, cancel);
            Last = x;
            Total += x.Result;
            Rounds++;
            Replies.Add(written);
            return events;
        }
    }
}
