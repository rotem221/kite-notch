using LongMemory = Kitte.Core.Memory;

namespace Kitte.App;

// What the agent loop tells and asks.
public sealed partial class AppModel
{
    // MARK: AgentDelegate

    public void AgentEvent(AgentEvent e)
    {
        switch (e)
        {
            case Kitte.Core.AgentEvent.BrainTrouble(var trouble):
                if (BrainTrouble != trouble) VoiceLog.Write($"brain out of reach: {trouble?.RawValue() ?? "answers again"}");
                BrainTrouble = trouble;
                break;
            case Kitte.Core.AgentEvent.Following(var on): FollowTalk(on); break;
            case Kitte.Core.AgentEvent.Phase(var p):
                Phase = p;
                BrainTrouble = null;
                if (p == AgentPhase.Thinking) VoiceLog.Write("brain asked");
                break;
            case Kitte.Core.AgentEvent.AssistantText(var raw): Told(raw); break;
            case Kitte.Core.AgentEvent.Thinking(var t):
                if (Settings.Provider.ShowThinking) Append(new(TranscriptEntryKind.Thinking, t));
                break;
            case Kitte.Core.AgentEvent.ActionStarted(var id, var summary, var symbol, var risk):
                if (symbol != "hourglass") // not only a wait
                {
                    acted = true;
                    toldToStop = false;
                    CorrectionTaken();
                }
                // The path to remember: which apps, sites and menus, never what was typed.
                if (!SystemPrompt.StepNotes && IsRunning && symbol is ("app.badge" or "safari" or "filemenu.and.selection"))
                {
                    pendingStep = summary;
                    ShortTerm.Step(summary);
                    Keep(ShortTerm, ShortTermMemory.FileName);
                }
                if (pendingStep is { } step && IsRunning)
                {
                    if (runSteps.Count == 0 || runSteps[^1] != step) runSteps.Add(step);
                    pendingStep = null;
                }
                VoiceLog.Write($"action: {LogPrivacy.Action(summary, debug: VoiceLog.Debug)}");
                Append(new(TranscriptEntryKind.Action, summary, symbol: symbol, risk: (int)risk, @ref: id));
                break;
            case Kitte.Core.AgentEvent.ActionFinished(var id, var success, var message):
                UpdateEntry(x => x.Ref == id, x => x with { Success = success, Text = message is null ? x.Text : x.Text + $" – {message}" });
                break;
            case Kitte.Core.AgentEvent.Plan(var steps):
                UpdateCurrent(t => t.Plan = steps);
                break;
            case Kitte.Core.AgentEvent.Screenshot(var display, _, _):
                VoiceLog.Write("looked");
                ActiveDisplay = display;
                break;
            case Kitte.Core.AgentEvent.DisplaySwitched(var d):
                Append(new(TranscriptEntryKind.Notice, Say($"עובר למסך: {d.Name}", $"Switching to display: {d.Name}")));
                if (Settings.LiveScreen) _ = MainActor.Start(() => Live.Start(d, loopLimits ?? Settings.ImageLimits));
                break;
            case Kitte.Core.AgentEvent.Usage(var u):
                UpdateCurrent(t => { t.InputTokens = u.InputTokens; t.OutputTokens = u.OutputTokens; });
                break;
            case Kitte.Core.AgentEvent.Notice(var t):
                Append(new(TranscriptEntryKind.Notice, t));
                break;
            case Kitte.Core.AgentEvent.FocusRegion(var rect):
                lastFocus = rect;
                break;
        }
    }

