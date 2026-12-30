using System.Text.RegularExpressions;

namespace Kitte.Core;

/// <summary>Captures displays. Implemented with Windows.Graphics.Capture in the app.</summary>
public interface IScreenProvider
{
    Task<IReadOnlyList<DisplayInfo>> Displays();
    /// <summary>Full display, sized to fit <paramref name="limits"/>, with the user's marks drawn in.</summary>
    Task<ImagePayload> Capture(DisplayInfo display, ImageLimits limits, IReadOnlyList<Annotation> marks);
    /// <summary>A global-point rect at full resolution, sized to fit <paramref name="limits"/>.</summary>
    Task<ImagePayload> CaptureRegion(CGRect rect, DisplayInfo display, ImageLimits limits);
    /// <summary>Waits for the screen to react to an action that ran at <paramref name="since"/>, at
    /// least <paramref name="minimum"/> seconds. Returns whether the screen changed, or null
    /// when the provider cannot tell (then it just waits <paramref name="minimum"/>).</summary>
    async Task<bool?> WaitForScreen(DateTime since, double minimum)
    {
        if (minimum > 0) await MainActor.Sleep(minimum);
        return null;
    }
    /// <summary>The same, giving up after <paramref name="idle"/> seconds with no change.</summary>
    Task<bool?> WaitForScreen(DateTime since, double minimum, double idle) => WaitForScreen(since, minimum);
    /// <summary><paramref name="quiet"/>: how long the screen has to be still after a change.</summary>
    Task<bool?> WaitForScreen(DateTime since, double minimum, double idle, double quiet) => WaitForScreen(since, minimum, idle);
    /// <summary>A model-requested wait: returns as soon as the screen has been still
    /// for a moment (a page finished loading), at most <paramref name="maximum"/> seconds.
    /// Returns false when the provider cannot watch (it then waits it all).</summary>
    async Task<bool> WaitUntilQuiet(double maximum)
    {
        if (maximum > 0) await MainActor.Sleep(maximum);
        return false;
    }
}

/// <summary>Posts mouse and keyboard events. Implemented with SendInput in the app.</summary>
public interface IInputDriver
{
    Task Perform(InputOperation op);
    /// <summary>Global points.</summary>
    CGPoint CursorLocation();
    /// <summary>Releases every key and button the driver holds down.</summary>
    void ReleaseAll();
}

/// <summary>A normal window on the screen and the app it belongs to.
/// <see cref="AppId"/> is null when it is not a regular app (a system helper's panel).</summary>
public sealed record WindowOwner
{
    public WindowOwner(CGRect frame, string? appId, string name)
    {
        Frame = frame;
        AppId = appId;
        Name = name;
    }

    public CGRect Frame { get; init; }
    public string? AppId { get; init; }
    public string Name { get; init; }
}

public sealed class CameraError(string message) : Exception(message);

