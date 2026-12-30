using System.Threading.Channels;

namespace Kitte.Core;

public sealed partial class AgentLoop
{
    // MARK: Batch execution

    /// <summary>One reply's calls being carried out, in order.</summary>
    internal sealed class Batch
    {
        public readonly List<ToolResult> Results = [];
        public string? Halt;
        public bool ChangedScreen;
        public bool EndedWithImage;
        /// <summary>Nothing more of it will run.</summary>
        public bool IsDone;
    }

    internal async Task<IReadOnlyList<ToolResult>> Execute(IReadOnlyList<ToolCall> calls, CancellationToken cancel = default)
    {
        var batch = new Batch();
        foreach (var call in calls) await Step(call, batch, cancel);
        return await Finish(batch, cancel);
    }

    /// <summary>The words that go with a step: Hebrew on the screen, English notes aside.</summary>
    private void ShowStep(string text, string request)
    {
        var (shown, aside) = SplitStatus(text, request);
        if (aside.Length > 0) Emit(new AgentEvent.Thinking(aside));
        if (shown.Length > 0) Emit(new AgentEvent.AssistantText(shown));
    }

    /// <summary>One model call. When the model can say its actions as it writes them,
    /// they are carried out meanwhile, one after the other through the same
    /// checks (stop, pause, corrections, approvals), and the results come
    /// back with the turn; null results: nothing was started.</summary>
    private async Task<(ModelTurn Turn, IReadOnlyList<ToolResult>? Results)> Think(TurnInput input, string request, CancellationToken cancel)
    {
        if (Session is not IEarlyModelSession session) return (await Session.Send(input, cancel), null);
        var batch = new Batch();
        var pipe = Channel.CreateUnbounded<EarlyPart>();
        // The hands' own: they are cancelled only while the brain is still writing.
        var hands = new CancellationTokenSource();
        List<ToolCall> started = [];
        written.Clear();
        settling = null;
        // Along with a talk the hands may still be at the steps before these.
        var before = inHand;
        var worker = MainActor.Start(async () =>
        {
            try
            {
                await foreach (var part in pipe.Reader.ReadAllAsync())
                {
                    if (before is { } b)
                    {
                        before = null;
                        await b.Worker;
                        if (b.Batch.Halt is { } halt) batch.Halt = $"Not executed: a step before it went differently ({halt}) Look first.";
                    }
                    switch (part)
                    {
                        case EarlyPart.Words(var t):
                            await WaitWhilePaused();
                            if (!stopRequested) ShowStep(t, request);
                            break;
                        case EarlyPart.Call(var call):
                            // Held while it was thinking: go on from there, as before.
                            if (batch.Results.Count == 0) await WaitWhilePaused();
                            if (!stopRequested && batch.Halt is null) Emit(new AgentEvent.Phase(AgentPhase.Acting));
                            await Step(call, batch, hands.Token);
                            break;
                        case EarlyPart.Trouble: break; // (told at once, below)
                        case EarlyPart.Drawing(var call):
                            if (batch.Halt is not null || stopRequested || IsPaused) break;
                            Emit(new AgentEvent.Phase(AgentPhase.Acting));
                            DrawSoFar(call);
                            break;
                    }
                }
            }
            finally { batch.IsDone = true; }
        });
        // Every call gets a result, also those a stop left in the pipe.
        async Task<IReadOnlyList<ToolResult>> Settle(IReadOnlyList<ToolCall> calls)
        {
            pipe.Writer.TryComplete();
            await worker;
            var answered = batch.Results.Select(r => r.ToolUseID).ToHashSet(StringComparer.Ordinal);
            foreach (var call in calls)
                if (!answered.Contains(call.Id)) batch.Results.Add(ToolResult.Text(call, batch.Halt ?? StoppedText, isError: true));
            return await Finish(batch, cancel);
        }
        try
        {
            ModelTurn turn;
            // (Cancelled, the pipe closes too, and what is in it already is still answered.)
            using (cancel.Register(() => { hands.Cancel(); pipe.Writer.TryComplete(); }))
                turn = await session.Send(input, part =>
                {
                    if (part is EarlyPart.Trouble(var trouble)) { Emit(new AgentEvent.BrainTrouble(trouble)); return; }
                    if (part is EarlyPart.Call(var call)) { started.Add(call); written.Add(call); HeadOn(); }
                    pipe.Writer.TryWrite(part);
                }, cancel);
            if (started.Count == 0)
            {
                pipe.Writer.TryComplete();
                await worker;
                return (turn, null);
            }
            foreach (var call in turn.ToolCalls.Skip(started.Count)) pipe.Writer.TryWrite(new EarlyPart.Call(call));
            if (Following)
            {
                pipe.Writer.TryComplete();
                // Only what the hands do in the app may go on without a look.
                if (!turn.ToolCalls.All(HandsOnly)) await worker;
                if (inHand is { } earlier) await earlier.Worker; // never more than one block ahead
                if (inHand is { } old)
                {
                    var wrong = old.Batch.Results.Skip(old.Told).Where(r => r.IsError).Take(2).Select(Words).ToList();
                    if (wrong.Count > 0) talkTrouble = wrong.Joined(" / ");
                }
                List<ToolResult> done = [.. batch.Results];
                inHand = new StepsInHand(batch, worker, done.Count);
                blind += 1;
                unseen = true;
                if (done.Count == turn.ToolCalls.Count && HasPicture(done)) { unseen = false; blind = 0; }
                return (turn, [.. done, .. turn.ToolCalls.Skip(done.Count).Select(c => ToolResult.Text(c, FollowTalk.InHand))]);
            }
            inHand = null;
            return (turn, await Settle(turn.ToolCalls));
        }
        catch
        {
            // The brain broke off: nothing more of this reply runs, and what
            // did run is told to it when the conversation goes on.
            batch.Halt ??= "Not executed: your reply broke off before it was complete.";
            var results = await Settle(started);
            if (started.Count > 0) outstanding.AddRange(results);
            throw;
        }
    }

