using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using LongMemory = Kitte.Core.Memory;

namespace Kitte.App;

/// <summary>App state and the bridge between the agent loop and the UI.
/// (One class in several files, by subject; the order inside each is the one
/// of the Mac's AppModel.swift.)</summary>
public sealed partial class AppModel : Observable, IAgentDelegate
{
    // MARK: What windows follow

    /// <summary>Values worked out from others: told when one of these changes.</summary>
    private static readonly Dictionary<string, string[]> workedOut = new(StringComparer.Ordinal)
    {
        [nameof(IsRunning)] = [nameof(WorkState), nameof(IsEngaged), nameof(StatusText)],
        [nameof(IsPaused)] = [nameof(WorkState)],
        [nameof(UserYielding)] = [nameof(WorkState)],
        [nameof(HandsHeld)] = [nameof(WorkState)],
        [nameof(Hearing)] = [nameof(WorkState)],
        [nameof(Correcting)] = [nameof(WorkState)],
        [nameof(Teaching)] = [nameof(WorkState)],
        [nameof(Following)] = [nameof(WorkState)],
        [nameof(BrainTrouble)] = [nameof(WorkState)],
        [nameof(Phase)] = [nameof(StatusText)],
        [nameof(Engaged)] = [nameof(IsEngaged)],
        [nameof(PendingQuestion)] = [nameof(IsEngaged)],
        [nameof(PendingConfirmation)] = [nameof(IsEngaged)],
        [nameof(PendingMaybe)] = [nameof(IsEngaged)],
        [nameof(MicOffer)] = [nameof(IsEngaged)],
        [nameof(AmbientListening)] = [nameof(IsListeningSession)],
        [nameof(ConversationActive)] = [nameof(IsListeningSession)],
        [nameof(DryRunOverride)] = [nameof(IsDryRun)],
        [nameof(PermissionsVersion)] = [nameof(MissingPermissions)],
        [nameof(Tasks)] = [nameof(CurrentTask), nameof(Transcript), nameof(Plan), nameof(WorkState)],
        [nameof(CurrentTaskID)] = [nameof(CurrentTask), nameof(Transcript), nameof(Plan), nameof(WorkState)],
    };

    private bool Put<T>(ref T field, T value, [CallerMemberName] string name = "")
    {
        if (!Set(ref field, value, name)) return false;
        TellWorkedOut(name);
        return true;
    }

    private void Tell(string name) { Changed(name); TellWorkedOut(name); }
    private void TellWorkedOut(string name)
    {
        if (workedOut.TryGetValue(name, out var others)) foreach (var o in others) Changed(o);
    }

    // MARK: Settings

    /// <summary>The settings as they were last seen: what changed since is told
    /// by comparing. (In Swift a change inside the settings is noticed by
    /// itself; here also after one was changed in place and
    /// <see cref="SaveSettings"/> was called.)</summary>
    private AppSettings known;
    private AppSettings settings;
    public AppSettings Settings
    {
        get => settings;
        set { settings = value; NoticeSettings(); }
    }

    /// <summary>Changes some of the settings, and does what follows from it.</summary>
    public void Change(Action<AppSettings> change)
    {
        var next = Copy(settings);
        change(next);
        Settings = next;
    }

    private static AppSettings Copy(AppSettings s) => s with { Provider = s.Provider with { }, Policy = s.Policy with { } };

    private bool NoticeSettings()
    {
        if (settings == known) return false;
        var old = known;
        if (settings.Language != old.Language)
        {
            Languages.Current = settings.Language;
            settings.VoiceLocale = settings.Language.VoiceLocale();
        }
        known = Copy(settings);
        if (settings.Language != old.Language) LanguageChanged();
        WriteSettings();
        if (settings.ListenShortcut != old.ListenShortcut) ShortcutsChanged();
        if (settings.VoiceLocale != old.VoiceLocale) VoiceController.Warm(settings.VoiceLocale);
        Changed(nameof(Settings));
        Changed(nameof(IsDryRun));
        // The texts that are worked out are in the new language.
        if (settings.Language != old.Language) { Changed(nameof(StatusText)); Changed(nameof(WorkState)); Changed(nameof(MissingPermissions)); }
        return true;
    }

