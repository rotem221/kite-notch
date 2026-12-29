namespace Kitte.App;

// Speech in the background: is it for Kitte, and what follows from that.
public sealed partial class AppModel
{
    /// <summary>The words right after the press, unless they are plainly for someone else.</summary>
    private bool CalledFor(string text) =>
        JustCalled && Addressee.Decide(text, new AddressContext(inCall: CallApp is not null, justCalled: true)) is AddressVerdict.Addressed;

    /// <summary>The user is in a chat (with people or with another AI): what they say is
    /// often dictated into it, also when it sounds like a request.</summary>
    private bool InChat =>
        !JustCalled && PendingConfirmation is null && PendingQuestion is null && PendingMaybe is null && MicOffer is null && Addressee.IsChatApp(FrontApp.Context().FrontmostAppId);

    /// <summary>Live words in the background: shown and acted on only when they are for us.</summary>
    private void AmbientPartial(string said)
    {
        if (ToldAboutLooking(said, whole: false)) return;
        if (AfterTalk(said, whole: false) is not { } text) return;
        if (Teaching || PartOfTalk(text, whole: false)) return;
        var wake = Addressee.AfterWakeWord(text);
        if (wake is not null) namedAt = DateTime.UtcNow;
        if (wake is not null && !Engaged)
        {
            Engage();
            Sounds.Play(InterfaceSound.Listen);
        }
        // It hears: said at the first word, before it is known who it is for.
        // Once it is understood to be for someone else, the word goes away.
        var others = room.WithOthers();
        if (!judgedForOther && Kitte.Core.WorkState.ShowsListening(toKitte: wake is not null || JustCalled || utteranceCleared || (Engaged && !others), running: IsRunning,
                withOthers: others || (InChat && !IsRunning), inCall: CallApp is not null,
                score: Addressee.Score(text), words: SpeechIntent.Words(text).Count)) Hear(); else Hearing = false;
        HoldForWords(text);
        JudgeInFlow(text);
        if (Pace.Quick) JudgeAtBreath(text);
        // Talking with someone else: the brain says whether this is for Kitte.
        // "עצור" still acts at once.
        var calledNow = wake is not null;
        if ((room.WithOthers() || InChat) && !calledNow && !utteranceCleared && SmallTalk.Kind(text) != SmallTalkKind.HearingCheck && !(IsRunning && VoiceCommands.IsStop(text)))
        {
            JudgeWhileSpoken(text);
            return;
        }
        if (!IsEngaged) return;
        var t = wake ?? text;
        if (string.IsNullOrWhiteSpace(t)) return;
        // Act while speaking only on words that clearly read as a request (or
        // follow the name). Other talk waits for the whole sentence and the
        // addressee check, so room conversation never starts a task.
        var named = wake is not null;
        // ("Stop" and "wait" during a task are held to nothing: hands still first.)
        if (!(named || utteranceCleared || CalledFor(t) || Addressee.Score(t) >= 2 || (IsRunning && (VoiceCommands.IsStop(t) || VoiceCommands.IsWait(t))))) return;
        HeardPartial(t);
    }

    #if KITTE_TEST_HOOKS
    /// <summary>Test hook (<c>--glide-demo</c>): a card appears, then Kitte moves it aside.</summary>
    public void TestGlide()
    {
        var d = WorkDisplay().Frame;
        var text = Say("# סיימתי את המיילים\n- 12 מיילים סווגו\n- 4 משימות נוספו ל־To Do", "# The emails are done\n- 12 emails sorted\n- 4 tasks added to To Do");
        ShowCard(new ScreenCard("answer", text, new CardPlacement.Place(ScreenCard.Place.Top), d, seconds: 12));
        Job.After(2.5, () => ShowCard(new ScreenCard("answer", text, new CardPlacement.At(new CGPoint(d.MinX + 140, d.MaxY - 330)), d, seconds: 8)));
    }

