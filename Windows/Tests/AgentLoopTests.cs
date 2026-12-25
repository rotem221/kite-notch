namespace Kitte.Tests;

public sealed partial class AgentLoopTests
{
    private static (AgentLoop Loop, FakeSession Session, FakeInput Input, FakeDelegate Delegate, FakeScreen Screen) MakeLoop(IReadOnlyList<ModelTurn> turns, SafetyPolicy? policy = null, FakeScreen? screen = null)
    {
        var session = new FakeSession(turns);
        var input = new FakeInput();
        var @delegate = new FakeDelegate();
        screen ??= new FakeScreen();
        return (new AgentLoop(session, screen, input, @delegate, policy ?? new SafetyPolicy(), Quick), session, input, @delegate, screen);
    }

    private static AgentOutcome Done(string text) => new AgentOutcome.Completed(text);
    private static bool PutOff(FakeSession s, int turn) => TextOf(s.Inputs[turn].ToolResults[0]) == AgentLoop.MoreSaidText;

    [Test] public async Task ClickMapsScreenshotPixelsToGlobalPoints()
    {
        var (loop, session, input, _, _) = MakeLoop([ToolTurn(At("left_click", 100, 50, "c1"), Call("screenshot", id: "s1")), EndTurn("done")]);
        Same(await loop.Run("click it"), Done("done"));
        // Image 500x250 over a 1000x500 display at x=100: 1 px = 2 points.
        Same<IReadOnlyList<InputOperation>>(input.Ops, [new InputOperation.Click(MouseButton.Left, 1, new CGPoint(300, 100), Modifiers.None)]);
        var first = session.Inputs[0];
        Same(first.Images.Count, 1);
        Expect(first.UserText[0].Has("click it"));
        var results = session.Inputs[1].ToolResults;
        Same(results.Select(r => r.ToolUseID), ["c1", "s1"]);
        Expect(results.All(r => r.Toolset == "computer"));
        Expect(Is(results[0], "OK"));
        // (The picture, then which app is in front: here the loop always has its delegate.)
        Expect(results[1].Content[0] is ResultContent.Image, "screenshot result has no image");
    }

    [Test] public async Task FailedActionHaltsTheRestOfTheBatch()
    {
        var (loop, session, input, _, _) = MakeLoop([ToolTurn(At("left_click", 900, 10, "bad"), Typing("x", "t"), Call("screenshot", id: "s")), EndTurn("ok")]);
        await loop.Run("go");
        Expect(input.Ops.Count == 0);
        var r = session.Inputs[1].ToolResults;
        Same(r.Count, 3);
        Expect(r[0].IsError);
        Same(TextOf(r[0]), "Error: coordinate (900.0, 10.0) is outside the screenshot (500x250).");
        Expect(r[1].IsError && Is(r[1], AgentLoop.HaltText));
        Expect(r[2].IsError && Is(r[2], AgentLoop.HaltText));
    }

    [Test] public async Task DriverErrorHaltsToo()
    {
        var (loop, session, input, _, _) = MakeLoop([ToolTurn(At("left_click", 10, 10, "a"), At("left_click", 20, 20, "b")), EndTurn("ok")]);
        input.FailNext = true;
        await loop.Run("go");
        var r = session.Inputs[1].ToolResults;
        Expect(r[0].IsError);
        Expect(Is(r[1], AgentLoop.HaltText));
        Expect(input.Ops.Count == 0);
    }

    [Test] public async Task DeniedConfirmationSkipsActionAndBatch()
    {
        var (loop, session, input, @delegate, _) = MakeLoop([ToolTurn(Typing("hello", "t"), Key("Return", "k")), EndTurn("ok")], new SafetyPolicy { Mode = ConfirmationMode.EveryAction });
        @delegate.Decisions = [new ConfirmationDecision.Deny("not now")];
        await loop.Run("type");
        Expect(input.Ops.Count == 0);
        Same(@delegate.Confirmations.Count, 1);
        var r = session.Inputs[1].ToolResults;
        Expect(r[0].IsError);
        Expect(TextOf(r[0])!.Has("not now"));
        Expect(Is(r[1], AgentLoop.DeniedHaltText));
    }

