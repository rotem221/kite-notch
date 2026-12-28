namespace Kitte.Tests;

/// <summary>The real brain with a clock on it: when each reply began and ended.</summary>
internal sealed class Timed(IEarlyModelSession inner) : IEarlyModelSession
{
    public List<(double First, double All, int Calls, int Out)> Rows = [];
    public Func<DateTime>? Began;
    public string Name = "";
    public int ImageCount => inner.ImageCount;
    public Task<ModelTurn> Send(TurnInput input, CancellationToken cancel = default) => Send(input, _ => { }, cancel);
    public async Task<ModelTurn> Send(TurnInput input, Action<EarlyPart> early, CancellationToken cancel = default)
    {
        var t = DateTime.UtcNow;
        double? first = null;
        var turn = await inner.Send(input, p =>
        {
            if (p is EarlyPart.Call) first ??= (DateTime.UtcNow - t).TotalSeconds;
            early(p);
        }, cancel);
        var all = (DateTime.UtcNow - t).TotalSeconds;
        if (Began?.Invoke() is { } zero)
            Console.WriteLine($"{Name} ROUND asked {(t - zero).TotalSeconds.Plain("0.0"),5} first {(first ?? all).Plain("0.0"),4} all {all.Plain("0.0"),4} steps {turn.ToolCalls.Count,2} pictures {input.Images.Count} words {input.UserText.Joined(" ").Words().Length}");
        Rows.Add((first ?? all, all, turn.ToolCalls.Count, turn.Usage?.OutputTokens ?? 0));
        return turn;
    }
    public void Use(string model, string effort) => inner.Use(model, effort);
}

/// <summary>Working along with a made-up talk, said at a person's pace, with the real
/// brain on a pretend drawing site (KITTE_FOLLOW=water,…). Nothing on the real screen.</summary>
[Live("KITTE_FOLLOW")]
public sealed class LiveFollowTests
{
    private static string? Env(string name) => Environment.GetEnvironmentVariable(name);
    private static readonly Dictionary<string, (string Ask, string[] Talk)> talks = new()
    {
        ["water"] = ("קייט, תצייר פה על הלוח את מה שאני מדבר עליו תוך כדי שאני מדבר לצופים",
        [
            "אהלן חברים מה שלומכם ברוכים הבאים לשידור",
            "אז היום אני רוצה לדבר איתכם על מאיפה מגיע הגשם",
            "השמש מחממת את הים והמים מתאדים ועולים למעלה",
            "רגע אני רק אשתה מים",
            "למעלה קר אז האדים הופכים לעננים גדולים",
            "ואז הענן נהיה כבד והגשם יורד על ההרים וזורם בנחל חזרה לים",
            "אתם מכירים את זה מבית הספר נכון",
            "קייט סיימתי תודה",
        ]),
        // Said in other words, that only the brain can take for it.
        ["coffee"] = ("אני עכשיו בשיעור עם תלמידים, תמחיש להם פה על הלוח את ההסבר שלי",
        [
            "תחשבו על עסק קטן של קפה",
            "יש לו שלוש הוצאות עיקריות שכירות עובדים וחומרי גלם",
            "השכירות היא עשרת אלפים בחודש העובדים עשרים אלף וחומרי הגלם רק חמשת אלפים",
            "איזה מהן הכי קל להוריד מה אתם אומרים",
            "קייט תוסיף גם פרסום",
            "קייט זהו סיימנו",
        ]),
        // Side talk that is no material: a phone call, words to another AI, about Kitte itself.
        ["aside"] = ("קייט, תצייר על הלוח את מה שאני מסביר לצופים תוך כדי שאני מדבר",
        [
            "אז בואו נדבר על איך עובד דואר",
            "קודם כותבים מכתב ושמים אותו בתיבת הדואר",
            "שניה הטלפון היי אמא כן אני באמצע תקני חלב וביצים ואני אבוא בערב",
            "קלוד תבדוק בבקשה את הקוד ותוסיף טבלה של משתמשים ותעשה לי כפתור אדום",
            "וואלה הקייט הזה עובד ממש יפה אחי",
            "טוב חזרתי אליכם אז הדוור לוקח את המכתב למרכז מיון",
            "ומשם הוא מגיע לבית של מי שכתבנו לו",
            "קייט סיימתי",
        ]),
    };

