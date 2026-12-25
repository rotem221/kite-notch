namespace Kitte.Tests;

public sealed class ListedControls(IReadOnlyList<IReadOnlyList<UIElement>> readings) : IElementProvider
{
    /// <summary>What the screen shows at each reading; the last one stays.</summary>
    public List<IReadOnlyList<UIElement>> Readings = [.. readings];
    /// <summary>So many first readings were cut short.</summary>
    public int Partial;
    public Task<UISnapshot?> Snapshot()
    {
        var now = Readings[0];
        if (Readings.Count > 1) Readings.RemoveAt(0);
        Partial -= 1;
        return Task.FromResult<UISnapshot?>(new UISnapshot("Notepad", "Letter", elements: now, complete: Partial < 0));
    }
}

/// <summary>Clicking by name and checking inside a block (<c>press</c>, <c>expect</c>).</summary>
public sealed class NamedStepsTests
{
    private static UIElement Control(string label, double x, double y, string role = "button", string? value = null, bool enabled = true) =>
        new(role, label, new CGRect(x - 30, y - 10, 60, 20), value, enabled);
    private static readonly CGRect area = FakeScreen.Display.Frame;
    private static UISnapshot Shot(params UIElement[] e) => new("Notepad", "Letter", elements: e);

    private static async Task<(FakeInput Input, ApprovalDelegate Delegate, FakeSession Session, FakeScreen Screen)> Run(IReadOnlyList<IReadOnlyList<UIElement>> readings, ToolCall[] calls, Action<ApprovalDelegate, AgentLoop>? prepare = null)
    {
        var s = new FakeSession([ToolTurn(calls), EndTurn("ok")]);
        var i = new FakeInput();
        var d = new ApprovalDelegate();
        var screen = new FakeScreen();
        var loop = new AgentLoop(s, screen, i, d, new SafetyPolicy(), QuickWithLooks) { Elements = new ListedControls(readings) };
        prepare?.Invoke(d, loop);
        await loop.Run("write the letter");
        return (i, d, s, screen);
    }

    private static ToolCall Press(string name, (double X, double Y)? near = null) =>
        Tool("press", near is { } n ? Obj(("name", name), ("near", [n.X, n.Y])) : Obj(("name", name)));
    private static string Answers(FakeSession s) => s.Inputs[^1].ToolResults.SelectMany(r => r.Content).OfType<ResultContent.Text>().Select(t => t.Value).Joined("\n");
    private static InputOperation ClickAt(double x, double y) => new InputOperation.Click(MouseButton.Left, 1, new CGPoint(x, y), Modifiers.None);

    [Test] public async Task PressesWhatAppearsOnlyLater()
    {
        UIElement[] first = [Control("Format", 300, 100)], later = [.. first, Control("Save", 700, 300)];
        var (input, _, _, _) = await Run([first, first, first, later], [Press("Save")]);
        Same<IReadOnlyList<InputOperation>>(input.Ops, [ClickAt(700, 300)]);
    }

    [Test] public void OnlyTheWholeName()
    {
        Same(NamedTarget.Find("Save", Shot(Control("Save and send", 300, 100)), area), NamedTarget.Found.None.It);
        var save = Control("Save…", 300, 100);
        Same(NamedTarget.Find("save", Shot(save), area), new NamedTarget.Found.One(save));
        var hebrew = Control("\u200Fשמור", 300, 100);
        Same(NamedTarget.Find("שמור", Shot(hebrew), area), new NamedTarget.Found.One(hebrew));
    }

    [Test] public void AButtonAndItsTextAreOneThing()
    {
        UIElement b = Control("Save", 300, 100), t = Control("Save", 301, 100, role: "text");
        Same(NamedTarget.Find("Save", Shot(t, b), area), new NamedTarget.Found.One(b));
    }

    [Test] public async Task SeveralWithTheSameNameNeedAPlace()
    {
        UIElement[] two = [Control("Edit", 300, 100), Control("Edit", 300, 300)];
        var (none, _, s, screen) = await Run([two], [Press("Edit"), Typing("12")]);
        Expect(none.Ops.Count == 0);
        Expect(Answers(s).Has("2 controls are named") && screen.Captures == 2, "the brain is shown the screen");
        // (100, 150) in the picture is (300, 300) on the display.
        var (one, _, _, _) = await Run([two], [Press("Edit", (100, 150))]);
        Same<IReadOnlyList<InputOperation>>(one.Ops, [ClickAt(300, 300)]);
    }

