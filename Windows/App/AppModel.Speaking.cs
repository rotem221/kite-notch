using System.Windows.Threading;
using LongMemory = Kitte.Core.Memory;

namespace Kitte.App;

// What was said, on its way into the work: while it is still being said and
// when it ended; not looking at passwords; short answers.
public sealed partial class AppModel
{
    /// <summary>The utterance ended. Whatever was not handled during it goes through
    /// the same routing as typed text (task, follow-up, correction, answer,
    /// yes/no, stop).</summary>
    private void Heard(string said)
    {
        if (!AmbientListening && ToldAboutLooking(said, whole: true)) { partialTimer?.Cancel(); utterance = new UtteranceTracker(); spokenEntryID = null; return; }
        if ((AmbientListening ? said : AfterTalk(said, whole: true)) is not { } text) return;
        partialTimer?.Cancel();
        VoiceLog.Write($"final: {VoiceLog.Said(text)}");
        if (stoppedByVoice) { stoppedByVoice = false; utterance = new UtteranceTracker(); return; }
        if (Teaching) { utterance = new UtteranceTracker(); spokenEntryID = null; HeardWhileTeaching(text); return; }
        // (In the background this was already asked, with the name still there.)
        if (!AmbientListening && PartOfTalk(text, whole: true)) { utterance = new UtteranceTracker(); spokenEntryID = null; return; }
        if (Tour.Shared.IsOpen && utterance.Sent is null && GuideTalk.Move(text) is not null && Guided(text)) { utterance = new UtteranceTracker(); spokenEntryID = null; return; }
        var begun = utterance.Sent is not null;
        var step = utterance.End(text);
        VoiceLog.Write($"end → {VoiceLog.Described(step)}");
        // (Also when there is nothing new: the brain may be waiting for more.)
        if (begun) { sentenceOver = true; loop?.FinishedSpeaking(); }
        switch (step)
        {
            case UtteranceTracker.Step.SmallTalk:
                if (IsRunning) DeliverSpoken(text, final: true); else BrainBrief(text);
                break;
            case UtteranceTracker.Step.StartTask(var t):
                StartSpoken(t);
                break;
            case UtteranceTracker.Step.Finished(var t):
                DeliverSpoken(t, final: true);
                break;
            case UtteranceTracker.Step.Complete(var t):
                if (ConversationActive && !IsRunning && VoiceCommands.IsEndConversation(t))
                {
                    ConversationActive = false;
                    Sounds.Play(InterfaceSound.Close);
                    ReplyBriefly(Say("להתראות 👋", "Bye 👋"));
                    return;
                }
                lastInputWasVoice = true;
                HandleUserText(t);
                break;
        }
        spokenEntryID = null;
        ReleaseSpeechHold();
    }

    /// <summary>Live words while the user talks. "Stop" acts at once; at each short
    /// pause small talk is answered, and a clear request starts working.</summary>
    private void HeardPartial(string said)
    {
        if (!AmbientListening && ToldAboutLooking(said, whole: false)) return;
        // (In the background the words were already told apart.)
        if ((AmbientListening ? said : AfterTalk(said, whole: false)) is not { } text) return;
        if (Teaching || !AmbientListening && PartOfTalk(text, whole: false)) return;
        if (!IsRunning && SpeechIntent.Words(text).Count <= 2) PrewarmModels();
        Hear();
        LookAhead();
        if (!AmbientListening) HoldForWords(text);
        partialTimer?.Cancel();
        lastPartial = text;
        if (stoppedByVoice || PendingConfirmation is not null || PendingQuestion is not null) return;
        ActInFlow(text);
        partialTimer = Job.Start(async cancel =>
        {
            // A breath: probably the end. Read the controls meanwhile.
            if (!await MainActor.Sleep(0.15, cancel) || cancel.IsCancellationRequested) return;
            if (!IsRunning && !Blind && !IsDryRun) axReader.Prepare();
            // Words that already say what to do need no longer breath, when the
            // microphone too hears that they stopped (and not only that the
            // next word is late).
            var left = 0.5;
            if (Pace.Quick && (!IsRunning || utterance.Sent is not null) && FirstStep.ClarityOf(text) == FirstStep.Clarity.Clear)
            {
                for (; left > 0 && MicLevel.Shared.SinceVoice < 0.45; left -= 0.05)
                    if (!await MainActor.Sleep(0.05, cancel) || cancel.IsCancellationRequested) return;
                left = 0;
            }
            if (left > 0 && !await MainActor.Sleep(left, cancel)) return;
            if (cancel.IsCancellationRequested || !Voice.IsListening || lastPartial != text) return;
            ActOnPause(text);
        });
    }

