using System.IO;
using System.Windows.Threading;
using LongMemory = Kitte.Core.Memory;

namespace Kitte.App;

// Running a task: starting it, which brain it gets, its end, stopping and waiting.
public sealed partial class AppModel
{
    /// <summary><paramref name="modelText"/> is what the model gets when it differs from what the
    /// transcript shows (a request that is still being spoken).</summary>
    public void Start(string text, string? modelText = null, IReadOnlyList<ImagePayload>? lesson = null)
    {
        // Every task begins with a look.
        if (Blind) { ReplyBriefly(NotLookingReply); return; }
        if (!IsRunning) { lessonRun = lesson is not null; guideNext = null; Tour.Shared.Close(); }
        if (!IsRunning) requestAsks = SpeechIntent.WantsAnswer(text) || lesson is not null; else if (SpeechIntent.WantsAnswer(text)) requestAsks = true;
        LiveLine = null;
        doneTask?.Cancel();
        DoneLine = null;
        // (The Mac stops here when a permission is missing: Windows has none for this.)
        string? recap = null;
        if (loop is null || CurrentTaskID is null)
        {
            // A fresh conversation still knows what was just asked (the user
            // often goes on with "now send it to him").
            recap = ShortTerm.Recap();
            EndConversation();
            loop = MakeLoop(text); // the user's own words pick the tier, not Kitte's notes
            NewTaskRecord(text);
        }
        else if (!IsRunning && loopProvider?.Kind != Settings.Provider.Kind)
        {
            // Another brain was chosen since: it answers from this request on,
            // told what was asked before.
            recap = ShortTerm.Recap();
            EndConversation();
            loop = MakeLoop(text);
        }
        else if (!IsRunning && loopProvider != Settings.Provider)
        {
            var (config, limits) = ProviderChoice(text);
            loop.Use(config.Model, config.Effort);
            var now = loop.Options.Limits with { MaxLongEdge = limits.MaxLongEdge };
            loop.Options = loop.Options with { Limits = now };
            loopLimits = now;
            loopProvider = Settings.Provider with { };
        }
        else RaiseTier(text);
        var working = loop;
        working.Policy = Settings.Policy;
        if (lesson is not null) working.Attachments = lesson;
        UpdateCurrent(t => t.Status = TaskRecordStatus.Running);
        Append(new(TranscriptEntryKind.User, text));
        if (!IsRunning) { IsPaused = false; working.PauseOnStart = false; runBegan = DateTime.UtcNow; Following = false; }
        IsRunning = true;
        lastFocus = null;
        lastActionPoint = null;
        headedTo = null;
        relistenOnce = false;
        // The blocks already on the screen stay: the brain sees them listed and
        // decides (move one aside, close it, or leave it to fade by itself).
        OverlayModel.DismissCallout();
        // What the user said is not written back on the screen.
        BubbleLine = lastInputWasVoice ? Say("עובד על זה…", "On it…") : text;
        if (BubbleExpanded && PendingQuestion is null) SetBubbleExpanded(false, sound: false);
        Bubble?.ResignFocus();
        Panel?.ReturnFocusToFrontApp();
        if (Settings.PauseOnUserInput || Settings.EscapeStops) activity.Start();
        // Typed or spoken, a Hebrew request gets Hebrew notes and answers;
        // what Kitte learned before (lessons, a known path) comes with it.
        if (runRequest is null)
        {
            ShortTerm.Begin(text);
            runRequest = text;
            runRequestForLanguage = text;
            runStarted = DateTime.UtcNow;
            runSteps.Clear();
            pendingStep = null;
            acted = false;
            toldToStop = false;
            Correcting = false;
            runCorrected = false;
        }
        else
        {
            // A new instruction in the middle: this run's path is no longer clean.
            runCorrected = true;
        }
        var message = modelText ?? text + SpeechIntent.LanguageHint(text);
        if (LongMemory.Briefing(text, Memory) is { } brief) message += "\n\n" + brief;
        if (recap is not null) message += "\n\n" + recap;
        if (news.Count > 0) { message += $"\n\n(Since then you told the user by yourself: {news.Joined("; ")})"; news = []; }
        // Kitte's own notes above are in English; the reply must still be in
        // the user's language, so that comes last.
        if (SpeechIntent.LanguageHint(text).Length > 0 && message.CharCount() > (modelText ?? text).CharCount() + 60)
            message += "\n\n(Anything you write to the user: in Hebrew.)";
        runNumber += 1;
        sentenceOver = false;
        var mine = runNumber;
        runTask = MainActor.Start(async () =>
        {
            // Without a live view pictures are taken one by one.
            try { await StartLive(); } catch (Exception e) { Safety.Log("no live view", e); }
            working.Called = CalledByName;
            namedAt = null; // (for these words, not for the next ones)
            working.BeganAfterItsEnd = sentenceOver && queuedMessage is null;
            AgentOutcome outcome;
            // (Stopped before the loop began: it would not know, and begin.)
            try { outcome = stoppedRun == mine ? AgentOutcome.Stopped.It : await working.Run(message, said: text); }
            // Whatever happens it ends: the capsule goes, and the next request can begin.
            catch (Exception e)
            {
                Safety.Log("the task broke off", e);
                outcome = new AgentOutcome.Failed(Say("משהו השתבש באמצע. אפשר לנסות שוב.", "Something went wrong in the middle. You can try again."));
            }
            // (A new task may have begun while this one was still stopping.)
            if (runNumber != mine) return;
            Finish(outcome);
        });
    }

