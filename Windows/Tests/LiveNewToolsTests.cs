namespace Kitte.Tests;

/// <summary>The new tools with the real brain, on made-up texts and drawn screens
/// (KITTE_NEW=guide,text,watch,judge,first,lesson,again,speed). Nothing on the
/// real screen is read or changed.</summary>
[Live("KITTE_NEW")]
public sealed class LiveNewToolsTests
{
    private static string? Env(string name) => Environment.GetEnvironmentVariable(name);
    private static readonly DisplayInfo display = PretendApp.Display;
    /// <summary>(Said, so that nothing looks tested that was not.)</summary>
    private static bool Only(string part)
    {
        if ((Env("KITTE_NEW") ?? "").Has(part)) return true;
        Console.WriteLine($"{part}: not asked for in KITTE_NEW");
        return false;
    }

    private static ImagePayload Page(string[] lines, int w = 1440, int h = 935, double? bar = null)
    {
        var on = new Canvas(w, h);
        for (var i = 0; i < lines.Length; i++) on.Text(lines[i], 60, 50 + i * 44, 20);
        if (bar is { } part)
        {
            on.Fill(new CGRect(60, h - 74, 600, 14), 0xAAAAAA);
            on.Fill(new CGRect(60, h - 74, 600 * part, 14), 0x007AFF);
        }
        return on.Image();
    }
    private static ProviderConfig Brain => Env("KITTE_LIVE_KIND") == "codex" ? ProviderConfig.CodexDefault : ProviderConfig.ClaudeCodeDefault;
    private static ProviderConfig Fast { get { var c = Brain; return c with { Model = c.QuickModel, Effort = "low" }; } }
    private static readonly string folder = Path.Combine(Path.GetTempPath(), "kite-live-round");

    /// <summary>The first reply of the brain to a request.</summary>
    private static async Task<(ModelTurn Turn, double Seconds)> First(string ask, string[] extra, ImagePayload[] images, IReadOnlyList<CustomToolSpec>? tools = null, string? model = null)
    {
        var c = Brain;
        var choice = RequestTier.Classify(ask).Choice(c);
        c = c with { Model = c.Kind == ProviderKind.Codex ? choice.Model : model ?? choice.Model, Effort = choice.Effort };
        var s = SessionFactory.Make(c, SystemPrompt.Build(contextNotes: [], displays: [display], activeIndex: 0), tools ?? KitteTools.All, folder);
        using var ends = s as IDisposable;
        await MainActor.Sleep(4); // warm, as in the app
        var t = DateTime.UtcNow;
        var turn = await s.Send(new TurnInput(userText: [ask + SpeechIntent.LanguageHint(ask), .. extra], images: images));
        return (turn, (DateTime.UtcNow - t).TotalSeconds);
    }

    private static string Show(ModelTurn turn) => turn.Text.Concat(turn.ToolCalls.Select(c => $"{c.Name} {c.Input.EncodedString()}")).Joined(" | ").With("\n", "⏎");

    /// <summary>Wordings the local recognition leaves to the brain, and near ones that are work.</summary>
    [Test] public async Task TheGuideIsOpenedByTheBrain()
    {
        if (!Only("guide")) return;
        foreach (var (ask, wanted) in new[]
        {
            ("אני חדש פה, תסביר לי מה בכלל אפשר לעשות עם העוזר הזה", true), ("לא הבנתי איך עובדים איתך, אפשר להראות לי?", true), ("I just installed you, walk me through what you do", true), ("תפתח את ההדרכה שלך", true), ("תן לי דוגמאות למה שאתה יודע", true),
            ("תסביר לי איך עושים תרשים באקסל", false), ("מה אפשר לעשות בתל אביב בשבת?", false), ("how do I use pivot tables?", false),
        })
        {
            Expect(GuideTalk.Asks(ask) is null, ask);
            var (turn, seconds) = await First(ask, [], [Page(["Desktop"])]);
            Console.WriteLine($"guide {seconds.Plain("0.0")} s {ask} → {Show(turn)}");
            Expect(turn.ToolCalls.Any(c => c.Name == KitteTools.ShowGuide) == wanted, ask);
        }
    }