    /// <summary>Test hook (<c>--look-demo</c>): how long the first look takes, cold and
    /// after the first words of a request. Nothing is kept or sent.</summary>
    public void TestLook() => _ = MainActor.Start(async () =>
    {
        async Task Look(string name)
        {
            var t = DateTime.UtcNow;
            var limits = Settings.ImageLimits with { MaxLongEdge = 1440 };
            loopLimits = limits;
            await StartLive();
            var a = DateTime.UtcNow;
            var list = axReader.Snapshot();
            ImagePayload? shot = null;
            try { shot = await capturer.Capture(WorkDisplay(), limits, []); } catch (Exception) { }
            var b = DateTime.UtcNow;
            var n = (await list)?.Elements.Count ?? -1;
            VoiceLog.Write($"look {name}: view {(int)(a - t).TotalMilliseconds} ms, picture {(int)(b - a).TotalMilliseconds} ms, all {(int)(DateTime.UtcNow - t).TotalMilliseconds} ms, {shot?.Width ?? 0} px, {n} controls, live {capturer.LiveFramesUsed}, early {axReader.EarlyUsed}");
        }
        for (var i = 1; i <= 3; i++)
        {
            await Live.Stop();
            axReader.DropPrepared();
            await Look($"cold {i}");
            await Live.Stop();
            HeardPartial(Say("תפתח", "open"));
            await MainActor.Sleep(0.7);
            HeardPartial(Say("תפתח את", "open the"));
            await MainActor.Sleep(0.66);
            await Look($"ahead {i}");
        }
        ScheduleLiveStop(after: 1);
        await MainActor.Sleep(2);
        VoiceLog.Write($"look: view closed {!Live.IsRunning}");
    });

    /// <summary>Test hook (<c>--heard &lt;sec&gt; &lt;text&gt;</c>): as if the background listener heard it.</summary>
    public void TestHeard(string text) => AmbientUtterance(text);
    #endif

    /// <summary>One utterance heard in the background: is it for us?</summary>
    private void AmbientUtterance(string said)
    {
        if (ToldAboutLooking(said, whole: true))
        {
            partialTimer?.Cancel();
            earlyTimer?.Cancel();
            breathTimer?.Cancel();
            early = null;
            utteranceCleared = false;
            judgedInFlow = false;
            judgedForOther = false;
            utterance = new UtteranceTracker();
            spokenEntryID = null;
            return;
        }
        if (AfterTalk(said, whole: true) is not { } text) return;
        partialTimer?.Cancel();
        earlyTimer?.Cancel();
        breathTimer?.Cancel();
        var cleared = utteranceCleared;
        var judged = judgedWords;
        utteranceCleared = false;
        judgedInFlow = false;
        judgedWords = 0;
        sentence += 1;
        judgedForOther = false;
        try { AmbientUtterance(text, cleared, judged); }
        finally { early = null; }
    }

