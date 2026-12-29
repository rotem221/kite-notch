using System.Text;

namespace Kitte.Tests;

internal sealed class FakeClaudeRunner : IClaudeCodeRunner
{
    public Queue<IReadOnlyList<JSONValue>> Replies { get; } = new();
    public List<JSONValue> Sent { get; } = [];

    public FakeClaudeRunner(params IReadOnlyList<JSONValue>[] replies) { foreach (var r in replies) Replies.Enqueue(r); }

    public Task<IReadOnlyList<JSONValue>> Exchange(string line, CancellationToken cancel = default)
    {
        Sent.Add(JSONValue.Parse(line));
        return Task.FromResult(Replies.TryDequeue(out var r) ? r : []);
    }

    public static IReadOnlyList<JSONValue> Reply(string text) =>
    [
        JSONValue.Parse("""{"type":"system","subtype":"init"}"""),
        JSONValue.Object(("type", "assistant"), ("message", JSONValue.Object(("model", "claude-opus-5-5"), ("content", new JSONValue[]
        {
            JSONValue.Object(("type", "thinking"), ("thinking", "")), JSONValue.Object(("type", "text"), ("text", text)),
        })))),
        JSONValue.Object(("type", "result"), ("subtype", "success"), ("is_error", false), ("result", text),
            ("usage", JSONValue.Object(("input_tokens", 10), ("output_tokens", 5)))),
    ];
}

/// <summary>(One class for all the suites of the Mac's file: the comparison goes by the file's name.)</summary>
public sealed class ClaudeCodeTests
{
    private static (string Visible, ValueList<JSONValue> List) Calls(string text)
    {
        var c = Require(ClaudeCodeSession.ExtractCalls(text) as ClaudeCodeSession.Extracted.Calls);
        return (c.Visible, c.List);
    }

    [Test] public void ParsesCallsFromJSONBlock()
    {
        var (visible, calls) = Calls("פותח את התפריט.\n```json\n{\"calls\": [{\"tool\": \"left_click\", \"coordinate\": [10, 20]}, {\"tool\": \"screenshot\"}]}\n```");
        Same(visible, "פותח את התפריט.");
        Same(calls.Count, 2);
    }

    [Test] public void BareCallsWithoutFence()
    {
        var (visible, calls) = Calls("מחפש בגוגל.\n{\"calls\": [{\"tool\": \"open_url\", \"url\": \"https://www.google.com/search?q=1\"}]}");
        Same(visible, "מחפש בגוגל.");
        Same(calls.Count, 1);
    }

    [Test] public void BareCallsWithStrayClosingFence() =>
        Same(Calls("{\"calls\": [{\"tool\": \"open_url\", \"url\": \"https://x.com\"}]}\n```").List.Count, 1);

    [Test] public void NoBlockEndsTurn() => Same(ClaudeCodeSession.ExtractCalls("Done."), new ClaudeCodeSession.Extracted.None("Done."));

    [Test] public void BadJSONIsInvalid() => Expect(ClaudeCodeSession.ExtractCalls("```json\n{calls: oops\n```") is ClaudeCodeSession.Extracted.Invalid);

    [Test] public async Task SessionTranslatesCallsAndResults()
    {
        var runner = new FakeClaudeRunner(
            FakeClaudeRunner.Reply("```json\n{\"calls\":[{\"tool\":\"left_click\",\"coordinate\":[5,6]},{\"tool\":\"update_plan\",\"steps\":[]}]}\n```"),
            FakeClaudeRunner.Reply("סיימתי."));
        var session = new ClaudeCodeSession(ProviderConfig.ClaudeCodeDefault, KitteTools.All, runner);
        var img = new ImagePayload("AAAA", "image/jpeg", 100, 50);
        var turn = await session.Send(new TurnInput(userText: ["task"], images: [img]));
        Same(turn.StopReason, StopReason.ToolUse.It);
        Same(turn.ToolCalls.Count, 2);
        Same(turn.ToolCalls[0].Name, "left_click");
        Same(turn.ToolCalls[0].Toolset, "computer");
        Same(turn.ToolCalls[0].Input["coordinate"]?.ArrayValue?.Count, 2);
        Expect(turn.ToolCalls[0].Input["tool"] is null);
        Same(turn.ToolCalls[1].Name, "update_plan");
        Expect(turn.ToolCalls[1].Toolset is null);
        Same(turn.Usage?.InputTokens, 10);
        Same(session.ImageCount, 1);

        var first = Require(runner.Sent[0]["message"]?["content"]?.ArrayValue);
        Expect(first.Any(c => c["type"]?.StringValue == "image"));

        var done = await session.Send(new TurnInput(toolResults:
        [
            new ToolResult(turn.ToolCalls[0].Id, "computer", [new ResultContent.Text("ok"), new ResultContent.Image(img)]),
            new ToolResult(turn.ToolCalls[1].Id, null, [new ResultContent.Text("bad")], isError: true),
        ]));
        Same(done.StopReason, StopReason.EndTurn.It);
        Same(done.Text, ["סיימתי."]);
        var second = Require(runner.Sent[1]["message"]?["content"]?.ArrayValue);
        var resultText = second[0]["text"]?.StringValue ?? "";
        Expect(resultText.Has("left_click: ok"));
        Expect(resultText.Has("update_plan ERROR: bad"));
        Expect(second.Any(c => c["type"]?.StringValue == "image"));
    }

