namespace Kitte.Tests;

/// <summary>How long until the first action, with the real brain on a made-up screen
/// (KITTE_LIVE=1 and KITTE_SPEED=1; KITTE_DESK is a picture of a desktop, 1440x935, as
/// JPEG). Nothing is clicked and nothing on the real screen is read.</summary>
[Live("KITTE_SPEED")]
public sealed class LiveSpeedTests
{
    /// <summary>The words, and how many of them make the first clear part.</summary>
    private static readonly (string Text, int First)[] Said =
    [
        ("תפתח את המחשבון ותחשב לי כמה זה מאה עשרים ושבע כפול שמונה", 3),
        ("תפתח את הפתקים ותכתוב פתק חדש עם רשימת קניות של חלב לחם וביצים", 3),
        ("תיכנס לתיקיית ההורדות ותמצא לי את הקובץ האחרון שירד ותפתח אותו", 3),
        ("תפתח את אדג' ותבדוק לי מה מזג האוויר מחר בחיפה", 3),
    ];
    private const double WordsPerSecond = 2.9; // measured in Kitte's own log

    // It costs money and time: not with every live run.
    public LiveSpeedTests() { if (Env("KITTE_SPEED") != "1") throw new RequirementFailed("asked for with KITTE_SPEED=1 only: not run"); }