    private void AmbientUtterance(string text, bool cleared, int judged)
    {
        if (Teaching) { utterance = new UtteranceTracker(); spokenEntryID = null; HeardWhileTeaching(text); return; }
        if (PartOfTalk(text, whole: true)) { utterance = new UtteranceTracker(); Hearing = false; return; }
        if (SaidBeforeAsked(text)) { utterance = new UtteranceTracker(); return; }
        if (Tour.Shared.IsOpen && CallApp is null && GuideTalk.Move(text) is not null && Guided(text)) { utterance = new UtteranceTracker(); Hearing = false; return; }
        var named = Addressee.AfterWakeWord(text) is not null;
        var context = new AddressContext(
            engaged: IsEngaged,
            inCall: CallApp is not null,
            awaitingAnswer: PendingQuestion is not null || PendingConfirmation is not null || PendingMaybe is not null || MicOffer is not null,
            appNames: OpenAppNames().Select(n => n.Lower()).ToList(),
            awaitingYesNo: PendingConfirmation is not null,
            afterTask: !IsRunning && lastFinishedAt is { } ended && Since(ended) < 120,
            working: IsRunning,
            justCalled: JustCalled);
        var verdict = Addressee.DecideWithTail(text, context);
        // How it was said (loudness, pitch): learned from the user's answers.
        var profile = Voice.TakeSpeechProfile();
        // In a talk with someone else words are not enough, a "כן" that would
        // approve something least of all: the brain reads it in context.
        if (cleared) verdict = new AddressVerdict.Addressed(text);
        else if ((room.WithOthers() || InChat) && !named && SmallTalk.Kind(text) != SmallTalkKind.HearingCheck && !(IsRunning && VoiceCommands.IsStop(text)))
        {
            verdict = verdict switch
            {
                AddressVerdict.Addressed(var t) => new AddressVerdict.Maybe(t),
                AddressVerdict.EndConversation => new AddressVerdict.Ignore("talking to someone else"),
                _ => verdict,
            };
        }
        if (verdict is AddressVerdict.Addressed(var meant))
        {
            lastVoiceStart = (meant, profile, DateTime.UtcNow);
            if (JustCalled) namedAt = DateTime.UtcNow;
            // "Do you hear me?" is not yet what they called it for.
            calledAt = JustCalled && SmallTalk.Kind(meant) is not null ? DateTime.UtcNow : null;
        }
        // Room talk stays off disk, unless debugging is turned on by hand
        // ("VoiceDebug": true in preferences.json).
        if (verdict is AddressVerdict.Ignore(var reason)) VoiceLog.Write($"heard: {VoiceLog.Said(text)} → ignored ({reason})");
        else VoiceLog.Write($"heard: {VoiceLog.Said(text)} → {VoiceLog.Described(verdict)}");
        switch (verdict)
        {
            case AddressVerdict.Addressed(var t):
            {
                if (MicOffer is not null && VoiceCommands.Confirmation(t) is { } raise)
                {
                    ResolveMicOffer(raise);
                    utterance = new UtteranceTracker();
                    return;
                }
                if (PendingMaybe is { } maybe && VoiceCommands.Confirmation(t) is { } yes)
                {
                    ResolveMaybe(yes ? maybe : null);
                    utterance = new UtteranceTracker();
                    return;
                }
                // Begun on its first words, in a chat or among people: is the whole
                // sentence for Kitte too?
                var among = room.WithOthers() || InChat;
                // (Out of a chat: when much was said after the words that were judged.)
                var grew = Pace.Quick && judged > 0 && SpeechIntent.Words(text).Count >= judged + 6;
                var doubt = cleared && !named && utterance.Sent is not null && (among || grew);
                var whole = doubt ? AskAddressee(text) : null;
                var opening = SaysOpening;
                Engage();
                room.Add(text, RoomTalkSide.Kitte);
                lastForKitte = text;
                if (string.IsNullOrWhiteSpace(t))
                {
                    // Only the name: show that it hears.
                    utterance = new UtteranceTracker();
                    ReplyBriefly(Say("כן? 👂", "Yes? 👂"));
                }
                else Heard(t);
                if (whole is not null) TakeBackUnlessForKitte(text, whole, began: opening, profile, hold: among);
                break;
            }
            case AddressVerdict.Maybe(var t):
                utterance = new UtteranceTracker();
                // The brain reads it in context; it asks only if it is still unsure.
                JudgeAddressee(t, profile, askIfUnsure: PendingConfirmation is null && PendingQuestion is null);
                break;
            case AddressVerdict.Ignore:
            {
                utterance = new UtteranceTracker();
                Hearing = false;
                // In a conversation with Kitte (or while it works), word rules do
                // not get the last say: the brain reads the sentence in context.
                var n = SpeechIntent.Words(text).Count;
                var score = Addressee.Score(text, context.AppNames);
                if (((IsEngaged || context.AfterTask) && n >= 2) || (n >= 2 && n <= 5 && score >= 0) || score >= 1)
                    JudgeAddressee(text, profile, askIfUnsure: false);
                else
                {
                    ReleaseSpeechHold();
                    if (n >= 3) room.Add(text, RoomTalkSide.Others);
                }
                break;
            }
            case AddressVerdict.EndConversation:
                utterance = new UtteranceTracker();
                engageTask?.Cancel();
                Engaged = false;
                if (!IsRunning) ReplyBriefly(Say("בכיף 🙂", "Anytime 🙂"));
                Engaged = false;
                break;
        }
    }

    /// <summary>The last words taken as a request without asking the brain.</summary>
    private string? lastForKitte;
    /// <summary>The talk around the PC in the last minutes (memory only, never saved).</summary>
    private RoomTalk room = new();
    /// <summary>The words being said now were already found to be for Kitte.</summary>
    private bool utteranceCleared;
    /// <summary>A sentence being judged while it is still said.</summary>
    private (string Text, Task<AddresseeQuestion.Answer> Answer)? early;
    private Job? earlyTimer;