/// <summary>The app side of the loop: UI, confirmations, overlay.</summary>
public interface IAgentDelegate
{
    void AgentEvent(AgentEvent @event);
    Task<ConfirmationDecision> Confirm(ConfirmationRequest request);
    Task<string?> Ask(string question);
    void ShowAnnotations(IReadOnlyList<Annotation> annotations, bool clearPrevious, double seconds);
    /// <summary>Called right before an input action runs: show it, move the panel out
    /// of the way, give the user a moment to react.</summary>
    Task WillPerform(ComputerAction action, CGPoint? at, DisplayInfo display);
    /// <summary>The place of the next step is known while the screen still settles after
    /// this one: only the shown cursor sets out for it. Nothing is clicked.</summary>
    void HeadOn(CGPoint to) { }
    /// <summary>The pointer moved while the button is held (drawing, dragging): the
    /// cursor follows at once, with no preview pause.</summary>
    void StrokeMoved(CGPoint to) { }
    /// <summary>True while the user is still saying something to Kitte.</summary>
    bool UserIsSpeaking() => false;
    /// <summary>After typing: true when the field with the keyboard does not hold the
    /// text, false when it does, null when it cannot tell.</summary>
    Task<bool?> TypingMissed(string text) => Task.FromResult<bool?>(null);
    /// <summary>The user is still saying the request, and has said more than the brain was told.</summary>
    bool UserIsAddingWords() => false;
    /// <summary>Web research by a separate researcher; null when not available.</summary>
    Task<string?> Research(string question) => Task.FromResult<string?>(null);
    RiskContext RiskContext();
    /// <summary>The app a click at <paramref name="at"/> (global points) lands in: the taskbar or
    /// another window rather than the app in front.</summary>
    RiskContext RiskContext(CGPoint? at) => RiskContext();
    /// <summary>The normal windows on the screen, front to back (not Kitte's).</summary>
    IReadOnlyList<WindowOwner> WindowOwners() => [];
    /// <summary>Marks the user drew on screen, in global points.</summary>
    IReadOnlyList<Annotation> UserMarks();
    /// <summary>Shows (or replaces, same id) a card on the screen.</summary>
    void ShowCard(ScreenCard card) { }
    /// <summary>Saves a drawing (null: the last one) as a picture. Returns where it is now.</summary>
    Outcome<string, DrawingFile.SaveError> SaveDrawing(string? id, string? name, string? folder) =>
        Outcome<string, DrawingFile.SaveError>.Failure(new DrawingFile.SaveError("Saving is not available."));
    /// <summary>A drawing as it is now (null: the last one), also after it was closed.</summary>
    ScreenCard? DrawnCard(string? id) => null;
    /// <summary>How it looks, for the brain: drawings are not in the screenshots.</summary>
    ImagePayload? LookAt(ScreenCard drawing) => null;
    /// <summary>Removes one card, or all with null.</summary>
    void ClearCards(string? id) { }
    /// <summary>Kitte's own blocks now on the screen (global points). They are drawn
    /// over the screen and left out of the screenshots.</summary>
    IReadOnlyList<ScreenCardInfo> ScreenCards() => [];
    /// <summary>Where the taskbar is (global points), when it takes room on a screen.</summary>
    CGRect? DockFrame() => null;
    /// <summary>Moves a block, its content kept; false when there is no such block.</summary>
    bool MoveCard(string id, CardPlacement to) => false;
    /// <summary>Default bubble colours the user asked for (null = back to the style).</summary>
    void SetBubbleStyle(string? background, string? text) { }
    /// <summary>Opens or activates an app by name. Returns null when done, else an error text.</summary>
    Task<string?> OpenApp(string named) => Task.FromResult<string?>("Opening apps is not available.");
    /// <summary>Where a running app's quit would land (its id and name), null if it is not running.</summary>
    RiskContext? RunningAppContext(string named) => null;
    /// <summary>Quits an app (File Explorer: closes its windows). Null when done, else what to tell the model.</summary>
    Task<string?> QuitApp(string named) => Task.FromResult<string?>("Closing apps is not available.");
    /// <summary>Sets how loud the microphone is (0…1), or only reads it. Returns what to tell the model.</summary>
    string MicrophoneVolume(double? level) => "Not available.";
    /// <summary>Opens an http(s) address. Returns null when done, else an error text.</summary>
    Task<string?> OpenURL(Uri url, string? app) => Task.FromResult<string?>("Opening addresses is not available.");
    /// <summary>Chooses an item of the front app's own menu. Null when done, else an error text.</summary>
    Task<string?> ChooseMenu(IReadOnlyList<string> path) => Task.FromResult<string?>("Menus are not available.");
    /// <summary>A photo from the camera (after a visible countdown), or an error text.</summary>
    Task<Outcome<ImagePayload, CameraError>> CameraPhoto(double countdown) =>
        Task.FromResult(Outcome<ImagePayload, CameraError>.Failure(new CameraError("No camera.")));
    /// <summary>Copies a screen area (global points) to the clipboard. Null when done.</summary>
    Task<string?> CopyScreenArea(CGRect rect) => Task.FromResult<string?>("Not available.");
    /// <summary>The commands of the app in front, with their shortcuts.</summary>
    Task<string> AppCommands(string? find) => Task.FromResult("Not available.");
    /// <summary>The dots of a picture of the screen; null when it cannot be read.</summary>
    Task<PictureDots?> Dots(ImagePayload picture) => Task.FromResult<PictureDots?>(null);
    /// <summary>Long-term memory. Returns what to tell the model.</summary>
    string Remember(MemoryItemKind kind, string text) => "Memory is not available.";
    string Forget(string text) => "Memory is not available.";
    /// <summary>Watches a place on the screen after the task. Null when it began, else why not.</summary>
    Task<string?> StartWatching(string @event, string title, CGRect? region, double? minutes) => Task.FromResult<string?>("Watching is not available.");
    string StopWatching() => "Nothing is being watched.";
    /// <summary>Watches how the user does something. Null when it began, else why not.</summary>
    string? StartTeaching(string topic) => "Watching the user is not available.";
    string SaveWay(string name, IReadOnlyList<string> also, IReadOnlyList<string> steps) => "Memory is not available.";
    string RecallWay(string name) => "Memory is not available.";
    /// <summary>Opens the guide when the work ends (null: all of it).</summary>
    void ShowGuide(Ability? about) { }
}