    [Test] public async Task RiskyShortcutAsksEvenInRiskyOnlyMode()
    {
        var (loop, _, input, @delegate, _) = MakeLoop([ToolTurn(Key("alt+F4")), EndTurn("ok")]);
        await loop.Run("quit");
        Same(@delegate.Confirmations.Count, 1);
        Same(@delegate.Confirmations[0].Risk, RiskLevel.Dangerous);
        Same(input.Ops.Count, 1); // approved by default in the fake
    }

    [Test] public async Task OpenModeNeverAsks()
    {
        var (loop, session, input, @delegate, _) = MakeLoop([
            ToolTurn(Key("alt+F4", "q")),
            ToolTurn(Tool("request_confirmation", Obj(("action_summary", "send"), ("risk", "high")), "c")),
            EndTurn("ok"),
        ], new SafetyPolicy { Mode = ConfirmationMode.Open });
        await loop.Run("quit");
        Expect(@delegate.Confirmations.Count == 0);
        Same(input.Ops.Count, 1);
        Expect(session.Inputs[0].UserText.Contains(SystemPrompt.OpenMode));
        Expect(TextOf(session.Inputs[2].ToolResults[0])!.Starts("approved"));
    }

    [Test] public async Task OpenModeStillLeavesBlockedAppsAlone()
    {
        var (loop, _, input, @delegate, _) = MakeLoop([ToolTurn(Typing("secret")), EndTurn("ok")], new SafetyPolicy { Mode = ConfirmationMode.Open });
        @delegate.Context = new RiskContext("keepass.exe", "KeePass");
        await loop.Run("x");
        Expect(input.Ops.Count == 0);
    }

    [Test] public async Task OtherModesDoNotMentionOpenMode()
    {
        var (loop, session, _, _, _) = MakeLoop([EndTurn("ok")]);
        await loop.Run("hello");
        Expect(!session.Inputs[0].UserText.Contains(SystemPrompt.OpenMode));
    }

    [Test] public async Task BlockedAppIsNeverTouched()
    {
        // (Credential Manager is what Keychain Access is on a Mac.)
        foreach (var context in new[] { new RiskContext("keepass.exe", "KeePass"), new RiskContext(SafetyPolicy.CredentialManager, "Credential Manager"), new RiskContext("explorer.exe", "מנהל האישורים") })
        {
            var (loop, session, input, @delegate, _) = MakeLoop([ToolTurn(Typing("secret")), EndTurn("ok")]);
            @delegate.Context = context;
            await loop.Run("x");
            Expect(input.Ops.Count == 0);
            Expect(@delegate.Confirmations.Count == 0);
            Expect(session.Inputs[1].ToolResults[0].IsError);
        }
    }

    [Test] public async Task StopDuringBatchStopsAndAnswersEveryCallNextTime()
    {
        var (loop, session, input, @delegate, _) = MakeLoop([ToolTurn(At("left_click", 10, 10, "a"), Typing("x", "b")), EndTurn("resumed")]);
        @delegate.OnWillPerform = _ => loop.Stop();
        Same(await loop.Run("go"), AgentOutcome.Stopped.It);
        Expect(input.Ops.Count == 0);
        Expect(input.Releases > 0);
        // The follow-up request first answers both pending tool calls.
        @delegate.OnWillPerform = null;
        Same(await loop.Run("continue"), Done("resumed"));
        var pending = session.Inputs[^1].ToolResults;
        Same(pending.Select(r => r.ToolUseID), ["a", "b"]);
        Expect(pending.All(r => r.IsError));
    }

    [Test] public async Task CorrectionMidBatchSkipsRestAndIsDelivered()
    {
        var (loop, session, input, @delegate, _) = MakeLoop([ToolTurn(At("left_click", 10, 10, "a"), Typing("x", "b")), EndTurn("ok")]);
        @delegate.OnWillPerform = n => { if (n == 1) loop.Interject("use the other window"); };
        await loop.Run("go");
        Same(input.Ops.Count, 1);
        var next = session.Inputs[1];
        Expect(Is(next.ToolResults[1], AgentLoop.CorrectionText));
        Expect(next.UserText.Any(t => t.Has("use the other window")));
    }