    private static bool HasPicture(IReadOnlyList<ToolResult> results) => results.Count > 0 && results[^1].Content.Any(c => c is ResultContent.Image { OfDrawing: false });

    private static ComputerAction? ActionOf(ToolCall call)
    {
        if (!call.IsComputerAction) return null;
        try { return ComputerAction.Parse(call.Name, call.Input); }
        catch (Exception) { return null; }
    }

    /// <summary>Clicks, drags, keys and typing: their outcome is known without looking.</summary>
    private static bool HandsOnly(ToolCall call) => call.Name == KitteTools.FollowTalk || ActionOf(call)?.IsInput == true;

    private static readonly string[] Changing = [KitteTools.Press, KitteTools.Pen, KitteTools.ReplaceSelection, KitteTools.WatchMe, KitteTools.ChooseMenu, KitteTools.QuitApp, KitteTools.MicrophoneVolume, KitteTools.RequestConfirmation];

    /// <summary>A step that is hard to take back if the user's next words change the
    /// request. Looking, waiting, scrolling and opening an app are not.</summary>
    private static bool ChangesThings(ToolCall call)
    {
        if (call.IsComputerAction)
            return ActionOf(call) switch
            {
                null or ComputerAction.MouseMove or ComputerAction.Scroll => false,
                var action => action.IsInput,
            };
        // Opening a site is like opening an app; an address with a query may
        // be made of the words said so far.
        if (call.Name == KitteTools.OpenURL)
        {
            if (call.Input["url"]?.StringValue is not { } text || !Uri.TryCreate(text.Has("://") ? text : "https://" + text, UriKind.Absolute, out var url)) return true;
            // ("mailto:someone@…" has no "://" and is no site.)
            return url.Scheme is not ("http" or "https") || url.Query.Length > 0 || url.UserInfo.Length > 0;
        }
        return Changing.Contains(call.Name);
    }

    /// <summary>The step put off because the user said more. Chosen again by the brain,
    /// which has those words by then, it is not put off a second time, unless
    /// what was said since may turn it around ("לא, את השני").</summary>
    private ToolCall? putOff;
    /// <summary>How many words of the sentence being said the brain has.</summary>
    private int wordsGiven;
    private string newestSaid = "";

    /// <summary>What was said since the brain last heard may change what it chose.</summary>
    private bool TurnedAround => VoiceCommands.MayTurn(SpeechIntent.Words(newestSaid).Skip(wordsGiven).Joined(" "));