    /// <summary>Is this sentence for Kitte? Decided by the (fast) brain from the talk
    /// around it, what Kitte is doing and the app in front, not by words.</summary>
    private Task<AddresseeQuestion.Answer> AskAddressee(string text)
    {
        if (early is { } e && !SpeechIntent.HasNews(sent: e.Text, now: text)) return e.Answer;
        var recent = Transcript.TakeLast(6).Where(l => l.Kind is TranscriptEntryKind.User or TranscriptEntryKind.Assistant).ToList();
        double? ago = recent.Count > 0 ? Since(recent[^1].Date) : null;
        var app = FrontApp.Context().FrontmostAppName ?? "?";
        var dictating = CallApp is null && micApp is not null ? $". {micApp} also has the microphone open: the user may be dictating into it" : "";
        var withKitte = (ago ?? double.PositiveInfinity) < 1800 ? recent.Select(l => $"{(l.Kind == TranscriptEntryKind.User ? "User" : "Kitte")}: {l.Text.First(160)}").ToList() : [];
        var around = room.Described(except: text);
        var working = IsRunning ? CurrentTaskRequest : null;
        var asked = PendingQuestion ?? (PendingConfirmation is { } c ? $"an approval, yes or no: {c.Title} {c.Detail}" : null)
            ?? (PendingMaybe is { } m ? $"\"Did you mean me?\", yes or no, about: {m}" : null)
            ?? (MicOffer is { } low ? $"\"The microphone is turned down to {low}%. Raise it?\", yes or no" : null);
        var inCall = CallApp is not null;
        VoiceLog.Write("addressee: asking the brain");
        return MainActor.Start(async () =>
        {
            // (Another program has to say where its caret is: asked, and read a moment later.)
            var typing = WindowLookup.CaretPoint() is not null;
            if (!typing) { await MainActor.Sleep(0.12); typing = WindowLookup.CaretPoint() is not null; }
            var front = app + (typing ? " (a text field is focused there: the user may be dictating into it)" : "")
                + " (if it is a chat, messaging, mail or AI app, the user may be dictating into it)" + dictating;
            var question = new AddresseeQuestion(sentence: text, withKitte: withKitte, secondsSinceKitte: ago, room: around,
                workingOn: working, kitteAsked: asked, front: front, inCall: inCall);
            var sent = DateTime.UtcNow;
            ProviderConfig config = AskingConfig(), fast = FastConfig();
            var reply = await TextModel.Complete(config: config, system: AddresseeQuestion.System, prompt: question.Prompt, timeout: 15);
            // An account without this model: the one that answers short requests, from now on.
            if (reply is null && config.Model != fast.Model && Since(sent) < 10)
            {
                reply = await TextModel.Complete(config: fast, system: AddresseeQuestion.System, prompt: question.Prompt, timeout: 15);
                if (reply is not null) askFastModel = true;
            }
            var answer = AddresseeQuestion.Parse(reply);
            VoiceLog.Write($"addressee by the brain: {answer switch { AddresseeQuestion.Answer.Kitte => "for Kitte", AddresseeQuestion.Answer.Other => "not for Kitte", _ => "unsure" }}");
            return answer;
        });
    }

    /// <summary>An answer that failed on the way counts as "unsure": held hands are let go.</summary>
    private static async Task<AddresseeQuestion.Answer> Unfailing(Task<AddresseeQuestion.Answer> asked)
    {
        try { return await asked; } catch (Exception) { return AddresseeQuestion.Answer.Unsure; }
    }

    private void JudgeAddressee(string text, SpeechProfile profile, bool askIfUnsure)
    {
        var asked = AskAddressee(text);
        var shown = confirmationShown;
        _ = MainActor.Start(async () =>
        {
            var answer = await Unfailing(asked);
            // In the middle of a talk with others nothing is asked.
            var ask = askIfUnsure && !room.WithOthers();
            // A question that came up meanwhile was not what this "yes" answered.
            if (PendingConfirmation is not null && confirmationShown != shown && VoiceCommands.Confirmation(text) == true) return;
            room.Add(text, answer switch { AddresseeQuestion.Answer.Kitte => RoomTalkSide.Kitte, AddresseeQuestion.Answer.Other => RoomTalkSide.Others, _ => RoomTalkSide.Unclear });
            if (answer == AddresseeQuestion.Answer.Kitte)
            {
                if (MicOffer is not null && VoiceCommands.Confirmation(text) is { } raise)
                {
                    ResolveMicOffer(raise);
                    return;
                }
                if (PendingMaybe is { } maybe && VoiceCommands.Confirmation(text) is { } yes)
                {
                    ResolveMaybe(yes ? maybe : null);
                    return;
                }
                Engage();
                lastForKitte = text;
                // Newer words are already being worked on: this sentence goes in by itself.
                if (utterance.Sent is not null) { lastInputWasVoice = true; HandleUserText(text); } else Heard(text);
            }
            else if (answer == AddresseeQuestion.Answer.Unsure && ask && AddressLearning.Settle(text, profile) != false)
            {
                ReleaseSpeechHold();
                maybeProfile = profile;
                AskMaybe(text);
            }
            else
            {
                Hearing = false;
                ReleaseSpeechHold();
            }
        });
    }