    /// <summary>Two replies with the same step, while the user goes on talking.</summary>
    private static async Task<(FakeInput Input, FakeSession Session)> SameStepTwice(ToolCall first, ToolCall second, string then)
    {
        var (loop, session, input, _, _) = MakeLoop([ToolTurn(first), ToolTurn(second), EndTurn("ok"), EndTurn("=")]);
        var n = 0;
        session.OnSend = _ =>
        {
            n += 1;
            const string start = "תפתח את התיקייה של הטיולים";
            if (n == 1) loop.Note(SpeechIntent.StillSpeaking(start), said: start);
            if (n == 2) loop.Note(SpeechIntent.StillSpeaking(start + " " + then), said: start + " " + then);
        };
        await loop.Run("תפתח את התיקייה");
        return (input, session);
    }

    private static ToolCall Search(string q, string id) => new(id, KitteTools.OpenURL, null, Obj(("url", $"https://example.com/search?q={q}")));

    [Test] public async Task AStepChosenAgainIsNotPutOffAgain()
    {
        var (_, session) = await SameStepTwice(Search("trips", "a"), Search("trips", "b"), then: "ותמיין לפי תאריך");
        Expect(PutOff(session, 1) && !PutOff(session, 2));
    }

    /// <summary>A click is seen at once and easily put right: it does not wait for the
    /// end of the sentence, unless the new words may turn it around.</summary>
    [Test] public async Task AClickGoesOnUnlessTheNewWordsMayTurnItAround()
    {
        var (on, _) = await SameStepTwice(At("left_click", 10, 10, "a"), At("left_click", 10, 10, "b"), then: "ותמיין לפי תאריך");
        Same(on.Ops.Count, 2);
        var (turned, session) = await SameStepTwice(At("left_click", 10, 10, "a"), At("left_click", 10, 10, "b"), then: "לא את השנייה");
        Expect(turned.Ops.Count == 1 && PutOff(session, 2));
    }

    [Test] public async Task AnotherStepOrTypingIsStillPutOff()
    {
        var (_, session) = await SameStepTwice(Search("trips", "a"), Search("pictures", "b"), then: "ותמיין לפי תאריך");
        Expect(PutOff(session, 1) && PutOff(session, 2));
        var (two, _) = await SameStepTwice(Typing("x", "a"), Typing("x", "b"), then: "ותמיין לפי תאריך");
        Expect(two.Ops.Count == 0);
    }

    [Test] public async Task ASiteOpensWhileTheUserIsStillTalking()
    {
        foreach (var (url, putOff) in new[] { ("www.example.com", false), ("https://example.com/a", false), ("https://example.com/search?q=half", true), ("mailto:a@example.com", true) })
        {
            var (_, session) = await SameStepTwice(new ToolCall("a", KitteTools.OpenURL, null, Obj(("url", url))), Call("wait", Obj(("duration", 0)), "b"), then: "ותבדוק מה חדש");
            Expect(PutOff(session, 1) == putOff, url);
        }
    }

    [Test] public async Task ALongWaitEndsWhenTheUserSpeaks()
    {
        foreach (var spokenRequest in new[] { true, false })
        {
            var (loop, session, _, _, _) = MakeLoop([ToolTurn(Call("wait", Obj(("duration", 60)), "w")), EndTurn("ok"), EndTurn("=")]); // "=": the look-back after an addition
            _ = MainActor.Start(async () =>
            {
                // (Once the wait is on: a busy computer may begin late.)
                while (session.Inputs.Count == 0) await MainActor.Sleep(0.01);
                await MainActor.Sleep(0.2);
                if (spokenRequest) loop.Note("open the calendar instead"); else loop.Interject("open the calendar instead");
            });
            var began = DateTime.UtcNow;
            Same(await loop.Run("go"), Done("ok"));
            Expect((DateTime.UtcNow - began).TotalSeconds < 5);
            Expect(session.Inputs[1].UserText.Any(t => t.Has("open the calendar instead")));
            Expect(TextOf(session.Inputs[1].ToolResults[0])!.Has("cut short"));
        }
    }

