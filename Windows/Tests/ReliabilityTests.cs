namespace Kitte.Tests;

/// <summary>Reliability: displays, terminal, typing.</summary>
public sealed class ReliabilityTests
{
    private static readonly DisplayInfo other = new(2, "Built-in", new CGRect(0, 0, 800, 400), scaleFactor: 1, isMain: true);
    private static readonly RiskContext terminal = new("windowsterminal.exe", "Terminal");
    private static readonly RiskContext browser = new("chrome.exe", "Google Chrome");

    private static (AgentLoop Loop, FakeSession Session, FakeInput Input, FakeDelegate Delegate, FakeScreen Screen) Make(IReadOnlyList<ModelTurn> turns, SafetyPolicy? policy = null)
    {
        var session = new FakeSession(turns);
        var input = new FakeInput();
        var @delegate = new FakeDelegate();
        var screen = new FakeScreen();
        return (new AgentLoop(session, screen, input, @delegate, policy ?? new SafetyPolicy(), Quick), session, input, @delegate, screen);
    }

    private static string Texts(ToolResult r) => r.Content.OfType<ResultContent.Text>().Select(t => t.Value).Joined("\n");
    private static ModelTurn[] Command(params ToolCall[] calls) => [ToolTurn(calls), EndTurn("ok")];

    // Displays

    [Test] public async Task ADisplayUnpluggedMidTaskMovesToTheOneLeft()
    {
        var (loop, session, _, @delegate, screen) = Make([ToolTurn(Call("screenshot", id: "s")), EndTurn("done")]);
        // Gone at the very moment of the second screenshot.
        screen.OnCapture = n => { if (n == 2) screen.DisplayList = [other]; };
        Same<AgentOutcome>(await loop.Run("go"), new AgentOutcome.Completed("done"));
        Same(loop.Displays[loop.ActiveIndex].Id, 2u);
        Expect(Texts(session.Inputs[1].ToolResults[0]).Has("is gone"));
        Expect(@delegate.Events.Any(e => e is AgentEvent.DisplaySwitched { Value.Id: 2 }));
    }

    [Test] public async Task TheNextRequestReadsTheDisplaysAgain()
    {
        var (loop, _, _, _, screen) = Make([EndTurn("one"), EndTurn("two")]);
        await loop.Run("a");
        screen.DisplayList = [other];
        Same<AgentOutcome>(await loop.Run("b"), new AgentOutcome.Completed("two"));
        Same(loop.Geometry?.Display.Id, 2u);
    }

    [Test] public async Task AnExtraDisplayDoesNotMoveTheWork()
    {
        var (loop, session, _, _, screen) = Make([ToolTurn(Call("screenshot", id: "s")), EndTurn("done")]);
        screen.OnCapture = n => { if (n == 1) screen.DisplayList = [other, FakeScreen.Display]; };
        await loop.Run("go");
        Same(loop.Displays[loop.ActiveIndex].Id, 1u);
        Expect(!Texts(session.Inputs[1].ToolResults[0]).Has("is gone"));
    }

    // Terminal

    [Test] public async Task ACommandIsApprovedOnceAsAWhole()
    {
        var (loop, _, input, @delegate, _) = Make(Command(Typing("uptime", "t"), Key("Return", "k")));
        @delegate.Context = terminal;
        await loop.Run("run it");
        Same(@delegate.Confirmations.Count, 1);
        Expect(@delegate.Confirmations.FirstOrDefault()?.Title.Has("uptime") == true);
        Same(input.Ops.Count, 2);
    }

    [Test] public async Task ADeniedCommandNeitherTypesNorRuns()
    {
        var (loop, _, input, @delegate, _) = Make(Command(Typing("uptime", "t"), Key("Return", "k")));
        @delegate.Context = terminal;
        @delegate.Decisions = [new ConfirmationDecision.Deny(null)];
        await loop.Run("run it");
        Expect(input.Ops.Count == 0);
    }

    [Test] public async Task ReturnAfterAnotherStepAsksAgain()
    {
        var (loop, _, _, @delegate, _) = Make(Command(Typing("uptime", "t"), Key("Up", "u"), Key("Return", "k")));
        @delegate.Context = terminal;
        await loop.Run("run it");
        Same(@delegate.Confirmations.Count, 2); // the command and the app; then the Enter, which runs another line
    }