    private int runNumber;
    /// <summary>The sentence that began this run has ended.</summary>
    private bool sentenceOver;
    /// <summary>The last run the user stopped.</summary>
    private int stoppedRun;
    /// <summary>The tier of the conversation now running (quick / standard / deep).</summary>
    private RequestTier loopTier = RequestTier.Standard;
    /// <summary>Screenshot size of the running conversation; the live stream matches
    /// it, so its newest frame can go to the model as is.</summary>
    private ImageLimits? loopLimits;
    /// <summary>The brain in Settings when the running conversation began.</summary>
    private ProviderConfig? loopProvider;

    /// <summary>The model, thinking and screenshot size for a request (Settings ›
    /// "smart model"); the user's own model when it is off.</summary>
    private (ProviderConfig Config, ImageLimits Limits) ProviderChoice(string request)
    {
        var config = Settings.Provider with { };
        var limits = Settings.ImageLimits;
        var tier = Settings.SmartModel ? RequestTier.Classify(request) : RequestTier.Standard;
        if (lessonRun && tier.Rank() < RequestTier.Standard.Rank()) tier = RequestTier.Standard;
        loopTier = tier;
        if (!Settings.SmartModel) return (config, limits);
        var choice = tier.Choice(config);
        config = config with { Model = choice.Model, Effort = choice.Effort };
        limits = limits with { MaxLongEdge = Math.Min(limits.MaxLongEdge, choice.ImageEdge) };
        VoiceLog.Write($"tier: {tier.RawValue()} {choice.Model} {choice.Effort} {limits.MaxLongEdge}");
        return (config, limits);
    }

    /// <summary>More was said (the rest of the sentence, or a next request in the same
    /// conversation): when it needs a stronger brain than the first words
    /// did, that brain takes over, with the conversation as it is.</summary>
    private void RaiseTier(string request)
    {
        if (!Settings.SmartModel || loop is not { } working || loopProvider?.Kind != Settings.Provider.Kind) return;
        var tier = RequestTier.Classify(request);
        if (tier.Rank() <= loopTier.Rank()) return;
        var (config, limits) = ProviderChoice(request);
        working.Use(config.Model, config.Effort);
        var now = working.Options.Limits with { MaxLongEdge = limits.MaxLongEdge };
        working.Options = working.Options with { Limits = now };
        loopLimits = now;
        if (IsRunning && Settings.LiveScreen && !Blind) _ = MainActor.Start(() => Live.Start(WorkDisplay(), now));
    }

    /// <summary>The system prompt a task started now would get.</summary>
    private string CurrentSystemPrompt()
    {
        var displays = ScreenCapturer.CurrentDisplays();
        var cursor = InputController.UserCursor();
        var active = Math.Max(0, displays.ToList().FindIndex(d => d.Frame.Contains(cursor)));
        var notes = Settings.ContextNotes.Where(n => n.Enabled).Select(n => n.Text).ToList();
        foreach (var known in new[] { LongMemory.Profile(Memory), LongMemory.TaughtNames(Memory) }) if (known is not null) notes.Add(known);
        return SystemPrompt.Build(contextNotes: notes, displays: displays, activeIndex: active);
    }

    /// <summary>Starts the model processes the next request will most likely use
    /// (the quick and the standard tier), so it answers about 2 s sooner.</summary>
    private DispatcherTimer? prewarmTimer;

    /// <summary>Keeps a fresh model process waiting: now, and every five minutes.</summary>
    public void StartPrewarming()
    {
        warmedFor = Settings.Provider with { };
        RemoveOldModelSessions();
        PrewarmModels();
        prewarmTimer?.Stop();
        prewarmTimer = Every(300, () =>
        {
            if (IsRunning) return;
            RemoveOldModelSessions();
            PrewarmModels();
        });
    }