    [Test] public async Task ALongWaitWithNoWordsRunsInFull()
    {
        var (loop, session, _, _, _) = MakeLoop([ToolTurn(Call("wait", Obj(("duration", 5.5)), "w")), EndTurn("ok")]);
        var began = DateTime.UtcNow;
        await loop.Run("wait a little");
        Expect((DateTime.UtcNow - began).TotalSeconds >= 5.4);
        Expect(Is(session.Inputs[1].ToolResults[0], "OK"));
    }

    [Test] public async Task PauseHaltsBatchUntilResumed()
    {
        var (loop, session, input, @delegate, _) = MakeLoop([ToolTurn(At("left_click", 10, 10, "a"), At("left_click", 20, 20, "b")), EndTurn("ok")]);
        @delegate.OnWillPerform = n =>
        {
            if (n != 1) return;
            loop.Pause();
            _ = MainActor.Start(async () => { await MainActor.Sleep(0.02); loop.Resume(); });
        };
        Same(await loop.Run("go"), Done("ok"));
        Expect(input.Ops.Count == 0); // paused while the cursor was still on its way
        Same(TextOf(session.Inputs[1].ToolResults[1]), AgentLoop.TakeoverText);
    }

    /// <summary>Working together: the user's own clicks hold Kitte's next action, then it
    /// carries on by itself with a fresh look, and is told the user did something.</summary>
    [Test] public async Task UserWorkingHoldsThenContinuesWithAFreshLook()
    {
        var session = new FakeSession([ToolTurn(At("left_click", 10, 10, "a"), At("left_click", 20, 20, "b")), EndTurn("ok")]);
        var input = new FakeInput();
        var @delegate = new FakeDelegate();
        var loop = new AgentLoop(session, new FakeScreen(), input, @delegate, new SafetyPolicy(), QuickWithLooks);
        @delegate.OnWillPerform = n =>
        {
            if (n != 1) return;
            loop.YieldToUser();
            _ = MainActor.Start(async () => { await MainActor.Sleep(0.02); loop.EndYield(); });
        };
        Same(await loop.Run("go"), Done("ok"));
        Expect(input.Ops.Count == 0); // both clicks waited and were re-planned
        var held = session.Inputs[1].ToolResults[1];
        Same(TextOf(held), AgentLoop.UserWorkedText);
        Expect(HasImage(held)); // a fresh look
        Expect(!loop.IsPaused);
    }

    [Test] public async Task AutoScreenshotAttachedAfterInputBatch()
    {
        var session = new FakeSession([ToolTurn(At("left_click", 10, 10, "a")), EndTurn("ok")]);
        await new AgentLoop(session, new FakeScreen(), new FakeInput(), new FakeDelegate(), new SafetyPolicy(), QuickWithLooks).Run("go");
        // (On the Mac the loop holds its delegate weakly, so in that test it is gone
        // at once. Here it lives, and the line naming the app in front follows.)
        var content = session.Inputs[1].ToolResults[0].Content;
        Expect(content.Count >= 2 && content[1] is ResultContent.Image, "no screenshot attached");
    }

    [Test] public async Task ZoomCapturesRegionInGlobalPoints()
    {
        var (loop, session, _, _, screen) = MakeLoop([ToolTurn(Call("zoom", Obj(("region", [0, 0, 50, 25])))), EndTurn("ok")]);
        await loop.Run("read");
        Same(screen.Regions, [new CGRect(100, 0, 100, 50)]);
        Expect(session.Inputs[1].ToolResults[0].Content[0] is ResultContent.Image { Value.Width: 400 }, "no zoom image");
    }