    /// <summary>A reflex, not a decision: "תעצור", "רגע", "אל תפרסם" anywhere in what is
    /// being said, and Kitte's hands stop at once. The whole sentence then goes
    /// to the brain, which decides.</summary>
    private void HoldForWords(string text)
    {
        lastWordsAt = DateTime.UtcNow;
        if (!IsRunning || IsPaused || speechHold is not null || PendingConfirmation is not null || PendingQuestion is not null
            || VoiceCommands.HoldsHands(text) is not { } kind) return;
        // "תפתח רגע את…" in the sentence that began the work is only a filler,
        // and among people it is said to them.
        if (kind == VoiceCommands.Hold.Soft && (SaysOpening || room.WithOthers())) return;
        VoiceLog.Write("hands held while the user speaks");
        HandsHeld = true;
        if (kind == VoiceCommands.Hold.Strong) toldToStop = true;
        Hear();
        loop?.YieldToUser();
        speechHold = Job.Start(async cancel =>
        {
            // Nothing came of it (not for Kitte): carry on.
            var began = DateTime.UtcNow;
            while (Since(lastWordsAt) < 8 && Since(began) < 30)
                if (!await MainActor.Sleep(0.3, cancel) || cancel.IsCancellationRequested) return;
            ReleaseSpeechHold();
        });
    }
    private DateTime lastWordsAt = DateTime.MinValue;
    private Job? speechHold;

    private void ReleaseSpeechHold()
    {
        Hearing = false;
        HandsHeld = false;
        if (speechHold is not { } hold) return;
        speechHold = null;
        hold.Cancel();
        loop?.EndYield();
    }

    private TranscriptEntry? SpokenEntry => spokenEntryID is { } id ? Transcript.FirstOrDefault(e => e.Id == id) : null;

    /// <summary>The words being said now are the ones that began the task.</summary>
    private bool SaysOpening => SpokenEntry is { } entry && !entry.Text.Starts("↪︎ ");

    /// <summary>No pause needed: the first clear words of a request start the work.</summary>
    private void ActInFlow(string text)
    {
        if (!Settings.ActWhileSpeaking || MayAskForGuide(text)) return;
        var step = utterance.Flow(text, waited: loop?.WantsWords == true);
        if (step is UtteranceTracker.Step.None) return;
        VoiceLog.Write($"flow: {VoiceLog.Said(text)} → {VoiceLog.Described(step)}");
        switch (step)
        {
            case UtteranceTracker.Step.StartTask(var t):
                utteranceCleared = AmbientListening;
                StartSpoken(t);
                break;
            case UtteranceTracker.Step.StillSpeaking(var t): DeliverSpoken(t, final: false); break;
        }
    }

    /// <summary>"What can you do… about this error?": known only at the end.</summary>
    private bool MayAskForGuide(string text) => !IsRunning && utterance.Sent is null && (GuideTalk.Maybe(text) || (Tour.Shared.IsOpen && GuideTalk.Move(text) is not null));

    private void ActOnPause(string text)
    {
        if (MayAskForGuide(text)) return;
        var step = utterance.Pause(text, minWords: Settings.ActWhileSpeaking ? 3 : int.MaxValue);
        if (step is not UtteranceTracker.Step.None) VoiceLog.Write($"pause: {VoiceLog.Said(text)} → {VoiceLog.Described(step)}");
        switch (step)
        {
            case UtteranceTracker.Step.SmallTalk: if (!IsRunning) BrainBrief(text); break;
            case UtteranceTracker.Step.StartTask(var t): StartSpoken(t); break;
            case UtteranceTracker.Step.StillSpeaking(var t): DeliverSpoken(t, final: false); break;
        }
    }

