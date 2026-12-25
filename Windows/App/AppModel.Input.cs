namespace Kitte.App;

// What the user says or writes, and what it means now.
public sealed partial class AppModel
{
    // MARK: User input

    public void SubmitDraft()
    {
        var text = Draft.Trim();
        Draft = "";
        if (text.Length == 0) return;
        lastInputWasVoice = false;
        HandleUserText(text);
    }

    /// <summary>Typed or spoken text goes here: a new task, a follow-up, a correction,
    /// an answer, a yes/no, or "stop".</summary>
    public void HandleUserText(string text)
    {
        if (Teaching && !VoiceCommands.IsStopListening(text)) { HeardWhileTeaching(text); return; }
        if (Guided(text)) return;
        if (VoiceCommands.IsStopWatching(text) && Watching.Count > 0)
        {
            StopWatching();
            FlashLine(Say("הפסקתי לעקוב", "Stopped watching"), 3);
            return;
        }
        // "תפסיק להקשיב": the microphone goes off (the task goes on).
        if (VoiceCommands.IsStopListening(text))
        {
            if (IsListeningSession) HoldListening();
            VoiceLog.Write("listening stopped by voice");
            // (At rest there is no kite on the screen to click: the shortcut is told.)
            var key = Settings.Shortcut(ShortcutAction.Listen).Title;
            FlashLine(Say($"המיקרופון כבוי · {key} מפעיל", $"The microphone is off · {key} turns it on"), 4);
            return;
        }
        // "תפסיק להסתכל": no screen until "אפשר להסתכל".
        if (VoiceCommands.IsStopLooking(text))
        {
            StopLooking();
            return;
        }
        // (An answer to a question that is already open is taken; what it
        // allows waits with the rest of the task.)
        if (Blind && (PendingConfirmation is null || VoiceCommands.Confirmation(text) is null))
        {
            if (VoiceCommands.IsLookAgain(text) && (IsRunning || !blindForSecret)) { SetBlind(false, reason: null); return; }
            if (IsRunning && VoiceCommands.IsStop(text)) { Stop(); return; }
            if (blindForSecret)
            {
                if (ScreenIsLocked)
                {
                    ReplyBriefly(Say("המסך נעול", "The screen is locked"));
                    return;
                }
                // Held until the password field is left (within a minute), then carried out.
                heldForSecret = (text, DateTime.UtcNow);
                ReplyBriefly(Say("שדה סיסמה פעיל · אעשה את זה כשתצא ממנו", "A password field is active · I’ll do it when you leave it"));
                return;
            }
            ReplyBriefly(NotLookingReply);
            return;
        }
        // Nothing is running: "עצור" only clears what is on the screen.
        if (!IsRunning && VoiceCommands.IsStop(text))
        {
            DismissCallout();
            return;
        }
        // While a task runs, what the user says goes to the brain with the
        // context, and the brain decides what it means (wait, go on, stop, a
        // correction). Kitte only held its hands while the words came in.
        if (IsRunning && IsPaused && PendingConfirmation is null && PendingQuestion is null) TogglePause();
        // A few words to Kitte when nothing runs ("שומע?", "תודה"): the brain
        // answers them in context, briefly. (During a task they go to the task's brain.)
        if (!IsRunning && PendingConfirmation is null && PendingQuestion is null && SmallTalk.Kind(text) is not null)
        {
            BrainBrief(text);
            return;
        }
        if (PendingConfirmation is not null)
        {
            if (VoiceCommands.Confirmation(text) is { } yes)
                ResolveConfirmation(yes ? ConfirmationDecision.Approve.It : new ConfirmationDecision.Deny(VoiceCommands.IsStop(text) ? text : null));
            // "רגע": the question is already waiting.
            else if (VoiceCommands.IsWait(text)) { }
            // Neither a yes nor a no: the question stays open.
            else if (lastInputWasVoice && VoiceCommands.IsUnclearYes(text)) VoiceLog.Write("an unclear answer to the question: still waiting");
            else
            {
                // Anything else is a correction: deny and pass it on.
                Append(new(TranscriptEntryKind.User, text));
                loop?.Interject(text);
                ResolveConfirmation(new ConfirmationDecision.Deny(text));
            }
            return;
        }
        if (PendingQuestion is not null)
        {
            Answer(text);
            return;
        }
        if (IsRunning && loop is { } working)
        {
            Append(new(TranscriptEntryKind.User, "↪︎ " + text));
            ShowHeardCorrection();
            runCorrected = true;
            RaiseTier(text);
            var lesson = text + "\n(The user spoke to you while you work. Understand from the context what they mean: a pause, going on, a stop, a correction, a question about something else (answer it and carry on), and act on it. If it shows a mistake to avoid or a lasting preference, call remember.)";
            if (working.IsRunning) { working.Interject(lesson); replyDue = true; } else queuedMessage = (text, lesson);
            ReleaseSpeechHold();
            return;
        }
        if (BeginsTeaching(text)) return;
        Start(text);
    }
}