    /// <summary>Seen at once and easily put right: not worth waiting for the end of the sentence.</summary>
    private static bool Light(ToolCall call) => ActionOf(call) switch
    {
        ComputerAction.Click or ComputerAction.Drag or ComputerAction.LeftMouseDown or ComputerAction.LeftMouseUp => true,
        ComputerAction.Key { Combo: var combo } => combo.Modifiers == Modifiers.None && combo.CanonicalName?.Lower() is "escape" or "tab" or "left" or "right" or "up" or "down",
        _ => false,
    };

    private static List<double>? Coordinate(ToolCall call) => call.Input["coordinate"]?.ArrayValue?.Select(v => v.DoubleValue).OfType<double>().ToList();

    private bool StillFits(ToolCall call)
    {
        if (putOff is not { } old || old.Name != call.Name || call.Name is not ("left_click" or "double_click" or KitteTools.Press or KitteTools.OpenURL)) return false;
        if (TurnedAround) return false;
        if (old.Input == call.Input) return true;
        return Coordinate(old) is { Count: 2 } a && Coordinate(call) is { Count: 2 } b && Math.Abs(a[0] - b[0]) <= 12 && Math.Abs(a[1] - b[1]) <= 12;
    }

    /// <summary>Carries out one call of the batch, or answers why not.</summary>
    private async Task Step(ToolCall call, Batch batch, CancellationToken cancel)
    {
        void HaltWith(string why)
        {
            batch.Halt = why;
            batch.Results.Add(ToolResult.Text(call, why, isError: true));
        }
        if (batch.Halt is { } halted)
        {
            batch.Results.Add(ToolResult.Text(call, halted, isError: true));
            return;
        }
        // The reply was written before the user's last words, and those may
        // change it ("תעביר את זה… לא, תשאיר"): let them finish the sentence.
        // A click or a drag goes on meanwhile, unless they are turning it around.
        if (!Following && Light(call))
        {
            if (pendingNotes.Count > 0 && pendingInterjections.Count == 0 && !stopRequested && TurnedAround && !StillFits(call))
            {
                putOff = call;
                HaltWith(MoreSaidText);
                return;
            }
        }
        else if (!Following && ChangesThings(call) && !StillFits(call))
        {
            var waited = 0.0;
            while (pendingNotes.Count == 0 && pendingInterjections.Count == 0 && waited < 4 && !stopRequested && !cancel.IsCancellationRequested
                   && Delegate?.UserIsAddingWords() == true)
            {
                await MainActor.Sleep(0.05, cancel);
                waited += 0.05;
            }
            if (pendingNotes.Count > 0 && pendingInterjections.Count == 0 && !stopRequested)
            {
                putOff = call;
                HaltWith(MoreSaidText);
                return;
            }
        }
        if (stopRequested || cancel.IsCancellationRequested) { HaltWith(StoppedText); return; }
        if (IsPaused) { await Hold(call, batch); return; }
        if (pendingInterjections.Count > 0) { HaltWith(CorrectionText); return; }
        try
        {
            putOff = null;
            if (call.Name is not ("wait" or "screenshot" or "zoom" or "cursor_position" or KitteTools.Notes)) didSomething = true;
            var (result, wasInput) = await ExecuteOne(call, cancel);
            batch.Results.Add(result);
            if (wasInput) batch.ChangedScreen = true;
            // The app did not come to the front: what follows in this batch
            // (keys, typing) would land in another app.
            if (result.IsError && call.Name == KitteTools.OpenApp)
            {
                batch.Halt = "Not executed: the app you opened is not in front (see above). Look first.";
                batch.ChangedScreen = true;
            }
            // (The picture of a drawing says nothing about the screen.)
            if (!result.Content.Any(c => c is ResultContent.Image { OfDrawing: true })) batch.EndedWithImage = result.Content.Any(c => c is ResultContent.Image);
        }
        catch (HeldByUser) { await Hold(call, batch); }
        catch (StopRequested) { HaltWith(StoppedText); }
        catch (OperationCanceledException e) when (e.InnerException is not TimeoutException) { HaltWith(StoppedText); }
        catch (ActionRefused e)
        {
            batch.Results.Add(ToolResult.Text(call, e.Message, isError: true));
            batch.Halt = DeniedHaltText;
        }
        catch (Exception e)
        {
            batch.Results.Add(ToolResult.Text(call, "Error: " + e.Message, isError: true));
            batch.Halt = HaltText;
            // Something is not as foreseen: the brain gets to see what.
            if (call.Name is KitteTools.Press or KitteTools.Expect or KitteTools.Pen) { batch.ChangedScreen = true; batch.EndedWithImage = false; }
        }
    }