public sealed record AgentOptions
{
    public AgentOptions(ImageLimits? limits = null, int maxSteps = 80, double settleDelay = 0.25, bool autoScreenshotAfterBatch = true)
    {
        Limits = limits ?? ImageLimits.Standard;
        MaxSteps = maxSteps;
        SettleDelay = settleDelay;
        AutoScreenshotAfterBatch = autoScreenshotAfterBatch;
    }

    public ImageLimits Limits { get; init; }
    public int MaxSteps { get; init; }
    /// <summary>Pause after each input action so the UI can settle.</summary>
    public double SettleDelay { get; init; }
    /// <summary>Attach a screenshot to the last result of a batch that changed the screen
    /// but did not end with a screenshot (saves a round trip).</summary>
    public bool AutoScreenshotAfterBatch { get; init; }
}

internal sealed class ActionRefused(string message) : Exception(message);

internal sealed class StopRequested : Exception;

internal sealed class ActionFailed(string message) : Exception(message);

/// <summary>The see -> decide -> act -> re-check loop.
///
/// One <c>AgentLoop</c> is one conversation: call <see cref="Run"/> again for follow-up
/// requests and the model keeps the context. It lives on the main thread.
///
/// A cancelled Swift task is a <see cref="CancellationToken"/> here, handed on
/// from <see cref="Run"/> to everything that waits.</summary>
public sealed partial class AgentLoop
{
    /// <summary>Model waits up to this long end early once the screen is still.</summary>
    public const double SmartWaitLimit = 5;
    public const string HaltText = "Not executed: an earlier computer action in this turn failed.";
    public const string DeniedHaltText = "Not executed: the user denied an earlier action in this turn.";
    public const string StoppedText = "Not executed: the user stopped the task.";
    public const string TakeoverText = "Not executed: the user took manual control of the computer. Take a new screenshot before continuing.";
    public const string UserWorkedText = "Not executed yet: the user used the mouse or keyboard for a moment, so you waited for them. Look at the new screenshot: they may have fixed, changed or moved something, or done part of the task. Continue from what is on the screen now, adjust your plan, and do not redo or undo what they did.";
    public const string NoChangeText = "OK, but nothing on the screen changed within 0.6 s. Check the next screenshot before assuming it worked.";
    public const string TypingMissedText = "Sent, but the field that has the keyboard does not hold this text. Look at the screen: if it is not there, do not type it again the same way. Get to the field another way (the app's menu item or shortcut for it, Tab) and then type.";
    public const string TypingMissedAgainText = "Sent, but again the text did not land in the field. Stop typing into it. Reach the goal by another route now (a different search or filter, sorting the list, the menu, scrolling), or tell the user in one sentence what does not work.";
    public const string MoreSaidText = "Not executed: the user said more after you wrote this (see their words). Decide again by everything they said.";
    public const string CorrectionText = "Not executed: the user sent a new instruction (see the user's message).";

    public IModelSession Session { get; }
    public IScreenProvider Screen { get; }
    public IInputDriver Input { get; }
    /// <summary>(Weak on the Mac, against a circle of owners. .NET frees such circles by itself.)</summary>
    public IAgentDelegate? Delegate { get; set; }
    public SafetyPolicy Policy { get; set; }
    public AgentOptions Options { get; set; }

    public IReadOnlyList<DisplayInfo> Displays { get; private set; } = [];
    public int ActiveIndex { get; private set; }
    public ScreenshotGeometry? Geometry { get; private set; }