    /// <summary>The shortcuts are registered again, and the menus show the new one.</summary>
    public Action ShortcutsChanged { get; set; } = () => { };
    /// <summary>While the user presses a new shortcut, the old ones do nothing.</summary>
    public bool ChoosingShortcut { get => choosingShortcut; set { if (Put(ref choosingShortcut, value)) ShortcutsChanged(); } }
    private bool choosingShortcut;
    /// <summary>Menus and window titles, which do not redraw by themselves.</summary>
    public Action LanguageChanged { get; set; } = () => { };

    // MARK: State

    private List<TaskRecord> tasks = [];
    public IReadOnlyList<TaskRecord> Tasks => tasks;
    public Guid? CurrentTaskID { get => currentTaskID; private set => Put(ref currentTaskID, value); }
    private Guid? currentTaskID;
    public AgentPhase Phase { get => phase; private set => Put(ref phase, value); }
    private AgentPhase phase = AgentPhase.Idle;
    public bool IsRunning { get => isRunning; private set => Put(ref isRunning, value); }
    private bool isRunning;
    public string Draft { get => draft; set => Put(ref draft, value); }
    private string draft = "";
    public ConfirmationRequest? PendingConfirmation
    {
        get => pendingConfirmation;
        private set { Put(ref pendingConfirmation, value); if (value is not null) PillMinimized = false; }
    }
    private ConfirmationRequest? pendingConfirmation;
    public string? PendingQuestion
    {
        get => pendingQuestion;
        private set { Put(ref pendingQuestion, value); if (value is not null) PillMinimized = false; }
    }
    private string? pendingQuestion;
    /// <summary>The current step, in a small glass drop that comes out of the pill.</summary>
    public string? StatusLine { get => statusLine; private set => Put(ref statusLine, value); }
    private string? statusLine;
    public string ActiveDisplay { get => activeDisplay; private set => Put(ref activeDisplay, value); }
    private string activeDisplay = "";
    public int PermissionsVersion { get => permissionsVersion; private set => Put(ref permissionsVersion, value); }
    private int permissionsVersion;
    public bool ShowHistory { get => showHistory; set => Put(ref showHistory, value); }
    private bool showHistory;
    /// <summary>The task waits because the user took over or pressed Pause.</summary>
    public bool IsPaused { get => isPaused; private set => Put(ref isPaused, value); }
    private bool isPaused;
    /// <summary>The input field under the pill is open (typing).</summary>
    public bool BubbleExpanded { get => bubbleExpanded; private set => Put(ref bubbleExpanded, value); }
    private bool bubbleExpanded;
    /// <summary>The user is saying something to Kitte at this moment.</summary>
    public bool Hearing { get => hearing; private set => Put(ref hearing, value); }
    private bool hearing;
    /// <summary>Hands held because the user said to stop or wait.</summary>
    public bool HandsHeld { get => handsHeld; private set => Put(ref handsHeld, value); }
    private bool handsHeld;
    /// <summary>A new instruction came in the middle, and Kitte is turning to it.</summary>
    public bool Correcting { get => correcting; private set => Put(ref correcting, value); }
    private bool correcting;
    private Job? hearingTask;
    private DateTime correctingSince = DateTime.MinValue;
    /// <summary>Something was really done in this run (waiting does not count).</summary>
    private bool acted;
    /// <summary>The user said to stop, and nothing was done since.</summary>
    private bool toldToStop;

    public WorkState? WorkState
    {
        get
        {
            var plan = Plan;
            int At(PlanStepStatus status) { for (var i = 0; i < plan.Count; i++) if (plan[i].Status == status) return i; return -1; }
            var at = At(PlanStepStatus.InProgress);
            if (at < 0) at = At(PlanStepStatus.Pending);
            return Kitte.Core.WorkState.Now(running: IsRunning, paused: IsPaused, yielding: UserYielding, handsHeld: HandsHeld,
                hearing: Hearing, correcting: Correcting, learning: Teaching, following: Following, trouble: BrainTrouble, step: at < 0 ? 0 : at + 1, of: plan.Count);
        }
    }

    /// <summary>The brain cannot be reached right now and tries again by itself.</summary>
    private BrainTrouble? BrainTrouble { get => brainTrouble; set => Put(ref brainTrouble, value); }
    private BrainTrouble? brainTrouble;

    private void Hear()
    {
        Hearing = true;
        hearingTask?.Cancel();
        hearingTask = Job.After(2.5, () => Hearing = false);
    }