    [Test] public async Task CursorPositionReportsScreenshotPixels()
    {
        var (loop, session, input, _, _) = MakeLoop([ToolTurn(Call("cursor_position")), EndTurn("ok")]);
        input.Cursor = new CGPoint(300, 100);
        await loop.Run("where");
        Expect(Is(session.Inputs[1].ToolResults[0], "X=100, Y=50"));
    }

    [Test] public async Task CustomTools()
    {
        var (loop, session, _, @delegate, _) = MakeLoop([
            ToolTurn(
                Tool("update_plan", Obj(("steps", [Obj(("title", "Open"), ("status", "done")), Obj(("title", "Send"), ("status", "pending"))]))),
                Tool("request_confirmation", Obj(("action_summary", "Send email to Dana"), ("risk", "high"))),
                Tool("ask_user", Obj(("question", "Which color?"))),
                Tool("annotate", Obj(("shapes", [Obj(("kind", "rect"), ("region", [0, 0, 50, 25]), ("text", "here"))]))),
                Tool("list_displays")),
            EndTurn("ok"),
        ]);
        await loop.Run("x");
        var r = session.Inputs[1].ToolResults;
        Expect(r.All(x => x.Toolset is null && !x.IsError));
        Expect(Is(r[1], "approved"));
        Expect(Is(r[2], "The user answered: blue"));
        Same(@delegate.Confirmations[0].Source, ConfirmationRequestSource.Model);
        Expect(@delegate.Events.Contains(new AgentEvent.Plan([new PlanStep(0, "Open", PlanStepStatus.Done), new PlanStep(1, "Send", PlanStepStatus.Pending)])));
        Same(@delegate.Annotations[0].Points, [new CGPoint(100, 0), new CGPoint(200, 50)]);
        Same(TextOf(r[4]), "0: Test, 1000x500 px at (100, 0), main, ACTIVE");
    }

    [Test] public async Task SwitchDisplayChangesCoordinateSpace()
    {
        var second = new DisplayInfo(2, "Second", new CGRect(1100, 0, 800, 600));
        var screen = new FakeScreen([FakeScreen.Display, second], (800, 600));
        var (loop, _, input, _, _) = MakeLoop([ToolTurn(Tool("switch_display", Obj(("index", 1)))), ToolTurn(At("left_click", 10, 10)), EndTurn("ok")], screen: screen);
        input.Cursor = new CGPoint(200, 200);
        await loop.Run("go");
        Same(loop.ActiveIndex, 1);
        Same<IReadOnlyList<InputOperation>>(input.Ops, [new InputOperation.Click(MouseButton.Left, 1, new CGPoint(1110, 10), Modifiers.None)]);
    }

    [Test] public async Task UserMarksGoIntoScreenshots()
    {
        var (loop, _, _, @delegate, screen) = MakeLoop([EndTurn("ok")]);
        @delegate.Marks = [new Annotation(AnnotationKind.Circle, [new CGPoint(200, 100), new CGPoint(260, 160)], byUser: true)];
        await loop.Run("what did I circle?");
        Same(screen.LastMarks.Count, 1);
    }

    [Test] public async Task RefusalFails()
    {
        var (loop, _, _, _, _) = MakeLoop([new ModelTurn(stopReason: new StopReason.Refusal("cyber"))]);
        Expect(await loop.Run("x") is AgentOutcome.Failed, "expected failure");
    }

    [Test] public async Task StepLimit()
    {
        var session = new FakeSession([.. Enumerable.Range(0, 5).Select(_ => ToolTurn(Call("cursor_position")))]);
        var loop = new AgentLoop(session, new FakeScreen(), new FakeInput(), new FakeDelegate(), new SafetyPolicy(), new AgentOptions(maxSteps: 3, settleDelay: 0));
        Same(await loop.Run("x"), AgentOutcome.StepLimit.It);
        Same(session.Inputs.Count, 3);
    }