    /// <summary>Removes Kitte's own Claude Code sessions that are more than a day old
    /// (they hold screenshots; the user agreed).</summary>
    public void RemoveOldModelSessions()
    {
        var dir = Path.Combine(store.Directory, "claude-code");
        _ = Task.Run(() =>
        {
            var n = ClaudeCodeProcess.RemoveOldSessions(workingDirectory: dir, since: DateTime.MinValue);
            if (n > 0) VoiceLog.Write($"removed {n} old model sessions");
        });
        // Quick questions (what the user said, who it was for) are not kept past an hour.
        var side = Path.Combine(store.Directory, "side");
        _ = Task.Run(() => ClaudeCodeProcess.RemoveOldSessions(workingDirectory: side, olderThan: 3600, since: DateTime.MinValue));
    }

    public void PrewarmModels()
    {
        if (IsDryRun) return;
        var system = CurrentSystemPrompt();
        List<ProviderConfig> configs = [Settings.Provider];
        if (Settings.SmartModel)
        {
            configs = [.. new[] { RequestTier.Quick, RequestTier.Standard, RequestTier.Deep }.Select(tier =>
            {
                var choice = tier.Choice(Settings.Provider);
                return Settings.Provider with { Model = choice.Model, Effort = choice.Effort };
            })];
        }
        foreach (var c in configs) SessionFactory.Prewarm(c, system, KitteTools.All);
        // The quick questions (who was that for? a few words back): ready too.
        TextModel.Prewarm(AskingConfig(), AddresseeQuestion.System);
        TextModel.Prewarm(FastConfig(), BriefSystem);
    }

    private AgentLoop MakeLoop(string request)
    {
        Pace.Note = VoiceLog.Write;
        var (provider, limits) = ProviderChoice(request);
        loopLimits = limits;
        loopProvider = Settings.Provider with { };
        capturer.JpegQuality = Settings.JpegQuality;
        realInput.ResetAgentCursor();
        realInput.ReturnCursor = Settings.ReturnCursor;
        var system = CurrentSystemPrompt();
        if (IsDryRun)
        {
            dryInput.Reset();
            system += "\n\nDRY RUN: the user is previewing you. Mouse and keyboard actions are shown on the screen but NOT performed, so screenshots will not change after them. Do not retry an action because the screen did not change; carry out the plan once and say what you would have done.";
        }
        var session = SessionFactory.Make(provider, system, KitteTools.All);
        var options = new AgentOptions(limits: limits, maxSteps: Settings.MaxSteps, settleDelay: 0.25);
        return new AgentLoop(
            session: session,
            screen: capturer,
            input: IsDryRun ? dryInput : realInput,
            @delegate: this,
            policy: Settings.Policy,
            options: options)
        { Elements = axReader };
    }