    [GeneratedRegex(@"\n[ \t]*(@\s*-?[0-9]+(?:\.[0-9]+)?(?:\s*,\s*-?[0-9]+(?:\.[0-9]+)?){3})(?![0-9,])", RegexOptions.CultureInvariant)]
    private static partial Regex AnchorAfter();
    [GeneratedRegex(@"^@\s*(-?[0-9]+(?:\.[0-9]+)?)\s*,\s*(-?[0-9]+(?:\.[0-9]+)?)\s*,\s*(-?[0-9]+(?:\.[0-9]+)?)\s*,\s*(-?[0-9]+(?:\.[0-9]+)?)", RegexOptions.CultureInvariant)]
    private static partial Regex AnchorFirst();

    /// <summary>Splits a leading "@x1,y1,x2,y2" line off the final reply.</summary>
    public static (CGRect? Region, string Text) SplitAnchor(string text)
    {
        var trimmed = text.Trim();
        if (!trimmed.Starts("@"))
        {
            // After the answer instead of before it: the place still counts
            // and its numbers are not shown.
            if (AnchorAfter().Match(trimmed) is not { Success: true } late) return (null, text);
            var before = trimmed[..late.Index].Trim();
            var (region, after) = SplitAnchor(trimmed[late.Index..]);
            return (region, after.Length == 0 ? before : before + "\n" + after);
        }
        // "@x1,y1,x2,y2" on its own line, or followed by the answer on the same line.
        if (AnchorFirst().Match(trimmed) is not { Success: true } m)
        {
            var end = trimmed.At("\n");
            var left = end < 0 ? "" : trimmed[end..].Trim();
            return (null, left.Length == 0 ? text : left);
        }
        var nums = new[] { m.Groups[1], m.Groups[2], m.Groups[3], m.Groups[4] }.Select(g => g.Value.Number()).OfType<double>().ToList();
        var rest = trimmed[(m.Index + m.Length)..].Trim();
        if (nums.Count != 4) return (null, rest);
        var r = new CGRect(Math.Min(nums[0], nums[2]), Math.Min(nums[1], nums[3]), Math.Abs(nums[2] - nums[0]), Math.Abs(nums[3] - nums[1]));
        return (r.Width > 0 && r.Height > 0 ? r : null, rest);
    }

    public bool IsRunning { get; private set; }
    public bool IsPaused { get; private set; }
    public Usage TotalUsage { get; private set; } = new();

    /// <summary>Reads the controls on the screen; their list goes with every full screenshot.</summary>
    public IElementProvider? Elements { get; set; }
    /// <summary>Frames of the controls in the latest element list (global points).</summary>
    internal List<CGRect> LastElementFrames = [];

    private bool stopRequested;
    /// <summary>What the user last approved when the model asked: for one kind of
    /// button ("Send"), the first one clicked after the approval.</summary>
    private sealed class ModelApproval(string summary)
    {
        public readonly string Summary = summary;
        public readonly DateTime At = DateTime.UtcNow;
        public string? Button;
    }
    private ModelApproval? modelApproval;
    /// <summary>Approved, but another app came forward before it was carried out: the
    /// same step in the same app is not asked about again for a short while.
    /// (The whole step, not its short title: another command that begins the
    /// same way, or another "Delete", is another step.)</summary>
    private (string Step, string? App, DateTime At)? waitingApproval;
    /// <summary>Sensitive apps the user let Kitte work in, for this task: one yes for
    /// each. Sending, deleting, permissions and commands still ask.</summary>
    private readonly HashSet<string> admitted = new(StringComparer.Ordinal);
    /// <summary>"Allow", "Approve"… was among the controls the brain last saw.</summary>
    private bool questionShown;
    /// <summary>The page of Settings and the switches the brain last saw, and in which app.</summary>
    private (string App, string? Page)? lastPage;
    private List<CGRect> lastSwitches = [];
    /// <summary>What the loop knows of the place, beside what the app says. (A copy: the
    /// app may hand out its own.)</summary>
    private RiskContext Placed(RiskContext c)
    {
        c = c with { Admitted = SafetyPolicy.Place(c) is { } place && admitted.Contains(place), QuestionShown = questionShown };
        if (SafetyPolicy.IsWindowsSecurity(c.FrontmostAppId)) c.SecurityPane = true;
        // (Read while another app was in front: this page is not known.)
        else if (c.FrontmostAppId == "systemsettings.exe") c.SecurityPane = SafetyPolicy.IsSecurityPane(lastPage is { } l && l.App == c.FrontmostAppName ? l.Page : null);
        return c;
    }
    private void Admit(RiskContext c)
    {
        if (Policy.Mode == ConfirmationMode.RiskyOnly && Policy.IsSensitive(c) && SafetyPolicy.Place(c) is { } id) admitted.Add(id);
    }
    private static string EntryTitle(RiskContext c)
    {
        var app = SafetyPolicy.NameOf(c);
        return Say($"לעבוד ב־{app}?", $"Work in {app}?");
    }
    private static string EntryDetail => Say("אישור אחד לכל המשימה. לפני שליחה, מחיקה או תשלום אשאל שוב.", "One yes for the whole task. I ask again before sending, deleting or paying.");
    // (A record writes out all it holds, also its whole text.)
    private static string Key(ComputerAction action, string? label) => $"{action} · {label ?? ""}";
    private bool ApprovedAlready(string step, string? app)
    {
        var waiting = waitingApproval;
        waitingApproval = null;
        if (waiting is not { } w) return false;
        return w.Step == step && w.App == app && Since(w.At) < 60;
    }
    /// <summary>A pause that came before the task's first step.</summary>
    public bool PauseOnStart { get; set; }
    private int cardCount;
    private int drawingCount;
    /// <summary>The drawings this brain wrote itself: it knows how their parts were written.
    /// (With the conversation it was in: a renewed one no longer knows.)</summary>
    private readonly Dictionary<string, int> ownDrawings = new(StringComparer.Ordinal);
    /// <summary>The name of the next drawing that is given none.</summary>
    private string? nextDrawing;
    /// <summary>The model put a card on the screen during the current task.</summary>
    public bool ShownCards { get; private set; }
    private readonly List<string> pendingInterjections = [];
    /// <summary>More of what the user is saying, passed on without stopping the step in progress.</summary>
    private readonly List<string> pendingNotes = [];
    /// <summary>Results the model has not received yet (after a stop or a network error).</summary>
    private List<ToolResult> outstanding = [];
    private List<TaskCompletionSource> pauseWaiters = [];