    private void TurnToCorrection()
    {
        Correcting = true;
        correctingSince = DateTime.UtcNow;
    }

    /// <summary>The first real step after the instruction: it is work again. The
    /// word stays long enough to be read.</summary>
    private void CorrectionTaken()
    {
        if (!Correcting) return;
        var since = correctingSince;
        Job.After(Math.Max(0, 1.2 - Since(since)), () =>
        {
            if (correctingSince != since) return;
            Correcting = false;
        });
    }

    /// <summary>What the assistant is doing right now, in its own short words.</summary>
    public string? LiveLine { get => liveLine; private set => Put(ref liveLine, value); }
    private string? liveLine;
    /// <summary>Hidden: the capsule does not come up until the user calls Kitte.</summary>
    public bool PillMinimized
    {
        get => pillMinimized;
        set
        {
            if (!Put(ref pillMinimized, value)) return;
            Preferences.Set("PillMinimized", value);
            if (MinimizeAnimation is { } play) play(value); else Bubble?.SetMinimized(value);
        }
    }
    private bool pillMinimized = Preferences.Bool("PillMinimized");
    /// <summary>"✓ סיימתי" for a moment after a task.</summary>
    public string? DoneLine { get => doneLine; private set => Put(ref doneLine, value); }
    private string? doneLine;
    private Job? doneTask;
    public int BubbleFocusTick { get => bubbleFocusTick; private set => Put(ref bubbleFocusTick, value); }
    private int bubbleFocusTick;
    /// <summary>The line the top bubble shows: the assistant's latest words.</summary>
    public string? BubbleLine { get => bubbleLine; private set => Put(ref bubbleLine, value); }
    private string? bubbleLine;
    /// <summary>Hands-free conversation in progress: listen again after each utterance.</summary>
    public bool ConversationActive { get => conversationActive; set => Put(ref conversationActive, value); }
    private bool conversationActive;
    /// <summary>Always-on listening is running (the microphone is open in the background).</summary>
    public bool AmbientListening { get => ambientListening; private set => Put(ref ambientListening, value); }
    private bool ambientListening;
    /// <summary>Talking with the user right now: speech counts without the wake word.</summary>
    public bool Engaged { get => engaged; private set => Put(ref engaged, value); }
    private bool engaged;
    public bool IsEngaged => Engaged || IsRunning || PendingQuestion is not null || PendingConfirmation is not null || PendingMaybe is not null || MicOffer is not null;
    /// <summary>Speech that might have been meant for Kitte: shown under the pill to confirm.</summary>
    public string? PendingMaybe
    {
        get => pendingMaybe;
        private set { Put(ref pendingMaybe, value); if (value is not null) PillMinimized = false; }
    }
    private string? pendingMaybe;
    /// <summary>Another app holds the microphone (a call): only the wake word counts.</summary>
    public string? CallApp { get => callApp; private set => Put(ref callApp, value); }
    private string? callApp;
    /// <summary>Any other app that has the microphone open, a call or not.</summary>
    private string? micApp;
    private Job? engageTask;
    private Job? maybeTask;
    private DispatcherTimer? callWatch;
    /// <summary>The user turned always-on listening off for now (mic button).
    /// Listening starts only from the kite button (or the hotkey): Kitte
    /// opens with the microphone off.</summary>
    public bool AmbientMuted { get => ambientMuted; private set => Put(ref ambientMuted, value); }
    private bool ambientMuted = true;
    private string lastPartial = "";
    /// <summary>Dry run for this launch only (<c>--dry-run</c>), not saved.</summary>
    public bool DryRunOverride { get => dryRunOverride; set => Put(ref dryRunOverride, value); }
    private bool dryRunOverride;
    public bool IsDryRun => Settings.DryRun || DryRunOverride;
    /// <summary><c>--no-takeover</c> (scripted checks): the user's own clicks don't pause the task.</summary>
    public bool TakeoverPauseDisabled { get; set; }

    public OverlayModel OverlayModel { get; } = new();
    /// <summary>Cards on the screen: answers and the model's own cards.</summary>
    public CardWindows Cards { get; } = new();
    /// <summary>Cards that have a ring around a result in the overlay.</summary>
    private readonly HashSet<string> ringCards = new(StringComparer.Ordinal);
    public VoiceController Voice { get; } = new();