    private void Finish(AgentOutcome outcome)
    {
        LiveLine = null;
        Cards.Close("status");
        StatusLine = null;
        // "עובד על זה…" from the start never outlives the work (a reply of "-" sets nothing else).
        // The bubble is for the work: the working notes in it end with the work
        // (the final words, when they belong there, are flashed below).
        BubbleLine = null;
        replyDue = false;
        if (BubbleExpanded && PendingQuestion is null && Draft.Length == 0) SetBubbleExpanded(false, sound: false);
        IsRunning = false;
        IsPaused = false;
        Correcting = false;
        Phase = AgentPhase.Idle;
        activity.Stop();
        OverlayModel.Preview = null;
        OverlayModel.ConfirmTarget = null;
        heading?.Cancel();
        OverlayModel.RetireCursor(3.5, CursorHome);
        runTask = null;
        ScheduleLiveStop();
        // Ready for the next request (a process for it starts in the background).
        Job.After(1.5, () =>
        {
            if (IsRunning) return;
            PrewarmModels();
        });
        if (queuedMessage is { } queued && outcome is AgentOutcome.Completed)
        {
            // Words that arrived as the task was ending: carry on with them.
            queuedMessage = null;
            Start(queued.Shown, modelText: queued.Model);
            return;
        }
        queuedMessage = null;
        var anchor = lastFocus ?? (lastActionPoint is { } p ? new CGRect(p.X - 3, p.Y - 3, 6, 6) : null);
        if (outcome is AgentOutcome.Completed && guideNext is { } about) { acted = true; OpenGuide(about); }
        if (Teaching) acted = true; // the user shows something now
        guideNext = null;
        switch (outcome)
        {
            case AgentOutcome.Completed(var text):
                // The final reply ("סיימתי") is not a step of the path.
                var final = FirstLine(text);
                while (runSteps.Count > 0 && (runSteps[^1] == final || runSteps[^1].CharCount() <= 2)) runSteps.RemoveAt(runSteps.Count - 1);
                EndShortTerm(ShortTermOutcome.Done, reply: text);
                LearnFromRun(success: true);
                UpdateCurrent(t => t.Status = TaskRecordStatus.Completed);
                // Words that were not for Kitte end in silence, and the talk they
                // belong to is remembered as a talk with someone else.
                if (text.Length == 0 && !acted && lastForKitte is { } said)
                {
                    room.Add(said, RoomTalkSide.Others);
                    engageTask?.Cancel();
                    Engaged = false;
                }
                lastForKitte = null;
                if (text.Length > 0 || acted) Sounds.Play(InterfaceSound.Done);
                if (loop?.EndedWithStep == true && text.Length > 0)
                {
                    // "Done", "I'll tell you": a word in the pill, whatever was asked.
                    FlashDone(FirstLine(text));
                }
                else if (loop?.ShownCards == true && !Cards.IsEmpty && text.Length > 0)
                {
                    // The model laid out (or moved) its own blocks: they stay as they
                    // are, and its last words come apart, briefly, on the screen.
                    if (!IsJustStatus(text)) ReplyBriefly(FirstLine(Speakable(text))); else FlashDone(FirstLine(text));
                }
                else if (text.Length > 0 && !acted && !toldToStop && text != "-" && SpeechIntent.Words(text).Count <= 10)
                {
                    // Only conversation, no work ("היי, אתה פה?"): a few words, big on the screen.
                    ReplyBriefly(FirstLine(text));
                }
                else if (text.Length > 0 && !requestAsks && (IsJustStatus(text) || InLanguage(text, of: runRequestForLanguage) is null))
                {
                    // Work orders end quietly: a word in the pill, no message.
                    FlashDone(FirstLine(text));
                }
                else if (Settings.ResultCallouts && text.Length > 0)
                {
                    // The answer goes on the screen, by the result; the pill only says it is done.
                    FlashDone(toldToStop ? Say("נעצר", "Stopped") : Say("סיימתי", "Done"));
                    ShowOnScreen(CardText(text), anchor: anchor);
                }
                else if (text.Length > 0) FlashLine(FirstLine(text), Math.Min(9, ScreenCard.ReadingTime(text)));
                ResumeConversation();
                break;
            case AgentOutcome.Stopped:
                EndShortTerm(ShortTermOutcome.Stopped, reply: null);
                LearnFromRun(success: false);
                UpdateCurrent(t => t.Status = TaskRecordStatus.Stopped);
                FlashLine(Say("נעצר", "Stopped"), 3);
                break;
            case AgentOutcome.Failed(var message):
                EndShortTerm(ShortTermOutcome.Failed, reply: null);
                LearnFromRun(success: false);
                UpdateCurrent(t => t.Status = TaskRecordStatus.Failed);
                Append(new(TranscriptEntryKind.Error, message));
                Sounds.Play(InterfaceSound.Error);
                FlashLine("⚠︎ " + message, 8);
                ShowOnScreen(message, anchor: null, isError: true);
                break;
            case AgentOutcome.StepLimit:
                UpdateCurrent(t => t.Status = TaskRecordStatus.Stopped);
                Append(new(TranscriptEntryKind.Notice, Say($"הגעתי למגבלת הצעדים ({Settings.MaxSteps}). אפשר להמשיך בהודעה נוספת.", $"I reached the step limit ({Settings.MaxSteps}). Send another message to go on.")));
                break;
        }
        SaveTasks();
    }

    /// <summary>Stops immediately: cancels the request, releases keys, clears prompts.</summary>
    public void Stop(string? reason = null)
    {
        partialTimer?.Cancel();
        // Words from before the stop start nothing after it.
        earlyTimer?.Cancel();
        breathTimer?.Cancel();
        early = null;
        sentence += 1;
        if (Teaching) EndTeaching(keep: false);
        if (lastVoiceStart is { } v && Since(v.At) < 4 && IsRunning) LearnAddress(v.Text, v.Profile, addressed: false);
        lastVoiceStart = null;
        queuedMessage = null;
        if (!IsRunning) return;
        stoppedRun = runNumber;
        loop?.Stop();
        ResolveConfirmation(new ConfirmationDecision.Deny("stopped"));
        if (answerWaiter is { } w) { answerWaiter = null; PendingQuestion = null; Cards.Close("answer"); w.TrySetResult(null); }
        Append(new(TranscriptEntryKind.Notice, reason ?? Say("נעצר", "Stopped")));
    }

