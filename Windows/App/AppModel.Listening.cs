using System.Windows.Threading;

namespace Kitte.App;

// The microphone: always-on listening, turning it on and off, and telling the
// user when it does not hear.
public sealed partial class AppModel
{
    // MARK: Always-on listening

    /// <summary>Names of the programs that are open now, so that they are heard and understood right.</summary>
    private static List<string> OpenAppNames() => FrontApp.RunningApps().Select(a => a.LocalizedName ?? "").Where(n => n.Length > 0).ToList();

    /// <summary>Opens the microphone in the background (setting "always listen").</summary>
    public void StartAmbient()
    {
        if (!Settings.SetupDone || !Settings.AlwaysListen || AmbientMuted || AmbientListening || Voice.IsListening) return;
        // The apps on this PC, so their names are heard right.
        VoiceController.Vocabulary = [.. VoiceController.CommonNames.Concat(OpenAppNames()).Take(90)];
        var locale = Settings.VoiceLocale;
        AmbientListening = true;
        WatchCalls();
        _ = MainActor.Start(async () =>
        {
            VoiceLog.Write("ambient listening on");
            await Voice.StartContinuous(locale, onPartial: AmbientPartial, onUtterance: AmbientUtterance, onEnd: () =>
            {
                AmbientListening = false;
                VoiceLog.Write("ambient listening off");
                if (Voice.LastError is { } broke)
                {
                    // It would only fail again: off, with the reason, until turned on.
                    AmbientMuted = true;
                    TellNotHearing(broke);
                    return;
                }
                // Ended by itself (not muted): open again shortly.
                if (Settings.AlwaysListen && !AmbientMuted) Job.After(1, StartAmbient);
            });
            if (Voice.LastError is { } err && !Voice.IsListening)
            {
                AmbientListening = false;
                AmbientMuted = true;
                var missing = NotGranted();
                var busy = micApp is { } holder ? Say($"{holder} תופסת את המיקרופון ולא הצלחתי לפתוח אותו. אפשר לכתוב לי, או להפעיל אותי שוב אחר כך.", $"{holder} is holding the microphone and I could not open it. Type to me, or turn me on again later.") : null;
                if (missing.Count == 0) TellNotHearing(busy ?? err); else TellMissing(missing);
                VoiceLog.Write($"ambient failed: {err}");
            }
        });
    }

    /// <summary>What listening needs and does not have.</summary>
    public static IReadOnlyList<PermissionKind> NotGranted() => Permissions.Missing(PermissionState.Denied, PermissionState.NotDetermined);

    public void StopAmbient(bool muted)
    {
        AmbientMuted = muted;
        Engaged = false;
        if (muted && BubbleLine == Greeting) BubbleLine = null;
        callWatch?.Stop();
        callWatch = null;
        if (AmbientListening) Voice.StopListening();
        AmbientListening = false;
        earlyTimer?.Cancel();
        breathTimer?.Cancel();
        early = null;
        utteranceCleared = false;
        judgedInFlow = false;
        judgedForOther = false;
        Hearing = false;
        room = new RoomTalk();
        calledAt = null;
    }

    /// <summary>Talking with the user: speech counts without the wake word for a while.</summary>
    public void Engage(double seconds = 8)
    {
        if (!Engaged) VoiceLog.Write("engaged");
        Engaged = true;
        engageTask?.Cancel();
        engageTask = Job.Start(async cancel =>
        {
            while (true)
            {
                if (!await MainActor.Sleep(seconds, cancel) || cancel.IsCancellationRequested) return;
                // Stays open while a task runs (for corrections), not while
                // others keep talking in the room.
                if (!IsRunning) break;
            }
            Engaged = false;
            VoiceLog.Write("disengaged");
        });
    }

    /// <summary>Said out loud on the screen, and the window to fix it opens: without
    /// this Kitte only looks deaf. (On Windows only hearing can be missing.)</summary>
    public void TellMissing(IReadOnlyList<PermissionKind> kinds)
    {
        // The window where it is given is open already.
        if (AppDelegate.Shared?.IsWelcoming == true) { FinishSettingUp(); return; }
        var names = kinds.Select(k => k.Title()).Joined(", ");
        VoiceLog.Write($"missing permissions: {kinds.Select(k => k.ToString()).Joined(", ")}");
        BubbleLine = null;
        ShowOnScreen(Say($"אני לא שומע: חסר לי משהו ({names}). פתחתי חלון להשלמה.", $"I can't hear you: something is missing ({names}). I opened a window to finish it."),
                     anchor: null, isError: true, seconds: 20);
        AppDelegate.Shared?.ShowWelcome(WelcomeStep.Permissions);
    }