    [Test] public async Task SelectedText()
    {
        if (!Only("text")) return;
        foreach (var (ask, editable, tool) in new[]
        {
            ("תקצר", true, KitteTools.ReplaceSelection), ("תתרגם לאנגלית", true, KitteTools.ReplaceSelection), ("תתקן את השגיאות", true, KitteTools.ReplaceSelection),
            ("מה הטון של זה?", true, ""), ("תתרגם את זה", false, ""), ("תפתח את המחשבון", true, KitteTools.OpenApp),
            ("make it shorter", true, KitteTools.ReplaceSelection), ("תכתוב את זה יותר רשמי", true, KitteTools.ReplaceSelection), ("תסביר לי את זה במשפט", true, ""),
        })
        {
            string[] lines = editable ? ["שלום לכולם, רציתי לעדכן שהמפגש של חוג הגינון שהיה אמור להתקיים ביום שלישי נדחה,", "ואנחנו נפגש במקום זה ביום חמישי באותה שעה, אז תגיעו בזמן ותביאו כפפות ומשפך."] : ["The garden club meeting moves to Thursday. Bring gloves and a watering can."];
            var app = editable ? "Notepad" : "Microsoft Edge";
            var marked = Require(TextSelection.From(lines.Joined("\n"), editable));
            var (turn, seconds) = await First(ask, [$"Screen elements (Accessibility). [text area \"\" (700,200)]\nApp in front: {app}", marked.Described(app)], [Page([editable ? "Notepad" : "Garden club", .. lines])]);
            Console.WriteLine($"TEXT {ask} {editable} {seconds.Plain("0.0")}s {Show(turn)}");
            Same(turn.ToolCalls.FirstOrDefault()?.Name ?? "", tool, ask);
        }
    }

    [Test] public async Task Watching()
    {
        if (!Only("watch")) return;
        foreach (var ask in new[] { "תגיד לי כשההורדה נגמרת", "תעדכן אותי כשנועה עונה", "let me know when the download is done" })
        {
            var chat = ask.Has("נועה");
            var (turn, seconds) = await First(ask, [$"App in front: {(chat ? "WhatsApp" : "Microsoft Edge")}"],
                [chat ? Page(["WhatsApp: Noa", "Noa: are you coming on Thursday?", "Me: yes, at five. Should I bring tomatoes?"]) : Page(["Downloads", "garden-video.mp4   412 MB of 980 MB, 6 minutes left"], bar: 0.42)]);
            Console.WriteLine($"WATCH {ask} {seconds.Plain("0.0")}s {Show(turn)}");
            Expect(turn.ToolCalls.Count == 1 && turn.ToolCalls[0].Name == KitteTools.WatchScreen, ask);
        }
    }

    private static async Task<(ScreenWatch.Answer Answer, double Seconds)> Judge(string prompt, ImagePayload[] images)
    {
        var t = DateTime.UtcNow;
        var reply = await TextModel.Complete(Fast, ScreenWatch.System, prompt, images, keepReady: false, timeout: 40);
        return (ScreenWatch.Parse(reply), (DateTime.UtcNow - t).TotalSeconds);
    }

    [Test] public async Task Judging()
    {
        if (!Only("judge")) return;
        var start = Page(["Downloads", "garden-video.mp4   412 MB of 980 MB, 6 minutes left"], w: 800, h: 300, bar: 0.42);
        var watch = new ScreenWatch(1, "The download of garden-video.mp4 is complete (now: 412 of 980 MB, 6 minutes left)", "ההורדה", region: null, minutes: null);
        (ImagePayload Picture, string Wanted)[] cases =
        [
            (Page(["Downloads", "garden-video.mp4   961 MB of 980 MB, 4 seconds left"], w: 800, h: 300, bar: 0.98), "no"),
            (Page(["Downloads", "garden-video.mp4   980 MB   Show in folder"], w: 800, h: 300), "yes"),
            (Page(["Downloads", "garden-video.mp4   Failed: network connection lost   Retry"], w: 800, h: 300), "yes"),
            (Page(["Recipes", "Tomato soup for four", "Cut the tomatoes and the onion"], w: 800, h: 300), "gone"),
        ];
        var asked = cases.Select(one => MainActor.Start(() => Judge(watch.Prompt(AppLanguage.Hebrew), [start, one.Picture]))).ToList();
        for (var i = 0; i < cases.Length; i++)
        {
            var (a, s) = await asked[i];
            Console.WriteLine($"JUDGE {cases[i].Wanted} {a} {s.Plain("0.0")}s");
            Expect(cases[i].Wanted switch { "no" => a is ScreenWatch.Answer.NotYet, "yes" => a is ScreenWatch.Answer.Happened, _ => a is ScreenWatch.Answer.OutOfSight }, $"case {i}: {a}");
        }
    }

