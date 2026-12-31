namespace Kitte.Core;

public sealed partial class AgentLoop
{
    /// <summary>A number the way Swift writes a Double: "5000.0".</summary>
    private static string Exact(double d) => d.Plain(d == Math.Round(d) ? "0.0" : null);

    private void Started(ToolCall call, string summary, string symbol, RiskLevel risk = RiskLevel.None) =>
        // (What is typed is shown as it goes: never a key.)
        Emit(new AgentEvent.ActionStarted(call.Id, SafetyPolicy.WithoutKeys(summary), symbol, risk));
    private void Finished(ToolCall call, bool success, string? message = null) => Emit(new AgentEvent.ActionFinished(call.Id, success, message));

    internal async Task<ToolResult> Perform(ComputerAction action, ToolCall call, CancellationToken cancel = default)
    {
        if (Geometry is not { } geo) throw new ActionRefused("Take a screenshot first.");
        foreach (var p in action.PointsToValidate)
            if (!geo.Contains(p)) throw new ActionFailed($"coordinate ({Exact(p.X)}, {Exact(p.Y)}) is outside the screenshot ({geo.ImageWidth.Plain()}x{geo.ImageHeight.Plain()}).");

        switch (action)
        {
            case ComputerAction.Screenshot:
                // Asked for right after a result that already carried a fresh
                // image (open_app, a zoom-free batch end), with nothing done since.
                if (lastScreenContentAt is { } at && Since(at) < 1.0)
                    return ToolResult.Text(call, "The screenshot in the previous result is current (nothing happened since).");
                return new ToolResult(call.Id, call.Toolset, await ScreenContent(cancel));

            case ComputerAction.Zoom(var zoomed):
            {
                Started(call, action.Summary, action.SymbolName);
                settling = call.Id;
                HeadOn();
                var rect = geo.GlobalRect(zoomed);
                if (rect.IsEmpty) throw new ActionFailed($"The region is outside the screenshot ({geo.ImageWidth}x{geo.ImageHeight}).");
                Emit(new AgentEvent.FocusRegion(rect));
                ImagePayload img;
                try { img = await Screen.CaptureRegion(rect, geo.Display, Options.Limits); }
                finally { settling = null; }
                Finished(call, true);
                return new ToolResult(call.Id, call.Toolset, [new ResultContent.Image(img)]);
            }

            case ComputerAction.CursorPosition:
            {
                var g = Input.CursorLocation();
                if (!geo.Display.Frame.Contains(g)) return ToolResult.Text(call, $"The cursor is on another display (global {N(g.X)}, {N(g.Y)}).");
                var p = geo.ToScreenshot(g);
                return ToolResult.Text(call, $"X={N(Math.Round(p.X, MidpointRounding.AwayFromZero))}, Y={N(Math.Round(p.Y, MidpointRounding.AwayFromZero))}");
            }

            case ComputerAction.Wait(var seconds):
                Started(call, action.Summary, action.SymbolName);
                settling = call.Id;
                HeadOn();
                // Short waits are for loading: watch the screen and go on once it
                // is still. Longer ones may be what the user asked for ("wait 30
                // seconds"), so they run in full.
                if (seconds <= SmartWaitLimit && !Following && Pace.Quick && await RestOfWords(cancel) is { } words)
                {
                    Finished(call, true);
                    return ToolResult.Text(call, words);
                }
                if (seconds <= SmartWaitLimit || Following)
                    await Screen.WaitUntilQuiet(Following ? Math.Min(seconds, 2) : seconds);
                else
                {
                    // Until something new is said: the user is not left without
                    // an answer for the rest of it.
                    var end = DateTime.UtcNow.AddSeconds(seconds);
                    double Rest() => (end - DateTime.UtcNow).TotalSeconds;
                    while (Rest() > 0 && pendingNotes.Count == 0 && pendingInterjections.Count == 0 && !stopRequested)
                        await Nap(Math.Max(0.01, Math.Min(0.2, Rest())), cancel);
                    var left = Rest();
                    if (left > 0.5 && !stopRequested)
                    {
                        Finished(call, true);
                        return ToolResult.Text(call, $"The wait was cut short because the user spoke ({N(Math.Round(left, MidpointRounding.AwayFromZero))} seconds were left). Deal with what they said first; wait for the rest only if it is still needed.");
                    }
                }
                CheckStop(cancel);
                Finished(call, true);
                return ToolResult.Text(call, "OK");
        }

        // Inside a stroke (button held), moves run back to back: no preview
        // pause, no waiting for the screen; it is checked on release.
        if (strokeHeld && action is ComputerAction.MouseMove(var stroke))
        {
            var global = geo.Landing(stroke);
            Started(call, action.Summary, action.SymbolName);
            Delegate?.StrokeMoved(global);
            try { await Input.Perform(new InputOperation.Move(global)); }
            catch (Exception e)
            {
                Finished(call, false, e.Message);
                throw;
            }
            Finished(call, true);
            return ToolResult.Text(call, "OK");
        }

        // Input actions: policy, confirmation, preview, then perform.
        CGPoint? target = action.TargetPoint is { } aim ? geo.Landing(aim) : null;
        // A click is judged by the app it lands in; keys go to the app in front.
        CGPoint? clickPoint = action switch
        {
            // Without a place it lands where the pointer already is.
            ComputerAction.Click when target is null => Input.CursorLocation(),
            ComputerAction.Click or ComputerAction.LeftMouseDown or ComputerAction.LeftMouseUp => target,
            // A drag acts on what it takes hold of.
            ComputerAction.Drag { From: var from } => geo.Landing(from),
            _ => null,
        };
        var context = Placed(Delegate?.RiskContext(clickPoint) ?? new RiskContext());
        if (context.SecurityPane && clickPoint is { } on) context.OnSwitch = lastSwitches.Any(f => f.InsetBy(-6, -6).Contains(on));
        // Pressed by its name: judged by that name, also when the app does not
        // say what is under the point.
        var labelSeen = context.TargetLabel;
        if (pressing is { } pressed && (labelSeen is null || Policy.LabelReason(labelSeen, context) is null && Policy.LabelReason(pressed, context) is not null)) context.TargetLabel = pressed;
        context.Pasting = pastingOver is not null;
        // Another app came to the front since the model looked (the user or
        // another program switched): the click or keys would land elsewhere.
        if (!actedSinceLook && frontAtLook is { } seenApp && Delegate?.RiskContext().FrontmostAppId is { } nowApp
            && nowApp != seenApp && !SystemUI.Contains(nowApp) && !SystemUI.Contains(seenApp)
            && action is ComputerAction.Click or ComputerAction.Key or ComputerAction.Type or ComputerAction.Drag or ComputerAction.LeftMouseDown)
        {
            var name = Delegate?.RiskContext().FrontmostAppName ?? nowApp;
            Started(call, action.Summary, action.SymbolName);
            Finished(call, false, Say($"{name} עלה לחזית", $"{name} came to the front"));
            return ToolResult.Text(call, $"Not sent: {name} came to the front since your last screenshot (the user or another program switched apps), so this would land in the wrong place. Look at the new screen and bring the right app forward first.", isError: true);
        }
        if (inTheWay is { } blocker)
            return NotSent(action, call, blocker, $"Not sent: {blocker} got in the way of the step before. Take a screenshot first.");
        // The same for the window under a click: another one may cover it now.
        WindowOwner? landsIn = null;
        switch (action)
        {
            case ComputerAction.Click or ComputerAction.Drag or ComputerAction.LeftMouseDown:
            {
                if ((clickPoint ?? target) is not { } p || Delegate?.WindowOwners().FirstOrDefault(w => w.Frame.Contains(p)) is not { } now) break;
                if (!actedSinceLook && ownersAtLook.FirstOrDefault(w => w.Frame.Contains(p)) is { AppId: { } was } seen && now.AppId is { } isNow && was != isNow)
                    return NotSent(action, call, now.Name, $"Not sent: a window of {now.Name} now covers the place you meant in {seen.Name} (the user or another program brought it up). Bring {seen.Name} forward (open_app) and look before you click or type. If it happens again, tell the user in one sentence.");
                // Along with a talk steps are written ahead: the user may have gone
                // to another app since, and it must not get them.
                if (Following && (actedSinceLook || blind > 0) && workApp is { } work && now.AppId is { } id && id != work.Id && !SystemUI.Contains(id))
                    return NotSent(action, call, now.Name, $"Not sent: {now.Name} is there now, not {work.Name}: the user went to another app. If they left the subject, leave them alone (reply only \"-\") until they are back. If they go on with it, bring {work.Name} forward (open_app) and look first.");
                // The place may still show the work, but they are at another app
                // beside it: a click would take them out of it.
                if (Following && (actedSinceLook || blind > 0) && Elsewhere is { } there)
                    return NotSent(action, call, there, $"Not sent: the user is in {there} now. If they left the subject, leave them alone (reply only \"-\") until they are back. If they go on with it, bring {workApp?.Name ?? "the app"} forward (open_app) and look first.");
                landsIn = now;
                break;
            }
            case ComputerAction.Key or ComputerAction.Type or ComputerAction.HoldKey:
                if (clickedOwner is { AppId: { } clickedId } clicked && context.FrontmostAppId is { } front && front != clickedId && !SystemUI.Contains(front))
                {
                    var name = context.FrontmostAppName ?? front;
                    return NotSent(action, call, name, $"Not sent: you clicked in {clicked.Name}, but {name} is in front now and would get the keys. Look at the screen; if {clicked.Name} is still the right place, bring it forward (open_app) first.");
                }
                break;
        }
        actedSinceLook = true;
        // (Selected text is where the user is: that is the place now.)
        if (action is ComputerAction.Key or ComputerAction.Type or ComputerAction.HoldKey
            && pastingOver is null && workApp is { } place && context.FrontmostAppId is { } frontID && frontID != place.Id && !SystemUI.Contains(frontID))
        {
            var front = context.FrontmostAppName ?? frontID;
            Started(call, action.Summary, action.SymbolName);
            Finished(call, false, Say($"{front} בחזית", $"{front} is in front"));
            return ToolResult.Text(call, $"Not sent: {front} is in front now (the user may be working in it), not {place.Name}. Bring {place.Name} forward (open_app), then send the keys again.", isError: true);
        }
        // The user just approved this step when the model asked: the button
        // that carries it out ("Pay", "Send") need not ask a second time. Another
        // button ("Delete account") was not part of that answer.
        var labelAsked = context.TargetLabel;
        string? usesApproval = null;
        if (modelApproval is { } approved && Since(approved.At) < 120
            && context.TargetLabel?.Trim().Lower() is { } button && Policy.LabelReason(button, context) is not null
            // (Not the way to the saved passwords: no answer opens it.)
            && !SafetyPolicy.ReachesCredentials(button)
            && (approved.Button == button || approved.Button is null && SafetyPolicy.Approval(approved.Summary, button)))
        {
            approved.Button = button;
            context.TargetLabel = null;
            context.Agreed = true;
        }
        else if (modelApproval is { } spoken && Since(spoken.At) < 120 && spoken.Button is null or "delete"
            && SafetyPolicy.KeyWord(action, context) is { } word && SafetyPolicy.Approval(spoken.Summary, word))
        {
            // The key that does it (Enter in a chat). One yes sends one message.
            context.Agreed = true;
            usesApproval = word;
        }
        // A weak model (a small local one) can click the same spot again and
        // again: the third identical input in a row is not sent.
        // (Scrolling and keys repeat on purpose; clicks and typing do not.)
        var repeatable = action is not (ComputerAction.Click or ComputerAction.Type);
        // (A tool's button, a drag, the same button, a drag: each is new work.)
        if (action is ComputerAction.Drag or ComputerAction.Key) { lastInput = ""; sameInputCount = 0; }
        if (!repeatable)
        {
            var sig = action.Summary;
            sameInputCount = sig == lastInput ? sameInputCount + 1 : 1;
            lastInput = sig;
            if (sameInputCount >= 3)
            {
                Started(call, action.Summary, action.SymbolName);
                Finished(call, false, Say("חוזר על עצמו", "Repeating itself"));
                return ToolResult.Text(call, "Not sent: this is the same action for the third time in a row, and repeating it has not helped. Do something different, or stop and tell the user in one sentence what you see. If the user only asked a question, just answer it with no action.", isError: true);
            }
        }
        var assessment = Policy.Assess(action, context);
        var line = CommandLine(action, context);
        // Name the button when UI Automation knows it: "לחיצה על "שלם"" reads better than coordinates.
        var summary = action.Summary;
        if (action is ComputerAction.Click && context.TargetLabel is { } label && label.CharCount() <= 40) summary = Say($"לחיצה על \"{label}\"", $"Click “{label}”");
        Started(call, summary, action.SymbolName, assessment.Level);

        if (assessment.Blocked)
        {
            Finished(call, false, Say("חסום", "Blocked"));
            throw new ActionRefused($"Blocked by the user's safety settings: {assessment.Reasons.Joined("; ")}. Do not try to work around this; tell the user.");
        }
        var step = Key(action, labelAsked);
        var approvedBefore = ApprovedAlready(step, context.FrontmostAppId);
        var approvedNow = approvedBefore;
        if (Policy.NeedsConfirmation(action, assessment)
            && !(line?.Approved ?? false) && !approvedBefore
            && !SafetyPolicy.ExplicitlyRequested(action, assessment, userWords.Joined(" ")))
        {
            Emit(new AgentEvent.Phase(AgentPhase.AwaitingConfirmation));
            // Only the app itself is the reason: the question is about working there.
            var entering = Policy.Mode == ConfirmationMode.RiskyOnly && line is null && assessment.Reasons.Count == 1 && assessment.Reasons[0] == SafetyPolicy.EntryReason(context);
            // A command is approved once, as a whole, when it is typed (or,
            // when typing did not ask, before the Enter that runs it).
            var request = new ConfirmationRequest(
                title: line is { } l ? Say($"להריץ במסוף: {l.Text}", $"Run in Terminal: {l.Text}") : entering ? EntryTitle(context) : summary,
                detail: entering ? EntryDetail : context.FrontmostAppName is { } inApp ? Say($"ב-{inApp}", $"in {inApp}") : "",
                reasons: assessment.Reasons,
                risk: assessment.Level,
                source: ConfirmationRequestSource.Policy,
                target: target);
            var decision = Delegate is { } asking ? await asking.Confirm(request) : new ConfirmationDecision.Deny("no UI");
            CheckStop(cancel);
            Emit(new AgentEvent.Phase(AgentPhase.Acting));
            if (decision is ConfirmationDecision.Deny(var reason))
            {
                Finished(call, false, Say("נדחה", "Denied"));
                typedCommand = null;
                modelApproval = null;
                throw new ActionRefused($"The user denied this action{Because(reason)}. Do not retry it; ask the user how to proceed.");
            }
            Admit(context);
            // The question can stay open for minutes. The answer was about this
            // app: if another one is there now, the click or keys would land in it.
            if (IsPaused)
            {
                await WaitWhilePaused();
                CheckStop(cancel);
            }
            approvedNow = true;
            var after = Delegate?.RiskContext(clickPoint) ?? new RiskContext();
            if (Policy.IsBlocked(after))
            {
                waitingApproval = (step, context.FrontmostAppId, DateTime.UtcNow);
                Finished(call, false, Say("חסום", "Blocked"));
                throw new ActionRefused($"Approved, but not sent: {after.FrontmostAppName ?? "a protected app"} is in front now, and Kitte never acts in it. If it asks the user for something, tell them and wait.");
            }
            if (after.TargetLabel != labelSeen && (after.TargetLabel ?? pressing) != labelAsked
                && (after.TargetLabel is { } a && Policy.LabelReason(a, context) is not null || labelAsked is { } b && Policy.LabelReason(b, context) is not null))
            {
                waitingApproval = (step, context.FrontmostAppId, DateTime.UtcNow);
                Finished(call, false, Say("המסך השתנה", "The screen changed"));
                throw new ActionFailed("Approved, but not clicked: what is under that place changed while the user was answering. Take a screenshot, find the button they approved, and click it.");
            }
            if (after.FrontmostAppId is { } id && context.FrontmostAppId is { } was && id != was && !SystemUI.Contains(id))
            {
                waitingApproval = (step, was, DateTime.UtcNow);
                var name = after.FrontmostAppName ?? id;
                Finished(call, false, Say($"{name} עלה לחזית", $"{name} came to the front"));
                throw new ActionFailed($"Approved, but not sent: {name} came to the front while the user was answering. Bring {context.FrontmostAppName ?? was} forward (open_app), look, and do exactly the same step again.");
            }
        }

        NoteCommand(action, line, asked: Policy.Mode != ConfirmationMode.EveryAction && Policy.NeedsConfirmation(action, assessment));

        CheckStop(cancel);
        settling = null;
        var before = DateTime.UtcNow;
        if (Delegate is { } showing) await showing.WillPerform(action, target, geo.Display);
        CheckStop(cancel);
        // Paused, or the user took the mouse, while the cursor was on its way.
        if (IsPaused && action.IsInput)
        {
            if (approvedNow) waitingApproval = (step, context.FrontmostAppId, DateTime.UtcNow);
            typedCommand = null;
            Finished(call, false, Say("נעצר לפני הביצוע", "Held before it was done"));
            throw new HeldByUser();
        }

        // The approval may have taken minutes, and the user goes on working.
        if (pastingOver is { } over && await ReadSelection() != over)
        {
            Finished(call, false, Say("הסימון השתנה", "The selection changed"));
            throw new ActionFailed("Not replaced: something else is selected now. Show the new text to the user instead, or look at the screen and select the old text again.");
        }

        var began = DateTime.UtcNow;
        try { await Input.Perform(Operation(action, geo)); }
        catch (Exception e)
        {
            typedCommand = null; // it may be there only in part
            Finished(call, false, e.Message);
            throw;
        }
        Finished(call, true);
        // New text is a new message: the button that sent the last one asks again.
        if (action is ComputerAction.Type && modelApproval?.Button is { } used && SafetyPolicy.CommitReason(used) is not null && SafetyPolicy.Approval("send", used)) modelApproval = null;
        if (usesApproval == "delete") { if (modelApproval is { } kept) kept.Button = "delete"; }
        else if (usesApproval is not null) modelApproval = null;
        if (landsIn is not null) clickedOwner = landsIn;
        switch (action)
        {
            case ComputerAction.LeftMouseDown:
                strokeHeld = true;
                NoteWorkApp();
                return ToolResult.Text(call, "OK");
            case ComputerAction.LeftMouseUp:
                strokeHeld = false;
                await Screen.WaitForScreen(began, 0.03);
                return ToolResult.Text(call, "OK");
        }
        var acted = DateTime.UtcNow;
        settling = call.Id;
        HeadOn();
        var brief = ScreenSettling.Brief(action);
        var ordinary = ScreenSettling.Work(action);
        var changed = Following ? await Screen.WaitForScreen(began, Math.Min(Options.SettleDelay, brief.Quiet), brief.Idle, brief.Quiet)
            : await Screen.WaitForScreen(began, Math.Min(Options.SettleDelay, ordinary.Minimum), ordinary.Idle, ordinary.Quiet);
        settling = null;
        Pace.Note?.Invoke($"step ms: cursor {(int)(began - before).TotalMilliseconds} act {(int)(acted - began).TotalMilliseconds} screen {(int)(DateTime.UtcNow - acted).TotalMilliseconds} changed {(changed is { } c ? c ? "yes" : "no" : "unknown")}");
        // The app a click brought forward (along with a talk not one the user
        // went to at that very moment).
        if (action is ComputerAction.Click or ComputerAction.Drag
            && (!Following || landsIn?.AppId is null || landsIn.AppId == Delegate?.RiskContext().FrontmostAppId)) NoteWorkApp();
        if (action is ComputerAction.Type(var typed) && !Following && Delegate is { } looking && await looking.TypingMissed(typed) == true)
        {
            missedTyping += 1;
            return ToolResult.Text(call, missedTyping == 1 ? TypingMissedText : TypingMissedAgainText);
        }
        if (changed == false && !Following && action.ExpectsVisibleChange) return ToolResult.Text(call, NoChangeText);
        return ToolResult.Text(call, "OK");
    }