    /// <summary>The user paused or took the mouse before this step was done: wait, then
    /// show the model what they did in the meantime.</summary>
    private async Task Hold(ToolCall call, Batch batch)
    {
        var byUser = yieldedToUser;
        await WaitWhilePaused();
        var halt = stopRequested ? StoppedText : byUser ? UserWorkedText : TakeoverText;
        batch.Halt = halt;
        batch.Results.Add(ToolResult.Text(call, halt, isError: true));
        batch.ChangedScreen = true;
    }
    private sealed class HeldByUser : Exception;

    /// <summary>The results, with a fresh look when the batch changed the screen.</summary>
    private async Task<IReadOnlyList<ToolResult>> Finish(Batch batch, CancellationToken cancel)
    {
        // Nothing left to decide: no need to look again.
        if (endWith is not null && MayEnd(batch.Results)) return [.. batch.Results];
        if (Options.AutoScreenshotAfterBatch && batch.ChangedScreen && !batch.EndedWithImage && !stopRequested && batch.Results.Count > 0)
        {
            List<ResultContent>? content = null;
            try { content = await ScreenContent(cancel); }
            catch (Exception) { }
            if (content is not null) batch.Results[^1] = batch.Results[^1] with { Content = batch.Results[^1].Content.Adding(content) };
        }
        return [.. batch.Results];
    }

    /// <summary>The strokes of a drawing the brain is still writing.</summary>
    private void DrawSoFar(ToolCall call)
    {
        // (One that is there stays until it is known what changes in it.)
        if (Standing(call.Input["id"]?.StringValue) is not null) return;
        if (Geometry is not { } geo) return;
        ScreenCard card;
        try { card = ScreenCard.Drawing(call.Input, geo, NewDrawingID(), complete: false); }
        catch (Exception) { return; }
        Delegate?.ShowCard(card);
        ShownCards = true;
    }

    /// <summary>The drawing with this name, if it is on the screen now.</summary>
    private ScreenCard? Standing(string? id) => id is not null && Delegate?.ScreenCards().Any(c => c.Id == id) == true ? Delegate.DrawnCard(id) : null;

    /// <summary>Never the name of a drawing from an earlier conversation.</summary>
    private string NewDrawingID()
    {
        if (nextDrawing is not null) return nextDrawing;
        var n = drawingCount + 1;
        while (Delegate?.DrawnCard($"drawing-{n.Plain()}") is not null) n++;
        return nextDrawing = $"drawing-{n.Plain()}";
    }

    /// <summary>Runs one call. Returns the result and whether it changed the screen.</summary>
    internal async Task<(ToolResult Result, bool WasInput)> ExecuteOne(ToolCall call, CancellationToken cancel = default)
    {
        if (call.IsComputerAction)
        {
            ComputerAction action;
            try { action = ComputerAction.Parse(call.Name, call.Input); }
            catch (Exception e) { throw new ActionFailed(e.Message); }
            if (action.IsInput) lastScreenContentAt = null;
            return (await Perform(action, call, cancel), action.IsInput);
        }
        if (call.Name == KitteTools.Press) return (await Press(call, cancel), true);
        if (call.Name == KitteTools.Expect) return (await Expect(call, cancel), false);
        if (call.Name == KitteTools.Pen) return (await Pen(call, cancel), true);
        if (call.Name == KitteTools.ReplaceSelection) return (await ReplaceSelection(call, cancel), true);
        typedCommand = null; // a menu, another app: no longer the plain command
        var result = await RunCustomTool(call, cancel);
        if (call.Name is KitteTools.OpenApp or KitteTools.OpenURL) NoteWorkApp();
        return (result, false);
    }

    // MARK: Steps by name