    /// <summary>Words taken as a correction mid-task are shown at once in the status
    /// bubble, so speech that was not meant for Kitte never changes a task
    /// unseen (the user can say "עצור" or press Esc).</summary>
    private void ShowHeardCorrection()
    {
        TurnToCorrection();
        if (!lastInputWasVoice) return;
        ShowStatus(Say("↪︎ מעדכן לפי מה שאמרת", "↪︎ Adjusting to what you said"));
    }

    /// <summary>The first words of a spoken request: start now (or correct the task in progress).</summary>
    private void StartSpoken(string text)
    {
        lastInputWasVoice = true;
        if (BeginsTeaching(text)) return;
        if (VoiceCommands.IsStopListening(text) || VoiceCommands.IsStopLooking(text) || (VoiceCommands.IsStopWatching(text) && Watching.Count > 0) || Blind)
        {
            HandleUserText(text);
            return;
        }
        if (IsRunning && loop is { IsRunning: true } working)
        {
            Append(new(TranscriptEntryKind.User, "↪︎ " + text));
            spokenEntryID = Transcript.LastOrDefault()?.Id;
            ShowHeardCorrection();
            RaiseTier(text);
            working.Interject(text);
            replyDue = true;
        }
        else if (!IsRunning)
        {
            Start(text, modelText: SpeechIntent.EarlyTask(text));
            spokenEntryID = Transcript.LastOrDefault(e => e.Kind == TranscriptEntryKind.User)?.Id;
        }
        else queuedMessage = (text, text);
    }

    /// <summary>The words being said now are a side question (not for the task).</summary>
    private bool sideUtterance;

    /// <summary>More of the same utterance: update the transcript line and tell the
    /// model without stopping the step it is on.</summary>
    private void DeliverSpoken(string text, bool final)
    {
        if (sideUtterance)
        {
            if (final) { sideUtterance = false; AnswerOnSide(text); }
            return;
        }
        if (spokenEntryID is { } id) UpdateEntry(e => e.Id == id, e => e with { Text = e.Text.Starts("↪︎ ") ? "↪︎ " + text : text });
        var message = final ? SpeechIntent.Finished(text) : SpeechIntent.StillSpeaking(text);
        RaiseTier(text);
        // What is remembered of the request is all of it, not its first words.
        var opening = SaysOpening;
        if (opening && runRequest is not null)
        {
            runRequest = text;
            runRequestForLanguage = text;
            ShortTerm.Said(text);
        }
        if (loop is { IsRunning: true } working)
        {
            // Lessons that fit the whole request (the first words had fewer).
            var brief = final && opening && LongMemory.Briefing(text, Memory) is { } b ? "\n\n" + b : "";
            working.Note(message + brief, said: text);
        }
        else if (IsRunning) queuedMessage = (text, message);
        else if (final) Start(text, modelText: message);
    }

    // MARK: Not looking, passwords

    /// <summary>Not looking at the screen (asked by the user, or a password field).</summary>
    public bool Blind { get => blind; private set => Put(ref blind, value); }
    private bool blind;
    private bool pausedForBlind;

    /// <summary>Asked by the user, and not only a password field: said until it ends.</summary>
    public bool NotLooking => Blind && !blindForSecret;
    public static string NotLookingLine => Say("לא מסתכל על המסך · אמור ״אפשר להסתכל״", "Not looking at the screen · say “you can look”");
    private static string NotLookingReply => Say("אני לא מסתכל עכשיו · אמור ״אפשר להסתכל״", "I’m not looking right now · say “you can look”");

    private void StopLooking()
    {
        // Asked for in a password field: it lasts after the field too.
        blindForSecret = false;
        toldToStop = false;
        if (Blind) { VoiceLog.Write("not looking at the screen, as asked"); Changed(nameof(NotLooking)); }
        SetBlind(true, reason: null);
        BubbleLine = null;
        ReleaseSpeechHold();
    }

    /// <summary>The words that stopped the looking before the sentence was over.</summary>
    private string? stoppedInFlow;