    private static string? Env(string name) => Environment.GetEnvironmentVariable(name);
    private static double Since(DateTime start) => (DateTime.UtcNow - start).TotalSeconds;
    private static ProviderConfig Config(string model) => new(ProviderKind.ClaudeCode, model, "low");
    private static string[] Models(string name, string usual) => (Env(name) ?? usual).Split(',', StringSplitOptions.RemoveEmptyEntries);
    private static ImagePayload Shot() => new(Convert.ToBase64String(File.ReadAllBytes(Require(Env("KITTE_DESK")))), "image/jpeg", 1440, 935);
    private static readonly DisplayInfo Display = new(1, "Main", new CGRect(0, 0, 1440, 935), scaleFactor: 1, isMain: true);
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "kite-live-speed");
    private static string Told(ToolCall c, int letters) => $"{c.Name} {c.Input.EncodedString().First(letters)}";

    [Test] public async Task FirstAction()
    {
        var shot = Shot();
        var system = SystemPrompt.Build(contextNotes: [], displays: [Display], activeIndex: 0);
        const string elements = "Screen elements (File Explorer, window \"Documents\"): [Downloads (270,313)] [Pictures (270,211)] [Taskbar: Microsoft Edge (547,912)] [Taskbar: Notepad (711,912)] [Taskbar: Calculator (793,912)]";
        foreach (var model in Models("KITTE_MODELS", "claude-sonnet-5-5"))
            foreach (var (text, k) in Said)
                foreach (var early in new[] { false, true })
                {
                    var words = text.Words();
                    var c = Config(model);
                    SessionFactory.Prewarm(c, system, KitteTools.All, Folder);
                    await Task.Delay(3500);
                    var s = Require(SessionFactory.Make(c, system, KitteTools.All, Folder) as IEarlyModelSession);
                    var t = DateTime.UtcNow;
                    (double At, string What)? first = null;
                    var ask = early ? SpeechIntent.EarlyTask(words.Take(k).Joined(" ")) : text + SpeechIntent.LanguageHint(text);
                    var turn = await s.Send(new TurnInput(userText: [ask, elements], images: [shot]), p => { if (p is EarlyPart.Call(var call)) first ??= (Since(t), Told(call, 90)); });
                    var step = first?.At ?? Since(t);
                    var ahead = early ? (words.Length - k) / WordsPerSecond : 0;
                    Console.WriteLine($"SPEED {model} {(early ? "early" : "full ")} first {step.Plain("0.00")} whole {Since(t).Plain("0.00")} afterLastWord {(step - ahead).Plain("0.00")} | {first?.What ?? "no action: " + turn.Text.Joined().First(60)}");
                    (s as IDisposable)?.Dispose();
                }
    }

    /// <summary>How many waits and escapes the brain puts in a block of known steps.</summary>
    [Test] public async Task WaitsInABlock()
    {
        const string elements = "Screen elements (Google Chrome, Google Slides \"Garden plan\", 4 slides, slide 1 open, a text box is being edited): [slide 2 thumbnail (1320,340)] [slide 3 thumbnail (1320,440)] [slide 4 thumbnail (1320,540)] [empty place of the picture (420,560)] [Arrange menu (560,120)] (it opens: [Centre on page (600,300)], which opens [Vertically (780,320)]). Behind it File Explorer, window \"Garden\": [tomato.png (300,400)] [cucumber.png (420,400)] [carrot.png (540,400)]. The slides have the same layout, and the pictures are small.";
        var done = Env("KITTE_FIRST_DONE") == "1" ? "\nSlide 2 is done: you copied tomato.png in File Explorer, clicked slide 2, clicked the empty place, pasted, and centred it through the Arrange menu. You have just looked: the picture is in its place and centred. Slides 3 and 4 are left." : "";
        const string text = "תעתיק את שלוש התמונות מהתיקייה Garden בסייר הקבצים לשקופיות 2, 3 ו־4 לפי הסדר, ותמרכז כל תמונה לגובה דרך תפריט Arrange";
        var c = Config(Env("KITTE_MODELS") ?? "claude-opus-5-6");
        try
        {
            for (var round = 0; round < 3; round++)
                foreach (var sparse in round % 2 == 0 ? new[] { false, true } : [true, false])
                {
                    SystemPrompt.SparseWaits = sparse;
                    var system = SystemPrompt.Build(contextNotes: [], displays: [Display], activeIndex: 0);
                    var s = SessionFactory.Make(c, system, KitteTools.All, Folder);
                    var t = DateTime.UtcNow;
                    var turn = await s.Send(new TurnInput(userText: [text + SpeechIntent.LanguageHint(text), elements + done]));
                    string N(Func<ToolCall, bool> f) => turn.ToolCalls.Count(f).Plain();
                    Console.WriteLine($"BLOCK {c.Model} {(sparse ? "sparse" : "before")} calls {turn.ToolCalls.Count.Plain()} waits {N(a => a.Name == "wait")} escapes {N(a => a.Name == "key" && a.Input.EncodedString().Lower().Has("esc"))} typed {N(a => a.Name == "type")} looks {N(a => a.Name == "screenshot")} {Since(t).Plain("0.0")}s");
                    (s as IDisposable)?.Dispose();
                }
        }
        finally { SystemPrompt.SparseWaits = true; }
    }

    /// <summary>The same steps with and without a note before the action, in turns.</summary>
    [Test] public async Task WithAndWithoutNotes()
    {
        var shot = Shot();
        const string elements = "Screen elements (File Explorer, window \"Documents\"): [Downloads (270,313)] [Pictures (270,211)] [file Trip plan.docx (480,218)] [file Notes.txt (480,258)] [Taskbar: Microsoft Edge (547,912)] [Taskbar: Notepad (711,912)] [Taskbar: Calculator (793,912)]";
        var c = Config(Env("KITTE_MODELS") ?? "claude-opus-5-6");
        try
        {
            for (var round = 0; round < 3; round++)
                foreach (var (text, _) in Said.Take(3))
                    foreach (var notes in round % 2 == 0 ? new[] { true, false } : [false, true])
                    {
                        SystemPrompt.StepNotes = notes;
                        var system = SystemPrompt.Build(contextNotes: [], displays: [Display], activeIndex: 0);
                        SessionFactory.Prewarm(c, system, KitteTools.All, Folder);
                        await Task.Delay(2000);
                        var s = Require(SessionFactory.Make(c, system, KitteTools.All, Folder) as IEarlyModelSession);
                        var input = new TurnInput(userText: [text + SpeechIntent.LanguageHint(text), elements], images: [shot]);
                        for (var step = 1; step <= 2; step++)
                        {
                            var t = DateTime.UtcNow;
                            double? first = null;
                            var turn = await s.Send(input, p => { if (p is EarlyPart.Call) first ??= Since(t); });
                            var said = turn.Text.Joined(" ");
                            Console.WriteLine($"NOTES {c.Model} {(notes ? "with" : "none")} step{step.Plain()} first {(first ?? -1).Plain("0.00")} whole {Since(t).Plain("0.00")} calls {turn.ToolCalls.Count.Plain()} words {SpeechIntent.Words(said).Count.Plain()} | {(turn.ToolCalls.FirstOrDefault() is { } a ? Told(a, 60) : "-")} | {said.First(70)}");
                            if (turn.ToolCalls.Count == 0) break;
                            input = new TurnInput([.. turn.ToolCalls.Select(a => ToolResult.Text(a, "OK"))], [elements], [shot]);
                        }
                        (s as IDisposable)?.Dispose();
                    }
        }
        finally { SystemPrompt.StepNotes = false; }
    }

    /// <summary>The thin layer: a tiny question with no picture, one word back.</summary>
    [Test] public async Task Reflex()
    {
        const string system = "The user is speaking to their PC; you get the words so far. If they already clearly ask to open or go to one app, folder or site, reply only with: OPEN <English name>. Otherwise reply only: WAIT.";
        foreach (var model in Models("KITTE_REFLEX", "claude-haiku-5-5"))
            foreach (var (text, k) in Said.Append(("תשמע אני חושב שמחר כדאי", 5)).Append(("תשלח לדנה הודעה שאני", 4)))
            {
                TextModel.Prewarm(Config(model), system);
                await Task.Delay(3000);
                var t = DateTime.UtcNow;
                var part = text.Words().Take(k).Joined(" ");
                var r = await TextModel.Complete(Config(model), system, part, timeout: 15);
                Console.WriteLine($"REFLEX {model} {Since(t).Plain("0.00")} | {part} → {r ?? "nothing"}");
            }
    }
}