    public PanelController? Panel { get; set; }
    public BubbleController? Bubble { get; set; }
    public SoundFX Sounds { get; } = new();
    /// <summary>Where the latest result is: the last zoom region, or the last target.</summary>
    private CGRect? lastFocus;
    private CGPoint? lastActionPoint;
    private bool lastInputWasVoice;
    public OverlayController? Overlay { get; set; }
    private AgentLoop? loop;
    private Task? runTask;
    private TaskCompletionSource<ConfirmationDecision>? confirmWaiter;
    private TaskCompletionSource<string?>? answerWaiter;
    private readonly ScreenCapturer capturer = new();
    public LiveScreen Live { get; } = new();
    private readonly ElementReader axReader = new();
    private Job? liveStopTask;
    /// <summary>What of the current utterance the model already has (acting while speaking).</summary>
    private UtteranceTracker utterance = new();
    /// <summary>Answered "do you hear me?": keep listening for what comes next.</summary>
    private bool relistenOnce;
    private Guid? spokenEntryID;
    private Job? partialTimer;
    /// <summary>The utterance already stopped the task ("עצור" heard mid-sentence).</summary>
    private bool stoppedByVoice;
    /// <summary>A message that arrived as the loop was ending: run it next.</summary>
    private (string Shown, string Model)? queuedMessage;
    private readonly InputController realInput = new();
    /// <summary>What Kitte borrowed for a moment: the clipboard and the keyboard's language.</summary>
    public void ReturnClipboard() { realInput.ReturnClipboard(); realInput.ReturnLayout(); }
    /// <summary>Lets go of any key or mouse button Kitte still holds down.</summary>
    public void ReleaseKeys() => realInput.ReleaseAll();
    private readonly DryRunInput dryInput = new();
    private readonly ActivityMonitor activity = new();
    private readonly JSONFileStore store = JSONFileStore.ApplicationSupport();

    // MARK: Small helpers

    /// <summary>Seconds since then.</summary>
    private static double Since(DateTime then) => (DateTime.UtcNow - then).TotalSeconds;