    /// <summary>"Stop looking" and "you can look" come before anything else, also in a
    /// call and among people: nobody waits for the end of a sentence, or for
    /// the brain, with a card number on the screen. True when the words were that.</summary>
    private bool ToldAboutLooking(string text, bool whole)
    {
        if (Teaching) return false;
        var toKitte = Addressee.AfterWakeWord(text) is not null || !AmbientListening || JustCalled || IsEngaged && CallApp is null && !room.WithOthers();
        if (VoiceCommands.IsStopLooking(text, plainly: !toKitte))
        {
            if (!NotLooking) { stoppedInFlow = text; StopLooking(); }
            if (whole) stoppedInFlow = null;
            return true;
        }
        if (!whole) return false;
        // The same sentence went on to be about something else ("stop looking for
        // flights"). Any other one, or one heard differently, leaves it as it is.
        var before = stoppedInFlow;
        stoppedInFlow = null;
        if (before is not null && NotLooking && text.StartsWith(before, StringComparison.Ordinal))
        {
            SetBlind(false, reason: null);
        }
        else if (NotLooking && VoiceCommands.IsLookAgainPlainly(text))
        {
            SetBlind(false, reason: Say("מסתכל שוב", "Looking again"));
            return true;
        }
        return false;
    }

    public void SetBlind(bool on, string? reason)
    {
        if (on == Blind) return;
        Blind = on;
        VoiceLog.Write(on ? "not looking at the screen" : "looking again");
        if (on)
        {
            axReader.DropPrepared();
            if (IsRunning && !IsPaused) { TogglePause(); pausedForBlind = true; }
            _ = MainActor.Start(() => Live.Stop());
        }
        else if (pausedForBlind)
        {
            pausedForBlind = false;
            if (IsRunning && IsPaused) TogglePause();
            LookAgain();
        }
        if (reason is not null) FlashLine(reason, 4);
    }

    /// <summary>A password field has focus: Kitte neither looks nor listens until it is left.</summary>
    private DispatcherTimer? secureTimer;
    private bool micOffForSecret;
    private (string Text, DateTime At)? heldForSecret;

    public static bool ScreenIsLocked => LockState.ScreenIsLocked;
    private bool blindForSecret;
    private bool toldOfSecret;

    public void WatchPasswordFields()
    {
        secureTimer?.Stop();
        secureTimer = Every(0.6, CheckPasswordField);
    }

    /// <summary>A locked screen and an administrator's question count too, as on the Mac: the
    /// password is asked there. At rest Kitte neither looks nor listens, and asks the
    /// program in front nothing: each answer costs it work, and a browser the most.</summary>
    private void CheckPasswordField()
    {
        if (IsRunning || IsListeningSession || Teaching || Watching.Count > 0 || Live.IsRunning || blindForSecret || micOffForSecret)
            CheckPasswordField(ScreenIsLocked || WindowLookup.FocusedIsSecure());
    }

    /// <summary>Also when the user pressed "continue" with the caret still in the field.</summary>
    private void HoldBeforePassword()
    {
        CheckPasswordField(true);
        if (IsRunning && !IsPaused) { TogglePause(); pausedForBlind = true; }
    }

    private void CheckPasswordField(bool secure)
    {
        if (!secure) toldOfSecret = false;
        if (secure && !blindForSecret)
        {
            // Told not to look anyway: said once, not over and over.
            if (toldOfSecret && Blind && !IsListeningSession) return;
            toldOfSecret = true;
            blindForSecret = !Blind;
            if (blindForSecret) SetBlind(true, reason: null);
            if (IsListeningSession) { micOffForSecret = true; HoldListening(); }
            FlashLine(Say("שדה סיסמה · Kitte לא מסתכל ולא מקשיב", "Password field · Kitte is not looking or listening"), 3);
            VoiceLog.Write("password field: not looking or listening");
        }
        else if (!secure && (blindForSecret || micOffForSecret))
        {
            if (blindForSecret) { blindForSecret = false; SetBlind(false, reason: null); }
            if (micOffForSecret)
            {
                micOffForSecret = false;
                if (!IsListeningSession) ToggleListeningSession(byUser: false);
                calledAt = null; // Opened by itself, not by the user.
            }
            VoiceLog.Write("password field left");
            if (heldForSecret is { } held)
            {
                heldForSecret = null;
                if (Since(held.At) < 60 && !ScreenIsLocked) HandleUserText(held.Text);
            }
        }
    }