    [Test] public async Task ADisabledOrHiddenOneIsNotPressed()
    {
        var (off, _, s, _) = await Run([[Control("Save", 300, 100, enabled: false)]], [Press("Save")]);
        Expect(off.Ops.Count == 0 && Answers(s).Has("disabled"));
        var (covered, _, t, _) = await Run([[Control("Save", 300, 100)]], [Press("Save")], (d, _) => d.Owners = [new WindowOwner(FakeScreen.Display.Frame, "onenote.exe", "OneNote")]);
        Expect(covered.Ops.Count == 0 && Answers(t).Has("covers"));
    }

    [Test] public async Task SendingByNameStillAsks()
    {
        // The app says nothing about what is under the point.
        var (denied, d, _, _) = await Run([[Control("Send", 300, 100)]], [Press("Send")], (d, _) => d.Decisions = [new ConfirmationDecision.Deny(null)]);
        Expect(d.Confirmations.Count == 1 && denied.Ops.Count == 0);
        var (sent, e, _, _) = await Run([[Control("Send", 300, 100)]], [Press("Send")]);
        Expect(e.Confirmations.Count == 1 && sent.Ops.Count == 1);
    }

    [Test] public async Task APictureOnAButtonDoesNotHideWhatItDoes()
    {
        var at = new CGPoint(300, 100);
        UIElement[] send = [Control("Send", 300, 100)];
        var (denied, d, _, _) = await Run([send], [Press("Send")], (d, _) => { d.Labels = new() { [at] = "paperplane" }; d.Decisions = [new ConfirmationDecision.Deny(null)]; });
        Expect(d.Confirmations.Count == 1 && denied.Ops.Count == 0);
        var (sent, e, _, _) = await Run([send], [Press("Send")], (d, _) => d.Labels = new() { [at] = "paperplane" });
        Expect(e.Confirmations.Count == 1 && sent.Ops.Count == 1);
        // Something else came to lie there while the user answered.
        var (moved, _, _, _) = await Run([send], [Press("Send")], (d, _) => { d.Labels = new() { [at] = "paperplane" }; d.OnConfirm = () => d.Labels = new() { [at] = "Delete" }; });
        Expect(moved.Ops.Count == 0);
    }

    [Test] public async Task APageReadInPartIsNotTrustedAtOnce()
    {
        static void Cut(ApprovalDelegate _, AgentLoop loop) => ((ListedControls)loop.Elements!).Partial = 2;
        // The first reading (after the look itself) stops before "Loading".
        UIElement[] some = [Control("Format", 300, 100)], all = [.. some, Control("Loading", 500, 300, role: "text")];
        var gone = Tool("expect", Obj(("text", "Loading"), ("gone", true), ("seconds", 0.4)));
        var (early, _, s, _) = await Run([some, some, all], [gone, At("left_click", 100, 50)], Cut);
        Expect(early.Ops.Count == 0 && Answers(s).Has("still shows"));
        var (went, _, _, _) = await Run([all, some], [gone, At("left_click", 100, 50)]);
        Same(went.Ops.Count, 1);
        // The second "Edit" comes only when the whole page is read.
        UIElement[] one = [Control("Edit", 300, 100)], two = [.. one, Control("Edit", 300, 300)];
        var (none, _, t, _) = await Run([one, one, two], [Press("Edit")], Cut);
        Expect(none.Ops.Count == 0 && Answers(t).Has("2 controls are named"));
    }

    [Test] public async Task AStepThatDidNotWorkStopsTheBlock()
    {
        var wait = Tool("expect", Obj(("text", "saved"), ("seconds", 0.3)));
        var (input, _, s, screen) = await Run([[Control("Format", 300, 100)]], [wait, At("left_click", 100, 50)]);
        Expect(input.Ops.Count == 0 && Answers(s).Has("does not show") && screen.Captures == 2);
        var (went, _, _, _) = await Run([[Control("Format", 300, 100)], [Control("Amount", 300, 100, role: "text", value: "12, Saved")]], [wait, At("left_click", 100, 50)]);
        Same(went.Ops.Count, 1);
    }

    [Test] public void OnItsOwnLineAndGone()
    {
        var s = Shot(Control("Amount 12, saved", 300, 100, role: "text"), Control("Amount 0", 300, 300, role: "text"));
        Expect(NamedTarget.Shows("saved", s, area, new CGPoint(500, 110)));
        Expect(!NamedTarget.Shows("saved", s, area, new CGPoint(500, 300)));
        Expect(NamedTarget.Shows("letter", s, area) && !NamedTarget.Shows("", s, area));
    }

    [Test] public async Task StoppingEndsTheWaitAtOnce()
    {
        var t = DateTime.UtcNow;
        await Run([[Control("Format", 300, 100)]], [Tool("expect", Obj(("text", "never"), ("seconds", 15)))], (d, loop) =>
            _ = MainActor.Start(async () => { await MainActor.Sleep(0.3); loop.Stop(); }));
        Expect((DateTime.UtcNow - t).TotalSeconds < 3);
    }
}