    /// <summary>Reads the controls until <paramref name="done"/> says so, or the time is up.</summary>
    private async Task<(T? Found, UISnapshot? Last)> Watch<T>(double seconds, Func<UISnapshot, T?> done, CancellationToken cancel) where T : class
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        UISnapshot? last = null;
        while (true)
        {
            if (await ReadControls() is { } snap)
            {
                last = snap;
                if (done(snap) is { } found) return (found, snap);
            }
            CheckStop(cancel);
            if (IsPaused) throw new HeldByUser();
            // What the user says meanwhile comes first.
            if (DateTime.UtcNow >= end || pendingInterjections.Count > 0) return (null, last);
            await Nap(0.12, cancel);
        }
    }

    /// <summary>The name of the control being pressed by <c>press</c>.</summary>
    private string? pressing;

    private CGPoint? PlaceOf(ToolCall call) =>
        Geometry is { } geo && call.Input["near"]?.ArrayValue?.Select(v => v.DoubleValue).OfType<double>().ToList() is { Count: 2 } n ? geo.ToGlobal(new CGPoint(n[0], n[1])) : null;

    /// <summary>Finds the control by its name now and clicks it, through the same
    /// checks as any click (safety, approvals, the app in front).</summary>
    private async Task<ToolResult> Press(ToolCall call, CancellationToken cancel)
    {
        if (Geometry is not { } geo) throw new ActionRefused("Take a screenshot first.");
        var name = call.Input["name"]?.StringValue ?? "";
        var near = PlaceOf(call);
        var display = geo.Display.Frame;
        if (Elements is null || name.Length == 0) throw new ActionFailed("Give the name of a control.");
        // A page too large to read in one go may hold another one of that
        // name: such a reading counts once a second one says the same.
        var partial = 0;
        var (found, last) = await Watch<UIElement>(3, snap =>
        {
            if (NamedTarget.Find(name, snap, display, near) is not NamedTarget.Found.One(var e)) { partial = 0; return null; }
            if (snap.Complete || near is not null) return e;
            partial += 1;
            return partial > 1 ? e : null;
        }, cancel);
        if (found is null)
            throw new ActionFailed((last is null ? null : NamedTarget.Find(name, last, display, near)) switch
            {
                NamedTarget.Found.Several(var all) =>
                    $"Not clicked: {all.Count.Plain()} controls are named \"{name}\", at {all.Take(6).Select(e => { var p = geo.ToScreenshot(e.Center); return $"({N(p.X)},{N(p.Y)})"; }).Joined(" ")}. Say which with near.",
                NamedTarget.Found.Disabled => $"Not clicked: \"{name}\" is there but disabled.",
                _ => $"Not clicked: nothing named \"{name}\" appeared on the screen.",
            });
        // Another app's window may lie over it.
        if (Delegate?.WindowOwners().FirstOrDefault(w => w.Frame.Contains(found.Center))?.AppId is { } owner
            && Delegate.RiskContext().FrontmostAppId is { } front && owner != front && !SystemUI.Contains(owner))
            throw new ActionFailed($"Not clicked: a window of another app covers \"{name}\".");
        pressing = found.Label;
        try
        {
            return await Perform(new ComputerAction.Click(MouseButton.Left, call.Input["count"]?.IntValue == 2 ? 2 : 1, geo.ToScreenshot(found.Center), Modifiers.None), call, cancel);
        }
        finally { pressing = null; }
    }

    private async Task<ToolResult> Expect(ToolCall call, CancellationToken cancel)
    {
        if (Geometry is not { } geo || Elements is null) return ToolResult.Text(call, "Take a screenshot first.", isError: true);
        var text = call.Input["text"]?.StringValue ?? "";
        var near = PlaceOf(call);
        var gone = call.Input["gone"]?.BoolValue ?? false;
        var seconds = Math.Min(20, Math.Max(0, call.Input["seconds"]?.DoubleValue ?? 3));
        var partial = 0;
        var (seen, _) = await Watch<UISnapshot>(gone ? Math.Max(seconds, 1) : seconds, snap =>
        {
            if (NamedTarget.Shows(text, snap, geo.Display.Frame, near) == gone) { partial = 0; return null; }
            // Not seen in a part of the page is not gone yet.
            if (!gone || snap.Complete) return snap;
            partial += 1;
            return partial > 1 ? snap : null;
        }, cancel);
        if (seen is null) throw new ActionFailed($"\"{text}\" {(gone ? "still shows" : "does not show")} on the screen. The rest was not carried out: look at what is there.");
        return ToolResult.Text(call, "OK");
    }
}