    [Test] public async Task AsksAgainAfterUnreadableBlock()
    {
        var runner = new FakeClaudeRunner(FakeClaudeRunner.Reply("```json\n{oops\n```"), FakeClaudeRunner.Reply("```json\n{\"calls\":[{\"tool\":\"screenshot\"}]}\n```"));
        var session = new ClaudeCodeSession(ProviderConfig.ClaudeCodeDefault, [], runner);
        var turn = await session.Send(new TurnInput(userText: ["x"]));
        Same(turn.ToolCalls.Select(c => c.Name), ["screenshot"]);
        Same(runner.Sent.Count, 2);
        Same(turn.Usage?.InputTokens, 20);
    }

    [Test] public async Task ErrorResultThrows()
    {
        var runner = new FakeClaudeRunner([JSONValue.Parse("""{"type":"result","subtype":"success","is_error":true,"result":"Claude AI usage limit reached"}""")]);
        var session = new ClaudeCodeSession(ProviderConfig.ClaudeCodeDefault, [], runner);
        Expect(await Thrown.By(() => session.Send(new TurnInput(userText: ["x"]))) is ProviderError);
    }

    [Test] public void ArgumentsDisableClaudeCodeTools()
    {
        var args = ClaudeCodeProcess.Arguments(ProviderConfig.ClaudeCodeDefault, "S").ToList();
        var i = args.IndexOf("--tools");
        Expect(i >= 0 && args[i + 1].Length == 0);
        Expect(args.Contains("--strict-mcp-config"));
        Expect(args.Contains("--disable-slash-commands"));
        Expect(args.Contains(ProviderConfig.ClaudeCodeDefault.Model));
    }

    // MARK: Wait and resume

    [Test] public void WaitPauses()
    {
        Expect(VoiceCommands.IsWait("רגע, חכה"));
        Expect(VoiceCommands.IsWait("לא רגע"));
        Expect(VoiceCommands.IsWait("wait"));
        Expect(!VoiceCommands.IsWait("רגע, תפתח לי במקום זה את הספארי"));
    }

    [Test] public void ResumeGoesOn()
    {
        Expect(VoiceCommands.IsResume("תמשיך"));
        Expect(VoiceCommands.IsResume("אוקיי המשך"));
        Expect(!VoiceCommands.IsResume("תפתח את המחשבון"));
    }

    // MARK: Going on after an answer

    [Test] public void ContinueAfterTaskIsForKitte()
    {
        var c = new AddressContext(afterTask: true);
        foreach (var t in new[] { "תמשיך", "אוקיי תמשיך הלאה", "continue" }) Same(Addressee.Decide(t, c), new AddressVerdict.Addressed(t));
    }

    [Test] public void RoomTalkStillIgnored()
    {
        Expect(Addressee.Decide("סידור של הארון שלה בצורה נכונה", new AddressContext(afterTask: true)) is not AddressVerdict.Addressed, "room talk taken as a request");
        Expect(Addressee.Decide("תמשיך", new AddressContext()) is not AddressVerdict.Addressed, "continue with no task taken");
    }

    // MARK: Faster answers

    [Test] public void AnchorLineIsSplitOff()
    {
        var (r, text) = AgentLoop.SplitAnchor("@100,200,300,260\n# 492");
        Same(r, new CGRect(100, 200, 200, 60));
        Same(text, "# 492");
        var (none, same) = AgentLoop.SplitAnchor("# 492");
        Expect(none is null && same == "# 492");
    }

    // MARK: A request inside talk in the room

    private static readonly AddressContext InTheRoom = new(engaged: true, appNames: ["calculator", "מחשבון"]);

    [Test] public void RequestAtTheEndOfLongTalkIsFound()
    {
        var talk = "ואז הוא אמר שהם יגיעו מחר בבוקר אבל לא ידע בדיוק באיזו שעה כי הרכבת מתעכבת. בכל מקרה נראה מה יהיה. תפתח את המחשבון ותחשב שבע כפול שש.";
        var found = Require(Addressee.DecideWithTail(talk, InTheRoom) as AddressVerdict.Addressed);
        Expect(found.Value.Has("המחשבון"));
        Expect(!found.Value.Has("הרכבת"));
    }