    #if KITTE_TEST_HOOKS
    /// <summary>Test hook: the first words of a spoken request, then the whole of it.</summary>
    public void TestSpoken(string first, string full, double after)
    {
        VoiceLog.Write("test: spoken start");
        StartSpoken(first);
        Job.After(after, () =>
        {
            VoiceLog.Write("test: spoken end");
            DeliverSpoken(full, final: true);
            spokenEntryID = null;
        });
    }
    #endif

    // MARK: Short answers

    /// <summary>The request the running task started with.</summary>
    private string CurrentTaskRequest => Transcript.FirstOrDefault(e => e.Kind == TranscriptEntryKind.User)?.Text ?? "";

    /// <summary>A quick question during a task: its own short model call, its own
    /// card; the task is not touched.</summary>
    public void AnswerOnSide(string question)
    {
        VoiceLog.Write($"side question while working: {VoiceLog.Said(question)}");
        var task = CurrentTaskRequest;
        var display = WorkDisplay().Frame;
        var place = new CardPlacement.Place(ScreenCard.Place.Bottom);
        ShowCard(new ScreenCard("side", "… " + question, place, display, fontSize: 17, maxWidth: 380, seconds: 30));
        _ = MainActor.Start(async () =>
        {
            var reply = await TextModel.Complete(FastConfig(), SideQuestion.SystemPrompt(task), question, timeout: 30);
            var text = reply ?? Say("לא הצלחתי לענות על זה עכשיו", "I couldn’t answer that right now");
            VoiceLog.Write($"side answer: {VoiceLog.Said(text)}");
            ShowCard(new ScreenCard("side", text, place, display, fontSize: 19, maxWidth: 420, seconds: ScreenCard.ReadingTime(text) + 2, isError: reply is null));
        });
    }

    /// <summary>A few words said to Kitte with nothing running: the fast brain answers,
    /// knowing the recent conversation.</summary>
    private void BrainBrief(string text)
    {
        var recent = Transcript.TakeLast(4)
            .Where(e => e.Kind is TranscriptEntryKind.User or TranscriptEntryKind.Assistant)
            .Select(e => $"{(e.Kind == TranscriptEntryKind.User ? "User" : "Kitte")}: {e.Text.First(160)}").Joined("\n");
        _ = MainActor.Start(async () =>
        {
            var reply = await TextModel.Complete(FastConfig(), BriefSystem,
                (recent.Length == 0 ? "" : $"Recent conversation:\n{recent}\n\n") + $"The user said: {text}", timeout: 15);
            var r = (reply ?? "").Trim();
            if (r.Length == 0) { ReplyBriefly("👂"); return; }
            if (r.Upper().Starts("TASK")) { Start(text); return; }
            ReplyBriefly(r);
        });
    }

    /// <summary>A few words, right away, on the screen: no model, no screen work.</summary>
    public void ReplyBriefly(string text)
    {
        VoiceLog.Write($"brief reply: {VoiceLog.Said(text)}");
        if (AmbientListening) Engage(12);
        relistenOnce = lastInputWasVoice || Voice.IsListening;
        // Once, in Kitte's message (a card on the screen as well used to cover it).
        var display = WorkDisplay().Frame;
        // Still drawing on the screen: the words come once the drawing is done.
        var drawingLeft = Math.Max((OverlayModel.ScheduleEnd - DateTime.UtcNow).TotalSeconds, Cards.DrawingLeft);
        if (drawingLeft > 0.1)
        {
            Job.After(drawingLeft + 0.2, () => ShowBrief(text, display));
            return;
        }
        ShowBrief(text, display);
    }

    private void ShowBrief(string text, CGRect display) =>
        ShowCard(new ScreenCard("brief", text, new CardPlacement.Place(ScreenCard.Place.Top), display, fontSize: 20, bold: true, maxWidth: 460,
            seconds: SpeechIntent.Words(text).Count <= 6 ? 4.5 : Math.Min(9, ScreenCard.ReadingTime(text))));

    /// <summary>A short line in Kitte's message, gone after a moment.</summary>
    public void FlashLine(string text, double seconds)
    {
        doneTask?.Cancel();
        BubbleLine = text;
        doneTask = Job.After(seconds, () =>
        {
            if (BubbleLine != text || IsRunning) return;
            BubbleLine = null;
        });
    }
}