    // Working along with a talk (`FollowTalk`)

    /// <summary>Everything the user says goes to the brain while they say it, and the
    /// brain is ahead of the hands: it writes the next steps while these are done.</summary>
    public bool Following { get; private set; }
    private TalkFeed talk = new();
    /// <summary>For checks: how many new words go on at once.</summary>
    internal int? TalkWords;
    /// <summary>Steps the brain wrote that the hands have not finished.</summary>
    private sealed record StepsInHand(Batch Batch, Task Worker, int Told);
    private StepsInHand? inHand;
    /// <summary>The screen changed since the brain last saw it, and for how many blocks.</summary>
    private bool unseen;
    private int blind;
    /// <summary>The brain saw how its first block of this talk came out. Until then it
    /// does not write on blindly: its way of drawing may do nothing there.</summary>
    private bool proven;

    /// <summary>What is being said now, and the sentence once it is over.</summary>
    public void Hear(string partial) { talk.Hear(partial); talkAt = DateTime.UtcNow; }
    public void Heard(string sentence) { talk.End(sentence); talkAt = DateTime.UtcNow; }
    private DateTime talkAt = DateTime.UtcNow;
    /// <summary>The talk began in the middle of a sentence whose first words were the request.</summary>
    public void Hear(string partial, string after) => talk.GoOn(partial, known: after);

    public void Follow(bool on)
    {
        if (!IsRunning || Following == on) return;
        Following = on;
        talkAt = DateTime.UtcNow;
        if (on && workApp is null) NoteWorkApp();
        if (on) reviewedBeforeEnd = true;
        if (!on && talk.Unheard.Length > 0) talkLeft = talk.Unheard;
        Emit(new AgentEvent.Following(on));
        if (!on) { talk = new TalkFeed(); proven = false; }
    }
    /// <summary>Said before the talk ended, and not heard by the brain yet.</summary>
    private string? talkLeft;
    /// <summary>What the brain heard of the sentence being said now: the rest of it is
    /// no longer part of a talk that ends here.</summary>
    public string HeardOfSentence => talk.HeardNow;
    /// <summary>Stop was asked for; the run is on its way out.</summary>
    public bool IsStopping => stopRequested;
    /// <summary>Steps along with a talk that went wrong after the brain had gone on.</summary>
    private string? talkTrouble;
    /// <summary>The left button is held by the agent (between left_mouse_down and up).</summary>
    private bool strokeHeld;
    private int progressNudges;
    /// <summary>Work turns in this run, and whether the brain already looked back over
    /// the whole request before ending.</summary>
    private int workTurns;
    private bool reviewedBeforeEnd;
    /// <summary>The final reply held back while the brain looks back over the request.</summary>
    private ValueList<string>? heldFinal;
    private string lastInput = "";
    private int sameInputCount;
    /// <summary>Everything the user said in this task (the request and later words).</summary>
    private readonly List<string> userWords = [];
    /// <summary>When the latest image went to the model; any input action clears it.</summary>
    private DateTime? lastScreenContentAt;

