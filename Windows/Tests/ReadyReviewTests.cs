namespace Kitte.Tests;

/// <summary>What the last review before the trial found.</summary>
public sealed class ReadyReviewTests
{
    [Test] public void WordsAboutTheAnswerOrThePageGoToTheBrain()
    {
        foreach (var t in new[] { "תן לי דוגמאות", "תראה לי דוגמאות", "give me examples", "open the guide", "start the tour" }) Expect(GuideTalk.Asks(t) is null, t);
    }

    [Test] public void MoreThanADemonstration()
    {
        foreach (var t in new[] { "תלמד איך אני כותב ותענה לו בסגנון שלי", "learn how I write from my sent mails and draft an answer", "תלמד איך אני כותב מתוך המיילים שלי", "watch how I name files, then rename these" })
            Expect(TeachingTalk.Begins(t) is null, t);
    }

    [Test] public void NumbersThatMayBePersonal()
    {
        foreach (var t in new[] { "123456782", "12-345678-2", "4580 1234 5678 9012", "0521234567", "052-123-4567" }) Expect(Memory.HasPersonalNumber(t), t);
        foreach (var t in new[] { "2026-12-24", "24-12-2026", "השקיה 14-20 בדצמבר", "1500000", "10:30", "דוח 2026" }) Expect(!Memory.HasPersonalNumber(t), t);
        Same(Memory.WithoutNumbers("המספר הוא 123456782 תודה"), "המספר הוא <number> תודה");
    }

    [Test] public void ANumberInPartsIsNotShown()
    {
        var d = new Demonstration("");
        foreach (var p in new[] { "4580", "1234", "5678", "9012" })
        {
            d.Add(new Demonstration.Act.Typed(p), app: "Form");
            d.Add(new Demonstration.Act.Keys("tab", 1), app: "Form");
        }
        d.Add(new Demonstration.Act.Typed("שלום"), app: "Form");
        d.Add(new Demonstration.Act.Said("הטלפון הוא 0521234567"));
        Expect(!d.Described.Has("4580") && !d.Described.Has("9012") && !d.Described.Has("052") && d.Described.Has("שלום"));
        var small = new Demonstration("");
        foreach (var p in new[] { "3", "1500" })
        {
            small.Add(new Demonstration.Act.Typed(p), app: "Form");
            small.Add(new Demonstration.Act.Keys("tab", 1), app: "Form");
        }
        Expect(small.Described.Has("1500"));
    }

    private sealed class Selected : IElementProvider
    {
        public TextSelection? Now;
        public Task<UISnapshot?> Snapshot() => Task.FromResult<UISnapshot?>(new UISnapshot("Word", "Letter"));
        public Task<TextSelection?> Selection() => Task.FromResult(Now);
    }

    /// <summary>Kitte worked in Edge; now the user selects something in Word.</summary>
    [Test] public async Task SelectedTextIsReplacedWhereTheUserIs()
    {
        var d = new ApprovalDelegate { Opens = new RiskContext("msedge.exe", "Edge") };
        var input = new FakeInput();
        var marked = new Selected();
        var s = new FakeSession([ToolTurn(Tool(KitteTools.OpenApp, Obj(("name", "Edge")))), EndTurn("ok"), ToolTurn(Tool(KitteTools.ReplaceSelection, Obj(("text", "short"), ("last", true))))]);
        var loop = new AgentLoop(s, new FakeScreen(), input, d, new SafetyPolicy(), QuickWithLooks) { Elements = marked };
        await loop.Run("open Edge");
        d.Context = new RiskContext("winword.exe", "Word");
        marked.Now = TextSelection.From("a long text", editable: true);
        input.OnPerform = op => { if (op is InputOperation.Paste) marked.Now = null; };
        Same<AgentOutcome>(await loop.Run("shorten it"), new AgentOutcome.Completed(Say("סיימתי", "Done")));
        Same<IReadOnlyList<InputOperation>>(input.Ops, [new InputOperation.Paste("short")]);
        Expect(loop.EndedWithStep);
    }

    /// <summary>Selected while Kitte works, with words about it.</summary>
    [Test] public async Task ASelectionMadeMeanwhileComesWithTheWords()
    {
        var input = new FakeInput();
        var marked = new Selected();
        var s = new FakeSession([ToolTurn(At("left_click", 100, 50)), EndTurn("ok"), EndTurn("ok"), EndTurn("ok")]);
        var loop = new AgentLoop(s, new FakeScreen(), input, new ApprovalDelegate(), new SafetyPolicy(), QuickWithLooks) { Elements = marked };
        input.OnPerform = _ =>
        {
            marked.Now = TextSelection.From("the new paragraph", editable: true);
            loop.Interject("shorten this");
        };
        await loop.Run("tidy the page");
        var all = s.Inputs.Skip(1).SelectMany(i => i.UserText.Concat(i.ToolResults.SelectMany(r => r.Content).OfType<ResultContent.Text>().Select(t => t.Value))).Joined("\n");
        Expect(all.Has("the new paragraph"));
    }

    [Test] public void TheFirstPictureIsAskedAbout()
    {
        var p = new ScreenWatch(1, "The download is complete", "", region: null, minutes: null).FirstPrompt(AppLanguage.Hebrew);
        Expect(p.Has("The download is complete") && p.Has("Hebrew"));
    }
}
