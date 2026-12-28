namespace Kitte.Tests;

/// <summary>Short requests to Kitte after it worked along with a talk, in the same
/// conversation: none may be met with silence (KITTE_AFTER=1). Made-up words,
/// a pretend board, nothing on the real screen.</summary>
[Live("KITTE_AFTER")]
public sealed class LiveAfterTalkTests
{
    private static readonly string[][] sets =
    [
        ["תכתוב כותרת למעלה", "תקשיב לי שוב", "תמחק את הכול", "אתה איתי עכשיו"],
        ["אני ממשיך להסביר עכשיו", "תצייר בית קטן", "בוא נתחיל מחדש", "מה כתוב כאן"],
        ["תמשיך להקשיב ולצייר", "תוסיף עיגול ליד", "תראה מה עשית", "תעשה את זה"],
    ];

    private static (AgentLoop Loop, PretendBoard Board, IDisposable? Ends) Make(string name)
    {
        var c = ProviderConfig.ClaudeCodeDefault;
        var choice = RequestTier.Standard.Choice(c);
        var board = new PretendBoard { Name = name };
        var session = SessionFactory.Make(c with { Model = choice.Model, Effort = choice.Effort }, SystemPrompt.Build(contextNotes: [], displays: [PretendBoard.Display], activeIndex: 0), KitteTools.All,
                                          Path.Combine(Path.GetTempPath(), $"kite-live-{name}"));
        return (new AgentLoop(session, board, board, board, new SafetyPolicy()) { Elements = board }, board, session as IDisposable);
    }

    [Test] public Task NothingIsMetWithSilence() => Task.WhenAll(sets.Select((asks, i) => Run(i, asks)));

    /// <summary>Words that reached the brain and were for someone else still end with
    /// nothing done and nothing said, also when it is asked once more.</summary>
    [Test] public Task OthersAreLeftAlone() =>
        Task.WhenAll(new[] { "דני בוא הנה רגע", "אמא אני כבר בא", "תביא לי בבקשה את המלח", "קלוד תבדוק את הקוד שוב", "רגע אני בטלפון נדבר אחר כך", "תגיד לה שאני מאחר" }.Select(async (t, i) =>
        {
            var (loop, board, ends) = Make($"others-{i}");
            using var _ = ends;
            var began = DateTime.UtcNow;
            var outcome = await loop.Run(t);
            Console.WriteLine($"OTHERS {t} -> {board.Acts} steps in {(DateTime.UtcNow - began).TotalSeconds.Plain("0.0")} s, {outcome}");
            Expect(board.Acts == 0, t);
        }));

    private static async Task<AgentOutcome> Within(double seconds, AgentLoop loop, Task<AgentOutcome> run)
    {
        if (await Task.WhenAny(run, MainActor.Sleep(seconds)) != run) loop.Stop();
        return await run;
    }

    private static async Task Run(int number, string[] asks)
    {
        var (loop, board, ends) = Make($"after-{number}");
        using var _ = ends;
        const string ask = "קייט, תצייר על הלוח את מה שאני מסביר לצופים תוך כדי שאני מדבר";
        var talk = MainActor.Start(() => loop.Run(ask + SpeechIntent.LanguageHint(ask)));
        await MainActor.Sleep(2.5);
        foreach (var s in new[] { "אז בואו נדבר על איך עובד דואר כותבים מכתב", "שניה הטלפון היי אמא כן אני באמצע תקני חלב", "קלוד תבדוק את הקוד ותוסיף טבלה", "וואלה זה עובד ממש יפה", "קייט סיימתי" })
        {
            var so = "";
            foreach (var w in s.Words()) { await MainActor.Sleep(0.18); so += (so.Length == 0 ? "" : " ") + w; loop.Hear(so); }
            loop.Heard(s);
            await MainActor.Sleep(0.9);
        }
        await Within(20, loop, talk);
        foreach (var t in asks)
        {
            int acts = board.Acts, said = board.Said.Count;
            var one = MainActor.Start(() => loop.Run(SpeechIntent.EarlyTask(t), said: t));
            await MainActor.Sleep(0.7);
            loop.FinishedSpeaking();
            loop.Note(SpeechIntent.Finished(t), said: t);
            var outcome = await Within(14, loop, one);
            var silent = board.Acts == acts && !loop.Following && outcome is AgentOutcome.Completed { Value.Length: 0 };
            Console.WriteLine($"AFTER {number} {(silent ? "SILENT" : "ok    ")} {t} -> {board.Acts - acts} steps, said {board.Said.Count - said}, {outcome}");
            Expect(!silent, t);
        }
    }
}