    [Test] public void PlainLongTalkStaysIgnored()
    {
        var talk = "ואז הוא אמר שהם יגיעו מחר בבוקר אבל לא ידע בדיוק באיזו שעה כי הרכבת מתעכבת. בכל מקרה נראה מה יהיה אחר כך כשנדבר שוב.";
        Expect(Addressee.DecideWithTail(talk, InTheRoom) is not AddressVerdict.Addressed, "room talk taken as a request");
    }

    // MARK: No markup on the screen

    [Test] public void ToolMarkupIsNotShown()
    {
        var (visible, calls) = Calls("<invoke name=\"computer\">\n</invoke>\n</invoke>\n```json\n{\"calls\": [{\"tool\": \"screenshot\"}]}\n```");
        Same(visible, "");
        Same(calls.Count, 1);
    }

    [Test] public void PlainWordsStay()
    {
        Same(ClaudeCodeSession.StripMarkup("מגדיל את המילה"), "מגדיל את המילה");
        Same(ClaudeCodeSession.StripMarkup("<invoke name=\"x\">\nסיימתי"), "סיימתי");
    }

    /// <summary>"Write hello, big, on the screen": the quick brain wrote the call as
    /// markup, nothing was shown but a small empty block (the fence left over).</summary>
    [Test] public void CallsWrittenAsMarkupAreCalls()
    {
        static ClaudeCodeSession.Extracted Read(string t) => ClaudeCodeSession.ExtractCalls(t, KitteTools.All);
        static void Reads(string t, string visible, string calls)
        {
            var c = Require(Read(t) as ClaudeCodeSession.Extracted.Calls);
            Same(c.Visible, visible);
            Same(JSONValue.Object(("calls", c.List.ToList())), JSONValue.Parse(calls));
        }
        Reads("\n<invoke name=\"show_card\">\n<parameter name=\"text\">שלום</parameter>\n<parameter name=\"font_size\">120</parameter>\n</invoke>\n```",
            "", """{"calls":[{"tool":"show_card","text":"שלום","font_size":120}]}""");
        // Numbers and points are numbers; what is typed stays words.
        Reads("רגע.\n```xml\n<invoke name=\"left_click\">\n<parameter name=\"coordinate\">[640, 412]</parameter>\n</invoke>\n<invoke name=\"type\">\n<parameter name=\"text\">12</parameter>\n</invoke>\n```",
            "רגע.", """{"calls":[{"tool":"left_click","coordinate":[640,412]},{"tool":"type","text":"12"}]}""");
        // Cut in the middle, or a tool there is not: asked for again.
        Expect(Read("<invoke name=\"wait\">\n<parameter name=\"duration\">2") is ClaudeCodeSession.Extracted.Invalid);
        Expect(Read("<invoke name=\"bash\">\n<parameter name=\"command\">ls</parameter>\n</invoke>") is ClaudeCodeSession.Extracted.Invalid);
        // One told about earlier in the answer is not done with the last.
        Reads("Written so:\n<invoke name=\"key\">\n<parameter name=\"text\">cmd+q</parameter>\n</invoke>\nThat one closes. Now I look.\n<invoke name=\"screenshot\">\n</invoke>",
            "Written so:\nThat one closes. Now I look.", """{"calls":[{"tool":"screenshot"}]}""");
        // Told about in an answer: words.
        Expect(Read("כותבים <invoke name=\"wait\"></invoke> ואז ממשיכים לשורה הבאה.") is ClaudeCodeSession.Extracted.None);
        Same(ClaudeCodeSession.StripMarkup("<invoke name=\"x\">\n</invoke>\n```"), "");
    }

    // MARK: Hebrew status lines

    [Test] public void LatinInitialBecomesHebrew()
    {
        Same(ClaudeCodeSession.FixLatinInitials("Kותב בסוף השורה"), "כותב בסוף השורה");
        Same(ClaudeCodeSession.FixLatinInitials("Lחוץ שוב"), "לחוץ שוב");
    }

    [Test] public void RealWordsStay()
    {
        Same(ClaudeCodeSession.FixLatinInitials("פותח את Chrome ואת Outlook"), "פותח את Chrome ואת Outlook");
        Same(ClaudeCodeSession.FixLatinInitials("A+ ו-A−"), "A+ ו-A−");
    }

    // MARK: Listening and looking

    [Test] public void StopListeningIsNotAStop()
    {
        Expect(VoiceCommands.IsStopListening("תפסיק להקשיב"));
        Expect(VoiceCommands.IsStopListening("לא, תפסיק להקשיב לי"));
        Expect(!VoiceCommands.IsStop("תפסיק להקשיב"));
        Expect(VoiceCommands.IsStop("תפסיק"));
    }