    private static readonly string[] NotNotes = ["סיימתי", "נפתח", "נסגר", "נשלח", "בוצע", "הנה", "done", "finished"];
    private static readonly string[] NoteStarts =
    [
        "אני מסתכל", "אני בודק", "אני מחפש", "אני פותח", "אני עובר", "מסתכל", "בודק", "מחפש", "פותח", "עובר ל", "מנסה", "ממתין", "גולל", "לוחץ", "מקליד", "סוגר",
        "looking", "checking", "searching", "opening", "let me", "i'll", "i will", "now i",
    ];

    /// <summary>A line that says what the model is about to do or is doing ("בודק",
    /// "אני מסתכל על…", "Opening…"), not an answer or a result.</summary>
    public static bool IsProgressNote(string text)
    {
        var t = text.Trim();
        if (t.Length == 0 || t.CharCount() > 70 || t.Has("\n")) return false;
        var lower = t.Lower();
        if (lower.Ends("...") || lower.Ends("…")) return true;
        // Numbers are an answer ("פותח ב-8:00", "בודק 3 קבצים: …").
        if (t.Any(char.IsNumber)) return false;
        if (NotNotes.Any(lower.Has)) return false;
        return NoteStarts.Any(lower.Starts);
    }

    /// <summary>The app Kitte is working in (last opened or clicked into). Keys and
    /// typing go only to it, never to an app the user brought forward.</summary>
    private (string Id, string Name)? workApp;

    /// <summary>System parts that are never "the app": the taskbar and the Start menu, the
    /// search box, notifications and quick settings, the emoji and touch
    /// keyboards, the snipping overlay, the password and permission windows, Kitte.</summary>
    internal static readonly IReadOnlySet<string> SystemUI = new HashSet<string>(StringComparer.Ordinal)
    {
        "taskbar", "startmenuexperiencehost.exe", "searchhost.exe", "searchapp.exe", "shellexperiencehost.exe", "shellhost.exe",
        "textinputhost.exe", "screenclippinghost.exe", "kitte.exe", "kite.exe",
        "logonui.exe", "lockapp.exe", "consent.exe", "credentialuibroker.exe",
    };

    /// <summary>After Kitte opens or clicks into something, the app in front is the one it works in.</summary>
    private void NoteWorkApp()
    {
        if (Delegate?.RiskContext() is not { FrontmostAppId: { } id } ctx || SystemUI.Contains(id)) return;
        workApp = (id, ctx.FrontmostAppName ?? id);
    }

    public AgentLoop(IModelSession session, IScreenProvider screen, IInputDriver input, IAgentDelegate? @delegate, SafetyPolicy policy, AgentOptions? options = null)
    {
        Session = session;
        Screen = screen;
        Input = input;
        Delegate = @delegate;
        Policy = policy with { };
        Options = options ?? new AgentOptions();
    }

    // MARK: Control

    /// <summary>Stops as soon as possible: no further actions run, held keys are released.</summary>
    public void Stop()
    {
        stopRequested = true;
        Input.ReleaseAll();
        ResumePaused();
    }

    /// <summary>The user took over the mouse or keyboard: finish nothing else until <see cref="Resume"/>.</summary>
    public void Pause()
    {
        // (While Kitte waits for the user's hands it is held but not paused:
        // pausing then must last until the user resumes.)
        if (!IsRunning || IsPaused && !yieldedToUser) return;
        yieldedToUser = false;
        IsPaused = true;
        typedCommand = null; // it may have been cut in the middle
        Input.ReleaseAll();
        Emit(new AgentEvent.Phase(AgentPhase.Paused));
    }

    /// <summary>The user is using the mouse or keyboard: hold the next action (do not
    /// stop the model's thinking) until <see cref="EndYield"/>.</summary>
    public void YieldToUser()
    {
        if (!IsRunning || IsPaused) return;
        IsPaused = true;
        yieldedToUser = true;
        typedCommand = null; // the user's hands were on the keyboard
        Input.ReleaseAll();
    }