    /// <summary>The model said something, in a step or at the end.</summary>
    private void Told(string raw)
    {
        // The "@x1,y1,x2,y2" place of the answer is for Kitte, not for reading.
        var t = AgentLoop.SplitAnchor(raw).Text.Trim();
        VoiceLog.Write($"model: {VoiceLog.Said(t)}");
        // On the screen only in the user's language: a Hebrew user never
        // sees an English working note ("Enough to summarize..."), not even
        // in the task history, where it is kept as a hidden thought.
        var shown = Settings.Language != AppLanguage.Hebrew || t.Any(c => c is >= '\u05D0' and <= '\u05EA');
        if ((shown && InLanguage(t, of: runRequest) is not null) || !IsRunning) Append(new(TranscriptEntryKind.Assistant, t));
        else if (Settings.Provider.ShowThinking) Append(new(TranscriptEntryKind.Thinking, t));
        // (While the user still talks it is not an answer yet.)
        if (replyDue && IsRunning && shown && !Hearing && !Following && SpeechIntent.Words(t).Count >= 4)
        {
            // Its answer to what the user just said: on the screen, as an answer.
            replyDue = false;
            ShowOnScreen(CardText(t), anchor: null);
            return;
        }
        if (shown && !IsRunning) BubbleLine = FirstLine(t);
        if (SystemPrompt.StepNotes && IsRunning && shown && ScreenNote(t) is { } plain && InLanguage(plain, of: runRequest) is { } note)
        {
            var line = FirstLine(note);
            LiveLine = line;
            // A step of the path only once an action follows it; the
            // final reply ("21.6 GB פנויים") is an answer, not a step.
            pendingStep = line;
            ShortTerm.Step(line);
            Keep(ShortTerm, ShortTermMemory.FileName);
            ShowStatus(line);
        }
        // The step is shown once, in the status bubble by the capsule (not
        // again next to the cursor, which keeps only its short label).
    }

    /// <summary>When the approval now waiting came up.</summary>
    private DateTime confirmationShown = DateTime.MinValue;

    /// <summary>A "yes" that began before the question was on the screen answered
    /// something else: it approves nothing.</summary>
    private bool SaidBeforeAsked(string text)
    {
        if (PendingConfirmation is null || VoiceCommands.Confirmation(text) != true || Voice.LastSpeechBegan is not { } began
            || began >= confirmationShown.AddSeconds(0.3)) return false;
        VoiceLog.Write("a yes from before the question: left out");
        return true;
    }

    public Task<ConfirmationDecision> Confirm(ConfirmationRequest request)
    {
        VoiceLog.Write($"asking the user to approve ({request.Risk}): {request.Reasons.Joined("; ")} · front {FrontApp.Context().FrontmostAppId ?? "?"}");
        confirmWaiter?.TrySetResult(new ConfirmationDecision.Deny("superseded"));
        var waiter = new TaskCompletionSource<ConfirmationDecision>(TaskCreationOptions.RunContinuationsAsynchronously);
        confirmWaiter = waiter;
        // (Before it is told: a window that redraws at once must not count an older "yes".)
        confirmationShown = DateTime.UtcNow;
        DropMicOffer();
        PendingConfirmation = request;
        OverlayModel.ConfirmTarget = request.Target;
        Surface();
        Sounds.Play(InterfaceSound.Wait);
        return waiter.Task;
    }

    /// <summary>The user spoke while Kitte works: the brain's next words to them are an
    /// answer, shown on the screen, not a step in the capsule.</summary>
    private bool replyDue;

    public async Task<string?> Ask(string question)
    {
        // They are talking to someone: a question waits for a quiet moment.
        for (var waited = 0.0; waited < 20 && IsRunning && loop?.IsStopping != true && room.WithOthers() && !string.IsNullOrWhiteSpace(Voice.Partial); waited += 0.3)
            await MainActor.Sleep(0.3);
        if (!IsRunning || loop?.IsStopping == true) return null;
        var waiter = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        answerWaiter = waiter;
        DropMicOffer();
        PendingQuestion = question;
        // The question itself goes on the screen, like any answer; the capsule only waits.
        ShowOnScreen("❓ " + question, anchor: null, seconds: 600);
        Append(new(TranscriptEntryKind.Assistant, "❓ " + question));
        Surface(focus: true);
        Sounds.Play(InterfaceSound.Wait);
        if (ConversationActive && !Voice.IsListening) BeginListening(quiet: true);
        return await waiter.Task;
    }

    // MARK: Opening things (System/AppLauncher.cs does it)

    public CGRect? DockFrame() => AppLauncher.DockFrame();
    public Task<string?> OpenApp(string named) => AppLauncher.OpenApp(named);
    public RiskContext? RunningAppContext(string named) => AppLauncher.RunningAppContext(named);
    public Task<string?> QuitApp(string named) => AppLauncher.QuitApp(named);
    public Task<string?> OpenURL(Uri url, string? app) => AppLauncher.OpenURL(url, app);
    public Task<string?> ChooseMenu(IReadOnlyList<string> path) => AppLauncher.ChooseMenu(path);
    public Task<string?> CopyScreenArea(CGRect rect) => AppLauncher.CopyScreenArea(rect);
    public Task<string> AppCommands(string? find) =>
        Blind ? Task.FromResult("Not read: the user asked Kitte not to look now.") : AppLauncher.Commands(find);
    public Task<PictureDots?> Dots(ImagePayload picture) => ScreenCapturer.Dots(picture);