    /// <summary>Work began while the sentence was still said, and the whole of it may
    /// show it was meant for someone else (dictated to another app, said to
    /// a person): the hands wait for the answer, about a second.</summary>
    private void TakeBackUnlessForKitte(string text, Task<AddresseeQuestion.Answer> asked, bool began, SpeechProfile profile, bool hold)
    {
        if (!IsRunning) return;
        var working = loop;
        var mine = runNumber;
        if (hold) working?.YieldToUser();
        _ = MainActor.Start(async () =>
        {
            var answer = await Unfailing(asked);
            if (loop != working) return;
            // (By now this work may be over, and the next one is another matter.)
            if (IsRunning && runNumber == mine && (answer == AddresseeQuestion.Answer.Other || (answer == AddresseeQuestion.Answer.Unsure && began && hold)))
            {
                VoiceLog.Write("taken back: the whole sentence was not for Kitte");
                lastForKitte = null;
                if (began)
                {
                    Stop(Say("זה לא היה בשבילי, עצרתי", "That was not for me, so I stopped"));
                    if (answer == AddresseeQuestion.Answer.Unsure) { maybeProfile = profile; AskMaybe(text); }
                }
                else working?.Interject($"[Kitte]: The user's last words (\"{text.First(300)}\") were said to someone else, not to you. Leave them, undo nothing, and carry on with the task as it was before them.");
            }
            if (hold && !UserYielding) working?.EndYield();
        });
    }

    /// <summary>Asked once in a sentence, while it is still said without a pause: is it
    /// for Kitte? The answer comes in about a second, so the work can start
    /// before the sentence ends.</summary>
    private bool judgedInFlow;
    /// <summary>How many words the answer that cleared the sentence was about.</summary>
    private int judgedWords;
    /// <summary>Changes with every sentence, and when Kitte is stopped: an answer about
    /// words that are over clears nothing.</summary>
    private int sentence;
    /// <summary>Something on the screen waits for the user's word.</summary>
    private bool AsksUser => PendingConfirmation is not null || PendingQuestion is not null || PendingMaybe is not null || MicOffer is not null;
    /// <summary>The words being said now were found to be for someone else.</summary>
    private bool judgedForOther;
    private void JudgeInFlow(string text)
    {
        if (!Settings.ActWhileSpeaking || judgedInFlow || utteranceCleared || JustCalled || AsksUser
            || Addressee.AfterWakeWord(text) is not null || SpeechIntent.Words(text).Count < (Pace.Quick ? 4 : 5)) return;
        // In a chat (often dictation) or among people a few words are not
        // enough: those are judged at a breath, and again at the end.
        // (While Kitte works, a change to the work is likely: judged right away.)
        var score = Addressee.Score(text);
        if (room.WithOthers() || InChat)
        {
            if (!IsRunning || CallApp is not null || score < 1) return;
        }
        // Already clear by its words, or no sign at all of a request.
        // (Out of a conversation clear words are judged too, or the first
        // request of the day would wait for the end of its sentence.)
        else if (!(score == 1 || (IsEngaged && score == 0) || Pace.Quick && !IsEngaged && score >= 2)) return;
        judgedInFlow = true;
        judgedWords = SpeechIntent.Words(text).Count;
        var asked = AskAddressee(text);
        // (A breath, or the end, right after the same words asks nothing again.)
        if (Pace.Quick) early = (text, asked);
        var mine = sentence;
        _ = MainActor.Start(async () =>
        {
            var answer = await Unfailing(asked);
            // (A question that came up meanwhile is answered by the whole sentence.)
            if (!judgedInFlow || sentence != mine || AsksUser || !Voice.IsListening) return;
            if (answer == AddresseeQuestion.Answer.Other && !utteranceCleared) { judgedForOther = true; ReleaseSpeechHold(); }
            if (answer != AddresseeQuestion.Answer.Kitte) return;
            VoiceLog.Write("cleared while speaking");
            utteranceCleared = true;
            Engage();
            // Not at the next word: now, with what was said meanwhile.
            if (Pace.Quick) AmbientPartial(Voice.Partial);
        });
    }