    public void TogglePause()
    {
        if (loop is not { } working || !IsRunning) return;
        // (The loop also holds still while the user's hands are busy; that is
        // not a pause, and pausing then must not become "go on".)
        if (IsPaused)
        {
            working.PauseOnStart = false;
            working.Resume();
            IsPaused = false;
            Append(new(TranscriptEntryKind.Notice, Say("ממשיך", "Going on")));
        }
        else
        {
            // (Before its first look the loop has not begun: it begins paused.)
            if (working.IsRunning) working.Pause(); else working.PauseOnStart = true;
            IsPaused = true;
            Append(new(TranscriptEntryKind.Notice, Say("מושהה", "Paused")));
        }
    }

    /// <summary>Working together: when the user clicks, scrolls or types while Kitte
    /// works, Kitte gives them the moment. It holds its next action until the
    /// user has been still for a short while, then looks at the screen again
    /// (they may have fixed or changed something) and carries on by itself.
    /// No "continue" button; Esc, "עצור" and ■ still stop it.</summary>
    private void UserTookOver()
    {
        if (!IsRunning || TakeoverPauseDisabled || loop is not { } working || IsPaused) return;
        if (!UserYielding)
        {
            UserYielding = true;
            working.YieldToUser();
            VoiceLog.Write("user working: holding the next action");
        }
        yieldTask?.Cancel();
        yieldTask = Job.After(UserQuietSeconds, () =>
        {
            if (!UserYielding) return;
            UserYielding = false;
            loop?.EndYield();
            VoiceLog.Write("user still: carrying on");
        });
    }

    /// <summary>How long the user's hands must be still before Kitte acts again.</summary>
    public const double UserQuietSeconds = 1.5;
    public bool UserYielding { get => userYielding; private set => Put(ref userYielding, value); }
    private bool userYielding;
    private Job? yieldTask;

    /// <summary>The conversation with the brain is over: its program ends with it. (After a
    /// task, also a stopped one, the conversation stays: the next words go on
    /// from it. On the Mac the last one to hold it closes it by itself.)</summary>
    public void EndConversation(bool now = false)
    {
        if (loop is not { } gone) return;
        loop = null;
        void Close() => (gone.Session as IDisposable)?.Dispose();
        // One that is still stopping keeps it until it has stopped.
        if (!now && runTask is { IsCompleted: false } run) _ = run.ContinueWith(_ => MainActor.Post(Close), TaskScheduler.Default);
        else Close();
    }

    public void NewTask()
    {
        if (IsRunning)
        {
            Stop(Say("נעצר – משימה חדשה", "Stopped: new task"));
            // (Its end may come when it is no longer the current one.)
            UpdateCurrent(t => t.Status = TaskRecordStatus.Stopped);
        }
        EndConversation();
        CurrentTaskID = null;
        OverlayModel.ClearAll();
        realInput.ResetAgentCursor();
        BubbleLine = null;
        Draft = "";
    }

    public void SelectTask(Guid id)
    {
        if (IsRunning) return;
        // Past transcripts are shown read-only; a new message starts a fresh conversation.
        EndConversation();
        CurrentTaskID = id;
        ShowHistory = false;
    }

    public void DeleteTask(Guid id)
    {
        tasks.RemoveAll(t => t.Id == id);
        if (CurrentTaskID == id) NewTask();
        Tell(nameof(Tasks));
        SaveTasks();
    }

    // MARK: Confirmation and questions

    public void ResolveConfirmation(ConfirmationDecision decision)
    {
        if (confirmWaiter is not { } waiter) return;
        confirmWaiter = null;
        if (PendingConfirmation is { } req)
        {
            var approved = decision is ConfirmationDecision.Approve;
            Append(new(TranscriptEntryKind.Notice, (approved ? Say("✓ אושר: ", "✓ Approved: ") : Say("✕ נדחה: ", "✕ Denied: ")) + req.Title));
        }
        PendingConfirmation = null;
        OverlayModel.ConfirmTarget = null;
        waiter.TrySetResult(decision);
    }

    public void Answer(string text)
    {
        if (answerWaiter is not { } waiter) return;
        answerWaiter = null;
        PendingQuestion = null;
        Cards.Close("answer");
        Append(new(TranscriptEntryKind.User, text));
        waiter.TrySetResult(text);
    }
}