    /// <summary>Before the first run is over there is nothing to hear with yet, perhaps, and no
    /// brain: that is no trouble to tell of. The window to go on in comes to the front.</summary>
    private bool WaitsForSetup()
    {
        if (Settings.SetupDone) return false;
        FinishSettingUp();
        return true;
    }

    private void FinishSettingUp()
    {
        VoiceLog.Write("listening waits for the first run");
        FlashLine(Say("קודם מסיימים להגדיר", "Finish setting up first"), 4);
        AppDelegate.Shared?.GoOnWithWelcome();
    }

    private void TellNotHearing(string text, double seconds = 15)
    {
        BubbleLine = null;
        ShowOnScreen(text, anchor: null, isError: true, seconds: seconds);
    }

    /// <summary>The microphone is open and nothing is heard: opened again once, and if
    /// that does not help the user is told, not left talking to nobody.</summary>
    private int hearingChecks;
    private void CheckHearing()
    {
        hearingChecks += 1;
        if (hearingChecks == 2) VoiceLog.Write(Voice.ChannelsLine + MicLevelLine);
        if (Voice.Trouble == HearingTrouble.NotOpening)
        {
            if (toldNotOpening) return;
            toldNotOpening = true;
            TellNotHearing(micApp is { } holder ? Say($"קשה לי לשמוע: {holder} תופסת את המיקרופון. מנסה שוב.", $"It’s hard for me to hear: {holder} is holding the microphone. Trying again.")
                : Say("המיקרופון עוד לא נפתח. מנסה שוב.", "The microphone has not opened yet. Trying again."), seconds: 6);
            return;
        }
        CheckHardToHear();
        if (Voice.Trouble is not { } trouble || hearingTold >= 2) return;
        hearingTold += 1;
        VoiceLog.Write($"not hearing ({trouble}); {Voice.ChannelsLine}");
        if (hearingTold != 2) { Voice.Reopen(); return; }
        if (trouble != HearingTrouble.NotOpening && OfferLouder()) return;
        switch (trouble)
        {
            case HearingTrouble.Silent:
                TellNotHearing(Say("המיקרופון פתוח, אבל לא מגיע ממנו קול. כדאי לבדוק איזה מיקרופון נבחר בהגדרות › מערכת › צליל.", "The microphone is open but no sound comes from it. Check which one is chosen in Settings › System › Sound."));
                break;
            case HearingTrouble.NoWords when Voice.IsNoisy:
                TellHardToHear(HearingTrouble.Noise);
                break;
            case HearingTrouble.NoWords:
                TellNotHearing(micApp is { } app ? Say($"אני שומע קול, אבל לא מצליח לזהות מילים. ייתכן ש-{app} תופסת את המיקרופון.", $"I hear a voice but can't make out words. {app} may be holding the microphone.")
                    : Say("אני שומע קול, אבל לא מצליח לזהות מילים. כדאי לכבות ולהדליק את המיקרופון שלי.", "I hear a voice but can't make out words. Try turning my microphone off and on."));
                break;
        }
    }
    private int hearingTold;
    private bool toldNotOpening;

    /// <summary>Words came before, and now there is only noise: the recognition begins
    /// afresh, and if that does not help it is said, once in a while.</summary>
    private void CheckHardToHear()
    {
        var toKitte = JustCalled || IsEngaged && !IsRunning || PendingQuestion is not null || PendingConfirmation is not null;
        if (Voice.LaterTrouble(toKitte) is not { } trouble) { hardChecks = 0; return; }
        hardChecks += 1;
        if (hardChecks == 1) { Voice.Refresh(); return; }
        // Music or a video in the room: once, until the microphone is opened again.
        if (toKitte ? hardToldAt is { } at && Since(at) < 60 : hardTold) return;
        hardTold = true;
        VoiceLog.Write($"hard to hear ({trouble})" + MicLevelLine);
        if (trouble == HearingTrouble.Faint && toKitte && OfferLouder()) { hardToldAt = DateTime.UtcNow; return; }
        TellHardToHear(trouble);
    }
    private int hardChecks;
    private bool hardTold;
    private DateTime? hardToldAt;

