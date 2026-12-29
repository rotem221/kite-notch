using LongMemory = Kitte.Core.Memory;
using Talk = Kitte.Core.FollowTalk;

namespace Kitte.App;

// Telling later, learning by watching, working along with a talk, the guide.
public sealed partial class AppModel
{
    // MARK: Telling later, learning by watching

    /// <summary>What Kitte waits for on the screen (a few words each).</summary>
    public IReadOnlyList<string> Watching { get => watching; private set => Put(ref watching, value); }
    private IReadOnlyList<string> watching = [];
    private ScreenWatcher? watcher;
    /// <summary>What Kitte told the user by itself since the last request.</summary>
    private List<string> news = [];

    private ScreenWatcher MakeWatcher()
    {
        if (watcher is not null) return watcher;
        var w = new ScreenWatcher();
        w.MayLook = () => !Blind && !ScreenIsLocked;
        w.Config = FastConfig;
        w.OnOutOfSight = watch =>
            FlashLine(Say($"{watch.Title}: לא מוצג עכשיו. אמשיך כשיחזור", $"{watch.Title}: not shown now. I’ll go on when it is back"), 7);
        w.OnEnd = WatchEnded;
        watcher = w;
        return w;
    }

    private IReadOnlyList<string> WatchedTitles => watcher?.Watches.Select(w => w.Title).ToList() ?? [];

    public async Task<string?> StartWatching(string @event, string title, CGRect? region, double? minutes)
    {
        var problem = await MakeWatcher().Start(@event, title, region, minutes);
        Watching = WatchedTitles;
        return problem;
    }

    public string StopWatching()
    {
        if (Watching.Count == 0) return "Nothing is being watched.";
        watcher?.StopAll();
        Watching = [];
        return "Stopped watching.";
    }

    private void WatchEnded(ScreenWatch watch, ScreenWatcher.Ending how)
    {
        Watching = WatchedTitles;
        var text = how switch
        {
            ScreenWatcher.Ending.Happened(var what) => what.Length == 0 ? Say($"{watch.Title}: זה קרה", $"{watch.Title}: it happened") : what,
            ScreenWatcher.Ending.WindowClosed => Say($"{watch.Title}: החלון נסגר או הוסתר, אז הפסקתי לעקוב", $"{watch.Title}: the window was closed or hidden, so I stopped watching"),
            _ => Say($"{watch.Title}: עבר הזמן ועוד לא קרה, אז הפסקתי לעקוב", $"{watch.Title}: time is up and it has not happened, so I stopped watching"),
        };
        news = [.. news.Append($"{text} (the user had asked to be told: {watch.Event.First(300)})").TakeLast(3)];
        Sounds.Play(InterfaceSound.Done);
        if (!IsRunning || PendingQuestion is not null) FlashLine(text, 20);
        // A question of Kitte's that waits for an answer stays on the screen.
        _ = MainActor.Start(async () =>
        {
            while (PendingQuestion is not null) await MainActor.Sleep(0.5);
            ShowOnScreen(text, anchor: null, seconds: 120);
        });
    }

    /// <summary>The user is showing Kitte how they do something.</summary>
    public bool Teaching { get => teaching; private set => Put(ref teaching, value); }
    private bool teaching;
    private Teacher? teacher;
    /// <summary>The words it began with, until the sentence is over.</summary>
    private string? teachingBegan;
    /// <summary>The run that turns what was shown into a way to keep.</summary>
    private bool lessonRun;

    public string? StartTeaching(string topic)
    {
        if (IsDryRun) return "Not in a dry run.";
        if (teacher is not null) return "Already watching the user.";
        var t = new Teacher(topic);
        t.IsPrivate = app => Blind || Settings.Policy.IsBlocked(app);
        t.Picture = async at =>
        {
            var k = UiScaleAt(at);
            var place = new CGRect(at.X - 210 * k, at.Y - 130 * k, 420 * k, 260 * k);
            try
            {
                var image = await ScreenWatcher.Answered(() => capturer.CaptureImage(place));
                return ScreenCapturer.Encode(image, 0.75);
            }
            catch (Exception) { return null; }
        };
        t.OnFull = () => EndTeaching();
        teacher = t;
        Teaching = true;
        t.Start();
        Sounds.Play(InterfaceSound.Listen);
        VoiceLog.Write("watching how the user does something");
        // Nothing done in a minute and a half: it was not meant.
        Job.After(90, () =>
        {
            if (teacher != t || !t.Demo.IsEmpty) return;
            EndTeaching();
        });
        return null;
    }