    /// <summary>Every so many seconds on the main thread, until it is stopped.</summary>
    private static DispatcherTimer Every(double seconds, Action work)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        timer.Tick += (_, _) => { try { work(); } catch (Exception e) { MainActor.Report(e); } };
        timer.Start();
        return timer;
    }

    /// <summary>Saves; a full or locked disk stops nothing.</summary>
    private void Keep<T>(T value, string to)
    {
        try { store.Save(value, to); }
        catch (Exception e) { VoiceLog.Write($"could not save {to}: {e.GetType().Name}"); }
    }

    // MARK: Memory and learning

    /// <summary>What Kitte has learned: about the user, from its mistakes, and the paths that worked.</summary>
    public MemoryState Memory { get; private set; } = new();
    /// <summary>The current request and how it is going, to learn a routine from it.</summary>
    private string? runRequest;
    private DateTime runStarted = DateTime.UtcNow;
    private readonly List<string> runSteps = [];
    private string? pendingStep;
    private bool runCorrected;
    /// <summary>The request's text, kept until its reply is shown (for its language).</summary>
    private string? runRequestForLanguage;

    /// <summary>The conversation of the last half hour (survives pauses and restarts).</summary>
    public ShortTermMemory ShortTerm { get; private set; } = new();
    /// <summary>What Kitte learned about when the user is talking to it.</summary>
    public AddressLearning AddressLearning { get; private set; } = new();
    private SpeechProfile maybeProfile = new();
    private (string Text, SpeechProfile Profile, DateTime At)? lastVoiceStart;

    public void ClearShortTerm()
    {
        ShortTerm = new ShortTermMemory();
        Keep(ShortTerm, ShortTermMemory.FileName);
        Changed(nameof(ShortTerm));
    }

    public void ResetAddressLearning()
    {
        AddressLearning = new AddressLearning();
        Keep(AddressLearning, AddressLearning.FileName);
        Changed(nameof(AddressLearning));
    }

    public void SaveMemory()
    {
        Keep(Memory, LongMemory.FileName);
        Keep(ShortTerm, ShortTermMemory.FileName);
        Changed(nameof(Memory));
        Changed(nameof(ShortTerm));
    }

    public string Remember(MemoryItemKind kind, string text)
    {
        if (!LongMemory.Remember(Memory, kind, text)) return "Not saved: too short, too long, or sensitive.";
        SaveMemory();
        VoiceLog.Write($"memory: saved a {kind.RawValue()}");
        return "Saved to memory.";
    }

    public string Forget(string text)
    {
        var n = LongMemory.Forget(Memory, text);
        SaveMemory();
        return n == 0 ? "Nothing matched." : $"Forgot {n} item(s).";
    }

    public void LearnAddress(string text, SpeechProfile profile, bool addressed)
    {
        AddressLearning.Learn(text, profile, addressed);
        Keep(AddressLearning, AddressLearning.FileName);
        Changed(nameof(AddressLearning));
        VoiceLog.Write($"addressee learned from an answer ({AddressLearning.Examples} so far)");
    }

    /// <summary>After each request: a success keeps (or speeds up) its routine; a
    /// failure, a stop or a correction counts against it.</summary>
    private void LearnFromRun(bool success)
    {
        if (runRequest is not { } request) return;
        runRequest = null;
        if (lessonRun) { lessonRun = false; return; }
        var seconds = Since(runStarted);
        // A corrected run is not a clean path to repeat.
        LongMemory.RecordRun(Memory, request, [.. runSteps], seconds, success: success && !runCorrected);
        SaveMemory();
    }

    private void EndShortTerm(ShortTermOutcome outcome, string? reply)
    {
        ShortTerm.End(outcome, lastStep: runSteps.Count > 0 ? runSteps[^1] : null, reply: reply is null ? null : FirstLine(reply));
        Keep(ShortTerm, ShortTermMemory.FileName);
        Changed(nameof(ShortTerm));
    }

    public AppModel()
    {
        capturer.MayLook = axReader.MayLook = () => !Blind;
        capturer.StillWanted = () => IsRunning;
        settings = store.Load<AppSettings>("settings.json") ?? AppSettings.FirstRun;
        // Installed again in another language, before the first run was over.
        if (!settings.SetupDone && Languages.Installed is { } chosen && chosen != settings.Language) (settings.Language, settings.VoiceLocale) = (chosen, chosen.VoiceLocale());
        known = Copy(settings);
        Languages.Current = settings.Language;
        tasks = store.Load<List<TaskRecord>>("tasks.json") ?? [];
        Memory = store.Load<MemoryState>(LongMemory.FileName) ?? new MemoryState();
        ShortTerm = store.Load<ShortTermMemory>(ShortTermMemory.FileName) ?? new ShortTermMemory();
        ShortTerm.MarkInterrupted();
        AddressLearning = store.Load<AddressLearning>(AddressLearning.FileName) ?? new AddressLearning();
        foreach (var name in store.DamagedFiles()) VoiceLog.Write($"a data file could not be read; kept as {name}");
        foreach (var t in tasks) if (t.Status == TaskRecordStatus.Running) t.Status = TaskRecordStatus.Stopped;
        activity.OnUserActivity = UserTookOver;
        activity.OnEscape = () =>
        {
            if (!IsRunning || !Settings.EscapeStops) return;
            Stop(Say("נעצר (Esc)", "Stopped (Esc)"));
        };
        LockState.Changed += locked =>
        {
            if (locked) CheckPasswordField(); else ReleaseKeys(); // (what Windows did not take while it was locked)
            LookAgain();
        };
        OverlayModel.KitteEndDrawing += () => SetDrawing(false);
        Sounds.Enabled = settings.SoundsEnabled;
        realInput.ReturnCursor = settings.ReturnCursor;
        // Whether the microphone is open is part of what windows show.
        Voice.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(VoiceController.IsListening)) return;
            Changed(nameof(StatusText));
            Changed(nameof(IsListeningSession));
        };
    }

    // MARK: Bubble

    public void SetBubbleExpanded(bool on, bool focus = false, bool sound = true)
    {
        var hidden = PillMinimized;
        Bubble?.Show();
        if (on != BubbleExpanded && sound) Sounds.Play(on ? InterfaceSound.Open : InterfaceSound.Close);
        BubbleExpanded = on;
        if (on && focus)
        {
            Bubble?.Focus();
            BubbleFocusTick += 1;
            // Called back from being hidden: the capsule comes up a moment later,
            // and only then can it take the keyboard.
            if (hidden) Job.After(0.1, () => { if (BubbleExpanded) Bubble?.Focus(); });
        }
        else if (!on) Bubble?.ResignFocus();
    }

    /// <summary>The request was a question (or asked to see something): its
    /// answer pops up on the screen; a work order only gets "done".</summary>
    private bool requestAsks;

    /// <summary>"סיימתי", "נשלח בהצלחה": a status, not something to read.</summary>
    public static bool IsJustStatus(string text) =>
        Speakable(text).Words().Length <= 4 && !text.Any(char.IsNumber);

    /// <summary>Shows "done" under the pill for a moment.</summary>
    private void FlashDone(string text) => FlashLine(text, 3);

    /// <summary>Bubble colours the user asked for ("make the bubbles white").</summary>
    public void SetBubbleStyle(string? background, string? text)
    {
        Change(s => { s.CardBackground = background; s.CardText = text; });
        Cards.DefaultBackground = background;
        Cards.DefaultText = text;
    }

    /// <summary>Brings the conversation up when the assistant needs the user.
    /// (The live window opens by itself for questions and confirmations.)</summary>
    public void Surface(bool focus = false)
    {
        Bubble?.Show();
        if (focus) SetBubbleExpanded(true, focus: true, sound: false);
    }

    /// <summary>Applies the settings that change windows and input right away.
    /// (Kitte's windows are never in captures on Windows: no setting for it.)</summary>
    public void ApplyLiveSettings()
    {
        if (Settings.AlwaysListen && !AmbientMuted && !AmbientListening && !Voice.IsListening) StartAmbient();
        if (!Settings.AlwaysListen && AmbientListening) StopAmbient(muted: false);
        Sounds.Enabled = Settings.SoundsEnabled;
        realInput.ReturnCursor = Settings.ReturnCursor;
        OverlayModel.AnswerStyle = Settings.AnswerStyle;
    }

    // MARK: Derived

    public TaskRecord? CurrentTask => CurrentTaskID is { } id ? tasks.Find(t => t.Id == id) : null;
    public IReadOnlyList<TranscriptEntry> Transcript => CurrentTask?.Transcript ?? [];
    public IReadOnlyList<PlanStep> Plan => CurrentTask?.Plan ?? [];

    public string StatusText
    {
        get
        {
            if (Voice.IsListening) return Say("מאזין…", "Listening…");
            return Phase switch
            {
                AgentPhase.Thinking => Say("חושב…", "Thinking…"),
                AgentPhase.Acting => Say("פועל על המסך", "Working on the screen"),
                AgentPhase.Paused => Say("מושהה – לקחת שליטה", "Paused: you took over"),
                AgentPhase.AwaitingConfirmation => Say("ממתין לאישור שלך", "Waiting for your approval"),
                AgentPhase.AwaitingAnswer => Say("ממתין לתשובה שלך", "Waiting for your answer"),
                _ => IsRunning ? Say("עובד…", "Working…") : Say("מוכן", "Ready"),
            };
        }
    }

    /// <summary>What Kitte cannot work without. Windows asks nobody about looking
    /// at the screen or using the mouse and the keyboard, so nothing is ever
    /// missing for a task; the microphone is told of when listening begins.</summary>
    public IReadOnlyList<string> MissingPermissions => [];

    // MARK: Records

    private void NewTaskRecord(string title)
    {
        var t = new TaskRecord(title: title.First(80));
        tasks.Insert(0, t);
        if (tasks.Count > 200) tasks.RemoveRange(200, tasks.Count - 200);
        CurrentTaskID = t.Id;
        Tell(nameof(Tasks));
    }

    /// <summary>Changes a copy and puts it in its place, so that whoever holds
    /// the old one (a list on the screen) sees a new one.</summary>
    private void UpdateCurrent(Action<TaskRecord> change)
    {
        var i = CurrentTaskID is { } id ? tasks.FindIndex(t => t.Id == id) : -1;
        if (i < 0) return;
        var copy = tasks[i] with { };
        change(copy);
        tasks[i] = copy;
        Tell(nameof(Tasks));
    }

    /// <summary>Changes one line of the transcript of the task now open.</summary>
    private void UpdateEntry(Func<TranscriptEntry, bool> which, Func<TranscriptEntry, TranscriptEntry> change) => UpdateCurrent(task =>
    {
        var lines = task.Transcript.ToArray();
        // (Looked for from the end: the newest one with this name.)
        var i = Array.FindLastIndex(lines, e => which(e));
        if (i < 0) return;
        lines[i] = change(lines[i]);
        task.Transcript = lines;
    });

    public void Append(TranscriptEntry entry)
    {
        if (CurrentTaskID is null) NewTaskRecord(entry.Text);
        UpdateCurrent(t => t.Transcript = t.Transcript.Adding(entry));
    }

    /// <summary>The brain the waiting model processes were started for.</summary>
    private ProviderConfig? warmedFor;

    /// <summary>Saves the settings; after one was changed in place it also does
    /// what follows from the change.</summary>
    public void SaveSettings() { if (!NoticeSettings()) WriteSettings(); }

    private void WriteSettings()
    {
        Keep(settings, "settings.json");
        // Another brain or model: drop what waits for the old one, warm the new.
        if (warmedFor is { } old && old != settings.Provider && !IsRunning)
        {
            // (A conversation with the other brain cannot go on with this one.)
            if (old.Kind != settings.Provider.Kind) EndConversation();
            SessionFactory.DropWarm();
            PrewarmModels();
        }
        warmedFor = settings.Provider with { };
        ApplyLiveSettings();
        capturer.JpegQuality = settings.JpegQuality;
        if (loop is not null) loop.Policy = settings.Policy;
    }

    /// <summary>Another key (or none): what waits was started with the old one.</summary>
    public void BrainKeyChanged()
    {
        if (IsRunning) return;
        EndConversation();
        SessionFactory.DropWarm(newKey: true);
        PrewarmModels();
    }

    public void SaveTasks() => Keep(tasks, "tasks.json");

    public void RefreshPermissions() => PermissionsVersion += 1;

    // MARK: Texts

    private static readonly Regex Place = new(@"\s*\(-?\d+, ?-?\d+\)", RegexOptions.CultureInvariant);
    private static readonly Regex Position = new(@"\d{2,4}\s*,\s*\d{2,4}", RegexOptions.CultureInvariant);
    private static readonly Regex HebrewLetter = new(@"\p{IsHebrew}", RegexOptions.CultureInvariant);
    private static readonly Regex Emphasis = new(@"[*_`#>]", RegexOptions.CultureInvariant);
    private static readonly Regex Quote = new(@"^>\s?", RegexOptions.CultureInvariant | RegexOptions.Multiline);
    private static readonly char[] lineEnds = ['\n', '\r', '\u2028', '\u2029', '\u0085', '\v', '\f'];
    private static string[] Lines(string text) => text.Split(lineEnds, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>A few words for the step bubble: the first clause, at most ~32 letters.</summary>
    public static string ShortStatus(string text)
    {
        var line = FirstLine(text).Trim();
        var clause = line.Split(['.', ':', ';', '–', '—', ','], StringSplitOptions.RemoveEmptyEntries) is [var first, ..] ? first : line;
        var brief = clause.Trim();
        return brief.CharCount() > 32 ? brief.First(31).Trim() + "…" : brief;
    }

    /// <summary>"לחיצה (700, 619)" → "לחיצה": the cursor already shows where.</summary>
    public static string CursorLabel(string summary) => Place.Replace(summary, "");

    /// <summary>What of the model's words goes on the screen: lines about
    /// positions ("icon at ~700,1200") are left out.</summary>
    public static string? ScreenNote(string text)
    {
        var kept = Lines(Speakable(text)).Select(l => l.Trim()).Where(l => l.Length > 0 && !Position.IsMatch(l)).ToList();
        return kept.Count == 0 ? null : kept.Joined("\n");
    }

    /// <summary>A Hebrew request gets Hebrew step messages only: a stray English
    /// thought of the model ("now bring Word forward") stays off screen.</summary>
    public static string? InLanguage(string note, string? of)
    {
        if (of is null || !HebrewLetter.IsMatch(of)) return note;
        var lines = Lines(note).Where(l => HebrewLetter.IsMatch(l)).ToList();
        return lines.Count == 0 ? null : lines.Joined("\n");
    }

    public static string FirstLine(string text) => Emphasis.Replace(Lines(text) is [var first, ..] ? first : text, "");

    /// <summary>The final reply for its bubble: Markdown kept (headings, bullets), only
    /// quote marks and emphasis characters the card does not draw are removed.</summary>
    public static string CardText(string text) => Quote.Replace(text, "").With("__", "");

    public static string Speakable(string text)
    {
        var plain = Emphasis.Replace(text, "");
        return plain.CharCount() > 600 ? plain.First(600) : plain;
    }
}