    /// <summary>The user's hands are still again: carry on, starting from a fresh look.</summary>
    public void EndYield()
    {
        if (!yieldedToUser) return;
        yieldedToUser = false;
        IsPaused = false;
        ResumePaused();
    }

    private bool yieldedToUser;

    public void Resume()
    {
        if (!IsPaused) return;
        IsPaused = false;
        yieldedToUser = false;
        ResumePaused();
        Emit(new AgentEvent.Phase(AgentPhase.Acting));
    }

    /// <summary>A correction or extra instruction while the agent works. Delivered at
    /// the next model call; the rest of the current batch is skipped.</summary>
    public void Interject(string text)
    {
        BeginFollowing(text);
        userWords.Add(text);
        wordsGiven = 0; newestSaid = ""; // another sentence
        pendingInterjections.Add(text);
        selectionMayBeNew = true;
    }

    /// <summary>The request grew: from the next model call on, another model carries on
    /// with the same conversation.</summary>
    public void Use(string model, string effort) => nextBrain = (model, effort);
    private (string Model, string Effort)? nextBrain;

    /// <summary>Spaces and tabs off both ends, line breaks kept.</summary>
    private static string WithoutBlanks(string s)
    {
        static bool Blank(char c) => c == '\t' || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.SpaceSeparator;
        int from = 0, to = s.Length;
        while (from < to && Blank(s[from])) from++;
        while (to > from && Blank(s[to - 1])) to--;
        return s[from..to];
    }

    /// <summary>A status line to a Hebrew speaker keeps only its Hebrew sentences on
    /// the screen; English ones ("Mail 1 → תמיכה. Adding the task…") go to
    /// the history as thinking.</summary>
    public static (string Shown, string Aside) SplitStatus(string line, string request)
    {
        if (!request.HasHebrew()) return (line, "");
        // Each sentence: how many Hebrew words, how many Latin ones.
        List<(string Text, int He, int Latin)> parts = [];
        var sentence = new System.Text.StringBuilder();
        void Flush()
        {
            var t = WithoutBlanks(sentence.ToString());
            sentence.Clear();
            if (t.Length == 0) return;
            var words = t.Words();
            var he = words.Count(w => w.HasHebrew());
            var latin = words.Count(w => w.Any(char.IsAsciiLetter) && !w.HasHebrew());
            parts.Add((t, he, latin));
        }
        foreach (var ch in line)
        {
            sentence.Append(ch);
            if (ch is '.' or '!' or '?' or '\n') Flush();
        }
        Flush();
        // A half-English sentence goes aside only when a Hebrew one says it.
        var hasHebrew = parts.Any(p => p.He > p.Latin);
        List<string> shown = [], aside = [];
        foreach (var p in parts)
        {
            var english = p.Latin >= 2 && p.Latin > p.He;
            var mixed = p.Latin > 0 && p.He <= 1 && p.Latin >= p.He;
            if (english || mixed && hasHebrew) aside.Add(p.Text); else shown.Add(p.Text);
        }
        return (shown.Joined(" "), aside.Joined(" "));
    }

    /// <summary>Extra words from the user (speech still coming in). Delivered at the
    /// next model call, word for word; the current batch keeps running.
    /// <paramref name="said"/> is the whole sentence so far: it takes the place of its first
    /// words in what the user asked for.</summary>
    public void Note(string text, string? said = null)
    {
        BeginFollowing(said ?? text);
        pendingNotes.Add(text);
        if (said is not null) newestSaid = said;
        if (said is not null && userWords.Count > 0) userWords[^1] = said;
    }

    /// <summary>Asked for in plain words: from the first moment, not a reply later.</summary>
    private void BeginFollowing(string text)
    {
        if (!IsRunning || Following || !FollowTalk.Asks(text)) return;
        Follow(true);
        pendingRules = true;
    }
    private bool pendingRules, rulesJustGiven;

    private void ResumePaused()
    {
        var waiters = pauseWaiters;
        pauseWaiters = [];
        foreach (var w in waiters) w.TrySetResult();
    }

    private async Task WaitWhilePaused()
    {
        while (IsPaused && !stopRequested)
        {
            var waiter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            pauseWaiters.Add(waiter);
            await waiter.Task;
        }
    }