    /// <summary>Out of a chat, words that are not yet known to be for Kitte are judged at
    /// the first breath and not after the silence that ends a sentence. The same
    /// answer serves the end of the sentence, so nothing is asked twice.</summary>
    private Job? breathTimer;
    private void JudgeAtBreath(string text)
    {
        breathTimer?.Cancel();
        if (!Settings.ActWhileSpeaking || utteranceCleared || JustCalled || CallApp is not null || room.WithOthers() || InChat
            || AsksUser || Addressee.AfterWakeWord(text) is not null || SpeechIntent.Words(text).Count < 2 || SmallTalk.Kind(text) is not null
            || VoiceCommands.IsStop(text) || VoiceCommands.IsWait(text)) return;
        var score = Addressee.Score(text);
        // In a conversation clear words start without being judged.
        if (IsEngaged ? score is not (0 or 1) : score < 1) return;
        var mine = sentence;
        breathTimer = Job.Start(async cancel =>
        {
            if (!await MainActor.Sleep(0.4, cancel) || cancel.IsCancellationRequested || utteranceCleared) return;
            if (!IsRunning) PrewarmModels();
            var asked = AskAddressee(text);
            early = (text, asked);
            var answer = await Unfailing(asked);
            if (cancel.IsCancellationRequested || answer != AddresseeQuestion.Answer.Kitte || sentence != mine || AsksUser || early?.Text != text || !Voice.IsListening || utteranceCleared) return;
            VoiceLog.Write("cleared at a breath");
            judgedWords = SpeechIntent.Words(text).Count;
            utteranceCleared = true;
            Engage();
            lastPartial = text;
            LookAhead();
            ActOnPause(text);
        });
    }

    /// <summary>In a talk with someone else, a sentence that sounds like a request is
    /// judged at the first breath, so one for Kitte starts right away.</summary>
    private void JudgeWhileSpoken(string text)
    {
        earlyTimer?.Cancel();
        if (Addressee.Score(text) < 2) return;
        var mine = sentence;
        var asking = AsksUser;
        earlyTimer = Job.Start(async cancel =>
        {
            if (!await MainActor.Sleep(Pace.Quick ? 0.3 : 0.5, cancel) || cancel.IsCancellationRequested) return;
            var asked = AskAddressee(text);
            early = (text, asked);
            var answer = await Unfailing(asked);
            // Not yet handed over by the end of the sentence. (More of the same
            // sentence takes nothing from the answer: the whole of it is judged
            // again at the end, and what is not for Kitte is taken back.)
            var now = Voice.Partial;
            IReadOnlyList<string> had = SpeechIntent.Words(text), all = SpeechIntent.Words(now);
            var goesOn = Pace.Quick && had.Count >= 4 && all.Take(had.Count).SequenceEqual(had);
            if (sentence != mine || !asking && AsksUser || cancel.IsCancellationRequested && !goesOn || answer != AddresseeQuestion.Answer.Kitte || early?.Text != text && !goesOn || !Voice.IsListening || utteranceCleared) return;
            judgedWords = had.Count;
            utteranceCleared = true;
            room.Add(text, RoomTalkSide.Kitte);
            if (goesOn && now != text)
            {
                VoiceLog.Write("cleared while the sentence goes on");
                lastForKitte = text;
                Engage();
                AmbientPartial(now);
                return;
            }
            lastForKitte = text;
            Engage();
            lastPartial = text;
            LookAhead();
            ActOnPause(text);
        });
    }

    public const string BriefSystem = "You are Kitte, the user's voice assistant on their PC. " + SystemPrompt.Name + " The user said a few words to you, not a task. Answer like a friendly person beside them, in their language, in at most 8 words. If it actually asks you to do something, reply only TASK.";

    /// <summary>"Did you mean me?" in Kitte's message, for a few seconds.</summary>
    private void AskMaybe(string text)
    {
        DropMicOffer();
        PendingMaybe = text;
        Engage(10);
        maybeTask?.Cancel();
        maybeTask = Job.After(10, () =>
        {
            // No answer: most likely it was not for Kitte.
            if (PendingMaybe is { } t) LearnAddress(t, maybeProfile, addressed: false);
            PendingMaybe = null;
        });
    }

    /// <summary>The user answered "did you mean me?": run it (text) or drop it (null).</summary>
    public void ResolveMaybe(string? text)
    {
        maybeTask?.Cancel();
        if (PendingMaybe is { } asked) LearnAddress(asked, maybeProfile, addressed: text is not null);
        PendingMaybe = null;
        if (text is null) return;
        Engage();
        lastInputWasVoice = true;
        HandleUserText(text);
    }
}
