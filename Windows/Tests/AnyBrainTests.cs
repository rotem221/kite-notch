namespace Kitte.Tests;

public sealed class AnyBrainTests
{
    [Test] public void OldSettingsStillLoad()
    {
        var c = JSONFileStore.Decode<ProviderConfig>("""{"kind":"claudeCode","baseURL":"","model":"claude-opus-5-5","apiVersion":"","effort":"medium","maxTokens":16000,"useFallbacks":false,"showThinking":true,"maxImagesInHistory":40,"keepRecentImages":3}""");
        Expect(c.Kind == ProviderKind.ClaudeCode && c.Model == "claude-opus-5-5");
        Same(c.QuickModel, "claude-sonnet-5-5");
        // A brain Kitte no longer has: back to the usual one, the rest is kept.
        var s = JSONFileStore.Decode<AppSettings>("""{"maxSteps":7,"authMode":"none","provider":{"kind":"openAICompatible","baseURL":"http://localhost:11434/v1","model":"m"}}""");
        Expect(s.Provider == ProviderConfig.ClaudeCodeDefault && s.MaxSteps == 7);
        // Codex without the rest: its own defaults, and those stay as they were.
        Same(JSONFileStore.Decode<ProviderConfig>("""{"kind":"codex","effort":"high"}"""), ProviderConfig.CodexDefault with { Effort = "high" });
        Same(ProviderConfig.CodexDefault.Effort, "medium");
    }

    [Test] public void SearchResultsAreParsed()
    {
        const string html = """
        <a rel="nofollow" class="result__a" href="//duckduckgo.com/l/?uddg=https%3A%2F%2Fwww.example.co.il%2Fguide&amp;rut=x">מדריך &amp; טיפים</a>
        <a class="result__a" href="https://www.youtube.com/watch?v=1">video</a>
        <a class="result__a" href="https://kolzchut.org.il/he/page">כל זכות</a>
        """;
        var r = WebResearch.ParseResults(html);
        Same(r.Select(x => x.Url.ToString()), ["https://www.example.co.il/guide", "https://kolzchut.org.il/he/page"]);
        Same(r[0].Title, "מדריך & טיפים");
    }

    [Test] public void PageTextSkipsMenusAndScripts()
    {
        const string html = """
        <html><head><script>var x = "לא להופיע בטקסט בשום מקרה כאן";</script></head><body>
        <nav><a>תפריט ראשי של האתר עם הרבה קישורים</a></nav>
        <p>עגבניות שרי צריכות שש עד שמונה שעות שמש ביום כדי לגדול היטב.</p>
        <p>שותלים באביב, בעציץ בקוטר של שלושים סנטימטר לפחות.</p><footer>כל הזכויות שמורות לאתר הזה ולבעליו</footer></body></html>
        """;
        var t = WebResearch.ReadableText(html);
        Expect(t.Has("שש עד שמונה שעות"));
        Expect(t.Has("שותלים באביב"));
        Expect(!t.Has("var x") && !t.Has("תפריט ראשי") && !t.Has("כל הזכויות"));
    }

    /// <summary>The third identical click in a row is not sent.</summary>
    [Test] public async Task ThirdSameClickIsRefused()
    {
        var click = JSONValue.Object(("coordinate", [100, 50]));
        var session = new FakeSession([ToolTurn(Call("left_click", click)), ToolTurn(Call("left_click", click)), ToolTurn(Call("left_click", click)), EndTurn("לא הצלחתי")]);
        var input = new FakeInput();
        var loop = new AgentLoop(session, new FakeScreen(), input, new FakeDelegate(), new SafetyPolicy(), new AgentOptions(settleDelay: 0, autoScreenshotAfterBatch: false));
        await loop.Run("תלחץ");
        Same(input.Ops.OfType<InputOperation.Click>().Count(), 2);
        Expect(session.Inputs[^1].ToolResults[0].IsError);
    }

    [Test] public void RiskyMenuItemsGoThroughAClick()
    {
        Expect(AgentLoop.RiskyMenuItem("Move to Trash"));
        Expect(AgentLoop.RiskyMenuItem("Delete"));
        Expect(AgentLoop.RiskyMenuItem("מחק"));
        Expect(AgentLoop.RiskyMenuItem("Exit"));
        Expect(!AgentLoop.RiskyMenuItem("New Window"));
        Expect(!AgentLoop.RiskyMenuItem("חלון חדש"));
    }

    [Test] public void ToolsAreListed()
    {
        var names = KitteTools.All.Select(t => t.Name).ToList();
        Expect(names.Contains("choose_menu") && names.Contains("look_camera") && names.Contains("copy_screen_area"));
        Expect(names.Contains("update_plan"));
    }

    [Test] public void EnglishSentencesLeaveTheScreen()
    {
        var r = AgentLoop.SplitStatus("Mail 1 → תמיכה. Adding the task, then opening mail 2.  מוסיף משימה לתמיכה.", request: "תעבור על המיילים");
        Same(r.Shown, "מוסיף משימה לתמיכה.");
        Expect(r.Aside.Has("Adding the task"));
        Same(AgentLoop.SplitStatus("פותח את Google Chrome.", request: "תפתח כרום").Shown, "פותח את Google Chrome.");
        Same(AgentLoop.SplitStatus("Opening Chrome.", request: "open chrome").Shown, "Opening Chrome.");
        Same(AgentLoop.SplitStatus("פותח את Google Chrome. ממתין לטעינה.", request: "תפתח כרום").Shown, "פותח את Google Chrome. ממתין לטעינה.");
    }
}
