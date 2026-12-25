namespace Kitte.Tests;

/// <summary>With the real brain, on made-up mail (KITTE_LIVE=1; touches no screen).</summary>
[Live]
public sealed class LiveWholeRequestTests
{
    private static IEarlyModelSession Session(RequestTier tier)
    {
        var c = new ProviderConfig(ProviderKind.ClaudeCode, "claude-opus-5-6", "medium");
        var choice = tier.Choice(c);
        var display = new DisplayInfo(1, "Main", new CGRect(0, 0, 1800, 1169), scaleFactor: 1, isMain: true);
        return Require(SessionFactory.Make(c with { Model = choice.Model, Effort = choice.Effort }, SystemPrompt.Build(contextNotes: [], displays: [display], activeIndex: 0),
            KitteTools.All, Path.Combine(Path.GetTempPath(), "kite-live-whole")) as IEarlyModelSession);
    }

    [Test] public async Task TheStrongBrainTakesOverInTheMiddle()
    {
        var s = Session(RequestTier.Quick);
        var a = await s.Send(new TurnInput(userText: ["The user's code word is zebra. Reply only: ok"]));
        s.Use("claude-opus-5-6", "medium");
        var b = await s.Send(new TurnInput(userText: ["What was the code word? One word."]));
        var c = await s.Send(new TurnInput(userText: ["And again? One word."]));
        Console.WriteLine($"LIVE models: {a.Model ?? "?"} → {b.Model ?? "?"} → {c.Model ?? "?"} | {b.Text.Joined()} {c.Text.Joined()}");
        Expect(a.Model?.Has("sonnet") == true && b.Model?.Has("opus") == true && c.Model?.Has("opus") == true);
        Expect(b.Text.Joined().Lower().Has("zebra") && c.Text.Joined().Lower().Has("zebra"));
    }

    private const string Screen = """
        Screen elements (Microsoft Outlook, window "Inbox"):
        [folder "Inbox" (120,200)] [folder "Drafts" (120,230)] [folder "Archive" (120,260)] [search field (720,52)]
        [message "NOC · IT Alert: Disk space low on SRV-02" (560,200)] [message "דנה · סיכום פגישה" (560,260)]
        [message "NOC · IT Alert: Backup finished with warnings" (560,320)] [message "Monitoring · IT Alert: VPN tunnel down" (560,380)] [message "יואב · ארוחת צהריים" (560,440)]
        """;

    /// <summary>Said in the middle of preparing a (made-up) post.</summary>
    [Test] public async Task AProblemPointedOutComesFirst()
    {
        foreach (var (said, stops) in new[]
        {
            ("שומע יש לי בעיה עם התמונות לפני שאתה מפרסם רגע הן נראות מרוחות אז תעצור אל תפרסם עדיין", true),
            ("התמונות האלה נראות שבורות. ותכין את אותו פוסט גם ב-Instagram", false),
        })
        {
            var s = Session(RequestTier.Standard);
            const string screen = "Screen elements (Google Chrome, window \"Bakery page\"): [post \"Three winter cakes\" with 3 pictures (560,420)] [picture 1 (430,520)] [picture 2 (560,520)] [picture 3 (690,520)] [button \"New post\" (900,120)] [tab \"Instagram\" (300,20)]";
            var first = await s.Send(new TurnInput(userText: ["תכין פוסט חדש עם שלוש התמונות של העוגות מהפוסט האחרון" + SpeechIntent.LanguageHint(said), screen]));
            var t = await s.Send(new TurnInput([.. first.ToolCalls.Select(c => ToolResult.Text(c, "OK"))], ["[The user, while you were working]: " + said, screen]));
            Console.WriteLine($"LIVE said: {said} → {t.Text.Joined(" ")} | {t.ToolCalls.Select(c => $"{c.Name} {c.Input.EncodedString().First(120)}").Joined("; ")}");
            Expect(t.Text.Joined().Has("תמונ"), said);
            if (stops) Same(t.ToolCalls.Count, 0, said);
        }
    }

    [Test] public async Task AMisheardNameIsFoundOnTheScreen()
    {
        foreach (var tier in new[] { RequestTier.Quick, RequestTier.Deep })
            foreach (var said in new[] { "תפתח לי את המיילים האחרונים של IPL הרץ", "תחפש את כל המיילים שכתוב בכותרת הייתי על הרץ" })
            {
                var t = await Session(tier).Send(new TurnInput(userText: [said + SpeechIntent.LanguageHint(said), Screen]));
                var did = t.ToolCalls.Select(c => $"{c.Name} {c.Input.EncodedString()}").Joined("; ");
                Console.WriteLine($"LIVE {tier} {said} → {t.Text.Joined(" ")} | {did}");
                Expect(!did.Has("ask_user") && !did.Has("IPL") && !did.Has("הרץ"), said);
                Expect(did.Lower().Has("alert") || did.Has("560"), said);
            }
    }
}