    public void EndTeaching(bool keep = true, bool quietly = false)
    {
        if (teacher is not { } t) return;
        teachingBegan = null;
        t.Stop();
        teacher = null;
        Teaching = false;
        VoiceLog.Write($"the user finished showing: {t.Demo.Steps.Count} steps, {t.Pictures.Count} pictures{(keep ? "" : " (dropped)")}");
        if (quietly) return;
        if (!keep || t.Demo.IsEmpty)
        {
            FlashLine(keep ? Say("לא ראיתי פעולות, אז לא למדתי כלום", "I saw no actions, so I learned nothing") : Say("ביטלתי, לא נשמר כלום", "Cancelled, nothing was kept"), 5);
            return;
        }
        _ = MainActor.Start(async () =>
        {
            await t.Settle();
            // Something is still being done, or a password field is open.
            var until = DateTime.UtcNow.AddSeconds(180);
            while ((IsRunning || Blind) && DateTime.UtcNow < until) await MainActor.Sleep(0.3);
            if (IsRunning || Blind)
            {
                FlashLine(Say("לא הספקתי ללמוד את מה שהראית", "I did not get to learn what you showed"), 6);
                return;
            }
            var topic = t.Demo.Topic;
            Start(topic.Length == 0 ? Say("הראיתי לך איך אני עושה משהו", "I showed you how I do something") : Say($"הראיתי לך: {topic}", $"I showed you: {topic}"),
                  modelText: t.Demo.Lesson(pictures: t.Pictures.Count) + SpeechIntent.LanguageHint(topic.Length == 0 ? Say("תלמד", "Learn") : topic), lesson: t.Pictures);
        });
    }

    /// <summary>While the user shows something, all they say belongs to it.</summary>
    private void HeardWhileTeaching(string text)
    {
        // It began with the first words; the whole sentence was a request
        // after all ("תראה איך אני… יכול לפנות מקום").
        var began = teachingBegan;
        teachingBegan = null;
        if (TeachingTalk.Begins(text) is { } topic) { teacher?.SetTopic(topic); return; }
        if (began is not null && SpeechIntent.Normalized(text).Starts(SpeechIntent.Normalized(began)))
        {
            EndTeaching(keep: false, quietly: true);
            HandleUserText(text);
            return;
        }
        // What the user says about their privacy comes first.
        if (VoiceCommands.IsStopListening(text)) { HandleUserText(text); return; }
        if (VoiceCommands.IsStopLooking(text)) { EndTeaching(keep: false); HandleUserText(text); return; }
        switch (TeachingTalk.Read(text))
        {
            case TeachingTalk.Done: EndTeaching(); break;
            case TeachingTalk.Cancel: EndTeaching(keep: false); break;
            case TeachingTalk.Explains(var t): teacher?.Said(t); break;
        }
    }

    /// <summary>"תראה איך אני…": begins at once, without asking the brain.</summary>
    private bool BeginsTeaching(string text)
    {
        if (IsRunning || IsDryRun || TeachingTalk.Begins(text) is not { } topic || StartTeaching(topic) is not null) return false;
        Tour.Shared.Close();
        teachingBegan = text;
        if (BubbleExpanded) SetBubbleExpanded(false, sound: false);
        Bubble?.ResignFocus();
        Panel?.ReturnFocusToFrontApp();
        return true;
    }

    // MARK: Working along with a talk

    /// <summary>Kitte works along with what the user says to others: all of it goes to
    /// the brain while it is said, and nothing interrupts them.</summary>
    public bool Following { get => following; private set => Put(ref following, value); }
    private bool following;
    private DateTime runBegan = DateTime.MinValue;

    private void FollowTalk(bool on)
    {
        Following = on;
        realInput.Quick = on;
        VoiceLog.Write(on ? "following the talk" : "no longer following the talk");
        if (!on || loop is not { } working)
        {
            // What was said until now is not said again to a next run. What
            // the brain heard of the sentence under way was part of the talk:
            // only its rest counts.
            runBegan = DateTime.UtcNow;
            talkEnded = Voice.IsListening ? loop?.HeardOfSentence ?? "" : "";
            utterance = new UtteranceTracker();
            Hearing = false;
            ReleaseSpeechHold();
            return;
        }
        talkEnded = "";
        if (Settings.SmartModel && loopTier != RequestTier.Standard && loopProvider?.Kind == Settings.Provider.Kind)
        {
            // The request may have looked small ("open a board") or weighty; a
            // talk takes the strong brain, thinking little: it has to keep up.
            loopTier = RequestTier.Standard;
            var strong = RequestTier.Standard.Choice(Settings.Provider);
            working.Use(strong.Model, strong.Effort);
        }
        var key = Settings.Shortcut(ShortcutAction.Listen).Title;
        if (!IsListeningSession) FlashLine(Say($"ההאזנה כבויה · {key} מפעיל", $"Listening is off · {key} turns it on"), 8);
        else if (!AmbientListening) ConversationActive = true; // not only until the first pause
        // What was said to others since they asked was not heard yet.
        foreach (var line in room.Lines) if (line.At > runBegan && line.Side != RoomTalkSide.Kitte) working.Heard(line.Text);
        // The sentence that asked for it goes on into the talk itself.
        var now = Voice.Partial;
        if (Voice.IsListening && SpeechIntent.Words(now).Count > 0) working.Hear(now, after: utterance.Sent ?? "");
        utterance = new UtteranceTracker();
        spokenEntryID = null;
        partialTimer?.Cancel();
        earlyTimer?.Cancel();
        breathTimer?.Cancel();
        early = null;
        PendingMaybe = null;
        DropMicOffer();
        ReleaseSpeechHold();
    }