    [Test] public async Task FollowUpKeepsConversation()
    {
        var (loop, session, _, _, _) = MakeLoop([EndTurn("first"), EndTurn("second")]);
        Same(await loop.Run("one"), Done("first"));
        Same(await loop.Run("two"), Done("second"));
        Same(session.Inputs.Count, 2);
        Expect(session.Inputs[1].UserText[0].Has("two"));
    }

    // Only here: a cancelled run is a token in C#, not a property of the task.

    [Test] public async Task CancellingTheRunStopsIt()
    {
        var (loop, session, input, _, _) = MakeLoop([ToolTurn(Call("wait", Obj(("duration", 60)), "w"), At("left_click", 10, 10, "c")), EndTurn("ok")]);
        using var cancel = new CancellationTokenSource();
        cancel.CancelAfter(100);
        var began = DateTime.UtcNow;
        Same(await loop.Run("go", cancel: cancel.Token), AgentOutcome.Stopped.It);
        Expect((DateTime.UtcNow - began).TotalSeconds < 5);
        Expect(input.Ops.Count == 0 && !loop.IsRunning && input.Releases > 0);
        // What did not run is answered next time.
        await loop.Run("go on");
        Same(session.Inputs[^1].ToolResults.Select(r => r.ToolUseID), ["w", "c"]);
    }
}

/// <summary>Another program brought Outlook forward between Kitte's look
/// and its click, and the typing landed in Outlook.</summary>
public sealed partial class AgentLoopTests
{
    [Test] public async Task TheFirstInputAfterASwitchIsNotSent()
    {
        var session = new FakeSession([ToolTurn(At("left_click", 100, 50, "c1"), Typing("שלום", "t1")), EndTurn("done")]);
        var input = new FakeInput();
        var @delegate = new FakeDelegate();
        session.OnSend = _ =>
        {
            // After the model looked (the first turn), Outlook comes forward.
            if (session.Inputs.Count == 1) @delegate.Context = new RiskContext("outlook.exe", "Outlook");
        };
        await new AgentLoop(session, new FakeScreen(), input, @delegate, new SafetyPolicy(), Quick).Run("click and type");
        Expect(input.Ops.Count == 0);
    }

    [Test] public async Task NoSwitchStillWorks()
    {
        var session = new FakeSession([ToolTurn(At("left_click", 100, 50, "c1"), Typing("שלום", "t1")), EndTurn("done")]);
        var input = new FakeInput();
        await new AgentLoop(session, new FakeScreen(), input, new FakeDelegate(), new SafetyPolicy(), Quick).Run("click and type");
        Expect(input.Ops.Count >= 2);
    }
}

/// <summary>Before ending a real piece of work, the brain looks back once over all
/// that was asked; a short task with no actions ends at once.</summary>
public sealed partial class AgentLoopTests
{
    private static readonly ModelTurn[] FourSteps = [.. Enumerable.Range(1, 4).Select(i => ToolTurn(At("left_click", i * 10, 10)))];

    [Test] public async Task AfterSeveralStepsItLooksBackOnce()
    {
        var session = new FakeSession([.. FourSteps, EndTurn("סיימתי"), ToolTurn(At("left_click", 50, 10)), EndTurn("סיימתי")]);
        var input = new FakeInput();
        Same(await new AgentLoop(session, new FakeScreen(), input, new FakeDelegate(), new SafetyPolicy(), Quick).Run("archive all the mails"), new AgentOutcome.Completed("סיימתי"));
        Expect(input.Ops.Count >= 5); // the step found in the look-back was done
    }

    [Test] public async Task TheFinalReplyIsShownOnce()
    {
        var session = new FakeSession([.. FourSteps, EndTurn("הכול הושלם: 5 מיילים"), EndTurn("=")]);
        var d = new FakeDelegate();
        Same(await new AgentLoop(session, new FakeScreen(), new FakeInput(), d, new SafetyPolicy(), Quick).Run("archive all the mails"), new AgentOutcome.Completed("הכול הושלם: 5 מיילים"));
        Same(d.Events.OfType<AgentEvent.AssistantText>().Select(e => e.Value), ["הכול הושלם: 5 מיילים"]);
    }