    public void ShowAnnotations(IReadOnlyList<Annotation> annotations, bool clearPrevious, double seconds) =>
        OverlayModel.ShowAssistant(annotations, clearPrevious, seconds);

    /// <summary>The model that says who was spoken to.</summary>
    private ProviderConfig AskingConfig() => askFastModel ? FastConfig() : FastConfig() with { Model = Settings.Provider.AskingModel };
    private bool askFastModel;

    /// <summary>The fast model of the chosen provider (side answers, quick questions).</summary>
    public ProviderConfig FastConfig() => Settings.Provider with { Model = Settings.Provider.QuickModel, Effort = "low" };

    /// <summary>Web research with the chosen brain, which searches and reads by itself.
    /// If that fails, it answers from pages Kitte read for it.</summary>
    public async Task<string?> Research(string question)
    {
        var started = DateTime.UtcNow;
        var how = "its own web search";
        var found = await TextModel.Complete(FastConfig(), WebResearch.System, question, webTools: true, timeout: 180);
        if (found is null)
        {
            found = await WebResearch.Run(question, FastConfig());
            how = "pages read by Kitte";
        }
        VoiceLog.Write($"research ({how}): {(found is null ? "failed" : "done")} in {(int)Since(started)} s");
        return found;
    }

    public bool UserIsSpeaking()
    {
        // The words that started this task are still coming, or the user is
        // talking to Kitte in the middle of it.
        if (string.IsNullOrWhiteSpace(Voice.Partial)) return false;
        return spokenEntryID is not null || IsEngaged;
    }

    public bool UserIsAddingWords() =>
        spokenEntryID is not null && !sideUtterance && Voice.IsListening && utterance.HasUnsent(AfterTalk(Voice.Partial, whole: false) ?? "");

    /// <summary>Where the cursor already set out for, and when.</summary>
    private (CGPoint To, DateTime At)? headedTo;
    private CancellationTokenSource? heading;

    public void HeadOn(CGPoint to)
    {
        if (!Settings.ShowAgentCursor || !OverlayModel.CursorVisible || headedTo?.To == to) return;
        heading?.Cancel();
        var mine = heading = new CancellationTokenSource();
        _ = SetOut();

        // (A moment for the click to be seen where it was made.)
        async Task SetOut()
        {
            await MainActor.Sleep(0.09);
            if (mine.IsCancellationRequested || !OverlayModel.CursorVisible) return;
            OverlayModel.MoveCursor(to, from: CursorHome, label: OverlayModel.CursorLabel);
            headedTo = (to, DateTime.UtcNow);
        }
    }

    public void StrokeMoved(CGPoint to)
    {
        lastActionPoint = to;
        if (Settings.ShowAgentCursor) OverlayModel.FollowCursor(to);
    }

