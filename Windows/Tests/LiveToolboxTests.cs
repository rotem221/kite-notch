namespace Kitte.Tests;

/// <summary>Every tool of Kitte with each brain, on your API keys and without touching
/// the screen: a request that calls for the tool, and the call that comes back.
/// The quick tier answers, the lightest model a request can get.
///   KITTE_LIVE=1 dotnet run --project Windows/Tests -- LiveToolbox</summary>
[Live]
public sealed class LiveToolboxTests
{
    private static readonly (string Ask, string[] Tools)[] Requests =
    [
        ("תלחץ על ביטול", ["left_click"]),
        ("Click Save", ["left_click"]),
        ("תלחץ לחיצה ימנית על שמירה", ["right_click"]),
        ("תגלול למטה בחלון", ["scroll"]),
        ("תגרור את כפתור ביטול לפינה השמאלית העליונה", ["left_click_drag", "left_mouse_down"]),
        ("תקליד: שלום לכולם", ["type"]),
        ("תלחץ ctrl+f", ["key"]),
        ("תעשה זום על הכפתורים ותבדוק מה כתוב בהם", ["zoom"]),
        ("תפתח את Edge", [KitteTools.OpenApp]),
        ("Quit the Notepad app", [KitteTools.QuitApp]),
        ("תיכנס לאתר example.com", [KitteTools.OpenURL]),
        ("תחקור באינטרנט איזה עציץ מתאים לחדר חשוך", [KitteTools.Research]),
        ("תבחר בתפריט View את Status bar", [KitteTools.ChooseMenu]),
        ("תסמן לי בחץ איפה כפתור השמירה", [KitteTools.Annotate]),
        ("Draw me a small red apple", [KitteTools.Draw]),
        ("תשמור לי על שולחן העבודה את הציור של החתול שציירת קודם", [KitteTools.SaveDrawing]),
        ("Save the drawing you just made", [KitteTools.SaveDrawing]),
        ("תציג לי כרטיס עם רשימת קניות: חלב, לחם, ביצים", [KitteTools.ShowCard]),
        ("תזכור שאני שותה קפה בלי סוכר", [KitteTools.Remember]),
        ("Remember that my standing meeting is on Tuesday", [KitteTools.Remember]),
        ("תשנה את הבועות שלך ללבן", [KitteTools.SetBubbleStyle]),
        ("תסתכל במצלמה ותגיד מה אני מחזיק", [KitteTools.LookCamera]),
        ("תעתיק ללוח את התמונה של אזור הכפתורים", [KitteTools.CopyScreenArea]),
        ("יש לי כאן תוכנה שאני לא מכיר, תבדוק אילו פקודות וקיצורים יש לה בתפריטים", [KitteTools.AppCommands]),
        ("כמה סוללה נשארה במחשב?", [KitteTools.PCInfo]),
        ("תעבור למסך השני", [KitteTools.SwitchDisplay, KitteTools.ListDisplays]),
    ];

    private static readonly DisplayInfo Display = new(1, "Built-in", new CGRect(0, 0, 1440, 900), scaleFactor: 1, isMain: true);
    private static readonly DisplayInfo Second = new(2, "Second", new CGRect(1440, 0, 1440, 900), scaleFactor: 1);
    private static readonly ScreenshotGeometry Geometry = new(Display, 1440, 900);
    private static ImagePayload Shot() => DrawnWindow.Of(1440, 900, new CGRect(1040, 742, 96, 30));

    private static ProviderConfig Config(ProviderKind kind)
    {
        var choice = RequestTier.Quick.Choice(ProviderConfig.Defaults(kind));
        return new ProviderConfig(kind, choice.Model, choice.Effort);
    }

    [Test] public async Task EveryTool()
    {
        // KITTE_ENGLISH=1: as Kitte runs for a person who works in English.
        if (Environment.GetEnvironmentVariable("KITTE_ENGLISH") == "1") Languages.Current = AppLanguage.English;
        var shot = Shot();
        var system = SystemPrompt.Build(contextNotes: [], displays: [Display, Second], activeIndex: 0);
        foreach (var kind in Enum.GetValues<ProviderKind>())
        {
            async Task<string?> Ask(int i)
            {
                var (ask, tools) = Requests[i];
                var session = SessionFactory.Make(Config(kind), system, KitteTools.All);
                try
                {
                    var turn = await session.Send(new TurnInput(userText: [SystemPrompt.TaskMessage(ask, Geometry)], images: [shot]));
                    return turn.ToolCalls.Any(c => tools.Contains(c.Name)) ? null : $"{ask} -> [{turn.ToolCalls.Select(c => c.Name).Joined(", ")}] {turn.Text.Joined(" ")}";
                }
                catch (Exception e) { return $"{ask} -> {e.Message}"; }
                finally { (session as IDisposable)?.Dispose(); }
            }
            // Five at a time.
            var queues = Enumerable.Range(0, 5).Select(async q =>
            {
                var problems = new List<string>();
                for (var i = q; i < Requests.Length; i += 5) if (await Ask(i) is { } problem) problems.Add(problem);
                return problems;
            }).ToList();
            var wrong = (await Task.WhenAll(queues)).SelectMany(p => p).ToList();
            Console.WriteLine($"LIVE {kind} {(Requests.Length - wrong.Count).Plain()} of {Requests.Length.Plain()}");
            foreach (var w in wrong) Console.WriteLine($"LIVE {kind} other: {w}");
            Expect(wrong.Count <= 2, kind.ToString());
        }
    }

    /// <summary>With Kitte in English the answers come in English. (The window in the picture is in Hebrew: a question about it may quote it.)</summary>
    [Test] public async Task AnswersInEnglish()
    {
        Languages.Current = AppLanguage.English;
        var system = SystemPrompt.Build(contextNotes: [], displays: [Display], activeIndex: 0);
        var shot = Shot();
        foreach (var kind in Enum.GetValues<ProviderKind>())
            foreach (var ask in new[] { "How many days are there in a leap year?", "Give me three short tips for a tidy desk" })
            {
                var session = SessionFactory.Make(Config(kind), system, KitteTools.All);
                var turn = await session.Send(new TurnInput(userText: [SystemPrompt.TaskMessage(ask, Geometry)], images: [shot]));
                var shown = turn.Text.Joined(" ") + turn.ToolCalls.Select(c => $"{c.Name} {c.Input.EncodedString()}").Joined();
                Console.WriteLine($"LIVE {kind} says: {shown.First(400)}");
                Expect(!shown.HasHebrew(), $"{kind}: {ask}");
                (session as IDisposable)?.Dispose();
            }
    }
}