    [Test] public async Task ATalk()
    {
        Pace.Quick = Env("KITTE_QUICK") != "0";
        var codex = Env("KITTE_LIVE_KIND") == "codex";
        // Side by side ("water", "water/model-name"): each is mostly waiting.
        await Task.WhenAll((Env("KITTE_FOLLOW") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select((one, i) => Run(one, codex, i)));
    }

    private static async Task Run(string one, bool codex, int number)
    {
        // "water+old+w5/model": the hands as they were, five words at a time.
        var slash = one.At("/");
        var flags = (slash < 0 ? one : one[..slash]).Split('+', StringSplitOptions.RemoveEmptyEntries);
        var name = flags[0];
        if (!talks.TryGetValue(name, out var chosen)) { Fail($"no talk is called {name}"); return; }
        var (ask, talk) = chosen;
        var c = codex ? ProviderConfig.CodexDefault : ProviderConfig.ClaudeCodeDefault;
        var choice = RequestTier.Standard.Choice(c); // as the app does for a talk
        c = c with { Model = slash < 0 ? choice.Model : one[(slash + 1)..], Effort = Env("KITTE_LIVE_EFFORT") ?? choice.Effort };
        var board = new PretendBoard { Name = $"{number} {flags.Joined("+")}", Slow = flags.Contains("old"), Deaf = flags.Contains("deaf") };
        var dir = Path.Combine(Path.GetTempPath(), $"kite-live-follow-{number}-{name}");
        var session = SessionFactory.Make(c, SystemPrompt.Build(contextNotes: [], displays: [PretendBoard.Display], activeIndex: 0), KitteTools.All, dir);
        using var ends = session as IDisposable;
        var timed = session is IEarlyModelSession early ? new Timed(early) : null;
        var loop = new AgentLoop(timed ?? session, board, board, board, new SafetyPolicy())
        {
            Elements = board,
            TalkWords = flags.Where(f => f[0] == 'w').Select(f => f[1..].Whole()).FirstOrDefault(n => n is not null),
        };
        List<(double At, string Word)> words = [];
        await MainActor.Sleep(4);
        board.Began = DateTime.UtcNow;
        if (timed is not null) (timed.Name, timed.Began) = (board.Name, () => board.Began);
        Console.WriteLine($"== {name} {c.Model} {c.Effort}");
        var run = MainActor.Start(() => loop.Run(ask + SpeechIntent.LanguageHint(ask)));
        await MainActor.Sleep(1.2);
        foreach (var s in talk)
        {
            var so = "";
            // Words to another AI are said over its window.
            if (s.Starts("קלוד")) { board.Away = true; board.Note("(goes to Claude)"); }
            if (s.Starts("טוב חזרתי") && board.Away) { board.Away = false; board.Note("(comes back)"); }
            foreach (var w in s.Split(' '))
            {
                await MainActor.Sleep(0.38);
                so += (so.Length == 0 ? "" : " ") + w;
                words.Add((board.Now, w));
                loop.Hear(so);
            }
            Console.WriteLine($"{board.Name} {board.Now.Plain("0.0"),6} {s}");
            await MainActor.Sleep(1);
            loop.Heard(s);
        }
        var ended = board.Now;
        if (await Task.WhenAny(run, MainActor.Sleep(60)) != run) loop.Stop();
        var outcome = await run;
        var over = board.Now;
        if (board.Deaf) Console.WriteLine($"{board.Name} DEAF {board.Missed} letter keys for nothing, {board.Log.Count(l => l.What.Starts("+ ") && l.At < ended)} things drawn while talking, {board.Log.Count(l => l.What.Starts("+ ") && l.At >= ended)} after");
        // From a word said to its label on the board: since it was first said, and since it was last said.
        List<double> Since(bool last) => [.. board.Log.Where(l => l.What.Starts("+ text: ")).Select(l =>
        {
            var stems = l.What[8..].Words().SelectMany(w => new[] { w.First(3), w.Length > 1 ? w[1..].First(3) : "" }).Where(x => x.CharCount() == 3).ToList();
            var said = words.Where(w => w.At < l.At && stems.Any(w.Word.Has)).Select(w => (double?)w.At).ToList();
            return l.At - (last ? said.LastOrDefault() : said.FirstOrDefault());
        }).OfType<double>().Order()];
        List<double> lags = Since(last: false), near = Since(last: true);
        if (near.Count > 0) Console.WriteLine($"{board.Name} NEAR since the word was last said: median {near[near.Count / 2].Plain("0.0")} s, mean {near.Average().Plain("0.0")} s, longest {near[^1].Plain("0.0")} s");
        if (lags.Count > 0) Console.WriteLine($"{board.Name} LAG from word to label: median {lags[lags.Count / 2].Plain("0.0")} s, longest {lags[^1].Plain("0.0")} s, {lags.Count} labels");
        if (timed?.Rows.Where(r => r.Calls > 0).ToList() is { Count: > 0 } rows)
        {
            var calls = rows.Sum(r => r.Calls);
            Console.WriteLine($"{board.Name} BRAIN {rows.Count} replies with steps ({timed.Rows.Count - rows.Count} without): first step after {rows.Average(r => r.First).Plain("0.0")} s, all after {rows.Average(r => r.All).Plain("0.0")} s, "
                + $"{((double)calls / rows.Count).Plain("0.0")} steps each, {(rows.Sum(r => r.All - r.First) / Math.Max(1, calls - rows.Count) * 1000).Plain("0")} ms a step, {rows.Sum(r => r.Out) / Math.Max(1, calls)} tokens a step");
        }
        Console.WriteLine($"{board.Name} RESULT {c.Model}: talk {ended.Plain("0")} s, over after {(over - ended).Plain("0.0")} s more, {board.Shapes.Count} shapes, hands busy {board.Busy.Plain("0")} s ({(board.Busy / over * 100).Plain("0")}%), {board.Acts} actions, {board.Captures} looks, outcome {outcome}");
        Expect(board.Asked.Count == 0, one);
        Expect(board.Shapes.Count >= 5, one);
        if (Env("KITTE_FOLLOW_OUT") is { } folder) File.WriteAllBytes(Path.Combine(folder, $"{number}-{name}.png"), board.Image().Png());
    }

    /// <summary>The same in an ordinary app with a table and forms: whole-app, not only drawing.</summary>
    [Live("KITTE_FOLLOW_TABLE")]
    [Test] public async Task ATable()
    {
        var codex = Env("KITTE_LIVE_KIND") == "codex";
        const string ask = "אני עובר עכשיו עם השותף שלי על התוכנית של הגינה, תעדכן את הטבלה בזמן שאני מדבר איתו";
        string[] talk = ["תקשיב דני עשיתי חשבון של כמה שתילים צריך", "עגבניות ומלפפונים שתים עשרה מכל אחד", "הגזר גם שתים עשרה הוא תופס מעט מקום", "מה אתה אומר על פלפל אולי גם שתים עשרה כן בוא נלך על זה", "ותאמת גם בצל ותפוחי אדמה אותו דבר", "קייט סיימנו"];
        var c = codex ? ProviderConfig.CodexDefault : ProviderConfig.ClaudeCodeDefault;
        var choice = RequestTier.Standard.Choice(c); // as the app does for a talk
        c = c with { Model = choice.Model, Effort = choice.Effort };
        var app = new PretendApp(PretendApp.Kind.Amounts);
        var session = SessionFactory.Make(c, SystemPrompt.Build(contextNotes: [], displays: [PretendApp.Display], activeIndex: 0), KitteTools.All, Path.Combine(Path.GetTempPath(), "kite-live-follow-table"));
        using var ends = session as IDisposable;
        var loop = new AgentLoop(session, app, app, app, new SafetyPolicy()) { Elements = app };
        await MainActor.Sleep(3);
        var began = DateTime.UtcNow;
        string Now() => $"table {(DateTime.UtcNow - began).TotalSeconds.Plain("0.0"),6}";
        var run = MainActor.Start(() => loop.Run(ask + SpeechIntent.LanguageHint(ask)));
        var last = 0;
        _ = MainActor.Start(async () =>
        {
            while (!run.IsCompleted)
            {
                var n = app.Saved.Count(s => s is not null);
                if (n != last) { last = n; Console.WriteLine($"{Now()}      {n} saved"); }
                await MainActor.Sleep(0.1);
            }
        });
        await MainActor.Sleep(1.2);
        foreach (var s in talk)
        {
            var so = "";
            foreach (var w in s.Split(' '))
            {
                await MainActor.Sleep(0.38);
                so += (so.Length == 0 ? "" : " ") + w;
                loop.Hear(so);
            }
            Console.WriteLine($"{Now()} {s}");
            await MainActor.Sleep(1);
            loop.Heard(s);
        }
        if (await Task.WhenAny(run, MainActor.Sleep(60)) != run) loop.Stop();
        var outcome = await run;
        Console.WriteLine($"table RESULT {c.Model}: over at {(DateTime.UtcNow - began).TotalSeconds.Plain("0")} s, saved [{app.Saved.OfType<string>().Joined(", ")}], errors [{app.Errors.Joined(", ")}], {outcome}");
        Expect(app.Done);
    }
}
