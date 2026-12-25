namespace Kitte.Tests;

/// <summary>Talks to the real Claude Code (uses your API key, so it costs money), so only on request:
/// KITTE_LIVE=1 KITTE_LIVE_MODEL=claude-opus-5-5 dotnet run --project Windows/Tests -- LiveBrain</summary>
[Live]
public sealed class LiveBrainTests
{
    private static double Since(DateTime start) => (DateTime.UtcNow - start).TotalSeconds;

    private static ClaudeCodeProcess Process(string folder) => new(Require(ClaudeCodeProcess.FindExecutable()),
    ClaudeCodeProcess.Bare([
        "-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose",
        "--tools", "", "--strict-mcp-config", "--setting-sources", "", "--disable-slash-commands",
        "--no-session-persistence",
        "--system-prompt", "Answer with the number only.", "--model", Environment.GetEnvironmentVariable("KITTE_LIVE_MODEL") ?? "claude-opus-5-5", "--effort", "low",
    ]), folder);

    private static async Task<string> Ask(ClaudeCodeProcess p, string text)
    {
        var start = DateTime.UtcNow;
        var events = await p.Exchange(ClaudeCodeSession.TextLine(text));
        var reply = events[^1]["result"]?.StringValue ?? "";
        Console.WriteLine($"LIVE {Since(start).Plain("0.0")}s {text} -> {reply}");
        return reply;
    }

    [Test] public async Task EightTurnsKeepTheConversation()
    {
        var folder = FakeBrain.NewFolder();
        var p = Process(folder);
        try
        {
            Expect((await Ask(p, "Remember 40. What is it?")).Has("40"));
            for (var i = 1; i <= 7; i++) Expect((await Ask(p, "Add 5 to the last number.")).Has((40 + i * 5).Plain()));
        }
        finally { p.Stop(); FakeBrain.Drop(folder); }
    }

    /// <summary>How much sooner the first action arrives than the end of the reply, with
    /// the real brain (touches no screen).</summary>
    [Test] public async Task ActionsArriveBeforeTheReplyEnds()
    {
        var config = ProviderConfig.ClaudeCodeDefault with { Effort = "low" };
        var folder = Path.Combine(Path.GetTempPath(), "kite-live-early");
        var session = Require(SessionFactory.Make(config, "You control a Windows PC through a computer tool. Reply in Hebrew.", KitteTools.All, folder) as IEarlyModelSession);
        var input = new TurnInput(userText: ["The screen (1920x1080) shows a form: name field at 600,300, email field at 600,380, city field at 600,460, Send button at 600,560. Fill in name Dana, email dana@example.com, city Haifa. Do not press Send. Send all the actions in one block."]);
        string[] names = ["Yossi", "Noa", "Avi", "Dana"], cities = ["Eilat", "Yavne", "Acre", "Haifa"];
        for (var turn = 1; turn <= 4; turn++)
        {
            var start = DateTime.UtcNow;
            double? first = null;
            var count = 0;
            var reply = await session.Send(input, part => { if (part is EarlyPart.Call) { count++; first ??= Since(start); } });
            var end = Since(start);
            Console.WriteLine($"LIVE turn {turn.Plain()}: first action {(first ?? -1).Plain("0.00")} s, end {end.Plain("0.00")} s, early {count.Plain()} of {reply.ToolCalls.Count.Plain()} {(count == 0 ? reply.Text.Joined(" ") : "")}");
            Expect(count == reply.ToolCalls.Count && count > 0);
            Expect((first ?? end) < end);
            input = new TurnInput(toolResults: [.. reply.ToolCalls.Select(c => ToolResult.Text(c, "OK"))],
                userText: [$"Now do the same again with the name {names[turn - 1]} and the city {cities[turn - 1]} (select the old text in each field first)."]);
        }
        (session as IDisposable)?.Dispose();
    }
}