    /// <summary>What was said around an approval that waits in the talk.</summary>
    private readonly TalkQuestion talkQuestion = new();

    /// <summary>True: these words belong to the talk. A stop said to Kitte, an answer it
    /// waits for and what the user says about their privacy do not.</summary>
    private bool PartOfTalk(string text, bool whole)
    {
        if (!Following || loop is not { IsRunning: true } working || PendingQuestion is not null) return false;
        if (Talk.IsStop(text))
        {
            // Hands still at the first word; it is over once it was only that.
            if (whole) Stop(); else HoldForWords(text);
            return true;
        }
        // An approval waits: a sentence that is only a yes or a no answers it,
        // with the name or without it.
        var said = talkQuestion.Read(text, whole, PendingConfirmation is null ? null : confirmationShown);
        if (said is TalkQuestion.Said.ToKitte) return false;
        if (speechHold is not null) ReleaseSpeechHold();
        if (said is TalkQuestion.Said.Answer answer)
        {
            if (!whole) return true;
            VoiceLog.Write($"the approval was answered in the talk: {(answer.Yes ? "yes" : "no")}");
            working.Heard(answer.Before);
            ResolveConfirmation(answer.Yes ? ConfirmationDecision.Approve.It : new ConfirmationDecision.Deny(null));
            return true;
        }
        if (whole && (VoiceCommands.IsStopListening(text) || VoiceCommands.IsStopLooking(text))) return false;
        if (whole)
        {
            working.Heard(text);
            // Said to others: when the work is over, words that go on from it
            // are read as part of that talk, not as requests.
            if (Addressee.AfterWakeWord(text) is null) room.Add(text, RoomTalkSide.Others);
        }
        else working.Hear(text);
        return true;
    }

    /// <summary>The part of the sentence being said that the talk already had, when it ended.</summary>
    private string talkEnded = "";
    /// <summary>Without the words that belonged to the talk; null when nothing is left.</summary>
    private string? AfterTalk(string text, bool whole)
    {
        if (talkEnded.Length == 0) return text;
        var rest = Talk.Rest(text, talkEnded);
        if (whole) talkEnded = "";
        return rest.Length == 0 ? null : rest;
    }

    public string SaveWay(string name, IReadOnlyList<string> also, IReadOnlyList<string> steps)
    {
        if (LongMemory.Teach(Memory, name, also, steps) is { } problem) return problem;
        SaveMemory();
        VoiceLog.Write($"memory: saved a way the user showed ({steps.Count} steps)");
        return "Saved. It will come by itself when the user asks for it.";
    }

    public string RecallWay(string name) =>
        LongMemory.Taught(name, Memory) is { } known ? LongMemory.Way(known) : $"No such way. Known: {LongMemory.TaughtNames(Memory) ?? "none"}";

    // MARK: The guide

    /// <summary>Asked for through the brain: opens when it ends.</summary>
    private GuideTalk.Request? guideNext;

    public void ShowGuide(Ability? about) => guideNext = about is { } one ? new GuideTalk.Request.One(one) : GuideTalk.Request.All.It;

    /// <summary>From a menu. While Kitte works it would lie where Kitte clicks: it waits.</summary>
    public void OpenGuideFromMenu()
    {
        if (!IsRunning) { OpenGuide(); return; }
        guideNext = GuideTalk.Request.All.It;
        FlashLine(Say("ההדרכה תיפתח כשאסיים", "The guide opens when I finish"), 4);
    }

    /// <summary>"What can you do?": the examples run on the screen.</summary>
    public void OpenGuide(GuideTalk.Request? about = null)
    {
        DismissCallout();
        if (BubbleExpanded) SetBubbleExpanded(false, sound: false);
        Tour.Shared.Show(about ?? GuideTalk.Request.All.It);
        VoiceLog.Write("guide opened");
    }

    /// <summary>Asks for the guide, or moves in it. Nothing goes to the brain.</summary>
    private bool Guided(string text)
    {
        if (IsRunning || PendingConfirmation is not null || PendingQuestion is not null) return false;
        if (Tour.Shared.IsOpen && GuideTalk.Move(text) is { } move) { Tour.Shared.Move(move); return true; }
        if (GuideTalk.Asks(text) is not { } about) return false;
        OpenGuide(about);
        return true;
    }
}
