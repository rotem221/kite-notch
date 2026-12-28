namespace Kitte.Tests;

/// <summary>Made-up requests said word by word at a person's own pace (2.8 words a
/// second), with the real brain on a made-up app: how long from the first word
/// to the first step, and was the work right. KITTE_START=1; KITTE_QUICK=0 for
/// the way it was. "|" is a second of silence in the middle of the sentence.</summary>
[Live("KITTE_START")]
public sealed class LiveStartTests
{
    private sealed record Said(string Words, int? Row, string Amount);
    private static readonly Said[] first =
    [
        new("תשנה את הכמות של carrot ל-12 ותשמור", 2, "12"),
        new("תפתח את העריכה של pepper", 3, ""),
        new("אני רוצה שאתה תעשה לי טובה קטנה ותיכנס לעריכה של onion ותשנה שם את הכמות ל-7 ואז תשמור", 4, "7"),
        new("תקשיב רגע יש לי פה רשימה של הגינה | ואני צריך שתשנה את tomato ל-15 ותשמור את זה בבקשה", 0, "15"),
        new("תלחץ על Edit של cucumber | ותכתוב שם 9 ותשמור", 1, "9"),
        new("אז מה שאני צריך ממך עכשיו זה שתעבור לשורה של potato ותעדכן את הכמות ל-20 ותשמור", 5, "20"),
        new("open the edit form of pepper and set the amount to 6 and then save it", 3, "6"),
        new("תפתח בבקשה את השורה של cucumber לא רגע את השורה של carrot ותשנה שם ל-8 ותשמור", 2, "8"),
    ];

    /// <summary>Not looked at while the rules were made.</summary>
    private static readonly Said[] more =
    [
        new("תעדכן לי את cucumber ל-11", 1, "11"),
        new("שמע אני רוצה לשנות את הכמות של onion | תשים שם 30 ותשמור לי את זה", 4, "30"),
        new("אפשר לפתוח את tomato ולרשום שם 5 ואז לשמור", 0, "5"),
        new("i think the potato amount is wrong please change it to 14 and save", 5, "14"),
        new("הכמות של pepper לא נכונה צריך להיות שם 18 תתקן ותשמור", 3, "18"),
        new("תפתח את carrot | תכתוב 21 | ותשמור", 2, "21"),
        new("תעזור לי רגע עם הרשימה הזאת | בשורה הראשונה צריך להיות 13 במקום 0 ותשמור", 0, "13"),
    ];

    private sealed record Result(double First, double All, int Waits, bool Right, string What);

    [Test] public async Task FromTheFirstWord()
    {
        static string? Env(string name) => Environment.GetEnvironmentVariable(name);
        Pace.Quick = Env("KITTE_QUICK") != "0";
        var c = new ProviderConfig(ProviderKind.ClaudeCode) with { Model = Env("KITTE_LIVE_MODEL") ?? "claude-opus-5-6", Effort = "low" };
        var system = SystemPrompt.Build(contextNotes: [], displays: [PretendApp.Display], activeIndex: 0);
        var dir = Path.Combine(Path.GetTempPath(), $"kite-live-start-{Pace.Quick}");
        Directory.CreateDirectory(dir);
        var said = (Env("KITTE_SET") == "more" ? more : first).Take(Env("KITTE_ONLY")?.Whole() ?? int.MaxValue).ToList();
        List<Task<Result>> runs = [];
        foreach (var s in said)
        {
            var brain = SessionFactory.Make(c, system, KitteTools.All, dir);
            // (Its process is up before the first word, as in the app.)
            await MainActor.Sleep(1);
            runs.Add(MainActor.Start(() => Play(s, brain)));
            if (runs.Count >= 3) await runs[^3];
        }
        var way = Pace.Quick ? "new" : "old";
        var all = await Task.WhenAll(runs);
        foreach (var (s, r) in said.Zip(all)) Console.WriteLine($"START {way} first {r.First.Plain("0.0")} all {r.All.Plain("0.0")} waits {r.Waits} {(r.Right ? "right" : "WRONG")} | {r.What} | {s.Words.First(40)}");
        Console.WriteLine($"START {way} SUM first {all.Average(r => r.First).Plain("0.0")} all {all.Average(r => r.All).Plain("0.0")} waits {all.Sum(r => r.Waits)} right {all.Count(r => r.Right)}/{all.Length}");
        Expect(all.All(r => r.Right));
    }

    /// <summary>The same moments as in the app: words as they come, a breath, the end.</summary>
    private static async Task<Result> Play(Said s, IModelSession brain)
    {
        using var ends = brain as IDisposable;
        var app = new PretendApp(PretendApp.Kind.Amounts) { Surprise = null };
        var loop = new AgentLoop(brain, app, app, app, new SafetyPolicy(), new AgentOptions()) { Elements = app };
        var u = new UtteranceTracker();
        var partial = "";
        Task<AgentOutcome>? running = null;
        app.Adding = () => u.HasUnsent(partial);
        List<string> took = [];
        var zero = app.Born = DateTime.UtcNow;
        double Now() => (DateTime.UtcNow - zero).TotalSeconds;
        void Begin(string message, string t) => running = MainActor.Start(() => loop.Run(message, said: t));
        void Take(UtteranceTracker.Step step)
        {
            if (step is not UtteranceTracker.Step.None) took.Add($"{Now().Plain("0.0")}:{partial.Words().Length}");
            switch (step)
            {
                case UtteranceTracker.Step.StartTask(var t): Begin(SpeechIntent.EarlyTask(t), t); break;
                case UtteranceTracker.Step.StillSpeaking(var t): loop.Note(SpeechIntent.StillSpeaking(t), said: t); break;
                case UtteranceTracker.Step.Finished(var t):
                    if (running is { IsCompleted: false }) loop.Note(SpeechIntent.Finished(t), said: t); else Begin(SpeechIntent.Finished(t), t);
                    break;
                case UtteranceTracker.Step.Complete(var t): Begin(t + SpeechIntent.LanguageHint(t), t); break;
            }
        }
        app.Speaking = true;
        Job? breath = null;
        var tokens = s.Words.Words();
        for (var i = 0; i < tokens.Length; i++)
        {
            if (tokens[i] == "|") { await MainActor.Sleep(1); continue; }
            await MainActor.Sleep(0.36);
            breath?.Cancel();
            partial += (partial.Length == 0 ? "" : " ") + tokens[i];
            Take(u.Flow(partial, waited: loop.WantsWords));
            var now = partial;
            // (The microphone tells silence from a slow word.)
            var silent = i + 1 == tokens.Length || tokens[i + 1] == "|";
            var clear = Pace.Quick && silent && FirstStep.ClarityOf(now) == FirstStep.Clarity.Clear;
            breath = Job.After(clear ? 0.35 : 0.65, () => Take(u.Pause(now)));
        }
        await MainActor.Sleep(1.6);
        app.Speaking = false;
        var begun = u.Sent is not null;
        Take(u.End(partial));
        if (begun && Pace.Quick) loop.FinishedSpeaking();
        if (running is { } last) await last;
        var over = Now();
        var right = s.Amount.Length == 0 ? app.Editing == s.Row : app.Saved.Index().All(x => x.Item == (x.Index == s.Row ? s.Amount : null)) && app.Editing is null;
        return new(app.FirstAct is { } act ? (act.At - zero).TotalSeconds : over, over, app.Waits, right, app.Log.Joined(" ; ") + " ; took " + took.Joined(" "));
    }
}