    [Test] public async Task ASecondReturnAsks()
    {
        var (loop, _, _, @delegate, _) = Make(Command(Typing("uptime", "t"), Key("Return", "k"), Key("Return", "k2")));
        @delegate.Context = terminal;
        await loop.Run("run it");
        Same(@delegate.Confirmations.Count, 2);
    }

    [Test] public async Task ACommandWrittenInPiecesIsShownWhole()
    {
        var (loop, _, _, @delegate, _) = Make(Command(Typing("ls ", "a"), Typing("-la /tmp", "b"), Key("Return", "k")));
        @delegate.Context = terminal;
        await loop.Run("run it");
        Same(@delegate.Confirmations.Count, 2);
        Expect(@delegate.Confirmations.LastOrDefault()?.Title.Has("ls -la /tmp") == true);
    }

    [Test] public async Task ACommandTooLongToReadAsksAgainBeforeItRuns()
    {
        var (loop, _, _, @delegate, _) = Make(Command(Typing("echo " + new string('a', 400), "t"), Key("Return", "k")));
        @delegate.Context = terminal;
        await loop.Run("run it");
        Same(@delegate.Confirmations.Count, 2);
    }

    [Test] public async Task ApprovalForEveryActionStaysPerAction()
    {
        var (loop, _, _, @delegate, _) = Make(Command(Typing("uptime", "t"), Key("Return", "k")), new SafetyPolicy(ConfirmationMode.EveryAction));
        @delegate.Context = terminal;
        await loop.Run("run it");
        Same(@delegate.Confirmations.Count, 2);
    }

    // A window that jumps in front

    private static readonly WindowOwner term = new(new CGRect(100, 0, 600, 400), "windowsterminal.exe", "Terminal");
    private static readonly WindowOwner chrome = new(new CGRect(100, 0, 1000, 500), "chrome.exe", "Google Chrome");
    private static ModelTurn[] ClickTypeReturn() => Command(At("left_click", 100, 50, "c"), Typing("uptime", "t"), Key("Return", "k"));

    [Test] public async Task AWindowThatCoversTheTargetGetsNothing()
    {
        var (loop, session, input, @delegate, _) = Make(ClickTypeReturn());
        // Chrome counts as in front already at the look, with the terminal still on top.
        @delegate.Context = browser;
        @delegate.Owners = [term, chrome];
        @delegate.OwnersAfterLook = [chrome, term];
        await loop.Run("run it");
        Expect(input.Ops.Count == 0);
        Expect(session.Inputs[1].ToolResults.All(r => r.IsError));
    }

    [Test] public async Task AWindowThatJumpsUpAfterTheClickGetsNoKeys()
    {
        var (loop, session, input, @delegate, _) = Make(ClickTypeReturn());
        @delegate.Context = terminal;
        @delegate.Owners = [term, chrome];
        @delegate.OnWillPerform = _ => @delegate.Context = browser;
        await loop.Run("run it");
        Same(input.Ops.Count, 1); // the click only
        Expect(Texts(session.Inputs[1].ToolResults[1]).Has("Google Chrome is in front"));
    }

    [Test] public async Task AClickInTheSameWindowTypesAsBefore()
    {
        var (loop, _, input, @delegate, _) = Make(ClickTypeReturn());
        @delegate.Owners = [chrome, term];
        @delegate.Context = browser;
        await loop.Run("type it");
        Same(input.Ops.Count, 3);
    }

    // Typing

    [Test] public async Task TheBrainHearsWhenTypingDidNotLand()
    {
        var (loop, session, _, @delegate, _) = Make(Command(Typing("Yarden", "a"), Typing("Yarden Ivry", "b")));
        @delegate.Missed = true;
        await loop.Run("search");
        var r = session.Inputs[1].ToolResults;
        Same(Texts(r[0]), AgentLoop.TypingMissedText);
        Same(Texts(r[1]), AgentLoop.TypingMissedAgainText);
    }

    [Test] public void FieldTextIsComparedLoosely()
    {
        Same(TypingCheck.Missed("Yarden", ""), true);
        Same(TypingCheck.Missed("from:Yarden", "From: yarden"), false);
        Same(TypingCheck.Missed("8:00", "08:00"), false);
        Same(TypingCheck.Missed("24.12", "24/12/2026"), false);
        Same(TypingCheck.Missed("תוכנית עבודה", "\u200Fתוכנית עבודה"), false);
        Same(TypingCheck.Missed("a@b.co", "\uFFFC"), null);
        Same(TypingCheck.Missed("Yarden\n", ""), null);
        Same(TypingCheck.Missed("Yarden", null), null);
    }
}