    private void TellHardToHear(HearingTrouble trouble)
    {
        hardToldAt = DateTime.UtcNow;
        var why = trouble == HearingTrouble.Noise ? Say("קצת קשה לי לשמוע, יש הרבה רעש ברקע.", "It’s a little hard for me to hear, there is a lot of noise.")
            : micApp is { } app ? Say($"קצת קשה לי לשמוע, גם {app} משתמשת במיקרופון.", $"It’s a little hard for me to hear, {app} is using the microphone too.")
            : Say("קצת קשה לי לשמוע.", "It’s a little hard for me to hear.");
        TellNotHearing(why + " " + Say("כדאי לדבר קרוב יותר, או לכתוב לי.", "Speak closer, or type to me."), seconds: 8);
    }

    private void WatchCalls()
    {
        hearingChecks = 0;
        hearingTold = 0;
        hardChecks = 0;
        toldNotOpening = false;
        hardTold = false;
        micOfferRefused = false;
        callWatch?.Stop();
        callWatch = Every(3, () =>
        {
            var apps = MicUsage.OtherAppsUsingInput();
            var call = apps.FirstOrDefault(CallApps.IsCall);
            if (call != CallApp) CallApp = call;
            var app = call ?? apps.FirstOrDefault();
            if (app != micApp) { micApp = app; VoiceLog.Write($"microphone also used by: {app ?? "nobody"}{(call is null ? "" : " (a call)")}"); }
            CheckHearing();
        });
    }

    /// <summary>The user pressed the microphone (or the hotkey) to talk to Kitte: until
    /// they have said something, or half a minute has passed, it is for Kitte,
    /// whatever was said in the room before.</summary>
    private DateTime? calledAt;
    private bool JustCalled => calledAt is { } at && Since(at) < 30;
    /// <summary>When its name was last heard.</summary>
    private DateTime? namedAt;
    private bool CalledByName => !lastInputWasVoice || !AmbientListening || JustCalled || namedAt is { } at && Since(at) < 12;
    private void Called()
    {
        calledAt = DateTime.UtcNow;
        room = new RoomTalk();
    }

    /// <summary>Push to talk, or (with hands-free on) start and end a conversation.</summary>
    public void ToggleListening()
    {
        if (!IsListeningSession && WaitsForSetup()) return;
        if (Settings.AlwaysListen)
        {
            if (AmbientListening)
            {
                if (Engaged || IsRunning)
                {
                    StopAmbient(muted: true);
                    Sounds.Play(InterfaceSound.Close);
                    TellMicrophone();
                }
                else
                {
                    // Hotkey or mic while listening in the background: "I'm talking to you".
                    Called();
                    Engage();
                    Sounds.Play(InterfaceSound.Listen);
                }
            }
            else
            {
                AmbientMuted = false;
                StartAmbient();
                Called();
                Engage();
                Sounds.Play(InterfaceSound.Listen);
                TellMicrophone();
                if (!LooksAgain()) Greet();
            }
            return;
        }
        if (Voice.IsListening || ConversationActive)
        {
            ConversationActive = false;
            Voice.StopListening();
            TellMicrophone();
            return;
        }
        ConversationActive = Settings.HandsFree;
        BeginListening(quiet: false);
        TellMicrophone();
        if (!LooksAgain()) Greet();
    }

    /// <summary>Said in Kitte's message only when the user turns the microphone on.</summary>
    public static string Greeting => Say("מה עושים היום?", "What can I do for you?");

    /// <summary>Told not to look, then turned off and on by the user: a fresh start, and nobody has
    /// to say "you can look" first. (A password field still holds it.)</summary>
    private bool LooksAgain()
    {
        if (!NotLooking) return false;
        SetBlind(false, reason: Say("מסתכל שוב", "Looking again"));
        return true;
    }

    private void Greet()
    {
        if (IsRunning || PendingQuestion is not null || PendingConfirmation is not null || PendingMaybe is not null || MicOffer is not null) return;
        FlashLine(Greeting, 5);
    }

    /// <summary>The kite in the capsule, or the icon's menu: play starts listening (and
    /// stays listening, acting on what is said to Kitte); stop closes the microphone.</summary>
    public bool IsListeningSession => AmbientListening || Voice.IsListening || ConversationActive;

    /// <summary>The microphone was just turned on or off: the capsule says so for a
    /// moment. (Only on Windows, where nothing of Kitte's is on the screen at rest
    /// and the icon by the clock may be hidden behind the arrow.)</summary>
    public bool MicrophoneJustChanged { get => microphoneJustChanged; private set => Put(ref microphoneJustChanged, value); }
    private bool microphoneJustChanged;
    private Job? microphoneTold;
    private void TellMicrophone()
    {
        microphoneTold?.Cancel();
        MicrophoneJustChanged = true;
        microphoneTold = Job.After(1.5, () => MicrophoneJustChanged = false);
    }