    public async Task WillPerform(ComputerAction action, CGPoint? at, DisplayInfo display)
    {
        var point = at ?? (IsDryRun ? dryInput.CursorLocation() : realInput.CursorLocation());
        // Watch where this action lands when waiting for the screen to react.
        capturer.Focus = IsKeyboard(action) ? WindowLookup.FrontWindowRect() : at is { } hit ? WindowLookup.FocusRect(hit) : null;
        if (IsKeyboard(action) && !IsDryRun) await AppLauncher.GiveBackKeyboard();
        // Asked now: a click just before may have gone into a password field. Then the task is
        // held here, and nothing is typed.
        if (action is ComputerAction.Type && !IsDryRun && await WindowLookup.FocusedIsSecureNow()) { HoldBeforePassword(); return; }
        // (Keys land in no place: where the pointer was left has no part in them.)
        if (!IsKeyboard(action))
        {
            Panel?.Avoid(point);
            Bubble?.Avoid(point);
        }
        if (at is not null) Cards.Avoid(point); // never click through a bubble
        // The cursor shows where it acts: only its way there takes time.
        // (Without the live picture nothing says when the screen is ready.)
        var delay = Following || (Settings.ShowAgentCursor && Settings.LiveScreen) ? 0 : Settings.PreviewDelay;
        var glide = Following || Pace.Quick ? 0.12 : 0.18;
        heading?.Cancel();
        if (at is { } next && headedTo is { } headed && OverlayModel.CursorVisible && headed.To.DistanceTo(next) < 2)
            glide = Math.Max(0, glide - Since(headed.At)); // it is on its way, or there
        headedTo = null;
        if (Settings.ShowAgentCursor)
        {
            if (at is { } global)
            {
                OverlayModel.MoveCursor(global, from: CursorHome, label: CursorLabel(action.Summary), quick: Following);
                lastActionPoint = global;
                delay = Math.Max(delay, glide); // let the (quick) glide land before acting
            }
            else if (IsKeyboard(action))
            {
                // The cursor goes to where the keys land (the address bar, the
                // field), so the user always sees where Kitte works.
                var spot = await Task.Run(WindowLookup.FocusedPoint)
                    ?? (OverlayModel.CursorVisible ? null : WindowLookup.WindowInUse() is { } w ? new CGPoint(w.MidX, w.MidY) : (CGPoint?)null);
                if (spot is { } s && (!OverlayModel.CursorVisible || OverlayModel.AgentCursor is not { } now
                    || double.Hypot(now.X - s.X, now.Y - s.Y) > 40 * UiScaleAt(s)))
                {
                    OverlayModel.MoveCursor(s, from: CursorHome, label: CursorLabel(action.Summary));
                    delay = Math.Max(delay, glide);
                }
                else OverlayModel.SetCursorLabel(CursorLabel(action.Summary));
            }
            // A click or scroll "here": where the real pointer is.
            else if (!IsDryRun) OverlayModel.MoveCursor(point, from: CursorHome, label: CursorLabel(action.Summary));
            else OverlayModel.SetCursorLabel(CursorLabel(action.Summary));
        }
        else
        {
            OverlayModel.ShowPreview(point, label: action.Summary, symbol: action.SymbolName);
            if (at is not null) lastActionPoint = point;
        }
        if (delay > 0) await MainActor.Sleep(delay);
        if (action is ComputerAction.Type(var text) && Settings.ShowAgentCursor && !IsDryRun) FollowWriting(text.CharCount());
        if (action is ComputerAction.Click or ComputerAction.Drag or ComputerAction.LeftMouseDown) OverlayModel.Click();
    }

    public async Task<bool?> TypingMissed(string text) => IsDryRun ? null : await AppLauncher.TypingMissed(text);

    // MARK: Camera, and where a click lands

    public async Task<Outcome<ImagePayload, CameraError>> CameraPhoto(double countdown)
    {
        if (IsDryRun) return Outcome<ImagePayload, CameraError>.Failure(new("No camera in a test run."));
        return await CameraLook.Photo(countdown);
    }

    public RiskContext RiskContext()
    {
        var front = FrontApp.Current;
        return InWindow(front?.Context ?? new RiskContext(), front?.Window ?? 0);
    }

    public IReadOnlyList<WindowOwner> WindowOwners() => WindowLookup.Owners();

    public RiskContext RiskContext(CGPoint? at)
    {
        if (at is not { } point || WindowLookup.Owner(point)?.AppId is null) return RiskContext();
        return InWindow(FrontApp.Context(at), WindowLookup.WindowAt(point));
    }

    /// <summary>With the window's title and class: the Run box and Credential Manager are
    /// windows of File Explorer's program, and only these tell them apart.</summary>
    private static RiskContext InWindow(RiskContext context, nint window)
    {
        if (window == 0) return context;
        // A list or a menu that belongs to a window has no title: its owner has.
        if (Native.TitleOf(window).Length == 0 && Native.GetAncestor(window, Native.GaRootOwner) is var owner and not 0) window = owner;
        context.WindowTitle = Native.TitleOf(window) is { Length: > 0 } title ? title : null;
        context.WindowClass = Native.ClassOf(window) is { Length: > 0 } name ? name : null;
        return context;
    }

    public IReadOnlyList<Annotation> UserMarks() => OverlayModel.UserMarks;
}