    /// <summary>The question about the very first picture: already over, or still to come?</summary>
    [Test] public async Task TheFirstPicture()
    {
        if (!Only("first")) return;
        const string download = "The download of garden-video.mp4 is complete (now: 961 of 980 MB, 4 seconds left)", mail = "A new message from Dana arrives in the inbox (now the newest is from Noa, 9:12)";
        (string Event, ImagePayload Picture, bool Over)[] cases =
        [
            (download, Page(["Downloads", "garden-video.mp4   980 MB   Show in folder"], w: 800, h: 300), true),
            (download, Page(["Downloads", "garden-video.mp4   972 MB of 980 MB, 2 seconds left"], w: 800, h: 300, bar: 0.99), false),
            (mail, Page(["Inbox", "Noa   9:12   Seeds for the spring", "Dana   Yesterday   Watering cans"], w: 800, h: 300), false),
            ("The export is finished (now: exporting, 90%)", Page(["Export", "Export failed: the disk is full"], w: 800, h: 300), true),
            ("Someone replies in the chat (now the last message is the user's own: see you)", Page(["Garden club", "Dana: great", "You: see you"], w: 800, h: 300), false),
        ];
        var asked = cases.Select(c => MainActor.Start(() => Judge(new ScreenWatch(1, c.Event, "", region: null, minutes: null).FirstPrompt(AppLanguage.Hebrew), [c.Picture]))).ToList();
        for (var i = 0; i < cases.Length; i++)
        {
            var (a, s) = await asked[i];
            Console.WriteLine($"FIRST {i} {cases[i].Over} {a} {s.Plain("0.0")}s");
            Expect(a is ScreenWatch.Answer.Happened == cases[i].Over, $"case {i}: {a}");
        }
    }

    [Test] public async Task Lesson()
    {
        if (!Only("lesson")) return;
        var d = new Demonstration("מוציא דוח השקיה שבועי");
        void Click(string on) => d.SetTarget(on, of: d.Add(new Demonstration.Act.Click(1), app: "Garden"));
        d.Add(new Demonstration.Act.App("Garden"), app: "Garden", window: "Garden plan");
        Click("Reports");
        Click("New report");
        d.Add(new Demonstration.Act.Said("כאן אני בוחר תמיד את השבוע שעבר"));
        Click("Last week");
        Click("Report name");
        d.Add(new Demonstration.Act.Typed("השקיה 14-20 בדצמבר"), app: "Garden");
        Click("Export PDF");
        d.Add(new Demonstration.Act.Keys("Ctrl+S", 1), app: "Garden");
        var (turn, seconds) = await First($"הראיתי לך: {d.Topic}", [d.Lesson(pictures: 0)], [Page(["Garden plan", "Report exported: השקיה 14-20 בדצמבר.pdf"])], model: "claude-opus-5-6");
        Console.WriteLine($"LESSON {seconds.Plain("0.0")}s {Show(turn)}");
        var way = Require(turn.ToolCalls.FirstOrDefault(c => c.Name == KitteTools.SaveWay));
        var m = new MemoryState();
        List<string> List(string key) => [.. (way.Input[key]?.ArrayValue ?? []).Select(v => v.StringValue).OfType<string>()];
        Same(Memory.Teach(m, way.Input["name"]?.StringValue ?? "", List("also"), List("steps")), null);
        foreach (var again in new[] { "תוציא דוח השקיה", "תוציא לי את הדוח השבועי של ההשקיה" }) Console.WriteLine($"FOUND {again} {Memory.Routine(again, m)?.IsTaught == true}");
    }