    [Test] public void StopLooking()
    {
        Expect(VoiceCommands.IsStopLooking("תפסיק להסתכל"));
        Expect(VoiceCommands.IsStopLooking("אל תסתכל רגע"));
        Expect(!VoiceCommands.IsStop("תפסיק להסתכל"));
        Expect(VoiceCommands.IsLookAgain("אפשר להסתכל"));
        Expect(!VoiceCommands.IsStopLooking("אפשר להסתכל"));
    }

    // MARK: Lines from a pipe

    [Test] public void SplitsAcrossChunks()
    {
        var b = new LineBuffer();
        Same(b.Append("{\"a\":1}\n{\"b\""u8), ["{\"a\":1}"]);
        Same(b.Append(":2}\nשלום\n"u8), ["{\"b\":2}", "שלום"]);
        Same(b.Append("tail"u8).Count, 0);
        Same(b.Flush(), "tail");
        Expect(b.Flush() is null);
        // A letter cut in the middle.
        var word = Encoding.UTF8.GetBytes("ש\n");
        Same(b.Append(word.AsSpan(0, 1)).Count, 0);
        Same(b.Append(word.AsSpan(1)), ["ש"]);
    }

    // MARK: Notes on the way

    [Test] public void StalledLines()
    {
        Expect(AgentLoop.IsProgressNote("אני מסתכל על סרגל הלשוניות."));
        Expect(AgentLoop.IsProgressNote("בודק את הדף…"));
        Expect(AgentLoop.IsProgressNote("Let me check the tabs"));
    }

    [Test] public void AnswersAreNotStalls()
    {
        Expect(!AgentLoop.IsProgressNote("סיימתי"));
        Expect(!AgentLoop.IsProgressNote("הסופר פותח ב-8:00"));
        Expect(!AgentLoop.IsProgressNote("עכשיו בירושלים מעונן, 13 מעלות"));
        Expect(!AgentLoop.IsProgressNote("הלשונית נסגרה"));
    }

    // MARK: Old sessions

    [Test] public void FolderNameMatchesClaudeCode()
    {
        Same(ClaudeCodeProcess.ProjectFolderName(@"C:\Users\me\AppData\Local\Kite\claude-code"), "C--Users-me-AppData-Local-Kite-claude-code");
        Same(ClaudeCodeProcess.ProjectFolderName(@"C:\Users\me\AppData\Local\Kite\claude-code\"), "C--Users-me-AppData-Local-Kite-claude-code");
        Same(ClaudeCodeProcess.ProjectFolderName(@"D:\עבודה 1"), "D--------1");
        if (!OperatingSystem.IsWindows())
            Same(ClaudeCodeProcess.ProjectFolderName("/Users/me/Library/Application Support/Kite/claude-code"), "-Users-me-Library-Application-Support-Kite-claude-code");
    }

    [Test] public void OnlyOldSessionsOfKitteGo()
    {
        var keys = new MemoryKeys();
        keys.Write("made-up", ProviderKind.ClaudeCode.RawValue());
        BrainKey.Use(keys);
        var folder = FakeBrain.NewFolder();
        var projects = Path.Combine(ClaudeCodeProcess.Home, "projects", ClaudeCodeProcess.ProjectFolderName(folder));
        try
        {
            Directory.CreateDirectory(projects);
            string Make(string name, double hours)
            {
                var file = Path.Combine(projects, name);
                File.WriteAllText(file, "x");
                File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddHours(-hours));
                return file;
            }
            var old = Make(Guid.NewGuid() + ".jsonl", 30);
            var recent = Make(Guid.NewGuid() + ".jsonl", 2);
            var other = Make("notes.txt", 30);
            Same(ClaudeCodeProcess.RemoveOldSessions(folder, since: DateTime.UtcNow.AddHours(-20)), 0);
            Same(ClaudeCodeProcess.RemoveOldSessions(folder, since: DateTime.MinValue), 1);
            Expect(!File.Exists(old) && File.Exists(recent) && File.Exists(other));
            Same(ClaudeCodeProcess.RemoveOldSessions(Path.Combine(folder, "none"), since: DateTime.MinValue), 0);
        }
        finally { BrainKey.Use(new MemoryKeys()); FakeBrain.Drop(projects); FakeBrain.Drop(folder); }
    }
}

internal static class Thrown
{
    /// <summary>What the work threw; null when it did not.</summary>
    public static async Task<Exception?> By(Func<Task> work)
    {
        try { await work(); return null; }
        catch (Exception e) { return e; }
    }
}