    [Test] public async Task APlainAnswerEndsAtOnce()
    {
        var session = new FakeSession([EndTurn("414")]);
        Same(await new AgentLoop(session, new FakeScreen(), new FakeInput(), new FakeDelegate(), new SafetyPolicy(), Quick).Run("18*23"), new AgentOutcome.Completed("414"));
        Same(session.Inputs.Count, 1);
    }
}

/// <summary>The answer's place may come on its own line or before the answer on the same line.</summary>
public sealed partial class AgentLoopTests
{
    [Test] public void OwnLine()
    {
        var (r, t) = AgentLoop.SplitAnchor("@10,20,110,70\nבדיסק D נשארו 5%");
        Same(r, new CGRect(10, 20, 100, 50));
        Same(t, "בדיסק D נשארו 5%");
    }

    [Test] public void SameLine()
    {
        var (r, t) = AgentLoop.SplitAnchor("@600,580,955,715 נשארו בדיסק של המחשב רק 5% מקום פנוי.");
        Expect(r is not null);
        Same(t, "נשארו בדיסק של המחשב רק 5% מקום פנוי.");
    }

    [Test] public void AfterTheAnswer()
    {
        var (r, t) = AgentLoop.SplitAnchor("הכי גבוה ביוני, 88.\n\n@1219,220,1275,503\nיוני: 88");
        Same(r, new CGRect(1219, 220, 56, 283));
        Same(t, "הכי גבוה ביוני, 88.\nיוני: 88");
        Same(AgentLoop.SplitAnchor("התשובה כאן\n@10,20,110,70").Text, "התשובה כאן");
        Same(AgentLoop.SplitAnchor("כתובת:\n@dana, 12, 3").Text, "כתובת:\n@dana, 12, 3");
    }

    [Test] public void NoAnchor() => Same(AgentLoop.SplitAnchor("סיימתי").Text, "סיימתי");
}

/// <summary>Keys after an app that did not come to the front are not sent (the fake
/// delegate cannot open apps, so open_app fails as a stuck app would).</summary>
public sealed partial class AgentLoopTests
{
    [Test] public async Task TheBatchStops()
    {
        var session = new FakeSession([ToolTurn(Tool("open_app", Obj(("name", "File Explorer")), "a"), Key("ctrl+n", "b")), EndTurn("לא הצלחתי")]);
        var input = new FakeInput();
        await new AgentLoop(session, new FakeScreen(), input, new FakeDelegate(), new SafetyPolicy(), Quick).Run("open the folder in File Explorer");
        Expect(input.Ops.Count == 0);
    }
}

/// <summary>When a part breaks mid-task, the task ends with a reason and nothing more is done.</summary>
public sealed partial class AgentLoopTests
{
    private sealed class DyingSession : IModelSession
    {
        public int ImageCount => 0;
        public int Sent;
        public Task<ModelTurn> Send(TurnInput input, CancellationToken cancel = default)
        {
            Sent += 1;
            return Sent == 1 ? Task.FromResult(ToolTurn(Key("Return", "a"))) : Task.FromException<ModelTurn>(new ProviderError.Silent(5));
        }
    }

    [Test] public async Task TheBrainDies()
    {
        var session = new DyingSession();
        var outcome = await new AgentLoop(session, new FakeScreen(), new FakeInput(), new FakeDelegate(), new SafetyPolicy(), Quick).Run("press return");
        Same(outcome, new AgentOutcome.Failed(new ProviderError.Silent(5).Message));
        Same(session.Sent, 2);
    }

    [Test] public async Task ScreenshotsStopWorking()
    {
        var session = new FakeSession([ToolTurn(Call("screenshot", id: "a"), Key("Return", "b")), EndTurn("לא רואה את המסך")]);
        var screen = new FakeScreen { FailCapturesAfter = 0 };
        var input = new FakeInput();
        await new AgentLoop(session, screen, input, new FakeDelegate(), new SafetyPolicy(), Quick).Run("press return");
        // Blind: the key after the failed look is not sent.
        Expect(input.Ops.Count == 0);
    }
}