    /// <summary>"Again", with the same words: it is done again, never only said to be.</summary>
    [Test] public async Task TheSameThingAgain()
    {
        if (!Only("again")) return;
        for (var n = 0; n < 4; n++)
        {
            var c = Brain with { Effort = "low" };
            if (n % 2 == 1) c = c with { Model = c.QuickModel };
            var s = SessionFactory.Make(c, SystemPrompt.Build(contextNotes: [], displays: [display], activeIndex: 0), KitteTools.All, folder);
            using var ends = s as IDisposable;
            var form = Page(["Garden club: new member", "Name:   [                    ]", "City:     [                    ]", "Members in the list: 14"]);
            const string controls = "Screen elements (Accessibility). [text field \"Name\" (240,115)] [text field \"City\" (240,160)] [button \"Add\" (900,160)]\nApp in front: Garden";
            const string ask = "תכתוב בטופס את השם יוסי ואת העיר אילת, בלי ללחוץ על Add";
            var next = new TurnInput(userText: [ask + SpeechIntent.LanguageHint(ask), controls], images: [form]);
            List<string> quiet = [];
            for (var turn = 1; turn <= 5; turn++)
            {
                var reply = await s.Send(next);
                if (!reply.ToolCalls.Any(t => t.Name is not ("screenshot" or "zoom" or "wait"))) quiet.Add($"turn {turn}: " + Show(reply));
                // The work is seen done, and it ends; then the user asks once more.
                for (var i = 0; i < 3 && !reply.ToolCalls.IsEmpty; i++)
                    reply = await s.Send(new TurnInput(toolResults: [.. reply.ToolCalls.Select(t => ToolResult.Text(t, "OK"))], userText: ["App in front: Garden. Screen elements: [text field \"Name\" = \"יוסי\" (240,115)] [text field \"City\" = \"אילת\" (240,160)] [button \"Add\" (900,160)]"],
                        images: [Page(["Garden club: new member", "Name:   [ יוסי              ]", "City:     [ אילת             ]", "Members in the list: 14"])]));
                next = new TurnInput(toolResults: [.. reply.ToolCalls.Select(t => ToolResult.Text(t, "OK"))], userText: ["שוב. " + ask, controls], images: [form]);
            }
            Console.WriteLine($"AGAIN {c.Model} {(quiet.Count == 0 ? "acted every time" : quiet.Joined(" || "))}");
            Expect(quiet.Count == 0, c.Model);
        }
    }

    /// <summary>The same request with and without the new tools in the prompt.</summary>
    [Test] public async Task Speed()
    {
        if (!Only("speed")) return;
        string[] @new = [KitteTools.ReplaceSelection, KitteTools.WatchScreen, KitteTools.StopWatching, KitteTools.WatchMe, KitteTools.SaveWay, KitteTools.RecallWay];
        var times = new Dictionary<bool, List<double>> { [true] = [], [false] = [] };
        var tokens = new Dictionary<bool, int>();
        for (var i = 0; i < 10; i++)
        {
            var with = i % 2 == 0;
            var (turn, seconds) = await First("תפתח את המחשבון", ["App in front: Notepad"], [Page(["Notepad"])], tools: with ? KitteTools.All : [.. KitteTools.All.Where(t => !@new.Contains(t.Name))]);
            times[with].Add(seconds);
            tokens[with] = (turn.Usage?.InputTokens ?? 0) + (turn.Usage?.CacheReadTokens ?? 0);
        }
        foreach (var with in new[] { true, false })
        {
            var s = times[with].Order().ToList();
            Console.WriteLine($"SPEED {(with ? "with new tools" : "without")} median {s[s.Count / 2].Plain("0.00")}s [{s.Select(x => x.Plain("0.00")).Joined(", ")}] tokens {tokens[with]}");
        }
    }
}