    private static string Because(string? reason) => reason is null ? "" : ": " + reason;

    private ToolResult NotSent(ComputerAction action, ToolCall call, string inFront, string text)
    {
        inTheWay = inFront;
        Started(call, action.Summary, action.SymbolName);
        Finished(call, false, Say($"{inFront} עלה לחזית", $"{inFront} came to the front"));
        return ToolResult.Text(call, text, isError: true);
    }

    internal InputOperation Operation(ComputerAction action, ScreenshotGeometry geo)
    {
        var cursor = Input.CursorLocation();
        CGPoint Landing(CGPoint? p) => p is { } q ? geo.Landing(q) : cursor;
        return action switch
        {
            ComputerAction.Click a => new InputOperation.Click(a.Button, a.Count, Landing(a.At), a.Modifiers),
            ComputerAction.Drag a => new InputOperation.Drag(geo.Landing(a.From), geo.Landing(a.To), a.Modifiers),
            ComputerAction.MouseMove(var p) => new InputOperation.Move(geo.Landing(p)),
            ComputerAction.LeftMouseDown(var p) => new InputOperation.LeftDown(Landing(p)),
            ComputerAction.LeftMouseUp(var p) => new InputOperation.LeftUp(Landing(p)),
            ComputerAction.Scroll a => new InputOperation.Scroll(a.Direction, a.Amount, Landing(a.At), a.Modifiers),
            ComputerAction.Type(var text) => pastingOver is not null ? new InputOperation.Paste(text) : new InputOperation.TypeText(text),
            ComputerAction.Key a => new InputOperation.Key(a.Combo, a.Repeat),
            ComputerAction.HoldKey a => new InputOperation.HoldKey(a.Combo, a.Duration),
            _ => new InputOperation.Move(cursor), // looking and waiting move nothing
        };
    }
}