    /// <summary>The brain waits because the request is not clear yet. It is asked again
    /// when there is something new to begin with, neither after a fixed time
    /// with the same words, nor long after the user has finished. Null: this
    /// wait is not for words.</summary>
    private async Task<string?> RestOfWords(CancellationToken cancel)
    {
        if (!spokenStart || didSomething) return null;
        var began = DateTime.UtcNow;
        WantsWords = true;
        try
        {
            while (!stopRequested && Since(began) < 8)
            {
                if (pendingInterjections.Count > 0) return "OK";
                if (spokenEnd) { spokenStart = false; return WordsOverText; }
                // (Something to begin with, or a breath after it.)
                if (pendingNotes.Count > 0 && (FirstStep.Ready(newestSaid, next: null, given: wordsGiven)
                    || FirstStep.ClarityOf(newestSaid) != FirstStep.Clarity.Opening && Delegate?.UserIsAddingWords() != true)) return "OK";
                // (Listening ended without a word of it.)
                if (Delegate?.UserIsSpeaking() != true && Since(began) > 1) { spokenStart = false; return pendingNotes.Count == 0 ? WordsOverText : "OK"; }
                await Nap(0.04, cancel);
            }
        }
        finally { WantsWords = false; }
        CheckStop(cancel);
        return "OK";
    }

    /// <summary>A step is done and the sentence goes on: the next question waits for
    /// what can be done next, a moment at most. Asked in the middle of the
    /// words, the brain could only answer "wait", and a whole round would go by.</summary>
    private async Task MoreToGoOn(CancellationToken cancel)
    {
        if (!Pace.Quick || !spokenStart || spokenEnd || !didSomething || Following || pendingInterjections.Count > 0) return;
        WantsWords = true;
        try
        {
            var began = DateTime.UtcNow;
            while (!stopRequested && !cancel.IsCancellationRequested && !spokenEnd && pendingInterjections.Count == 0 && Since(began) < 1.8)
            {
                var adding = Delegate?.UserIsAddingWords() == true;
                if (pendingNotes.Count > 0 && (!adding || FirstStep.Ready(newestSaid, next: null, given: wordsGiven))) return;
                if (pendingNotes.Count == 0 && !adding && Since(began) > 0.1) return;
                await Nap(0.04, cancel);
            }
        }
        finally { WantsWords = false; }
    }

    internal const string WordsOverText = "OK. The user has finished speaking: what they said so far is the whole request. Carry it out now.";

    /// <summary>The task began on the first words of a sentence, and the brain has done
    /// nothing on the screen yet.</summary>
    private bool spokenStart, didSomething;
    /// <summary>An empty reply was sent back once in this run.</summary>
    private bool askedAgain;
    /// <summary>The words that were last met with silence, and when.</summary>
    private (DateTime At, string Words)? silence;
    /// <summary>The request came with Kitte's name, or was typed to it.</summary>
    public bool Called { get; set; }
    /// <summary>The sentence that began this run was over before the run was under way.</summary>
    public bool BeganAfterItsEnd { get; set; }
    /// <summary>The sentence ended, and the brain has all of it.</summary>
    private bool spokenEnd;
    /// <summary>Nothing is done until more is said.</summary>
    public bool WantsWords { get; private set; }
    public void FinishedSpeaking() => spokenEnd = true;

    private void CheckStop(CancellationToken cancel)
    {
        if (stopRequested || cancel.IsCancellationRequested) throw new StopRequested();
    }

    // (An API key is never shown or read out, whatever the brain writes.)
    private void Emit(AgentEvent e) => Delegate?.AgentEvent(e switch
    {
        AgentEvent.AssistantText(var t) => new AgentEvent.AssistantText(SafetyPolicy.WithoutKeys(t)),
        AgentEvent.Thinking(var t) => new AgentEvent.Thinking(SafetyPolicy.WithoutKeys(t)),
        _ => e,
    });

    private static double Since(DateTime at) => (DateTime.UtcNow - at).TotalSeconds;

    /// <summary>Swift's <c>try await Task.sleep</c>: an error when the run is cancelled.</summary>
    private static Task Nap(double seconds, CancellationToken cancel) => Task.Delay(TimeSpan.FromSeconds(seconds), cancel);

    /// <summary>The whole part of a number, as text.</summary>
    private static string N(double d) => ((int)d).Plain();
}
