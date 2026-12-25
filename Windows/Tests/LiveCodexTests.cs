using System.Text.RegularExpressions;

namespace Kitte.Tests;

/// <summary>Talks to the real Codex on this PC (uses an OpenAI API key, touches no
/// screen), so only on request: KITTE_LIVE=1 dotnet run --project Windows/Tests -- LiveCodex</summary>
[Live]
public sealed class LiveCodexTests
{
    private static double Since(DateTime start) => (DateTime.UtcNow - start).TotalSeconds;
    private static string Told(ToolCall c) => $"{c.Name} {c.Input.EncodedString()}";

    private static IEarlyModelSession Session(RequestTier tier)
    {
        var config = ProviderConfig.CodexDefault;
        var choice = tier.Choice(config);
        var system = SystemPrompt.Build(contextNotes: [], displays: [], activeIndex: 0);
        return (IEarlyModelSession)SessionFactory.Make(config with { Model = choice.Model, Effort = choice.Effort }, system, KitteTools.All);
    }

    [Test] public async Task SeesPressesAndEnds()
    {
        foreach (var tier in new[] { RequestTier.Quick, RequestTier.Standard, RequestTier.Deep })
        {
            var button = new CGRect(1043, 742, 90, 30);
            var (w, h) = tier == RequestTier.Quick ? (1440, 900) : (1920, 1200);
            var session = Session(tier);
            var start = DateTime.UtcNow;
            double? first = null;
            var turn = await session.Send(new TurnInput(userText: ["תלחץ על שמירה"], images: [DrawnWindow.Of(w, h, button)]), _ => first ??= Since(start));
            Console.WriteLine($"LIVE {tier} {turn.Model ?? "?"} first {(first ?? -1).Plain("0.0")} all {Since(start).Plain("0.0")} {turn.Text.Joined(" ")} {turn.ToolCalls.Select(Told).Joined("; ")} in {(turn.Usage?.InputTokens ?? 0).Plain()}+{(turn.Usage?.CacheReadTokens ?? 0).Plain()}");
            var click = Require(turn.ToolCalls.FirstOrDefault(c => c.Name == "left_click"));
            var at = Require(click.Input["coordinate"]?.PointValue);
            Expect(button.Contains(new CGPoint(at.Item1, at.Item2)), tier.ToString());
            var again = DateTime.UtcNow;
            turn = await session.Send(new TurnInput(toolResults: [.. turn.ToolCalls.Select(c => ToolResult.Text(c, "OK. The window closed: the file is saved."))]));
            Console.WriteLine($"LIVE {tier} then {Since(again).Plain("0.0")} {turn.Text.Joined(" ")} {turn.ToolCalls.Select(c => c.Name).Joined(", ")}");
            Expect(turn.ToolCalls.All(c => c.Name is "screenshot" or "zoom" or "wait"), tier.ToString());
        }
    }

    /// <summary>A request that comes in parts while the user talks: it starts on the
    /// first words, takes the rest, and writes nothing before its actions.
    /// <c>old</c>: as it was when the brain wrote a note before each step.</summary>
    [Test] public async Task ARequestInParts()
    {
        foreach (var old in new[] { true, false })
        {
            IEarlyModelSession session;
            (SystemPrompt.StepNotes, SystemPrompt.SparseWaits) = (old, !old);
            try { session = Session(RequestTier.Standard); }
            finally { (SystemPrompt.StepNotes, SystemPrompt.SparseWaits) = (false, true); }
            var times = new List<double>();
            var words = 0;
            var did = new List<string>();
            async Task<ModelTurn> Tell(TurnInput input)
            {
                var t = DateTime.UtcNow;
                var turn = await session.Send(input);
                times.Add(Since(t));
                if (turn.ToolCalls.Count > 0) words += turn.Text.Joined(" ").Words().Length;
                did.AddRange(turn.ToolCalls.Select(Told));
                return turn;
            }
            static ToolResult[] All(ModelTurn turn, string text) => [.. turn.ToolCalls.Select(c => ToolResult.Text(c, text))];
            var window = DrawnWindow.Of(1920, 1200, new CGRect(1043, 742, 90, 30));
            var turn = await Tell(new TurnInput(userText: [SpeechIntent.EarlyTask("תפתח לי את המחשבון")], images: [window]));
            Expect(did.Joined().Lower().Has("calculator") || did.Joined().Has("מחשבון"));
            turn = await Tell(new TurnInput(All(turn, "OK. Calculator is open and in front."), [SpeechIntent.StillSpeaking("תפתח לי את המחשבון ותחשב כמה זה 12")]));
            turn = await Tell(new TurnInput(All(turn, "OK"), [SpeechIntent.Finished("תפתח לי את המחשבון ותחשב כמה זה 12 ועוד 30")]));
            Console.WriteLine($"CODEX {(old ? "before" : "now")} rounds {times.Select(t => t.Plain("0.0")).Joined(", ")} words before actions {words.Plain()} | {did.Joined("; ").First(420)} | {turn.Text.Joined(" ")}");
            // Typed at once or key by key: 12+30 in the end.
            var typed = string.Concat(did.Where(d => d.Starts("key") || d.Starts("type")).Joined().Where(char.IsAsciiDigit));
            Expect(typed.Has("1230") || turn.Text.Joined().Has("42"));
            if (!old) Same(words, 0);
        }
    }

    [Test] public async Task SearchesTheWeb()
    {
        var config = ProviderConfig.CodexDefault;
        config = config with { Model = config.QuickModel, Effort = "low" };
        var start = DateTime.UtcNow;
        var answer = await TextModel.Complete(config, WebResearch.System, "מה הגרסה היציבה האחרונה של Swift לפי swift.org?", webTools: true, timeout: 90);
        Console.WriteLine($"LIVE web {Since(start).Plain("0.0")} {answer?.First(300) ?? "nil"}");
        Expect(answer is not null && Regex.IsMatch(answer, @"\d+\.\d+", RegexOptions.CultureInvariant));
    }
}