    public void ToggleListeningSession(bool byUser = true)
    {
        if (!IsListeningSession && WaitsForSetup()) return;
        if (IsListeningSession)
        {
            HoldListening();
            VoiceLog.Write("listening stopped by the user");
        }
        else
        {
            var missing = Permissions.Missing(PermissionState.Denied);
            ResumeListening();
            Called();
            Engage(20);
            var looks = byUser && LooksAgain();
            if (missing.Count > 0) TellMissing(missing); else if (byUser && !looks) Greet();
            VoiceLog.Write("listening started by the user");
        }
    }

    /// <summary>The shortcut, wherever the user is: off when listening, on when not.</summary>
    public void SwitchListening()
    {
        if (!IsListeningSession && WindowLookup.FocusedIsSecure())
        {
            // Pressed again in the field: it stays off after it too.
            micOffForSecret = !micOffForSecret;
            FlashLine(micOffForSecret ? Say("שדה סיסמה · ההאזנה תופעל אחריו", "Password field · listening starts after it") : Say("ההאזנה כבויה", "Listening is off"), 3);
            return;
        }
        ToggleListeningSession();
    }

    /// <summary>The white stop button: on hold, not listening at all.</summary>
    public void HoldListening()
    {
        if (AmbientListening) StopAmbient(muted: true);
        ConversationActive = false;
        if (Voice.IsListening) Voice.StopListening();
        if (BubbleLine == Greeting) BubbleLine = null;
        Sounds.Play(InterfaceSound.Close);
        TellMicrophone();
    }

    /// <summary>The white microphone button: listening again.</summary>
    public void ResumeListening()
    {
        if (Settings.AlwaysListen)
        {
            AmbientMuted = false;
            StartAmbient();
            Sounds.Play(InterfaceSound.Listen);
        }
        else
        {
            ConversationActive = Settings.HandsFree;
            BeginListening(quiet: false);
        }
        TellMicrophone();
    }

    private void BeginListening(bool quiet)
    {
        Bubble?.Show();
        if (!quiet) Sounds.Play(InterfaceSound.Listen);
        var locale = Settings.VoiceLocale;
        _ = MainActor.Start(async () =>
        {
            utterance = new UtteranceTracker();
            stoppedByVoice = false;
            VoiceLog.Write("listening");
            await Voice.StartListening(locale, onPartial: HeardPartial, onFinal: text =>
            {
                if (SaidBeforeAsked(text)) return;
                Heard(text);
            }, onEnd: ListeningEnded);
            if (Voice.LastError is { } err && !Voice.IsListening)
            {
                ConversationActive = false;
                Append(new(TranscriptEntryKind.Error, err));
                BubbleLine = err;
            }
        });
    }

    private void ListeningEnded()
    {
        if (Settings.AlwaysListen && !AmbientMuted)
        {
            // Push-to-talk ended: go back to listening in the background.
            Job.After(0.3, StartAmbient);
            return;
        }
        if (relistenOnce && !ConversationActive)
        {
            // After a quick "yes, I hear you" the user usually goes on talking.
            relistenOnce = false;
            if (utterance.Sent is null && !IsRunning)
            {
                Job.After(0.25, () =>
                {
                    if (Voice.IsListening) return;
                    BeginListening(quiet: true);
                });
            }
            return;
        }
        if (!ConversationActive) return;
        Job.After(0.4, () =>
        {
            if (!ConversationActive || Voice.IsListening) return;
            BeginListening(quiet: true);
        });
    }

    /// <summary>When the last task ended: a "go on" soon after belongs to it.</summary>
    private DateTime? lastFinishedAt;

    /// <summary>No spoken replies: answers are shown on the screen. In a hands-free
    /// conversation, listening simply starts again.</summary>
    private void ResumeConversation()
    {
        lastFinishedAt = DateTime.UtcNow;
        // The user started listening: the talk goes on after the answer.
        if (AmbientListening) { Engage(30); return; }
        if (!ConversationActive || IsRunning || Voice.IsListening) return;
        BeginListening(quiet: true);
    }

    /// <summary>The PC woke up: the microphone that was open before is opened again, and the live view.</summary>
    public void HearAgain()
    {
        LookAgain();
        if (Voice.IsListening) Voice.Reopen();
    }
}
