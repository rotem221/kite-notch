import CoreGraphics
import Foundation

/// Captures displays. Implemented with ScreenCaptureKit in the app.
@MainActor
public protocol ScreenProvider: AnyObject {
    func displays() async throws -> [DisplayInfo]
    /// Full display, sized to fit `limits`, with the user's marks drawn in.
    func capture(display: DisplayInfo, limits: ImageLimits, marks: [Annotation]) async throws -> ImagePayload
    /// A global-point rect at full resolution, sized to fit `limits`.
    func captureRegion(_ rect: CGRect, display: DisplayInfo, limits: ImageLimits) async throws -> ImagePayload
    /// Waits for the screen to react to an action that ran at `start`, at
    /// least `minimum` seconds. Returns whether the screen changed, or nil
    /// when the provider cannot tell (then it just waits `minimum`).
    func waitForScreen(since start: Date, minimum: Double) async -> Bool?
    /// The same, giving up after `idle` seconds with no change.
    func waitForScreen(since start: Date, minimum: Double, idle: Double) async -> Bool?
    /// `quiet`: how long the screen has to be still after a change.
    func waitForScreen(since start: Date, minimum: Double, idle: Double, quiet: Double) async -> Bool?
    /// A model-requested wait: returns as soon as the screen has been still
    /// for a moment (a page finished loading), at most `maximum` seconds.
    /// Returns false when the provider cannot watch (it then waits it all).
    func waitUntilQuiet(maximum: Double) async -> Bool
}

public extension ScreenProvider {
    func waitForScreen(since start: Date, minimum: Double) async -> Bool? {
        if minimum > 0 { try? await Task.sleep(nanoseconds: UInt64(minimum * 1_000_000_000)) }
        return nil
    }

    func waitForScreen(since start: Date, minimum: Double, idle: Double) async -> Bool? {
        await waitForScreen(since: start, minimum: minimum)
    }
    func waitForScreen(since start: Date, minimum: Double, idle: Double, quiet: Double) async -> Bool? {
        await waitForScreen(since: start, minimum: minimum, idle: idle)
    }

    func waitUntilQuiet(maximum: Double) async -> Bool {
        if maximum > 0 { try? await Task.sleep(nanoseconds: UInt64(maximum * 1_000_000_000)) }
        return false
    }
}

/// Posts mouse and keyboard events. Implemented with CGEvent in the app.
@MainActor
public protocol InputDriver: AnyObject {
    func perform(_ op: InputOperation) async throws
    /// Global points.
    func cursorLocation() -> CGPoint
    /// Releases every key and button the driver holds down.
    func releaseAll()
}

/// A normal window on the screen and the app it belongs to.
public struct WindowOwner: Sendable, Equatable {
    public var frame: CGRect
    /// nil when it is not a regular app (a system helper's panel).
    public var bundleID: String?
    public var name: String

    public init(frame: CGRect, bundleID: String?, name: String) {
        self.frame = frame
        self.bundleID = bundleID
        self.name = name
    }
}

/// The app side of the loop: UI, confirmations, overlay.
@MainActor
public protocol AgentDelegate: AnyObject {
    func agentEvent(_ event: AgentEvent)
    func confirm(_ request: ConfirmationRequest) async -> ConfirmationDecision
    func ask(_ question: String) async -> String?
    func showAnnotations(_ annotations: [Annotation], clearPrevious: Bool, seconds: Double)
    /// Called right before an input action runs: show it, move the panel out
    /// of the way, give the user a moment to react.
    func willPerform(_ action: ComputerAction, at global: CGPoint?, display: DisplayInfo) async
    /// The place of the next step is known while the screen still settles
    /// after this one: only the shown cursor sets out for it. Nothing is
    /// clicked, and every check is made when the step's turn comes.
    func headOn(to global: CGPoint)
    /// The pointer moved while the button is held (drawing, dragging): the
    /// cursor follows at once, with no preview pause.
    func strokeMoved(to global: CGPoint)
    /// True while the user is still saying something to Kitte.
    func userIsSpeaking() -> Bool
    /// After typing: true when the field with the keyboard does not hold the
    /// text, false when it does, nil when it cannot tell.
    func typingMissed(_ text: String) async -> Bool?
    /// The user is still saying the request, and has said more than the brain was told.
    func userIsAddingWords() -> Bool
    /// Web research by a separate researcher; nil when not available.
    func research(_ question: String) async -> String?
    func riskContext() -> RiskContext
    /// The app a click at `point` (global points) lands in: the Dock or
    /// another window rather than the app in front.
    func riskContext(at point: CGPoint?) -> RiskContext
    /// The normal windows on the screen, front to back (not Kitte's).
    func windowOwners() -> [WindowOwner]
    /// Marks the user drew on screen, in global points.
    func userMarks() -> [Annotation]
    /// Shows (or replaces, same id) a card on the screen.
    func showCard(_ card: ScreenCard)
    /// Saves a drawing (nil: the last one) as a picture. Returns where it is now.
    func saveDrawing(id: String?, name: String?, folder: String?) -> Result<String, DrawingFile.SaveError>
    /// A drawing as it is now (nil: the last one), also after it was closed.
    func drawnCard(id: String?) -> ScreenCard?
    /// How it looks, for the brain: drawings are not in the screenshots.
    func look(at drawing: ScreenCard) -> ImagePayload?
    /// Removes one card, or all with nil.
    func clearCards(id: String?)
    /// Kitte's own blocks now on the screen (global points). They are drawn
    /// over the screen and left out of the screenshots.
    func screenCards() -> [ScreenCardInfo]
    /// Where the Dock is (global points), when it takes room on a screen.
    func dockFrame() -> CGRect?
    /// Moves a block, its content kept; false when there is no such block.
    func moveCard(id: String, to placement: ScreenCard.Placement) -> Bool
    /// Default bubble colours the user asked for (nil = back to the style).
    func setBubbleStyle(background: String?, text: String?)
    /// Opens or activates an app by name. Returns nil when done, else an error text.
    func openApp(named name: String) async -> String?
    /// Where a running app's quit would land (bundle id and name), nil if it is not running.
    func runningAppContext(named name: String) -> RiskContext?
    /// Quits an app (Finder: closes its windows). Nil when done, else what to tell the model.
    func quitApp(named name: String) async -> String?
    /// Sets how loud the microphone is (0…1), or only reads it. Returns what to tell the model.
    func microphoneVolume(_ level: Double?) -> String
    /// Opens an http(s) address. Returns nil when done, else an error text.
    func openURL(_ url: URL, app: String?) async -> String?
    /// Chooses a menu bar item of the front app. Nil when done, else an error text.
    func chooseMenu(path: [String]) async -> String?
    /// A photo from the camera (after a visible countdown), or an error text.
    func cameraPhoto(countdown: Double) async -> Result<ImagePayload, CameraError>
    /// Copies a screen area (global points) to the clipboard. Nil when done.
    func copyScreenArea(_ rect: CGRect) async -> String?
    /// The menu commands of the app in front, with their shortcuts.
    func appCommands(find: String?) async -> String
    /// Long-term memory. Returns what to tell the model.
    func remember(kind: MemoryItem.Kind, text: String) -> String
    func forget(_ text: String) -> String
    /// Watches a place on the screen after the task. Nil when it began, else why not.
    func startWatching(event: String, title: String, region: CGRect?, minutes: Double?) async -> String?
    func stopWatching() -> String
    /// Watches how the user does something. Nil when it began, else why not.
    func startTeaching(_ topic: String) -> String?
    func saveWay(name: String, also: [String], steps: [String]) -> String
    func recallWay(_ name: String) -> String
    /// Opens the guide when the work ends (nil: all of it).
    func showGuide(_ about: Ability?)
}

public struct CameraError: Error, Sendable { public let message: String; public init(_ m: String) { message = m } }

public extension AgentDelegate {
    func chooseMenu(path: [String]) async -> String? { "Menus are not available." }
    func cameraPhoto(countdown: Double) async -> Result<ImagePayload, CameraError> { .failure(CameraError("No camera.")) }
    func copyScreenArea(_ rect: CGRect) async -> String? { "Not available." }
    func appCommands(find: String?) async -> String { "Not available." }
    func showCard(_ card: ScreenCard) {}
    func saveDrawing(id: String?, name: String?, folder: String?) -> Result<String, DrawingFile.SaveError> { .failure(.init("Saving is not available.")) }
    func drawnCard(id: String?) -> ScreenCard? { nil }
    func look(at drawing: ScreenCard) -> ImagePayload? { nil }
    func clearCards(id: String?) {}
    func screenCards() -> [ScreenCardInfo] { [] }
    func dockFrame() -> CGRect? { nil }
    func moveCard(id: String, to placement: ScreenCard.Placement) -> Bool { false }
    func setBubbleStyle(background: String?, text: String?) {}
    func openApp(named name: String) async -> String? { "Opening apps is not available." }
    func runningAppContext(named name: String) -> RiskContext? { nil }
    func quitApp(named name: String) async -> String? { "Closing apps is not available." }
    func microphoneVolume(_ level: Double?) -> String { "Not available." }
    func openURL(_ url: URL, app: String?) async -> String? { "Opening addresses is not available." }
    func remember(kind: MemoryItem.Kind, text: String) -> String { "Memory is not available." }
    func riskContext(at point: CGPoint?) -> RiskContext { riskContext() }
    func forget(_ text: String) -> String { "Memory is not available." }
    func startWatching(event: String, title: String, region: CGRect?, minutes: Double?) async -> String? { "Watching is not available." }
    func stopWatching() -> String { "Nothing is being watched." }
    func startTeaching(_ topic: String) -> String? { "Watching the user is not available." }
    func saveWay(name: String, also: [String], steps: [String]) -> String { "Memory is not available." }
    func recallWay(_ name: String) -> String { "Memory is not available." }
    func showGuide(_ about: Ability?) {}
}

public struct AgentOptions: Sendable, Equatable {
    public var limits: ImageLimits
    public var maxSteps: Int
    /// Pause after each input action so the UI can settle.
    public var settleDelay: Double
    /// Attach a screenshot to the last result of a batch that changed the screen
    /// but did not end with a screenshot (saves a round trip).
    public var autoScreenshotAfterBatch: Bool

    public init(limits: ImageLimits = .standard, maxSteps: Int = 80, settleDelay: Double = 0.25, autoScreenshotAfterBatch: Bool = true) {
        self.limits = limits
        self.maxSteps = maxSteps
        self.settleDelay = settleDelay
        self.autoScreenshotAfterBatch = autoScreenshotAfterBatch
    }
}

struct ActionRefused: Error, LocalizedError {
    var message: String
    var errorDescription: String? { message }
}

struct StopRequested: Error {}

struct ActionFailed: Error, LocalizedError {
    var message: String
    var errorDescription: String? { message }
}

/// The see -> decide -> act -> re-check loop.
///
/// One `AgentLoop` is one conversation: call `run` again for follow-up
/// requests and the model keeps the context.
@MainActor
public final class AgentLoop {
    /// Model waits up to this long end early once the screen is still.
    public static let smartWaitLimit: Double = 5
    public static let haltText = "Not executed: an earlier computer action in this turn failed."
    public static let deniedHaltText = "Not executed: the user denied an earlier action in this turn."
    public static let stoppedText = "Not executed: the user stopped the task."
    public static let takeoverText = "Not executed: the user took manual control of the computer. Take a new screenshot before continuing."
    public static let userWorkedText = "Not executed yet: the user used the mouse or keyboard for a moment, so you waited for them. Look at the new screenshot: they may have fixed, changed or moved something, or done part of the task. Continue from what is on the screen now, adjust your plan, and do not redo or undo what they did."
    public static let noChangeText = "OK, but nothing on the screen changed within 0.6 s. Check the next screenshot before assuming it worked."
    public static let typingMissedText = "Sent, but the field that has the keyboard does not hold this text. Look at the screen: if it is not there, do not type it again the same way. Get to the field another way (the app's menu item or shortcut for it, Tab) and then type."
    public static let typingMissedAgainText = "Sent, but again the text did not land in the field. Stop typing into it. Reach the goal by another route now (a different search or filter, sorting the list, the menu, scrolling), or tell the user in one sentence what does not work."
    public static let moreSaidText = "Not executed: the user said more after you wrote this (see their words). Decide again by everything they said."
    public static let correctionText = "Not executed: the user sent a new instruction (see the user's message)."

    public let session: ModelSession
    public let screen: ScreenProvider
    public let input: InputDriver
    public weak var delegate: AgentDelegate?
    public var policy: SafetyPolicy
    public var options: AgentOptions

    public private(set) var displays: [DisplayInfo] = []
    public private(set) var activeIndex = 0
    public private(set) var geometry: ScreenshotGeometry?

    /// Splits a leading "@x1,y1,x2,y2" line off the final reply.
    public nonisolated static func splitAnchor(_ text: String) -> (CGRect?, String) {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard trimmed.hasPrefix("@") else {
            // After the answer instead of before it: the place still counts
            // and its numbers are not shown.
            guard let m = trimmed.firstMatch(of: /\n[ \t]*(@\s*-?\d+(?:\.\d+)?(?:\s*,\s*-?\d+(?:\.\d+)?){3})(?![\d,])/) else { return (nil, text) }
            let before = String(trimmed[..<m.range.lowerBound]).trimmingCharacters(in: .whitespacesAndNewlines)
            let (region, after) = splitAnchor(String(trimmed[m.range.lowerBound...]))
            return (region, after.isEmpty ? before : before + "\n" + after)
        }
        // "@x1,y1,x2,y2" on its own line, or followed by the answer on the same line.
        guard let m = trimmed.firstMatch(of: /^@\s*(-?\d+(?:\.\d+)?)\s*,\s*(-?\d+(?:\.\d+)?)\s*,\s*(-?\d+(?:\.\d+)?)\s*,\s*(-?\d+(?:\.\d+)?)/) else {
            let firstLine = trimmed.prefix { $0 != "\n" }
            let rest = String(trimmed.dropFirst(firstLine.count)).trimmingCharacters(in: .whitespacesAndNewlines)
            return (nil, rest.isEmpty ? text : rest)
        }
        let nums = [m.1, m.2, m.3, m.4].compactMap { Double($0) }
        let rest = String(trimmed[m.range.upperBound...]).trimmingCharacters(in: .whitespacesAndNewlines)
        guard nums.count == 4 else { return (nil, rest) }
        let r = CGRect(x: min(nums[0], nums[2]), y: min(nums[1], nums[3]), width: abs(nums[2] - nums[0]), height: abs(nums[3] - nums[1]))
        return (r.width > 0 && r.height > 0 ? r : nil, rest)
    }
    public private(set) var isRunning = false
    public private(set) var isPaused = false
    public private(set) var totalUsage = Usage()

    /// Reads the controls on the screen; their list goes with every full screenshot.
    public weak var elements: ElementProvider?
    /// Frames of the controls in the latest element list (global points).
    var lastElementFrames: [CGRect] = []

    private var stopRequested = false
    /// What the user last approved when the model asked: for one kind of
    /// button ("Send"), the first one clicked after the approval.
    private struct ModelApproval { var summary: String; var at = Date(); var button: String? }
    private var modelApproval: ModelApproval?
    /// Approved, but another app came forward before it was carried out: the
    /// same step in the same app is not asked about again for a short while.
    /// (The whole step, not its short title: another command that begins the
    /// same way, or another "Delete", is another step.)
    private var waitingApproval: (step: String, app: String?, at: Date)?
    /// Sensitive apps the user let Kitte work in, for this task: one yes for
    /// each. Sending, deleting, permissions and commands still ask.
    private var admitted: Set<String> = []
    /// "Allow", "Approve"… was among the controls the brain last saw.
    private var questionShown = false
    /// The window and the switches the brain last saw.
    private var lastWindow: String?
    private var lastSwitches: [CGRect] = []
    private func placed(_ c: RiskContext) -> RiskContext {
        var c = c
        c.admitted = c.frontmostBundleID.map(admitted.contains) ?? false
        c.questionShown = questionShown
        if let id = c.frontmostBundleID, ["com.apple.systempreferences", "com.apple.Settings"].contains(id) { c.securityPane = SafetyPolicy.isSecurityPane(lastWindow) }
        return c
    }
    private func admit(_ c: RiskContext) {
        if policy.mode == .riskyOnly, policy.isSensitive(c), let id = c.frontmostBundleID { admitted.insert(id) }
    }
    private static func entryTitle(_ app: String?) -> String { say("לעבוד ב־\(app ?? "אפליקציה")?", "Work in \(app ?? "the app")?") }
    private static var entryDetail: String { say("אישור אחד לכל המשימה. לפני שליחה, מחיקה או תשלום אשאל שוב.", "One yes for the whole task. I ask again before sending, deleting or paying.") }
    private static func key(_ action: ComputerAction, _ label: String?) -> String { "\(action) · \(label ?? "")" }
    private func approvedAlready(_ step: String, in app: String?) -> Bool {
        defer { waitingApproval = nil }
        guard let w = waitingApproval else { return false }
        return w.step == step && w.app == app && Date().timeIntervalSince(w.at) < 60
    }
    /// A pause that came before the task's first step.
    public var pauseOnStart = false
    private var cardCount = 0
    private var drawingCount = 0
    /// The drawings this brain wrote itself: it knows how their parts were written.
    private var ownDrawings: [String: Int] = [:]
    /// The name of the next drawing that is given none.
    private var nextDrawing: String?
    /// The model put a card on the screen during the current task.
    public private(set) var shownCards = false
    private var pendingInterjections: [String] = []
    /// More of what the user is saying, passed on without stopping the step in progress.
    private var pendingNotes: [String] = []
    /// Results the model has not received yet (after a stop or a network error).
    private var outstanding: [ToolResult] = []
    private var pauseWaiters: [CheckedContinuation<Void, Never>] = []

    // Working along with a talk (`FollowTalk`)

    /// Everything the user says goes to the brain while they say it, and the
    /// brain is ahead of the hands: it writes the next steps while these are done.
    public private(set) var following = false
    private var talk = TalkFeed()
    /// For checks: how many new words go on at once.
    var talkWords: Int?
    /// Steps the brain wrote that the hands have not finished.
    private var inHand: (batch: Batch, worker: Task<Void, Never>, told: Int)?
    /// The screen changed since the brain last saw it, and for how many blocks.
    private var unseen = false, blind = 0
    /// The brain saw how its first block of this talk came out. Until then it
    /// does not write on blindly: its way of drawing may do nothing there.
    private var proven = false

    /// What is being said now, and the sentence once it is over.
    public func hear(_ partial: String) { talk.hear(partial); talkAt = Date() }
    public func heard(_ sentence: String) { talk.end(sentence); talkAt = Date() }
    private var talkAt = Date()
    /// The talk began in the middle of a sentence whose first words were the request.
    public func hear(_ partial: String, after known: String) { talk.goOn(partial, known: known) }

    public func follow(_ on: Bool) {
        guard isRunning, following != on else { return }
        following = on
        talkAt = Date()
        if on, workApp == nil { noteWorkApp() }
        if on { reviewedBeforeEnd = true }
        if !on, !talk.unheard.isEmpty { talkLeft = talk.unheard }
        emit(.following(on))
        if !on { talk = TalkFeed(); proven = false }
    }
    /// Said before the talk ended, and not heard by the brain yet.
    private var talkLeft: String?
    /// What the brain heard of the sentence being said now: the rest of it is
    /// no longer part of a talk that ends here.
    public var heardOfSentence: String { talk.heardNow }
    /// Stop was asked for; the run is on its way out.
    public var isStopping: Bool { stopRequested }
    /// Steps along with a talk that went wrong after the brain had gone on.
    private var talkTrouble: String?
    /// The left button is held by the agent (between left_mouse_down and up).
    private var strokeHeld = false
    private var progressNudges = 0
    /// Work turns in this run, and whether the brain already looked back over
    /// the whole request before ending.
    private var workTurns = 0
    private var reviewedBeforeEnd = false
    /// The final reply held back while the brain looks back over the request.
    private var heldFinal: [String]?
    private var lastInput = ""
    private var sameInputCount = 0
    /// Everything the user said in this task (the request and later words).
    private var userWords: [String] = []
    /// When the latest image went to the model; any input action clears it.
    private var lastScreenContentAt: Date?

    /// A line that says what the model is about to do or is doing ("בודק",
    /// "אני מסתכל על…", "Opening…"), not an answer or a result.
    public nonisolated static func isProgressNote(_ text: String) -> Bool {
        let t = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !t.isEmpty, t.count <= 70, !t.contains("\n") else { return false }
        let lower = t.lowercased()
        if lower.hasSuffix("...") || lower.hasSuffix("…") { return true }
        // Numbers are an answer ("פותח ב-8:00", "בודק 3 קבצים: …").
        if t.contains(where: \.isNumber) { return false }
        let done = ["סיימתי", "נפתח", "נסגר", "נשלח", "בוצע", "הנה", "done", "finished"]
        if done.contains(where: { lower.contains($0) }) { return false }
        let starts = ["אני מסתכל", "אני בודק", "אני מחפש", "אני פותח", "אני עובר", "מסתכל", "בודק", "מחפש", "פותח", "עובר ל", "מנסה", "ממתין", "גולל", "לוחץ", "מקליד", "סוגר",
                      "looking", "checking", "searching", "opening", "let me", "i'll", "i will", "now i"]
        return starts.contains { lower.hasPrefix($0) }
    }
    /// The app Kitte is working in (last opened or clicked into). Keys and
    /// typing go only to it, never to an app the user brought forward.
    private var workApp: (id: String, name: String)?

    /// System parts that are never "the app": the Dock, menus, Spotlight, Kitte.
    static let systemUI: Set<String> = [
        "com.apple.dock", "com.apple.WindowManager", "com.apple.controlcenter", "com.apple.systemuiserver",
        "com.apple.Spotlight", "com.apple.notificationcenterui", "com.apple.screencaptureui", "app.kitenotch.kite",
        "com.apple.loginwindow", "com.apple.SecurityAgent",
    ]

    /// After Kitte opens or clicks into something, the app in front is the one it works in.
    private func noteWorkApp() {
        guard let ctx = delegate?.riskContext(), let id = ctx.frontmostBundleID, !Self.systemUI.contains(id) else { return }
        workApp = (id, ctx.frontmostAppName ?? id)
    }

    public init(session: ModelSession, screen: ScreenProvider, input: InputDriver, delegate: AgentDelegate?, policy: SafetyPolicy, options: AgentOptions = AgentOptions()) {
        self.session = session
        self.screen = screen
        self.input = input
        self.delegate = delegate
        self.policy = policy
        self.options = options
    }

    // MARK: Control

    /// Stops as soon as possible: no further actions run, held keys are released.
    public func stop() {
        stopRequested = true
        input.releaseAll()
        resumePaused()
    }

    /// The user took over the mouse or keyboard: finish nothing else until `resume`.
    public func pause() {
        // (While Kitte waits for the user's hands it is held but not paused:
        // pausing then must last until the user resumes.)
        guard isRunning, !isPaused || yieldedToUser else { return }
        yieldedToUser = false
        isPaused = true
        typedCommand = nil // it may have been cut in the middle
        input.releaseAll()
        emit(.phase(.paused))
    }

    /// The user is using the mouse or keyboard: hold the next action (do not
    /// stop the model's thinking) until `endYield`.
    public func yieldToUser() {
        guard isRunning, !isPaused else { return }
        isPaused = true
        yieldedToUser = true
        typedCommand = nil // the user's hands were on the keyboard
        input.releaseAll()
    }

    /// The user's hands are still again: carry on, starting from a fresh look.
    public func endYield() {
        guard yieldedToUser else { return }
        yieldedToUser = false
        isPaused = false
        resumePaused()
    }

    private var yieldedToUser = false

    public func resume() {
        guard isPaused else { return }
        isPaused = false
        yieldedToUser = false
        resumePaused()
        emit(.phase(.acting))
    }

    /// A correction or extra instruction while the agent works. Delivered at
    /// the next model call; the rest of the current batch is skipped.
    public func interject(_ text: String) {
        beginFollowing(text)
        userWords.append(text)
        wordsGiven = 0; newestSaid = "" // another sentence
        pendingInterjections.append(text)
        selectionMayBeNew = true
    }

    /// The request grew: from the next model call on, another model carries on
    /// with the same conversation.
    public func use(model: String, effort: String) { nextBrain = (model, effort) }
    private var nextBrain: (model: String, effort: String)?

    /// True for a line with no Hebrew at all, of a few Latin words, when
    /// the request was in Hebrew.
    /// A status line to a Hebrew speaker keeps only its Hebrew sentences on
    /// the screen; English ones ("Mail 1 → תמיכה. Adding the task…") go to
    /// the history as thinking.
    public nonisolated static func splitStatus(_ line: String, request: String) -> (shown: String, aside: String) {
        let hebrewLetter: (Character) -> Bool = { $0.unicodeScalars.contains { (0x05D0...0x05EA).contains($0.value) } }
        guard request.contains(where: hebrewLetter) else { return (line, "") }
        // Each sentence: how many Hebrew words, how many Latin ones.
        var parts: [(text: String, he: Int, latin: Int)] = []
        var sentence = ""
        func flush() {
            let t = sentence.trimmingCharacters(in: .whitespaces)
            sentence = ""
            guard !t.isEmpty else { return }
            let words = t.split(whereSeparator: \.isWhitespace)
            let he = words.filter { $0.contains(where: hebrewLetter) }.count
            let latin = words.filter { w in w.contains { $0.isASCII && $0.isLetter } && !w.contains(where: hebrewLetter) }.count
            parts.append((t, he, latin))
        }
        for ch in line {
            sentence.append(ch)
            if ".!?\n".contains(ch) { flush() }
        }
        flush()
        // A half-English sentence goes aside only when a Hebrew one says it.
        let hasHebrew = parts.contains { $0.he > $0.latin }
        var shown: [String] = [], aside: [String] = []
        for p in parts {
            let english = p.latin >= 2 && p.latin > p.he
            let mixed = p.latin > 0 && p.he <= 1 && p.latin >= p.he
            if english || (mixed && hasHebrew) { aside.append(p.text) } else { shown.append(p.text) }
        }
        return (shown.joined(separator: " "), aside.joined(separator: " "))
    }

    /// Extra words from the user (speech still coming in). Delivered at the
    /// next model call, word for word; the current batch keeps running.
    /// `said` is the whole sentence so far: it takes the place of its first
    /// words in what the user asked for.
    public func note(_ text: String, said: String? = nil) {
        beginFollowing(said ?? text)
        pendingNotes.append(text)
        if let said { newestSaid = said }
        if let said, !userWords.isEmpty { userWords[userWords.count - 1] = said }
    }

    /// Asked for in plain words: from the first moment, not a reply later.
    private func beginFollowing(_ text: String) {
        guard isRunning, !following, FollowTalk.asks(text) else { return }
        follow(true)
        pendingRules = true
    }
    private var pendingRules = false, rulesJustGiven = false

    private func resumePaused() {
        let waiters = pauseWaiters
        pauseWaiters = []
        waiters.forEach { $0.resume() }
    }

    private func waitWhilePaused() async {
        while isPaused && !stopRequested {
            await withCheckedContinuation { pauseWaiters.append($0) }
        }
    }

    /// The brain waits because the request is not clear yet. It is asked again
    /// when there is something new to begin with, neither after a fixed time
    /// with the same words, nor long after the user has finished. Nil: this
    /// wait is not for words.
    private func restOfWords() async throws -> String? {
        guard spokenStart, !didSomething else { return nil }
        let began = Date()
        wantsWords = true
        defer { wantsWords = false }
        while !stopRequested, Date().timeIntervalSince(began) < 8 {
            if !pendingInterjections.isEmpty { return "OK" }
            if spokenEnd { spokenStart = false; return Self.wordsOverText }
            // (Something to begin with, or a breath after it.)
            if !pendingNotes.isEmpty, FirstStep.ready(newestSaid, next: nil, given: wordsGiven) || FirstStep.clarity(newestSaid) != .opening && delegate?.userIsAddingWords() != true { return "OK" }
            // (Listening ended without a word of it.)
            if delegate?.userIsSpeaking() != true, Date().timeIntervalSince(began) > 1 { spokenStart = false; return pendingNotes.isEmpty ? Self.wordsOverText : "OK" }
            try await Task.sleep(nanoseconds: 40_000_000)
        }
        try checkStop()
        return "OK"
    }
    /// A step is done and the sentence goes on: the next question waits for
    /// what can be done next, a moment at most. Asked in the middle of the
    /// words, the brain could only answer "wait", and a whole round would go by.
    private func moreToGoOn() async {
        guard Pace.quick, spokenStart, !spokenEnd, didSomething, !following, pendingInterjections.isEmpty else { return }
        wantsWords = true
        defer { wantsWords = false }
        let began = Date()
        while !stopRequested, !Task.isCancelled, !spokenEnd, pendingInterjections.isEmpty, Date().timeIntervalSince(began) < 1.8 {
            let adding = delegate?.userIsAddingWords() == true
            if !pendingNotes.isEmpty, !adding || FirstStep.ready(newestSaid, next: nil, given: wordsGiven) { return }
            if pendingNotes.isEmpty, !adding, Date().timeIntervalSince(began) > 0.1 { return }
            try? await Task.sleep(nanoseconds: 40_000_000)
        }
    }

    static let wordsOverText = "OK. The user has finished speaking: what they said so far is the whole request. Carry it out now."

    /// The task began on the first words of a sentence, and the brain has done
    /// nothing on the screen yet.
    private var spokenStart = false, didSomething = false
    /// An empty reply was sent back once in this run.
    private var askedAgain = false
    /// The words that were last met with silence, and when.
    private var silence: (at: Date, words: String)?
    /// The request came with Kitte's name, or was typed to it.
    public var called = false
    /// The sentence that began this run was over before the run was under way.
    public var beganAfterItsEnd = false
    /// The sentence ended, and the brain has all of it.
    private var spokenEnd = false
    /// Nothing is done until more is said.
    public private(set) var wantsWords = false
    public func finishedSpeaking() { spokenEnd = true }

    private func checkStop() throws {
        if stopRequested || Task.isCancelled { throw StopRequested() }
    }

    private func emit(_ e: AgentEvent) { delegate?.agentEvent(e) }

    // MARK: Run

    /// `said`: the user's own words, when Kitte's notes come with them.
    public func run(_ userMessage: String, said: String? = nil) async -> AgentOutcome {
        guard !isRunning else { interject(userMessage); return .failed("already running") }
        isRunning = true
        defer {
            isRunning = false
            input.releaseAll()
            emit(.phase(.idle))
        }
        let outcome = await work(userMessage, said: said ?? userMessage)
        // The hands let go before it is said to be over.
        await inHand?.worker.value
        inHand = nil
        follow(false)
        return outcome
    }

    private func work(_ userMessage: String, said: String) async -> AgentOutcome {
        userWords = [userMessage]
        toldSelection = nil; selectionMayBeNew = false; endWith = nil; handedOver = false; endedWithStep = false
        let extra = attachments
        attachments = []
        putOff = nil; wordsGiven = 0; newestSaid = ""
        spokenStart = SpeechIntent.isEarlyTask(userMessage); spokenEnd = beganAfterItsEnd; beganAfterItsEnd = false; didSomething = false
        workTurns = 0; reviewedBeforeEnd = false; heldFinal = nil
        lastInput = ""; sameInputCount = 0
        askedAgain = false; following = false; pendingRules = false; rulesJustGiven = false; talk = TalkFeed(); if let talkWords { talk.enough = talkWords }; inHand = nil; unseen = false; blind = 0; proven = false; talkLeft = nil; talkTrouble = nil
        stopRequested = false
        isPaused = pauseOnStart
        pauseOnStart = false
        yieldedToUser = false
        shownCards = false
        modelApproval = nil
        waitingApproval = nil
        admitted = []; questionShown = false
        typedCommand = nil
        missedTyping = 0
        beginFollowing(said)
        do {
            // Screens come and go between requests: the list is read anew.
            _ = try await refreshDisplays()
            guard !displays.isEmpty else { return .failed(say("לא נמצא מסך לצילום", "No display to capture")) }
            // The picture and the list of controls are read side by side.
            async let controls = readControls()
            async let selected = readSelection()
            let shot = try await captureActive()
            displayNote = nil // the task message describes the display as it is now
            let snap = await controls
            let list = elementsText(snap), marked = selectionText(await selected)
            var next = TurnInput(
                toolResults: outstanding,
                userText: [SystemPrompt.taskMessage(userMessage, geometry: geometry!)] + [list, marked, policy.mode == .open ? SystemPrompt.openMode : nil].compactMap { $0 },
                images: extra + [shot]
            )
            var steps = 0
            while steps < options.maxSteps {
                // (A talk goes on as long as it goes on.)
                if !following { steps += 1 }
                try checkStop()
                emit(.phase(.thinking))
                await moreToGoOn()
                try checkStop()
                next.userText += drainInterjections()
                if let words = talkLeft { talkLeft = nil; next.userText.append(FollowTalk.left(words)) }
                if pendingRules, following { pendingRules = false; rulesJustGiven = true; next.userText.append("[Kitte]: " + FollowTalk.how) }
                if let marked = await newSelection() { next.userText.append(marked) }
                outstanding = next.toolResults
                if let b = nextBrain { nextBrain = nil; session.use(model: b.model, effort: b.effort) }
                let (turn, done) = try await think(next, request: userMessage)
                outstanding = done ?? []
                if let u = turn.usage {
                    totalUsage.inputTokens += u.inputTokens
                    totalUsage.outputTokens += u.outputTokens
                    totalUsage.cacheReadTokens += u.cacheReadTokens
                    emit(.usage(totalUsage))
                }
                turn.thinking.forEach { emit(.thinking($0)) }
                // "Wait" holds everything, the answer too, until "go on" or stop.
                if isPaused {
                    await waitWhilePaused()
                    try checkStop()
                }
                // A status line in English to a user who speaks Hebrew goes
                // to the history as thinking, not onto the screen.
                // A reply with no action may be the final one: shown once it is
                // known to be (not before the look-back, which could show it twice).
                var finalText: [String] = []
                func flushFinal() { finalText.forEach { emit(.assistantText($0)) }; finalText = [] }
                for t in turn.text {
                    guard !turn.toolCalls.isEmpty else { finalText.append(t); continue }
                    if done == nil { showStep(t, request: userMessage) }
                }
                try checkStop()

                if case .refusal(let category) = turn.stopReason {
                    return .failed(ProviderError.refused(category).localizedDescription)
                }
                if following {
                    finalText.removeAll { ["", "-", "—", "–", "…"].contains($0.trimmingCharacters(in: .whitespacesAndNewlines)) }
                    flushFinal()
                    // (A brain that does not say its steps as it writes them.)
                    if done == nil, !turn.toolCalls.isEmpty { next = TurnInput(toolResults: await execute(turn.toolCalls)); outstanding = next.toolResults; continue }
                    workTurns += turn.toolCalls.isEmpty ? 0 : 1
                    next = try await nextOfTalk(TurnInput(toolResults: done ?? []))
                    continue
                }
                if turn.toolCalls.isEmpty {
                    if turn.stopReason == .pauseTurn {
                        flushFinal()
                        next = TurnInput()
                        continue
                    }
                    // The user is still talking (the task started on the first
                    // words): wait for the rest instead of ending here.
                    var waited = 0.0
                    while delegate?.userIsSpeaking() == true, waited < 6, !stopRequested {
                        try await Task.sleep(nanoseconds: 200_000_000)
                        waited += 0.2
                    }
                    if waited > 0 { try await Task.sleep(nanoseconds: 300_000_000) }
                    try checkStop()
                    let corrections = drainInterjections()
                    if !corrections.isEmpty {
                        flushFinal()
                        let shot = try await captureActive()
                        next = TurnInput(userText: corrections + [takeDisplayNote(), await elementsText(), await newSelection()].compactMap { $0 }, images: [shot])
                        continue
                    }
                    // "@x1,y1,x2,y2" first: where on the screen the answer is
                    // (a zoom without the extra turn).
                    // "אני מסתכל על סרגל הלשוניות." and no action: the model
                    // stopped mid-way. Tell it once to go on.
                    if progressNudges < 2, Self.isProgressNote(turn.text.joined(separator: " ")) {
                        progressNudges += 1
                        flushFinal()
                        next = TurnInput(userText: ["[Kitte]: You wrote what you are doing but sent no action, so nothing happened and the task is not done. Carry on now with the actions (in this same reply), or, if it really is finished, give the final reply."], images: [])
                        continue
                    }
                    // Before ending a real piece of work (several steps, or words
                    // the user added while it worked), the brain looks back once
                    // over everything asked: its own judgment, not a rule.
                    let endText = turn.text.joined(separator: " ").trimmingCharacters(in: .whitespacesAndNewlines)
                    // "-" in the middle of the work ("not for me": words said to
                    // someone else, or the user went to another app) does not
                    // end the work that came before it.
                    let silent = ["", "-", "—", "–", "…"].contains(endText)
                    let asked = userWords.map { "- \($0.prefix(1500))" }.joined(separator: "\n")
                    // Nothing done and nothing said to somebody who called Kitte
                    // by its name, or who says it again after a silence: asked
                    // once more. (Other words may well have been for someone else.)
                    if silent, workTurns == 0, !handedOver {
                        let again = silence.map { Date().timeIntervalSince($0.at) < 60 && SpeechIntent.isAgain(said, $0.words) } ?? false
                        silence = (Date(), said)
                        guard called || again, !askedAgain else { flushFinal(); return .completed("") }
                        askedAgain = true
                        next = TurnInput(userText: ["[Kitte]: You did nothing and said nothing. The user's words:\n\(asked)\n\(called ? "This was meant for you: they called you for it, or wrote it to you." : "They said it before too, and you were silent then as well.") Do what they ask now, or answer in one short sentence (also when you are not sure what they meant: then ask). Only if it was plainly said to someone else, or dictated for another app, reply \"-\" again."])
                        continue
                    }
                    if silent, !handedOver, !reviewedBeforeEnd, workTurns > 0 {
                        reviewedBeforeEnd = true
                        next = TurnInput(userText: ["[Kitte]: You replied that there is nothing for you, in the middle of a task. The user's words in this run:\n\(asked)\nWords that were not for you, or the user working in another app meanwhile, do not end the task: leave them and carry on with what is left (open the app you worked in again if it is not in front). If everything asked of you is done, or none of it was for you, reply only \"-\"."], images: [])
                        continue
                    }
                    if !reviewedBeforeEnd, !silent, workTurns >= 4 || userWords.count > 1 && workTurns > 0 {
                        reviewedBeforeEnd = true
                        heldFinal = turn.text
                        next = TurnInput(userText: ["[Kitte]: Before you end, look back at everything the user asked in this run:\n\(asked)\nGo over it part by part: is each one done, on the screen, for every item, including what they added while you worked? If anything is left, carry on with it now (actions in this reply); a way that did not work (a search, a menu) is a reason to try another way, not to end. If it is all done, reply only \"=\" (your final reply above stands)."], images: [])
                        continue
                    }
                    // "=" (or nothing) after the look-back: the held reply stands.
                    var texts = turn.text
                    if let held = heldFinal {
                        let t = texts.joined().trimmingCharacters(in: .whitespacesAndNewlines)
                        if ["", "=", "-", "—", "–", "…"].contains(t) { texts = held }
                        heldFinal = nil
                    }
                    finalText = texts
                    flushFinal()
                    let (region, raw) = Self.splitAnchor(texts.joined(separator: "\n"))
                    // "-": nothing for Kitte (talk to someone else in the room).
                    let reply = ["-", "—", "–", "…"].contains(raw.trimmingCharacters(in: .whitespacesAndNewlines)) ? "" : raw
                    if let region, let geo = geometry { emit(.focusRegion(geo.globalRect(fromScreenshotRegion: region))) }
                    return .completed(reply)
                }
                emit(.phase(.acting))
                workTurns += 1
                let results: [ToolResult]
                if let done { results = done } else { results = await execute(turn.toolCalls) }
                if let words = endWith {
                    endWith = nil
                    if mayEnd(results) {
                        outstanding = results
                        endedWithStep = true
                        if !words.isEmpty { emit(.assistantText(words)) }
                        return .completed(words)
                    }
                }
                next = TurnInput(toolResults: results)
                if stopRequested {
                    outstanding = results
                    return .stopped
                }
            }
            return .stepLimit
        } catch is StopRequested {
            return .stopped
        } catch is CancellationError {
            return .stopped
        } catch let e as URLError where e.code == .cancelled {
            return .stopped
        } catch {
            return stopRequested ? .stopped : .failed(error.localizedDescription)
        }
    }

    /// Waits for the next words of the talk. When none come and the hands are
    /// done, the brain looks once at how it came out.
    private func nextOfTalk(_ input: TurnInput) async throws -> TurnInput {
        var next = input
        // It just began: what was asked, and said until now, comes first.
        if rulesJustGiven { rulesJustGiven = false; return next }
        var still = Date(), nextGlance = Date.distantPast
        let working = inHand
        while true {
            try checkStop()
            let finished = working?.batch.isDone != false
            if !finished { still = Date() }
            // Every few blocks the brain has to see what it drew.
            let mayGo = finished || blind < (proven ? Self.blindBlocks : 1)
            if finished, Date().timeIntervalSince(talkAt) > FollowTalk.longSilence {
                follow(false)
                next.userText.append(FollowTalk.silent)
                break
            }
            // Something written to it, or said to it alone: the steps in hand
            // were from before that. They end here, and then it hears it.
            if !finished, !pendingInterjections.isEmpty {
                if working?.batch.halt == nil { working?.batch.halt = Self.correctionText }
                try await Task.sleep(nanoseconds: 40_000_000)
                continue
            }
            // It is time to look, and the hands are still at it: the words do not
            // wait for them. A picture of the work as it stands goes along.
            // (The picture first: when there is none the words stay for later.)
            if !mayGo, Pace.quick, Date() >= nextGlance, talk.ready() != nil {
                guard let shot = await glance(), let words = talk.take() else { nextGlance = Date().addingTimeInterval(0.4); continue }
                next.userText.append(FollowTalk.glance)
                next.userText.append(FollowTalk.heard(words, in: elsewhere))
                next.images.append(shot)
                blind = Self.blindBlocks - 1 // (the block in hand is not all in it)
                proven = true
                break
            }
            if mayGo {
                if !pendingNotes.isEmpty || !pendingInterjections.isEmpty { break }
                if let words = talk.take(idle: finished) { next.userText.append(FollowTalk.heard(words, in: elsewhere)); break }
            }
            // The brain asked to look, or something went differently.
            if finished, next.toolResults.contains(where: \.isError) || working?.batch.halt != nil || Self.hasPicture(next.toolResults) { break }
            // (Not while they are talking: the look comes with the next words, and
            // they do not wait for an answer about it.)
            if finished, unseen, Date().timeIntervalSince(still) > 0.7, Date().timeIntervalSince(talkAt) > 1 {
                next.userText.append(FollowTalk.quiet)
                break
            }
            try await Task.sleep(nanoseconds: 40_000_000)
        }
        if let t = talkTrouble { talkTrouble = nil; next.userText.insert("[Kitte]: Of the steps before, not done: " + t, at: 0) }
        if working?.batch.isDone != false {
            if let batch = working?.batch {
                let late = batch.results.dropFirst(working?.told ?? 0)
                let wrong = late.filter(\.isError).prefix(2).map { r in r.content.compactMap { if case .text(let t) = $0 { t } else { nil } }.joined(separator: " ") }
                if !late.isEmpty { next.userText.insert("[Kitte]: The steps that were in hand: " + (wrong.isEmpty ? "done." : "\(late.count - late.filter(\.isError).count) done, then: " + wrong.joined(separator: " / ")), at: 0) }
            }
            inHand = nil
            if unseen {
                let shot = try await captureActive()
                next.images.append(shot)
                if let list = await elementsText() { next.userText.append(list) }
                unseen = false
                blind = 0
                proven = true
            }
        }
        return next
    }
    /// The screen in the middle of the hands' work. It does not count as a look
    /// for the steps in hand: those are still checked against the one before.
    private func glance() async -> ImagePayload? {
        guard let geo = geometry, displays.indices.contains(activeIndex), displays[activeIndex].frame == geo.display.frame,
              let shot = try? await screen.capture(display: displays[activeIndex], limits: options.limits, marks: []),
              shot.width == geo.imageWidth, shot.height == geo.imageHeight else { return nil }
        return shot
    }
    /// The app the user went to, away from the one the work is in.
    private var elsewhere: String? {
        guard let work = workApp, let now = delegate?.riskContext(), let id = now.frontmostBundleID, id != work.id, !Self.systemUI.contains(id) else { return nil }
        return now.frontmostAppName ?? id
    }

    /// How many blocks may be written without a look at the screen.
    static let blindBlocks = 2

    private func drainInterjections() -> [String] {
        defer { pendingInterjections = []; pendingNotes = [] }
        if !pendingNotes.isEmpty { wordsGiven = SpeechIntent.words(newestSaid).count }
        // Only the newest note matters: each one repeats everything said so far.
        return pendingNotes.suffix(1) + pendingInterjections.map { "[The user, while you were working]: \($0)" }
    }

    // MARK: Batch execution

    /// One reply's calls being carried out, in order.
    @MainActor final class Batch {
        var results: [ToolResult] = []
        var halt: String?
        var changedScreen = false
        var endedWithImage = false
        /// Nothing more of it will run.
        var isDone = false
    }

    func execute(_ calls: [ToolCall]) async -> [ToolResult] {
        let batch = Batch()
        for call in calls { await step(call, in: batch) }
        return await finish(batch)
    }

    /// The words that go with a step: Hebrew on the screen, English notes aside.
    private func showStep(_ text: String, request: String) {
        let (shown, aside) = Self.splitStatus(text, request: request)
        if !aside.isEmpty { emit(.thinking(aside)) }
        if !shown.isEmpty { emit(.assistantText(shown)) }
    }

    /// The calls of the reply being carried out, as they are written, and the
    /// one the hands are done with while the screen settles after it.
    private var written: [ToolCall] = [], settling: String?

    /// The cursor sets out for the next place, over a wait in between.
    private func headOn() {
        guard Pace.headsOn, Pace.quick, !following, !strokeHeld, let id = settling, let i = written.firstIndex(where: { $0.id == id }),
              !stopRequested, !isPaused, pendingInterjections.isEmpty, pendingNotes.isEmpty, let geo = geometry else { return }
        for next in written.dropFirst(i + 1).prefix(2) {
            guard next.isComputerAction, let action = try? ComputerAction.parse(name: next.name, input: next.input) else { return }
            switch action {
            case .wait: continue
            case .click(_, _, let at?, _), .drag(let at, _, _), .scroll(_, _, let at?, _):
                guard geo.contains(screenshotPoint: at) else { return }
                settling = nil
                delegate?.headOn(to: geo.landing(at))
            default: break
            }
            return
        }
    }

    /// One model call. When the model can say its actions as it writes them,
    /// they are carried out meanwhile, one after the other through the same
    /// checks (stop, pause, corrections, approvals), and the results come
    /// back with the turn; nil results: nothing was started.
    private func think(_ input: TurnInput, request: String) async throws -> (ModelTurn, [ToolResult]?) {
        guard let session = session as? EarlyModelSession else { return (try await session.send(input), nil) }
        let batch = Batch()
        let (parts, pipe) = AsyncStream<EarlyPart>.makeStream()
        var started: [ToolCall] = []
        written = []
        settling = nil
        // Along with a talk the hands may still be at the steps before these.
        var before = inHand
        let worker = Task { [weak self] in
            defer { batch.isDone = true }
            for await part in parts {
                guard let self else { return }
                if let b = before {
                    before = nil
                    await b.worker.value
                    if let halt = b.batch.halt { batch.halt = "Not executed: a step before it went differently (\(halt)) Look first." }
                }
                switch part {
                case .words(let t):
                    await self.waitWhilePaused()
                    if !self.stopRequested { self.showStep(t, request: request) }
                case .call(let call):
                    // Held while it was thinking: go on from there, as before.
                    if batch.results.isEmpty { await self.waitWhilePaused() }
                    if !self.stopRequested, batch.halt == nil { self.emit(.phase(.acting)) }
                    await self.step(call, in: batch)
                case .trouble: break // (told at once, below)
                case .drawing(let call):
                    guard batch.halt == nil, !self.stopRequested, !self.isPaused else { continue }
                    self.emit(.phase(.acting))
                    self.drawSoFar(call)
                }
            }
        }
        /// Every call gets a result, also those a stop left in the pipe.
        func settle(_ calls: [ToolCall]) async -> [ToolResult] {
            pipe.finish()
            await worker.value
            let answered = Set(batch.results.map(\.toolUseID))
            for call in calls where !answered.contains(call.id) {
                batch.results.append(.text(call, batch.halt ?? Self.stoppedText, isError: true))
            }
            return await finish(batch)
        }
        do {
            let turn = try await withTaskCancellationHandler {
                try await session.send(input) { part in
                    if case .trouble(let trouble) = part { self.emit(.brainTrouble(trouble)); return }
                    if case .call(let call) = part { started.append(call); self.written.append(call); self.headOn() }
                    pipe.yield(part)
                }
            } onCancel: { worker.cancel() }
            guard !started.isEmpty else {
                pipe.finish()
                await worker.value
                return (turn, nil)
            }
            for call in turn.toolCalls.dropFirst(started.count) { pipe.yield(.call(call)) }
            if following {
                pipe.finish()
                // Only what the hands do in the app may go on without a look.
                if !turn.toolCalls.allSatisfy(Self.handsOnly) { await worker.value }
                await inHand?.worker.value // never more than one block ahead
                if let old = inHand {
                    let wrong = old.batch.results.dropFirst(old.told).filter(\.isError).prefix(2).map { r in r.content.compactMap { if case .text(let t) = $0 { t } else { nil } }.joined(separator: " ") }
                    if !wrong.isEmpty { talkTrouble = wrong.joined(separator: " / ") }
                }
                let done = batch.results
                inHand = (batch, worker, done.count)
                blind += 1
                unseen = true
                if done.count == turn.toolCalls.count, Self.hasPicture(done) { unseen = false; blind = 0 }
                return (turn, done + turn.toolCalls.dropFirst(done.count).map { .text($0, FollowTalk.inHand) })
            }
            inHand = nil
            return (turn, await settle(turn.toolCalls))
        } catch {
            // The brain broke off: nothing more of this reply runs, and what
            // did run is told to it when the conversation goes on.
            batch.halt = batch.halt ?? "Not executed: your reply broke off before it was complete."
            let results = await settle(started)
            if !started.isEmpty { outstanding += results }
            throw error
        }
    }

    private static func hasPicture(_ results: [ToolResult]) -> Bool {
        results.last?.content.showScreen == true
    }

    /// Clicks, drags, keys and typing: their outcome is known without looking.
    private static func handsOnly(_ call: ToolCall) -> Bool {
        if call.name == KitteTools.followTalk { return true }
        guard call.isComputerAction, let action = try? ComputerAction.parse(name: call.name, input: call.input) else { return false }
        return action.isInput
    }

    /// A step that is hard to take back if the user's next words change the
    /// request. Looking, waiting, scrolling and opening an app are not.
    private func changesThings(_ call: ToolCall) -> Bool {
        if call.isComputerAction {
            guard let action = try? ComputerAction.parse(name: call.name, input: call.input) else { return false }
            switch action {
            case .mouseMove, .scroll: return false
            default: return action.isInput
            }
        }
        // Opening a site is like opening an app; an address with a query may
        // be made of the words said so far.
        if call.name == KitteTools.openURL {
            guard let text = call.input["url"]?.stringValue, let url = URL(string: text.contains("://") ? text : "https://" + text) else { return true }
            // ("mailto:dana@…" has no "://" and is no site.)
            return !["http", "https"].contains(url.scheme?.lowercased() ?? "") || url.query != nil || url.user != nil
        }
        return [KitteTools.press, KitteTools.pen, KitteTools.replaceSelection, KitteTools.watchMe, KitteTools.chooseMenu, KitteTools.quitApp, KitteTools.microphoneVolume, KitteTools.requestConfirmation].contains(call.name)
    }

    /// The step put off because the user said more. Chosen again by the brain,
    /// which has those words by then, it is not put off a second time, unless
    /// what was said since may turn it around ("לא, את השני").
    private var putOff: ToolCall?
    /// How many words of the sentence being said the brain has.
    private var wordsGiven = 0
    private var newestSaid = ""

    /// What was said since the brain last heard may change what it chose.
    private var turnedAround: Bool {
        VoiceCommands.mayTurn(SpeechIntent.words(newestSaid).dropFirst(wordsGiven).joined(separator: " "))
    }

    /// Seen at once and easily put right: not worth waiting for the end of the sentence.
    private func light(_ call: ToolCall) -> Bool {
        guard call.isComputerAction, let action = try? ComputerAction.parse(name: call.name, input: call.input) else { return false }
        switch action {
        case .click, .drag, .leftMouseDown, .leftMouseUp: return true
        case .key(let combo, _, _): return combo.modifiers.isEmpty && ["escape", "tab", "left", "right", "up", "down"].contains(combo.canonicalName?.lowercased() ?? "")
        default: return false
        }
    }

    private func stillFits(_ call: ToolCall) -> Bool {
        guard let old = putOff, old.name == call.name, ["left_click", "double_click", KitteTools.press, KitteTools.openURL].contains(call.name) else { return false }
        let since = SpeechIntent.words(newestSaid).dropFirst(wordsGiven).joined(separator: " ")
        guard !VoiceCommands.mayTurn(since) else { return false }
        if old.input == call.input { return true }
        guard let a = old.input["coordinate"]?.arrayValue?.compactMap(\.doubleValue), let b = call.input["coordinate"]?.arrayValue?.compactMap(\.doubleValue),
              a.count == 2, b.count == 2 else { return false }
        return abs(a[0] - b[0]) <= 12 && abs(a[1] - b[1]) <= 12
    }

    /// Carries out one call of the batch, or answers why not.
    private func step(_ call: ToolCall, in batch: Batch) async {
        if let halt = batch.halt {
            batch.results.append(.text(call, halt, isError: true))
            return
        }
        // The reply was written before the user's last words, and those may
        // change it ("תעביר את זה… לא, תשאיר"): let them finish the sentence.
        // A click or a drag goes on meanwhile, unless they are turning it around.
        if !following, light(call) {
            if !pendingNotes.isEmpty, pendingInterjections.isEmpty, !stopRequested, turnedAround, !stillFits(call) {
                putOff = call
                batch.halt = Self.moreSaidText
                batch.results.append(.text(call, Self.moreSaidText, isError: true))
                return
            }
        } else if !following, changesThings(call), !stillFits(call) {
            var waited = 0.0
            while pendingNotes.isEmpty, pendingInterjections.isEmpty, waited < 4, !stopRequested, !Task.isCancelled,
                  delegate?.userIsAddingWords() == true {
                try? await Task.sleep(nanoseconds: 50_000_000)
                waited += 0.05
            }
            if !pendingNotes.isEmpty, pendingInterjections.isEmpty, !stopRequested {
                putOff = call
                batch.halt = Self.moreSaidText
                batch.results.append(.text(call, Self.moreSaidText, isError: true))
                return
            }
        }
        if stopRequested || Task.isCancelled {
            batch.halt = Self.stoppedText
            batch.results.append(.text(call, Self.stoppedText, isError: true))
            return
        }
        if isPaused { return await hold(call, in: batch) }
        if !pendingInterjections.isEmpty {
            batch.halt = Self.correctionText
            batch.results.append(.text(call, Self.correctionText, isError: true))
            return
        }
        do {
            putOff = nil
            if !["wait", "screenshot", "zoom", "cursor_position", KitteTools.notes].contains(call.name) { didSomething = true }
            let (result, wasInput) = try await executeOne(call)
            batch.results.append(result)
            if wasInput { batch.changedScreen = true }
            // The app did not come to the front: what follows in this batch
            // (keys, typing) would land in another app.
            if result.isError, call.name == KitteTools.openApp {
                batch.halt = "Not executed: the app you opened is not in front (see above). Look first."
                batch.changedScreen = true
            }
            // (A correction shows the drawing: what was seen before it still stands.)
            if call.name != KitteTools.changeDrawing { batch.endedWithImage = result.content.showScreen }
        } catch is HeldByUser {
            await hold(call, in: batch)
        } catch is StopRequested {
            batch.halt = Self.stoppedText
            batch.results.append(.text(call, Self.stoppedText, isError: true))
        } catch is CancellationError {
            batch.halt = Self.stoppedText
            batch.results.append(.text(call, Self.stoppedText, isError: true))
        } catch let e as ActionRefused {
            batch.results.append(.text(call, e.message, isError: true))
            batch.halt = Self.deniedHaltText
        } catch {
            batch.results.append(.text(call, "Error: \(error.localizedDescription)", isError: true))
            batch.halt = Self.haltText
            // Something is not as foreseen: the brain gets to see what.
            if [KitteTools.press, KitteTools.expect, KitteTools.pen].contains(call.name) { batch.changedScreen = true; batch.endedWithImage = false }
        }
    }

    /// The user paused or took the mouse before this step was done: wait, then
    /// show the model what they did in the meantime.
    private func hold(_ call: ToolCall, in batch: Batch) async {
        let byUser = yieldedToUser
        await waitWhilePaused()
        let halt = stopRequested ? Self.stoppedText : (byUser ? Self.userWorkedText : Self.takeoverText)
        batch.halt = halt
        batch.results.append(.text(call, halt, isError: true))
        batch.changedScreen = true
    }
    private struct HeldByUser: Error {}

    /// The results, with a fresh look when the batch changed the screen.
    private func finish(_ batch: Batch) async -> [ToolResult] {
        // Nothing left to decide: no need to look again.
        if endWith != nil, mayEnd(batch.results) { return batch.results }
        if options.autoScreenshotAfterBatch, batch.changedScreen, !batch.endedWithImage, !stopRequested, !batch.results.isEmpty,
           let content = try? await screenContent() {
            batch.results[batch.results.count - 1].content.append(contentsOf: content)
        }
        return batch.results
    }

    /// The strokes of a drawing the brain is still writing.
    private func drawSoFar(_ call: ToolCall) {
        // (One that is there stays until it is known what changes in it.)
        if standing(call.input["id"]?.stringValue) != nil { return }
        guard let geo = geometry,
              let card = try? ScreenCard.drawing(call.input, geometry: geo, defaultID: newDrawingID(), complete: false) else { return }
        delegate?.showCard(card)
        shownCards = true
    }

    /// The drawing with this name, if it is on the screen now.
    private func standing(_ id: String?) -> ScreenCard? {
        guard let id, delegate?.screenCards().contains(where: { $0.id == id }) == true else { return nil }
        return delegate?.drawnCard(id: id)
    }

    /// Never the name of a drawing from an earlier conversation.
    private func newDrawingID() -> String {
        if let nextDrawing { return nextDrawing }
        var n = drawingCount + 1
        while delegate?.drawnCard(id: "drawing-\(n)") != nil { n += 1 }
        nextDrawing = "drawing-\(n)"
        return "drawing-\(n)"
    }

    /// Runs one call. Returns the result and whether it changed the screen.
    func executeOne(_ call: ToolCall) async throws -> (ToolResult, Bool) {
        if call.isComputerAction {
            let action: ComputerAction
            do {
                action = try ComputerAction.parse(name: call.name, input: call.input)
            } catch {
                throw ActionFailed(message: error.localizedDescription)
            }
            if action.isInput { lastScreenContentAt = nil }
            let result = try await perform(action, call: call)
            return (result, action.isInput)
        }
        if call.name == KitteTools.press {
            let result = try await press(call)
            return (result, true)
        }
        if call.name == KitteTools.expect { return (try await expect(call), false) }
        if call.name == KitteTools.pen { return (try await pen(call), true) }
        if call.name == KitteTools.replaceSelection { return (try await replaceSelection(call), true) }
        typedCommand = nil // a menu, another app: no longer the plain command
        let result = try await runCustomTool(call)
        if call.name == KitteTools.openApp || call.name == KitteTools.openURL { noteWorkApp() }
        return (result, false)
    }

    // MARK: Drawing with the mouse

    private var copiedShape: ShapeCopy?

    private func region(_ call: ToolCall, _ geo: ScreenshotGeometry) throws -> CGRect {
        let n = (call.input["region"]?.arrayValue ?? []).compactMap(\.doubleValue)
        guard n.count == 4 else { throw ActionFailed(message: "region = [x0, y0, x1, y1] in the latest screenshot.") }
        let r = CGRect(x: min(n[0], n[2]), y: min(n[1], n[3]), width: abs(n[2] - n[0]), height: abs(n[3] - n[1]))
        guard r.width >= 8, r.height >= 8 else { throw ActionFailed(message: "The region is too small.") }
        guard geo.contains(screenshotPoint: CGPoint(x: r.minX, y: r.minY)), geo.contains(screenshotPoint: CGPoint(x: r.maxX - 1, y: r.maxY - 1)) else {
            throw ActionFailed(message: "The region is outside the screenshot (\(geo.imageWidth)x\(geo.imageHeight)).")
        }
        return r
    }

    private func pen(_ call: ToolCall) async throws -> ToolResult {
        guard let geo = geometry else { throw ActionRefused(message: "Take a screenshot first.") }
        let room = geo.globalRect(fromScreenshotRegion: try region(call, geo))
        let brush = call.input["brush"]?.doubleValue.map { max(1.5, $0 * room.width / max(1, (try? region(call, geo).width) ?? room.width)) }
        var lines: [[CGPoint]]
        if call.input["copied"]?.boolValue == true {
            guard let copiedShape else { throw ActionFailed(message: "Nothing was copied yet: use copy_shape on a picture first.") }
            lines = copiedShape.lines(in: room, brush: brush)
        } else {
            guard let svg = call.input["svg"]?.stringValue, let drawing = MousePen.read(svg) else { throw ActionFailed(message: "Give svg with a viewBox, or copied: true.") }
            lines = MousePen.lines(drawing, in: room, brush: brush)
        }
        guard !lines.isEmpty else { throw ActionFailed(message: "There are no lines in it.") }
        // The far edge of this display is the first point of the one beside it.
        let edge = geo.display.frame
        lines = lines.map { $0.map { CGPoint(x: min($0.x, edge.maxX - 0.5), y: min($0.y, edge.maxY - 0.5)) } }
        let from = max(1, call.input["from"]?.intValue ?? 1) - 1
        guard from < lines.count, let first = lines[from].first else { throw ActionFailed(message: "It has only \(lines.count) lines, and they are drawn.") }
        // A line that begins and ends on one button is a click on it: when it sends,
        // pays or deletes that is not drawing, and the click has its own approval.
        func onButton(_ line: [CGPoint], _ under: RiskContext?) -> String? {
            guard policy.mode != .open, let under, let label = under.targetLabel, policy.labelReason(label, in: placed(under)) != nil else { return nil }
            return delegate?.riskContext(at: line[line.count - 1]).targetLabel == label ? label : nil
        }
        let ground = delegate?.riskContext(at: first)
        if let button = onButton(lines[from], ground) {
            throw ActionFailed(message: "Nothing was drawn: \"\(button)\" is there, not the canvas. Give the region of the canvas; to press that button, click it.")
        }
        // The first line begins through every check a press of the button has
        // (the app in front, what covers the place, approvals).
        let began = try await perform(.leftMouseDown(geo.toScreenshot(first)), call: call)
        if began.isError { return began }
        let canvas = delegate?.windowOwners().first { $0.frame.contains(first) }
        var done = from
        func off(_ why: String) -> ActionFailed {
            ActionFailed(message: "\(why) \(done) of \(lines.count) lines are drawn. Look at what is there and go on from it.")
        }
        defer { if strokeHeld { input.releaseAll(); strokeHeld = false } }
        // What the user says meanwhile comes first: a drawing can take a while.
        func heard() -> ToolResult {
            .text(call, "The user said something, so the mouse stopped: \(done) of \(lines.count) lines are drawn. If the drawing goes on as it was, call pen again with the same values and from: \(done + 1).")
        }
        for (i, line) in lines.enumerated().dropFirst(from) {
            try checkStop()
            let lineBegan = Date()
            if i > from {
                if !pendingInterjections.isEmpty { return heard() }
                if isPaused { throw off("The user took over.") }
                if let canvas {
                    guard let there = delegate?.windowOwners().first(where: { $0.frame.contains(line[0]) }) else { throw off("The next line would be outside the window.") }
                    if there.bundleID != canvas.bundleID || there.frame != canvas.frame { throw off("A window of \(there.name) is over the place now.") }
                }
                // (Also what is no ordinary window: a question of macOS, a floating panel.)
                let under = delegate?.riskContext(at: line[0])
                if let under, policy.isBlocked(under) || under.frontmostBundleID != ground?.frontmostBundleID { throw off("A window of \(under.frontmostAppName ?? "another app") is over the place now.") }
                if let button = onButton(line, under) { throw off("\"\(button)\" is there now, not the canvas.") }
                delegate?.strokeMoved(to: line[0])
                strokeHeld = true
                do { try await input.perform(.leftDown(at: line[0])) } catch { throw off(error.localizedDescription) }
            }
            try checkStop()
            if isPaused { throw off("The user took over.") }
            do {
                for (n, p) in line.dropFirst().enumerated() {
                    if n % 4 == 0 { delegate?.strokeMoved(to: p) }
                    try await input.perform(.move(p))
                    try checkStop()
                    if isPaused { throw off("The user took over.") }
                    if !pendingInterjections.isEmpty, Date().timeIntervalSince(lineBegan) > 0.7 {
                        try await input.perform(.leftUp(at: p))
                        strokeHeld = false
                        return heard()
                    }
                }
                try await input.perform(.leftUp(at: line[line.count - 1]))
            } catch is StopRequested { throw StopRequested() } catch let e as ActionFailed where e.message.hasSuffix("go on from it.") { throw e } catch { throw off(error.localizedDescription) }
            strokeHeld = false
            done += 1
        }
        delegate?.strokeMoved(to: lines[lines.count - 1].last ?? first)
        _ = await screen.waitForScreen(since: Date(), minimum: 0.05, idle: 0.3, quiet: 0.12)
        return .text(call, "OK: \(done) lines drawn (cmd+Z takes back one at a time).")
    }

    private func copyShape(_ call: ToolCall) async throws -> ToolResult {
        guard let geo = geometry else { throw ActionRefused(message: "Take a screenshot first.") }
        let place = geo.globalRect(fromScreenshotRegion: try region(call, geo))
        emit(.actionStarted(id: call.id, summary: say("מעתיק צורה מהתמונה", "Copying a shape from the picture"), symbol: "scribble.variable", risk: .none))
        let picture: ImagePayload
        do { picture = try await screen.captureRegion(place, display: geo.display, limits: ImageLimits()) } catch {
            emit(.actionFinished(id: call.id, success: false, message: error.localizedDescription))
            throw error
        }
        let detail = call.input["detail"]?.intValue ?? 2
        let shape = await Task.detached(priority: .userInitiated) { ShapeCopy(picture, detail: detail) }.value
        emit(.actionFinished(id: call.id, success: shape != nil, message: nil))
        guard let shape else { return .text(call, "No clear shape there. It needs a picture that stands out from a plain ground: open a larger or clearer one.", isError: true) }
        copiedShape = shape
        return ToolResult(toolUseID: call.id, toolset: nil, content: [.text("Copied: \(shape.lines.count) closed lines, \(String(format: "%.2f", shape.size.width / max(shape.size.height, 0.0001))) times as wide as high. This is how they look:")] + (shape.preview().map { [.image($0)] } ?? []))
    }

    // MARK: Steps by name

    /// Reads the controls until `done` says so, or the time is up.
    private func watch<T>(for seconds: Double, _ done: (UISnapshot) -> T?) async throws -> (T?, UISnapshot?) {
        let end = Date().addingTimeInterval(seconds)
        var last: UISnapshot?
        while true {
            if let snap = await readControls() {
                last = snap
                if let found = done(snap) { return (found, snap) }
            }
            try checkStop()
            if isPaused { throw HeldByUser() }
            // What the user says meanwhile comes first.
            guard end.timeIntervalSinceNow > 0, pendingInterjections.isEmpty else { return (nil, last) }
            try await Task.sleep(nanoseconds: 120_000_000)
        }
    }

    /// The name of the control being pressed by `press`.
    private var pressing: String?

    private func place(_ call: ToolCall) -> CGPoint? {
        guard let geo = geometry, let n = call.input["near"]?.arrayValue?.compactMap(\.doubleValue), n.count == 2 else { return nil }
        return geo.toGlobal(CGPoint(x: n[0], y: n[1]))
    }

    /// Finds the control by its name now and clicks it, through the same
    /// checks as any click (safety, approvals, the app in front).
    private func press(_ call: ToolCall) async throws -> ToolResult {
        guard let geo = geometry else { throw ActionRefused(message: "Take a screenshot first.") }
        let name = call.input["name"]?.stringValue ?? "", near = place(call), display = geo.display.frame
        guard elements != nil, !name.isEmpty else { throw ActionFailed(message: "Give the name of a control.") }
        // A page too large to read in one go may hold another one of that
        // name: such a reading counts once a second one says the same.
        var partial = 0
        let (found, last) = try await watch(for: 3) { snap -> UIElement? in
            guard case .one(let e) = NamedTarget.find(name, in: snap, on: display, near: near) else { partial = 0; return nil }
            if snap.complete || near != nil { return e }
            partial += 1
            return partial > 1 ? e : nil
        }
        guard let found else {
            switch last.map({ NamedTarget.find(name, in: $0, on: display, near: near) }) ?? .none {
            case .several(let all):
                let places = all.prefix(6).map { e -> String in let p = geo.toScreenshot(e.center); return "(\(Int(p.x)),\(Int(p.y)))" }
                throw ActionFailed(message: "Not clicked: \(all.count) controls are named \"\(name)\", at \(places.joined(separator: " ")). Say which with near.")
            case .disabled: throw ActionFailed(message: "Not clicked: \"\(name)\" is there but disabled.")
            default: throw ActionFailed(message: "Not clicked: nothing named \"\(name)\" appeared on the screen.")
            }
        }
        // Another app's window may lie over it.
        if let owner = delegate?.windowOwners().first(where: { $0.frame.contains(found.center) })?.bundleID,
           let front = delegate?.riskContext().frontmostBundleID, owner != front, !Self.systemUI.contains(owner) {
            throw ActionFailed(message: "Not clicked: a window of another app covers \"\(name)\".")
        }
        pressing = found.label
        defer { pressing = nil }
        return try await perform(.click(button: .left, count: call.input["count"]?.intValue == 2 ? 2 : 1, at: geo.toScreenshot(found.center), modifiers: []), call: call)
    }

    private func expect(_ call: ToolCall) async throws -> ToolResult {
        guard let geo = geometry, elements != nil else { return .text(call, "Take a screenshot first.", isError: true) }
        let text = call.input["text"]?.stringValue ?? "", near = place(call), gone = call.input["gone"]?.boolValue ?? false
        let seconds = min(20, max(0, call.input["seconds"]?.doubleValue ?? 3))
        var partial = 0
        let (seen, _) = try await watch(for: gone ? max(seconds, 1) : seconds) { snap -> Bool? in
            guard NamedTarget.shows(text, in: snap, on: geo.display.frame, near: near) != gone else { partial = 0; return nil }
            // Not seen in a part of the page is not gone yet.
            if !gone || snap.complete { return true }
            partial += 1
            return partial > 1 ? true : nil
        }
        guard seen == true else { throw ActionFailed(message: "\"\(text)\" \(gone ? "still shows" : "does not show") on the screen. The rest was not carried out: look at what is there.") }
        return .text(call, "OK")
    }

    // MARK: Computer actions

    /// The app in front when the model last looked, and whether Kitte has
    /// acted since: the first input after a look must land on what it saw.
    private var frontAtLook: String?
    private var actedSinceLook = false
    /// The windows at that look, and the app Kitte has clicked in since: a
    /// window that jumps in front must not get the click or the keys.
    private var ownersAtLook: [WindowOwner] = []
    private var clickedOwner: WindowOwner?
    /// The app that got in the way: the rest of the steps planned from that
    /// look are not sent either.
    private var inTheWay: String?

    @discardableResult
    /// A full screenshot of the active display plus the list of its controls.
    func screenContent() async throws -> [ResultContent] {
        defer { lastScreenContentAt = Date() }
        let img = try await captureActive()
        var out: [ResultContent] = [.image(img)]
        if let note = takeDisplayNote() { out.append(.text(note)) }
        let snap = await readControls()
        if let t = elementsText(snap) { out.append(.text(t)) }
        // (What Kitte itself selects as it works is no news.)
        if let t = await newSelection() { out.append(.text(t)) }
        // Keys and typing go to this app: if it is not the one the work is
        // in (the user may be using another app), bring the right one forward first.
        if let front = delegate?.riskContext().frontmostAppName {
            out.append(.text("App in front (receives keys and typing): \(front)"))
        }
        return out
    }

    func elementsText() async -> String? {
        elementsText(await readControls())
    }

    private func readControls() async -> UISnapshot? { await elements?.snapshot() }

    private func elementsText(_ snap: UISnapshot?) -> String? {
        guard let geo = geometry else { return nil }
        let blocks = cardsText(geo)
        guard let snap else { return blocks.isEmpty ? nil : blocks }
        lastElementFrames = snap.elements.map(\.frame)
        questionShown = SafetyPolicy.questionWaits(snap.elements.filter { $0.role == "button" }.map(\.label))
        lastWindow = snap.window
        lastSwitches = snap.elements.filter { ["switch", "checkbox"].contains($0.role) }.map(\.frame)
        guard let described = ElementText.describe(snap, geometry: geo) else { return blocks.isEmpty ? nil : blocks }
        return described + blocks
    }

    /// Pictures that go with the next request, before the screen's own.
    public var attachments: [ImagePayload] = []

    /// The selected text the brain knows of: told once, not with every look.
    private var toldSelection: TextSelection?
    /// The user spoke while Kitte works: they may have selected another text.
    private var selectionMayBeNew = false

    private func readSelection() async -> TextSelection? { await elements?.selection() }

    /// What the user selected as they said more.
    private func newSelection() async -> String? {
        guard selectionMayBeNew else { return nil }
        selectionMayBeNew = false
        return selectionText(await elements?.selection())
    }

    private func selectionText(_ marked: TextSelection?) -> String? {
        guard let marked, marked != toldSelection else { return nil }
        let front = delegate?.riskContext()
        if let front, policy.isBlocked(front) { return nil }
        toldSelection = marked
        return marked.described(app: front?.frontmostAppName ?? "the app in front")
    }

    /// Typed over by `perform`, but in one go: line breaks stay line breaks (a
    /// Return in a chat would send), and one ⌘Z brings the old text back.
    private var pastingOver: TextSelection?

    private func replaceSelection(_ call: ToolCall) async throws -> ToolResult {
        let text = call.input["text"]?.stringValue ?? ""
        guard !text.isEmpty else { throw ActionFailed(message: "Give the new text.") }
        guard let known = toldSelection else { throw ActionFailed(message: "Nothing is selected, as far as Kitte can tell. Select the text on the screen first, then type.") }
        guard known.editable, !known.cut else { throw ActionFailed(message: "Not replaced: \(known.cut ? "the selection is too long to be replaced in one go" : "this text cannot be edited where it is"). Show the result to the user instead.") }
        guard await elements?.selection() == known else {
            throw ActionFailed(message: "Not replaced: that text is no longer what is selected (the user or the app changed it). Look at the screen: select it again, or show the result to the user.")
        }
        pastingOver = known
        defer { pastingOver = nil }
        let result = try await perform(.type(text), call: call)
        guard !result.isError else { return result }
        noteWorkApp()
        // Web pages and heavy apps take a moment to show it.
        let sent = Date()
        while text != known.text, await elements?.selection() == known {
            guard Date().timeIntervalSince(sent) < 1.5 else {
                throw ActionFailed(message: "Sent, but the old text still seems to be there and selected. It may still arrive: take a screenshot before anything else, and if it really did not change, show the new text to the user.")
            }
            try await Task.sleep(nanoseconds: 100_000_000)
            try checkStop()
        }
        toldSelection = nil
        if call.input["last"]?.boolValue == true { endWith = say("סיימתי", "Done") }
        return .text(call, "OK, replaced.")
    }

    /// Set by a step after which there is nothing left to think about: the run
    /// ends with these words, without another round of the brain.
    private var endWith: String?
    /// The user shows something now, or the guide opens: silence is the end.
    private var handedOver = false
    /// The last run ended with the step itself ("Done"): no answer to read.
    public private(set) var endedWithStep = false

    private func mayEnd(_ results: [ToolResult]) -> Bool {
        !results.contains(where: \.isError) && !stopRequested && !isPaused && pendingNotes.isEmpty && pendingInterjections.isEmpty
            && delegate?.userIsSpeaking() != true && delegate?.userIsAddingWords() != true
    }

    /// Where Kitte's own blocks are: they are not in the screenshot, so the
    /// brain is told, to see whether one hides something.
    func cardsText(_ geo: ScreenshotGeometry) -> String {
        let shown = (delegate?.screenCards() ?? []).compactMap { c -> String? in
            let a = geo.toScreenshot(CGPoint(x: c.frame.minX, y: c.frame.minY))
            let b = geo.toScreenshot(CGPoint(x: c.frame.maxX, y: c.frame.maxY))
            guard b.x > 0, b.y > 0 else { return nil }
            let first = c.text.split(whereSeparator: \.isNewline).first.map(String.init) ?? ""
            return "- \"\(c.id)\" at \(Int(a.x)),\(Int(a.y)),\(Int(b.x)),\(Int(b.y))\(c.isDrawing ? " (a drawing: correct it with \(KitteTools.changeDrawing))" : ""): \(first.prefix(60))"
        }
        var dock = ""
        if let d = delegate?.dockFrame() {
            let a = geo.toScreenshot(CGPoint(x: d.minX, y: d.minY)), b = geo.toScreenshot(CGPoint(x: d.maxX, y: d.maxY))
            if geo.display.frame.intersects(d), b.x > 0, b.y > 0, a.y < Double(geo.imageHeight) {
                dock = "\n\nThe Dock (app icons) is at \(Int(max(0, a.x))),\(Int(max(0, a.y))),\(Int(b.x)),\(Int(b.y)): a click there opens an app; what a window shows under it cannot be clicked there (scroll it up first)."
            }
        }
        guard !shown.isEmpty else { return dock }
        return dock + "\n\nYour blocks on the screen (drawn over it, not in the screenshot; move one with move_card if it hides something):\n" + shown.joined(separator: "\n")
    }

    func captureActive() async throws -> ImagePayload {
        frontAtLook = delegate?.riskContext().frontmostBundleID
        actedSinceLook = false
        ownersAtLook = delegate?.windowOwners() ?? []
        clickedOwner = nil
        inTheWay = nil
        followDisplays(try await refreshDisplays())
        var display = displays[activeIndex]
        let marks = delegate?.userMarks().filter { !$0.bounds.isNull && display.frame.intersects($0.bounds.insetBy(dx: -1, dy: -1)) } ?? []
        // The system now and then refuses one capture (a passing TCC or
        // stream error); try again before failing the user's request.
        var img: ImagePayload
        var attempt = 0
        while true {
            do {
                img = try await screen.capture(display: display, limits: options.limits, marks: marks)
                break
            } catch {
                if error is CancellationError { throw error }
                attempt += 1
                // The screen it worked on may be gone (unplugged, lid closed):
                // carry on with one that is left. While none is there (they
                // are being rearranged) wait a little longer.
                let change = try await refreshDisplays()
                followDisplays(change)
                display = displays[activeIndex]
                if attempt >= (change == .noneConnected ? 8 : 3) { throw error }
                try await Task.sleep(nanoseconds: UInt64(min(attempt, 3)) * 400_000_000)
            }
        }
        geometry = ScreenshotGeometry(display: display, imageWidth: img.width, imageHeight: img.height)
        emit(.screenshot(display: display.name, width: img.width, height: img.height))
        return img
    }

    /// The command Kitte is writing in a terminal, from the last Return on.
    struct TypedCommand: Equatable {
        var text: String
        /// The user approved exactly this text, to be run.
        var approved: Bool
        var app: String?
        var at: Date
    }
    private var typedCommand: TypedCommand?
    /// How often typing did not reach its field in this run.
    private var missedTyping = 0

    /// The whole command this step writes or runs, or nil when it is not a
    /// plain command in a terminal. `approved`: this is the Return right after
    /// the user approved that very command.
    private func commandLine(for action: ComputerAction, context: RiskContext) -> TypedCommand? {
        guard let id = context.frontmostBundleID, SafetyPolicy.terminalApps.contains(id) else { return nil }
        let before = typedCommand.flatMap { $0.app == id ? $0 : nil }
        switch action {
        case .type(let text) where !text.contains(where: \.isNewline) && !text.contains("\t"):
            return TypedCommand(text: (before?.text ?? "") + text, approved: false, app: id, at: Date())
        case .key(let combo, _, let times):
            guard times <= 1, combo.modifiers.isEmpty, combo.canonicalName == "return", var c = before else { return nil }
            c.approved = c.approved && Date().timeIntervalSince(c.at) < 60
            return c
        default: return nil
        }
    }

    /// Follows the command being written. Anything else done in between (a
    /// click, another key, the user's own hands) ends the approval.
    private func noteCommand(_ action: ComputerAction, line: TypedCommand?, asked: Bool) {
        guard case .type = action, var line else { typedCommand = nil; return }
        // Only what fits on the card was really read.
        line.approved = asked && line.text.count <= 300
        line.at = Date()
        typedCommand = line
    }

    /// Said to the brain with the next screenshot, once.
    private var displayNote: String?

    static func displayLostText(_ name: String) -> String {
        "The display you were working on is gone (unplugged or turned off). You now see \(name); windows from the other display moved here. Find your window (open_app brings it forward) and carry on; coordinates from earlier screenshots no longer apply."
    }

    private func takeDisplayNote() -> String? {
        defer { displayNote = nil }
        return displayNote
    }

    enum DisplayChange { case same, resized, lost, noneConnected }

    /// Reads the connected displays again. Keeps the active one if it is
    /// still there, else picks the one with the pointer, or the main one.
    @discardableResult
    func refreshDisplays() async throws -> DisplayChange {
        let old = displays.indices.contains(activeIndex) ? displays[activeIndex] : nil
        let now = try await screen.displays()
        // None for a moment: keep what we know until they are back.
        guard !now.isEmpty else { return .noneConnected }
        displays = now
        if let old, let i = now.firstIndex(where: { $0.id == old.id }) {
            activeIndex = i
            return now[i].frame == old.frame ? .same : .resized
        }
        let cursor = input.cursorLocation()
        activeIndex = now.firstIndex { $0.frame.contains(cursor) } ?? now.firstIndex { $0.isMain } ?? 0
        return old == nil ? .same : .lost
    }

    private func followDisplays(_ change: DisplayChange) {
        guard change == .lost || change == .resized else { return }
        if change == .lost { displayNote = Self.displayLostText(displays[activeIndex].name) }
        emit(.displaySwitched(displays[activeIndex]))
    }

    func perform(_ action: ComputerAction, call: ToolCall) async throws -> ToolResult {
        guard let geo = geometry else { throw ActionRefused(message: "Take a screenshot first.") }
        for p in action.pointsToValidate where !geo.contains(screenshotPoint: p) {
            throw ActionFailed(message: "coordinate (\(p.x), \(p.y)) is outside the screenshot (\(geo.imageWidth)x\(geo.imageHeight)).")
        }

        switch action {
        case .screenshot:
            // Asked for right after a result that already carried a fresh
            // image (open_app, a zoom-free batch end), with nothing done since.
            if let at = lastScreenContentAt, Date().timeIntervalSince(at) < 1.0 {
                return .text(call, "The screenshot in the previous result is current (nothing happened since).")
            }
            return ToolResult(toolUseID: call.id, toolset: call.toolset, content: try await screenContent())

        case .zoom(let region):
            emit(.actionStarted(id: call.id, summary: action.summary, symbol: action.symbolName, risk: .none))
            settling = call.id
            headOn()
            defer { settling = nil }
            let rect = geo.globalRect(fromScreenshotRegion: region)
            guard !rect.isEmpty else { throw ActionFailed(message: "The region is outside the screenshot (\(geo.imageWidth)x\(geo.imageHeight)).") }
            emit(.focusRegion(rect))
            let img = try await screen.captureRegion(rect, display: geo.display, limits: options.limits)
            emit(.actionFinished(id: call.id, success: true, message: nil))
            return ToolResult(toolUseID: call.id, toolset: call.toolset, content: [.image(img)])

        case .cursorPosition:
            let g = input.cursorLocation()
            guard geo.display.frame.contains(g) else {
                return .text(call, "The cursor is on another display (global \(Int(g.x)), \(Int(g.y))).")
            }
            let p = geo.toScreenshot(g)
            return .text(call, "X=\(Int(p.x.rounded())), Y=\(Int(p.y.rounded()))")

        case .wait(let seconds):
            emit(.actionStarted(id: call.id, summary: action.summary, symbol: action.symbolName, risk: .none))
            settling = call.id
            headOn()
            defer { settling = nil }
            // Short waits are for loading: watch the screen and go on once it
            // is still. Longer ones may be what the user asked for ("wait 30
            // seconds"), so they run in full.
            if seconds <= Self.smartWaitLimit, !following, Pace.quick, let words = try await restOfWords() {
                emit(.actionFinished(id: call.id, success: true, message: nil))
                return .text(call, words)
            }
            if seconds <= Self.smartWaitLimit || following {
                _ = await screen.waitUntilQuiet(maximum: following ? min(seconds, 2) : seconds)
            } else {
                // Until something new is said: the user is not left without
                // an answer for the rest of it.
                let end = Date().addingTimeInterval(seconds)
                while end.timeIntervalSinceNow > 0, pendingNotes.isEmpty, pendingInterjections.isEmpty, !stopRequested {
                    try await Task.sleep(nanoseconds: UInt64(max(0.01, min(0.2, end.timeIntervalSinceNow)) * 1_000_000_000))
                }
                let left = end.timeIntervalSinceNow
                if left > 0.5, !stopRequested {
                    emit(.actionFinished(id: call.id, success: true, message: nil))
                    return .text(call, "The wait was cut short because the user spoke (\(Int(left.rounded())) seconds were left). Deal with what they said first; wait for the rest only if it is still needed.")
                }
            }
            try checkStop()
            emit(.actionFinished(id: call.id, success: true, message: nil))
            return .text(call, "OK")

        default:
            break
        }

        // Inside a stroke (button held), moves run back to back: no preview
        // pause, no waiting for the screen; it is checked on release.
        if strokeHeld, case .mouseMove(let p) = action {
            let global = geo.landing(p)
            emit(.actionStarted(id: call.id, summary: action.summary, symbol: action.symbolName, risk: .none))
            delegate?.strokeMoved(to: global)
            do { try await input.perform(.move(global)) } catch {
                emit(.actionFinished(id: call.id, success: false, message: error.localizedDescription))
                throw error
            }
            emit(.actionFinished(id: call.id, success: true, message: nil))
            return .text(call, "OK")
        }

        // Input actions: policy, confirmation, preview, then perform.
        let target = action.targetPoint.map(geo.landing)
        // A click is judged by the app it lands in; keys go to the app in front.
        var clickPoint: CGPoint?
        switch action {
        // Without a place it lands where the pointer already is.
        case .click where target == nil: clickPoint = input.cursorLocation()
        case .click, .leftMouseDown, .leftMouseUp: clickPoint = target
        // A drag acts on what it takes hold of.
        case .drag(let from, _, _): clickPoint = geo.landing(from)
        default: break
        }
        var context = placed(delegate?.riskContext(at: clickPoint) ?? RiskContext())
        if context.securityPane, let clickPoint { context.onSwitch = lastSwitches.contains { $0.insetBy(dx: -6, dy: -6).contains(clickPoint) } }
        // Pressed by its name: judged by that name, also when the app does not
        // say what is under the point.
        let labelSeen = context.targetLabel
        if let pressing, labelSeen == nil || labelSeen.flatMap({ policy.labelReason($0, in: context) }) == nil && policy.labelReason(pressing, in: context) != nil { context.targetLabel = pressing }
        context.pasting = pastingOver != nil
        // Another app came to the front since the model looked (the user or
        // another program switched): the click or keys would land elsewhere.
        if !actedSinceLook, let seen = frontAtLook, let now = delegate?.riskContext().frontmostBundleID,
           now != seen, !Self.systemUI.contains(now), !Self.systemUI.contains(seen) {
            switch action {
            case .click, .key, .type, .drag, .leftMouseDown:
                let name = delegate?.riskContext().frontmostAppName ?? now
                emit(.actionStarted(id: call.id, summary: action.summary, symbol: action.symbolName, risk: .none))
                emit(.actionFinished(id: call.id, success: false, message: say("\(name) עלה לחזית", "\(name) came to the front")))
                return .text(call, "Not sent: \(name) came to the front since your last screenshot (the user or another program switched apps), so this would land in the wrong place. Look at the new screen and bring the right app forward first.", isError: true)
            default: break
            }
        }
        if let name = inTheWay {
            return notSent(action, call, name, "Not sent: \(name) got in the way of the step before. Take a screenshot first.")
        }
        // The same for the window under a click: another one may cover it now.
        var landsIn: WindowOwner?
        switch action {
        case .click, .drag, .leftMouseDown:
            guard let p = clickPoint ?? target, let now = delegate?.windowOwners().first(where: { $0.frame.contains(p) }) else { break }
            if !actedSinceLook, let seen = ownersAtLook.first(where: { $0.frame.contains(p) }),
               let was = seen.bundleID, let isNow = now.bundleID, was != isNow {
                return notSent(action, call, now.name, "Not sent: a window of \(now.name) now covers the place you meant in \(seen.name) (the user or another program brought it up). Bring \(seen.name) forward (open_app) and look before you click or type. If it happens again, tell the user in one sentence.")
            }
            // Along with a talk steps are written ahead: the user may have gone
            // to another app since, and it must not get them.
            if following, actedSinceLook || blind > 0, let work = workApp, let id = now.bundleID, id != work.id, !Self.systemUI.contains(id) {
                return notSent(action, call, now.name, "Not sent: \(now.name) is there now, not \(work.name): the user went to another app. If they left the subject, leave them alone (reply only \"-\") until they are back. If they go on with it, bring \(work.name) forward (open_app) and look first.")
            }
            // The place may still show the work, but they are at another app
            // beside it: a click would take them out of it.
            if following, actedSinceLook || blind > 0, let there = elsewhere {
                return notSent(action, call, there, "Not sent: the user is in \(there) now. If they left the subject, leave them alone (reply only \"-\") until they are back. If they go on with it, bring \(workApp?.name ?? "the app") forward (open_app) and look first.")
            }
            landsIn = now
        case .key, .type, .holdKey:
            if let clicked = clickedOwner, let id = clicked.bundleID, let front = context.frontmostBundleID,
               front != id, !Self.systemUI.contains(front) {
                let name = context.frontmostAppName ?? front
                return notSent(action, call, name, "Not sent: you clicked in \(clicked.name), but \(name) is in front now and would get the keys. Look at the screen; if \(clicked.name) is still the right place, bring it forward (open_app) first.")
            }
        default: break
        }
        actedSinceLook = true
        switch action {
        case .key, .type, .holdKey:
            // (Selected text is where the user is: that is the place now.)
            if pastingOver == nil, let work = workApp, let frontID = context.frontmostBundleID, frontID != work.id, !Self.systemUI.contains(frontID) {
                let front = context.frontmostAppName ?? frontID
                emit(.actionStarted(id: call.id, summary: action.summary, symbol: action.symbolName, risk: .none))
                emit(.actionFinished(id: call.id, success: false, message: say("\(front) בחזית", "\(front) is in front")))
                return .text(call, "Not sent: \(front) is in front now (the user may be working in it), not \(work.name). Bring \(work.name) forward (open_app), then send the keys again.", isError: true)
            }
        default: break
        }
        // The user just approved this step when the model asked: the button
        // that carries it out ("Pay", "Send") need not ask a second time. Another
        // button ("Delete account") was not part of that answer.
        let labelAsked = context.targetLabel
        var usesApproval: String?
        if let approved = modelApproval, Date().timeIntervalSince(approved.at) < 120,
           let label = context.targetLabel?.trimmingCharacters(in: .whitespacesAndNewlines).lowercased(), policy.labelReason(label, in: context) != nil,
           approved.button == label || (approved.button == nil && SafetyPolicy.approval(approved.summary, covers: label)) {
            modelApproval?.button = label
            context.targetLabel = nil
            context.agreed = true
        } else if let approved = modelApproval, Date().timeIntervalSince(approved.at) < 120, approved.button == nil || approved.button == "delete",
                  let word = SafetyPolicy.keyWord(action, in: context), SafetyPolicy.approval(approved.summary, covers: word) {
            // The key that does it (Return in a chat). One yes sends one message.
            context.agreed = true
            usesApproval = word
        }
        // A weak model (a small local one) can click the same spot again and
        // again: the third identical input in a row is not sent.
        // (Scrolling and keys repeat on purpose; clicks and typing do not.)
        var repeatable = true
        switch action { case .click, .type: repeatable = false; default: break }
        // (A tool's button, a drag, the same button, a drag: each is new work.)
        switch action { case .drag, .key: lastInput = ""; sameInputCount = 0; default: break }
        if !repeatable {
            let sig = action.summary
            sameInputCount = sig == lastInput ? sameInputCount + 1 : 1
            lastInput = sig
            if sameInputCount >= 3 {
                emit(.actionStarted(id: call.id, summary: action.summary, symbol: action.symbolName, risk: .none))
                emit(.actionFinished(id: call.id, success: false, message: say("חוזר על עצמו", "Repeating itself")))
                return .text(call, "Not sent: this is the same action for the third time in a row, and repeating it has not helped. Do something different, or stop and tell the user in one sentence what you see. If the user only asked a question, just answer it with no action.", isError: true)
            }
        }
        let assessment = policy.assess(action, context: context)
        let line = commandLine(for: action, context: context)
        // Name the button when Accessibility knows it: "לחיצה על "שלם"" reads better than coordinates.
        var summary = action.summary
        if case .click = action, let label = context.targetLabel, label.count <= 40 { summary = say("לחיצה על \"\(label)\"", "Click “\(label)”") }
        emit(.actionStarted(id: call.id, summary: summary, symbol: action.symbolName, risk: assessment.level))

        if assessment.blocked {
            emit(.actionFinished(id: call.id, success: false, message: say("חסום", "Blocked")))
            throw ActionRefused(message: "Blocked by the user's safety settings: \(assessment.reasons.joined(separator: "; ")). Do not try to work around this; tell the user.")
        }
        let step = Self.key(action, labelAsked)
        let approvedBefore = approvedAlready(step, in: context.frontmostBundleID)
        var approvedNow = approvedBefore
        if policy.needsConfirmation(action, assessment: assessment),
           !(line?.approved ?? false), !approvedBefore,
           !SafetyPolicy.explicitlyRequested(action, assessment: assessment, words: userWords.joined(separator: " ")) {
            emit(.phase(.awaitingConfirmation))
            // Only the app itself is the reason: the question is about working there.
            let entering = policy.mode == .riskyOnly && line == nil && assessment.reasons == [SafetyPolicy.entryReason(context)]
            // A command is approved once, as a whole, when it is typed (or,
            // when typing did not ask, before the Return that runs it).
            let request = ConfirmationRequest(
                title: line.map { say("להריץ במסוף: \($0.text)", "Run in Terminal: \($0.text)") } ?? (entering ? Self.entryTitle(context.frontmostAppName) : summary),
                detail: entering ? Self.entryDetail : context.frontmostAppName.map { say("ב-\($0)", "in \($0)") } ?? "",
                reasons: assessment.reasons,
                risk: assessment.level,
                source: .policy,
                target: target
            )
            let decision = await delegate?.confirm(request) ?? .deny(reason: "no UI")
            try checkStop()
            emit(.phase(.acting))
            if case .deny(let reason) = decision {
                emit(.actionFinished(id: call.id, success: false, message: say("נדחה", "Denied")))
                typedCommand = nil
                modelApproval = nil
                throw ActionRefused(message: "The user denied this action\(reason.map { ": \($0)" } ?? ""). Do not retry it; ask the user how to proceed.")
            }
            admit(context)
            // The question can stay open for minutes. The answer was about this
            // app: if another one is there now, the click or keys would land in it.
            if isPaused {
                await waitWhilePaused()
                try checkStop()
            }
            approvedNow = true
            let after = delegate?.riskContext(at: clickPoint) ?? RiskContext()
            if policy.isBlocked(after) {
                waitingApproval = (step, context.frontmostBundleID, Date())
                emit(.actionFinished(id: call.id, success: false, message: say("חסום", "Blocked")))
                throw ActionRefused(message: "Approved, but not sent: \(after.frontmostAppName ?? "a protected app") is in front now, and Kitte never acts in it. If it asks the user for something, tell them and wait.")
            }
            if after.targetLabel != labelSeen, (after.targetLabel ?? pressing) != labelAsked, [after.targetLabel, labelAsked].contains(where: { $0.flatMap { policy.labelReason($0, in: context) } != nil }) {
                waitingApproval = (step, context.frontmostBundleID, Date())
                emit(.actionFinished(id: call.id, success: false, message: say("המסך השתנה", "The screen changed")))
                throw ActionFailed(message: "Approved, but not clicked: what is under that place changed while the user was answering. Take a screenshot, find the button they approved, and click it.")
            }
            if let id = after.frontmostBundleID, let was = context.frontmostBundleID, id != was, !Self.systemUI.contains(id) {
                waitingApproval = (step, was, Date())
                let now = after
                let name = now.frontmostAppName ?? id
                emit(.actionFinished(id: call.id, success: false, message: say("\(name) עלה לחזית", "\(name) came to the front")))
                throw ActionFailed(message: "Approved, but not sent: \(name) came to the front while the user was answering. Bring \(context.frontmostAppName ?? was) forward (open_app), look, and do exactly the same step again.")
            }
        }

        noteCommand(action, line: line, asked: policy.mode != .everyAction && policy.needsConfirmation(action, assessment: assessment))

        try checkStop()
        settling = nil
        let before = Date()
        await delegate?.willPerform(action, at: target, display: geo.display)
        try checkStop()
        // Paused, or the user took the mouse, while the cursor was on its way.
        if isPaused, action.isInput {
            if approvedNow { waitingApproval = (step, context.frontmostBundleID, Date()) }
            typedCommand = nil
            emit(.actionFinished(id: call.id, success: false, message: say("נעצר לפני הביצוע", "Held before it was done")))
            throw HeldByUser()
        }

        // The approval may have taken minutes, and the user goes on working.
        if let over = pastingOver, await elements?.selection() != over {
            emit(.actionFinished(id: call.id, success: false, message: say("הסימון השתנה", "The selection changed")))
            throw ActionFailed(message: "Not replaced: something else is selected now. Show the new text to the user instead, or look at the screen and select the old text again.")
        }

        let started = Date()
        do {
            try await input.perform(operation(for: action, geometry: geo))
        } catch {
            typedCommand = nil // it may be there only in part
            emit(.actionFinished(id: call.id, success: false, message: error.localizedDescription))
            throw error
        }
        emit(.actionFinished(id: call.id, success: true, message: nil))
        // New text is a new message: the button that sent the last one asks again.
        if case .type = action, let used = modelApproval?.button, SafetyPolicy.commitReason(used) != nil, SafetyPolicy.approval("send", covers: used) { modelApproval = nil }
        if let usesApproval { modelApproval = usesApproval == "delete" ? modelApproval.map { ModelApproval(summary: $0.summary, at: $0.at, button: "delete") } : nil }
        if let landsIn { clickedOwner = landsIn }
        switch action {
        case .leftMouseDown:
            strokeHeld = true
            noteWorkApp()
            return .text(call, "OK")
        case .leftMouseUp:
            strokeHeld = false
            _ = await screen.waitForScreen(since: started, minimum: 0.03)
            return .text(call, "OK")
        default: break
        }
        let acted = Date()
        settling = call.id
        headOn()
        defer { settling = nil }
        let brief = ScreenSettling.brief(after: action), work = ScreenSettling.work(after: action)
        let changed = following ? await screen.waitForScreen(since: started, minimum: min(options.settleDelay, brief.quiet), idle: brief.idle, quiet: brief.quiet)
            : await screen.waitForScreen(since: started, minimum: min(options.settleDelay, work.minimum), idle: work.idle, quiet: work.quiet)
        Pace.note?("step ms: cursor \(Int(started.timeIntervalSince(before) * 1000)) act \(Int(acted.timeIntervalSince(started) * 1000)) screen \(Int(Date().timeIntervalSince(acted) * 1000)) changed \(changed.map { $0 ? "yes" : "no" } ?? "unknown")")
        switch action {
        // The app a click brought forward (along with a talk not one the user
        // went to at that very moment).
        case .click, .drag:
            if !following || landsIn?.bundleID == nil || landsIn?.bundleID == delegate?.riskContext().frontmostBundleID { noteWorkApp() }
        default: break
        }
        if case .type(let text) = action, !following, await delegate?.typingMissed(text) == true {
            missedTyping += 1
            return .text(call, missedTyping == 1 ? Self.typingMissedText : Self.typingMissedAgainText)
        }
        if changed == false, !following, action.expectsVisibleChange {
            return .text(call, Self.noChangeText)
        }
        return .text(call, "OK")
    }

    private func notSent(_ action: ComputerAction, _ call: ToolCall, _ inFront: String, _ text: String) -> ToolResult {
        inTheWay = inFront
        emit(.actionStarted(id: call.id, summary: action.summary, symbol: action.symbolName, risk: .none))
        emit(.actionFinished(id: call.id, success: false, message: say("\(inFront) עלה לחזית", "\(inFront) came to the front")))
        return .text(call, text, isError: true)
    }

    func operation(for action: ComputerAction, geometry geo: ScreenshotGeometry) -> InputOperation {
        let cursor = input.cursorLocation()
        switch action {
        case .click(let button, let count, let at, let mods):
            return .click(button: button, count: count, at: at.map(geo.landing) ?? cursor, modifiers: mods)
        case .drag(let from, let to, let mods):
            return .drag(from: geo.landing(from), to: geo.landing(to), modifiers: mods)
        case .mouseMove(let p):
            return .move(geo.landing(p))
        case .leftMouseDown(let p):
            return .leftDown(at: p.map(geo.landing) ?? cursor)
        case .leftMouseUp(let p):
            return .leftUp(at: p.map(geo.landing) ?? cursor)
        case .scroll(let dir, let amount, let at, let mods):
            return .scroll(direction: dir, amount: amount, at: at.map(geo.landing) ?? cursor, modifiers: mods)
        case .type(let text):
            return pastingOver != nil ? .paste(text) : .typeText(text)
        case .key(let combo, _, let rep):
            return .key(combo, repeat: rep)
        case .holdKey(let combo, _, let d):
            return .holdKey(combo, duration: d)
        case .screenshot, .zoom, .cursorPosition, .wait:
            return .move(cursor)
        }
    }

    // MARK: Custom tools

    func runCustomTool(_ call: ToolCall) async throws -> ToolResult {
        switch call.name {
        case KitteTools.notes:
            return .text(call, "Kept.")

        case KitteTools.updatePlan:
            let steps = (call.input["steps"]?.arrayValue ?? []).enumerated().map { i, s in
                PlanStep(
                    id: i,
                    title: s["title"]?.stringValue ?? "",
                    status: PlanStep.Status(rawValue: s["status"]?.stringValue ?? "pending") ?? .pending
                )
            }
            emit(.plan(steps))
            return .text(call, "Plan shown to the user.")

        case KitteTools.annotate:
            guard let geo = geometry else { return .text(call, "Take a screenshot first.", isError: true) }
            let frames = lastElementFrames
            let shapes = Self.annotations(from: call.input, geometry: geo).map { a -> Annotation in
                // A circle or box around a control lands exactly on it.
                guard [.circle, .rect, .highlight].contains(a.kind), a.points.count == 2, a.fillHex == nil else { return a }
                let r = CGRect(x: min(a.points[0].x, a.points[1].x), y: min(a.points[0].y, a.points[1].y),
                               width: abs(a.points[1].x - a.points[0].x), height: abs(a.points[1].y - a.points[0].y))
                let s = FreeSpot.snap(r, to: frames)
                var b = a
                b.points = [CGPoint(x: s.minX, y: s.minY), CGPoint(x: s.maxX, y: s.maxY)]
                return b
            }
            delegate?.showAnnotations(shapes, clearPrevious: call.input["clear_previous"]?.boolValue ?? true, seconds: call.input["seconds"]?.doubleValue ?? 12)
            return .text(call, "Shown \(shapes.count) annotation(s) to the user.")

        case KitteTools.requestConfirmation:
            let summary = call.input["action_summary"]?.stringValue ?? say("פעולה", "Action")
            let risk: RiskLevel = call.input["risk"]?.stringValue == "high" ? .dangerous : .sensitive
            if policy.mode == .open { return .text(call, "approved. " + SystemPrompt.openMode) }
            emit(.phase(.awaitingConfirmation))
            let decision = await delegate?.confirm(ConfirmationRequest(
                title: summary,
                detail: call.input["reason"]?.stringValue ?? "",
                reasons: [],
                risk: risk,
                source: .model
            )) ?? .deny(reason: nil)
            try checkStop()
            emit(.phase(.acting))
            switch decision {
            case .approve:
                modelApproval = ModelApproval(summary: summary)
                return .text(call, "approved")
            case .deny(let reason):
                // What the reply already holds after this question was written
                // before the answer: none of it runs.
                modelApproval = nil
                throw ActionRefused(message: "denied" + (reason.map { ": \($0)" } ?? ""))
            }

        case KitteTools.followTalk:
            let on = call.input["on"]?.boolValue ?? true
            if on, following { return .text(call, "Yes: you hear them.") }
            follow(on)
            rulesJustGiven = on
            return .text(call, on ? FollowTalk.how : "You no longer hear what is said to others.")

        case KitteTools.askUser where following:
            return .text(call, "Not asked: they are talking to other people and must not be interrupted. Choose what makes most sense and go on.")

        case KitteTools.askUser:
            let question = call.input["question"]?.stringValue ?? ""
            emit(.phase(.awaitingAnswer))
            let answer = await delegate?.ask(question)
            try checkStop()
            emit(.phase(.acting))
            return .text(call, answer.map { "The user answered: \($0)" } ?? "The user did not answer.")

        case KitteTools.showCard:
            guard let geo = geometry else { return .text(call, "Take a screenshot first.", isError: true) }
            cardCount += 1
            do {
                let card = try ScreenCard.parse(call.input, geometry: geo, cursor: input.cursorLocation(), defaultID: "card-\(cardCount)")
                delegate?.showCard(card)
                shownCards = true
                return .text(call, "Card \"\(card.id)\" is on the screen." + Fonts.news(card.fonts, text: card.text))
            } catch {
                return .text(call, error.localizedDescription, isError: true)
            }

        case KitteTools.draw:
            guard let geo = geometry else { return .text(call, "Take a screenshot first.", isError: true) }
            do {
                var card = try ScreenCard.drawing(call.input, geometry: geo, defaultID: newDrawingID())
                // The same drawing written once more: what is the same in it stays.
                if let old = standing(call.input["id"]?.stringValue), let was = old.picture, let pen = card.picture?.differs(from: was) {
                    card.pen = pen
                    if !["place", "at", "near", "region", "width"].contains(where: { call.input[$0] != nil }) {
                        (card.placement, card.pictureSize, card.maxWidth) = (old.placement, old.pictureSize, old.maxWidth)
                        if call.input["paper"] == nil { card.backgroundHex = old.backgroundHex }
                    }
                }
                drawingCount += 1
                nextDrawing = nil
                ownDrawings[card.id] = session.renewals
                delegate?.showCard(card)
                shownCards = true
                return .text(call, "The user watched you draw it: drawing \"\(card.id)\", \(card.picture?.elements.count ?? 0) shapes." + (card.picture?.fontNews ?? ""))
            } catch {
                return .text(call, error.localizedDescription, isError: true)
            }

        case KitteTools.changeDrawing:
            guard var card = delegate?.drawnCard(id: call.input["id"]?.stringValue), var picture = card.picture else {
                return .text(call, "There is no such drawing of yours. What you drew in an app is corrected there, with the mouse and the keyboard.", isError: true)
            }
            let own = ownDrawings[card.id] == session.renewals, change = DrawingChange(call.input)
            if !own { picture = picture.settled() }
            func answer(_ text: String) -> ToolResult {
                var r = ToolResult.text(call, text + " Its sheet is \(picture.box.corners). Its parts, lowest first: \(picture.partsText)")
                if var image = delegate?.look(at: card) { image.ofDrawing = true; r.content.append(.image(image)) }
                return r
            }
            if change.isEmpty { return answer("Drawing \"\(card.id)\" as it is now.") }
            do {
                let new = try picture.changed(change)
                card.picture = picture // (settled, when another brain drew it)
                card = card.changed(new)
                picture = new.drawing
                ownDrawings[card.id] = session.renewals
                delegate?.showCard(card)
                shownCards = true
                return answer("Changed in place: \(new.pen.count) shapes drawn, the rest stayed as it was. This is how it looks now." + picture.fontNews)
            } catch {
                return .text(call, error.message, isError: true)
            }

        case KitteTools.saveDrawing:
            emit(.actionStarted(id: call.id, summary: say("שמירת הציור", "Save the drawing"), symbol: "square.and.arrow.down", risk: .none))
            switch delegate?.saveDrawing(id: call.input["id"]?.stringValue, name: call.input["name"]?.stringValue, folder: call.input["folder"]?.stringValue) {
            case .success(let path): return .text(call, "Saved: \(path). Tell the user in a few words where it is.")
            case .failure(let error): return .text(call, error.message, isError: true)
            case nil: return .text(call, "Not available.", isError: true)
            }

        case KitteTools.setBubbleStyle:
            let bg = ScreenCard.color(call.input["background"]?.stringValue)
            let fg = ScreenCard.color(call.input["text_color"]?.stringValue)
            delegate?.setBubbleStyle(background: bg, text: fg == "none" ? nil : fg)
            return .text(call, bg == nil && fg == nil ? "Bubbles use the user's style again." : "Bubble colours set.")

        case KitteTools.moveCard:
            guard let geo = geometry else { return .text(call, "Take a screenshot first.", isError: true) }
            guard let id = call.input["id"]?.stringValue else { return .text(call, "Give the id of the block to move.", isError: true) }
            var placement: ScreenCard.Placement?
            if let r = call.input["away_from"]?.arrayValue, r.count == 4, let x0 = r[0].doubleValue, let y0 = r[1].doubleValue,
               let x1 = r[2].doubleValue, let y1 = r[3].doubleValue {
                let a = geo.toGlobal(CGPoint(x: min(x0, x1), y: min(y0, y1)))
                let b = geo.toGlobal(CGPoint(x: max(x0, x1), y: max(y0, y1)))
                placement = .near(CGRect(x: a.x, y: a.y, width: b.x - a.x, height: b.y - a.y))
            } else if let at = call.input["at"]?.arrayValue, at.count == 2, let x = at[0].doubleValue, let y = at[1].doubleValue {
                placement = .at(geo.toGlobal(CGPoint(x: x, y: y)))
            } else if let s = call.input["place"]?.stringValue, let place = ScreenCard.Place(rawValue: s.lowercased()) {
                placement = .place(place)
            }
            guard let placement else { return .text(call, "Say where: place, at [x, y] (its top-left corner), or away_from [x1, y1, x2, y2].", isError: true) }
            let ids = delegate?.screenCards().map(\.id) ?? []
            let open = ids.contains(id)
            guard delegate?.moveCard(id: id, to: placement) == true else {
                return .text(call, "No block \"\(id)\" on the screen. Blocks now: \(ids.isEmpty ? "none" : ids.joined(separator: ", ")).", isError: true)
            }
            guard open else { return .text(call, "Block \"\(id)\" had already closed. Your next answers and questions will appear at that place.") }
            shownCards = true // the block it moved stays as it is: the final words do not replace it
            return .text(call, "Block \"\(id)\" moved; its content is unchanged and still on the screen.")

        case KitteTools.clearCards:
            delegate?.clearCards(id: call.input["id"]?.stringValue)
            return .text(call, "Cleared.")

        case KitteTools.openApp:
            let name = call.input["name"]?.stringValue ?? ""
            emit(.actionStarted(id: call.id, summary: say("פתיחת \(name)", "Open \(name)"), symbol: "app.badge", risk: .none))
            guard let delegate else { return .text(call, "Not available.", isError: true) }
            if let error = await delegate.openApp(named: name) {
                return .text(call, error, isError: true)
            }
            try checkStop()
            _ = await screen.waitForScreen(since: Date(), minimum: 0.5)
            return ToolResult(toolUseID: call.id, toolset: nil, content: [.text("\(name) is in front.")] + (try await screenContent()))

        case KitteTools.chooseMenu:
            let path = (call.input["path"]?.arrayValue ?? []).compactMap { $0.stringValue }.filter { !$0.isEmpty }
            guard path.count >= 2 else { return .text(call, "Give the menu title and the item, e.g. [\"File\", \"New Window\"].", isError: true) }
            if policy.mode != .open, Self.riskyMenuItem(path.last ?? "") {
                return .text(call, "This menu item deletes, sends or quits: click it yourself so the user can approve it.", isError: true)
            }
            emit(.actionStarted(id: call.id, summary: say("תפריט: \(path.joined(separator: " › "))", "Menu: \(path.joined(separator: " › "))"), symbol: "filemenu.and.selection", risk: .none))
            guard let delegate else { return .text(call, "Not available.", isError: true) }
            // The same rules as a click in that app.
            let app = placed(delegate.riskContext())
            if policy.mode == .riskyOnly, policy.labelReason(path.last ?? "", in: app) != nil {
                emit(.actionFinished(id: call.id, success: false, message: nil))
                return .text(call, "This menu item asks the user first: click it yourself so they can approve it.", isError: true)
            }
            if policy.isBlocked(app) {
                emit(.actionFinished(id: call.id, success: false, message: say("חסום", "Blocked")))
                throw ActionRefused(message: "Blocked by the user's safety settings. Do not try to work around this; tell the user.")
            }
            let step = "menu " + path.joined(separator: " › ")
            if policy.mode == .everyAction || (policy.mode == .riskyOnly && policy.isSensitive(app) && !app.admitted), !approvedAlready(step, in: app.frontmostBundleID) {
                let name = app.frontmostAppName ?? say("האפליקציה", "the app")
                emit(.phase(.awaitingConfirmation))
                let decision = await delegate.confirm(ConfirmationRequest(
                    title: policy.mode == .everyAction ? say("תפריט: \(path.joined(separator: " › "))", "Menu: \(path.joined(separator: " › "))") : Self.entryTitle(app.frontmostAppName),
                    detail: policy.mode == .everyAction ? say("ב-\(name)", "in \(name)") : Self.entryDetail,
                    reasons: policy.isSensitive(app) ? [say("\(name) מוגדרת כאפליקציה רגישה", "\(name) is set as a sensitive app")] : [], risk: .sensitive, source: .policy))
                try checkStop()
                emit(.phase(.acting))
                if case .deny(let reason) = decision {
                    emit(.actionFinished(id: call.id, success: false, message: say("נדחה", "Denied")))
                    throw ActionRefused(message: "The user denied this menu item\(reason.map { ": \($0)" } ?? ""). Do not retry it.")
                }
                admit(app)
                let after = delegate.riskContext()
                if after.frontmostBundleID != app.frontmostBundleID, after.frontmostBundleID.map(Self.systemUI.contains) != true || policy.isBlocked(after) {
                    waitingApproval = (step, app.frontmostBundleID, Date())
                    throw ActionFailed(message: "Not chosen: another app came to the front while the user was answering. Bring \(name) forward first, then choose it again.")
                }
            }
            if let error = await delegate.chooseMenu(path: path) { return .text(call, error, isError: true) }
            try checkStop()
            _ = await screen.waitForScreen(since: Date(), minimum: 0.4)
            return ToolResult(toolUseID: call.id, toolset: nil, content: [.text("Chose \(path.joined(separator: " > ")).")] + (try await screenContent()))

        case KitteTools.lookCamera:
            let seconds = min(6, max(1, call.input["seconds"]?.doubleValue ?? 3))
            emit(.actionStarted(id: call.id, summary: say("מסתכל במצלמה", "Looking through the camera"), symbol: "camera", risk: .none))
            guard let delegate else { return .text(call, "Not available.", isError: true) }
            switch await delegate.cameraPhoto(countdown: seconds) {
            case .success(let img):
                return ToolResult(toolUseID: call.id, toolset: nil, content: [.text("The camera photo (what the user shows you):"), .image(img)])
            case .failure(let e):
                return .text(call, e.message, isError: true)
            }

        case KitteTools.copyShape:
            return try await copyShape(call)

        case KitteTools.appCommands:
            emit(.actionStarted(id: call.id, summary: say("קורא את התפריטים", "Reading the menus"), symbol: "menubar.rectangle", risk: .none))
            let list = await delegate?.appCommands(find: call.input["find"]?.stringValue) ?? "Not available."
            emit(.actionFinished(id: call.id, success: true, message: nil))
            return .text(call, list)

        case KitteTools.copyScreenArea:
            guard let geo = geometry else { return .text(call, "Take a screenshot first.", isError: true) }
            let n = (call.input["region"]?.arrayValue ?? []).compactMap { $0.doubleValue }
            guard n.count == 4 else { return .text(call, "region = [x1, y1, x2, y2].", isError: true) }
            let r = CGRect(x: min(n[0], n[2]), y: min(n[1], n[3]), width: abs(n[2] - n[0]), height: abs(n[3] - n[1]))
            guard r.width >= 8, r.height >= 8 else { return .text(call, "The area is too small.", isError: true) }
            guard !geo.globalRect(fromScreenshotRegion: r).isEmpty else { return .text(call, "The area is outside the screenshot (\(geo.imageWidth)x\(geo.imageHeight)).", isError: true) }
            emit(.actionStarted(id: call.id, summary: say("מעתיק אזור מהמסך", "Copying an area of the screen"), symbol: "camera.viewfinder", risk: .none))
            guard let delegate else { return .text(call, "Not available.", isError: true) }
            if let error = await delegate.copyScreenArea(geo.globalRect(fromScreenshotRegion: r)) { return .text(call, error, isError: true) }
            return .text(call, "The area is on the clipboard as an image: click where it should go and press ⌘V.")

        case KitteTools.quitApp:
            let name = call.input["name"]?.stringValue ?? ""
            guard let delegate else { return .text(call, "Not available.", isError: true) }
            guard let ctx = delegate.runningAppContext(named: name).map(placed) else {
                return .text(call, "\(name) is not running (nothing to close).")
            }
            let shown = ctx.frontmostAppName ?? name
            let ask = policy.quitNeedsConfirmation(ctx)
            emit(.actionStarted(id: call.id, summary: say("סגירת \(shown)", "Quit \(shown)"), symbol: "xmark.app", risk: ask ? .sensitive : .none))
            if policy.isBlocked(ctx) {
                emit(.actionFinished(id: call.id, success: false, message: say("חסום", "Blocked")))
                return .text(call, "Blocked by the user's safety settings.", isError: true)
            }
            if ask {
                emit(.phase(.awaitingConfirmation))
                let decision = await delegate.confirm(ConfirmationRequest(
                    title: say("סגירת \(shown)", "Quit \(shown)"), detail: "", reasons: [policy.quitReason(ctx)], risk: .sensitive, source: .policy))
                try checkStop()
                emit(.phase(.acting))
                if case .deny(let reason) = decision {
                    emit(.actionFinished(id: call.id, success: false, message: say("נדחה", "Denied")))
                    throw ActionRefused(message: "The user denied closing \(shown)\(reason.map { ": \($0)" } ?? ""). Do not retry it.")
                }
            }
            let started = Date()
            let note = await delegate.quitApp(named: name)
            emit(.actionFinished(id: call.id, success: note == nil, message: nil))
            try checkStop()
            _ = await screen.waitForScreen(since: started, minimum: 0.4)
            return ToolResult(toolUseID: call.id, toolset: nil, content: [.text(note ?? "\(shown) is closed.")] + (try await screenContent()))

        case KitteTools.microphoneVolume:
            guard let delegate else { return .text(call, "Not available.", isError: true) }
            guard let asked = call.input["percent"]?.doubleValue else { return .text(call, delegate.microphoneVolume(nil)) }
            guard let level = MicVolume.level(percent: asked) else { return .text(call, "percent = 1 to 100.", isError: true) }
            emit(.actionStarted(id: call.id, summary: say("מיקרופון ל־\(MicVolume.percent(level))%", "Microphone to \(MicVolume.percent(level))%"), symbol: "mic", risk: .none))
            let note = delegate.microphoneVolume(level)
            emit(.actionFinished(id: call.id, success: true, message: nil))
            return .text(call, note)

        case KitteTools.remember:
            let kind = MemoryItem.Kind(rawValue: call.input["kind"]?.stringValue ?? "fact") ?? .fact
            return .text(call, delegate?.remember(kind: kind, text: call.input["text"]?.stringValue ?? "") ?? "Not available.")

        case KitteTools.forget:
            return .text(call, delegate?.forget(call.input["text"]?.stringValue ?? "") ?? "Not available.")

        case KitteTools.watchScreen:
            let event = (call.input["event"]?.stringValue ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
            guard !event.isEmpty else { return .text(call, "Say what to wait for.", isError: true) }
            var region: CGRect?
            if let n = call.input["region"]?.arrayValue?.compactMap(\.doubleValue), n.count == 4, let geo = geometry {
                region = geo.globalRect(fromScreenshotRegion: CGRect(x: min(n[0], n[2]), y: min(n[1], n[3]), width: abs(n[2] - n[0]), height: abs(n[3] - n[1])))
                guard region?.isEmpty == false else { return .text(call, "The region is outside the screenshot (\(geo.imageWidth)x\(geo.imageHeight)).", isError: true) }
            }
            emit(.actionStarted(id: call.id, summary: say("מתחיל לעקוב", "Starting to watch"), symbol: "eye", risk: .none))
            guard let delegate else { return .text(call, "Not available.", isError: true) }
            let problem = await delegate.startWatching(event: event, title: call.input["title"]?.stringValue ?? "", region: region, minutes: call.input["minutes"]?.doubleValue)
            emit(.actionFinished(id: call.id, success: problem == nil, message: nil))
            if let problem { return .text(call, problem, isError: true) }
            if call.input["last"]?.boolValue == true { endWith = say("אגיד לך", "I’ll tell you") }
            return .text(call, "Kitte is watching and will tell the user by itself. Do not wait for it: when nothing else was asked, end now with a few words (\(say("\"אגיד לך\"", "\"I'll tell you\"")).")

        case KitteTools.stopWatching:
            return .text(call, delegate?.stopWatching() ?? "Not available.")

        case KitteTools.watchMe:
            guard let delegate else { return .text(call, "Not available.", isError: true) }
            if let problem = delegate.startTeaching(call.input["topic"]?.stringValue ?? "") { return .text(call, problem, isError: true) }
            endWith = ""
            handedOver = true
            return .text(call, "Kitte is watching the user now. Do nothing on the screen, and end this turn at once with \"-\". When they say they are done, you get what they did.")

        case KitteTools.saveWay:
            func texts(_ key: String) -> [String] { (call.input[key]?.arrayValue ?? []).compactMap(\.stringValue) }
            return .text(call, delegate?.saveWay(name: call.input["name"]?.stringValue ?? "", also: texts("also"), steps: texts("steps")) ?? "Not available.")

        case KitteTools.recallWay:
            return .text(call, delegate?.recallWay(call.input["name"]?.stringValue ?? "") ?? "Not available.")

        case KitteTools.showGuide:
            guard let delegate else { return .text(call, "Not available.", isError: true) }
            delegate.showGuide(call.input["about"]?.stringValue.flatMap(Ability.init))
            endWith = ""
            handedOver = true
            return .text(call, "The guide opens now. End this turn at once with \"-\".")

        case KitteTools.openURL:
            let raw = call.input["url"]?.stringValue ?? ""
            let fixed = raw.contains("://") ? raw : "https://" + raw
            guard let url = URL(string: fixed), ["http", "https"].contains(url.scheme?.lowercased() ?? "") else {
                return .text(call, "Only http and https addresses can be opened.", isError: true)
            }
            emit(.actionStarted(id: call.id, summary: say("פתיחת \(url.host() ?? fixed)", "Open \(url.host() ?? fixed)"), symbol: "safari", risk: .none))
            guard let delegate else { return .text(call, "Not available.", isError: true) }
            if let error = await delegate.openURL(url, app: call.input["app"]?.stringValue) {
                return .text(call, error, isError: true)
            }
            try checkStop()
            _ = await screen.waitForScreen(since: Date(), minimum: 1.2)
            return ToolResult(toolUseID: call.id, toolset: nil, content: [.text("Opened \(url.absoluteString).")] + (try await screenContent()))

        case KitteTools.research:
            let question = call.input["question"]?.stringValue ?? ""
            guard !question.isEmpty else { return .text(call, "Give the research question.", isError: true) }
            emit(.actionStarted(id: call.id, summary: say("מחקר ברשת: \(question.prefix(60))", "Web research: \(question.prefix(60))"), symbol: "magnifyingglass", risk: .none))
            guard let delegate, let found = await delegate.research(question) else {
                try checkStop()
                return .text(call, "Web research is not available now. Search in the browser instead: open several results, not one, and read them.", isError: true)
            }
            try checkStop()
            return .text(call, "Research findings (from the web, read by a researcher):\n\(found)\n\nGive the user these findings in your final reply: the answer line, the key bullets and the sources. Keep the facts as found; do not shorten them to one line.")

        case KitteTools.macInfo:
            emit(.actionStarted(id: call.id, summary: say("בדיקת נתוני המחשב", "Checking this Mac"), symbol: "laptopcomputer", risk: .none))
            return .text(call, MacInfo.summary())

        case KitteTools.listDisplays:
            let lines = displays.enumerated().map { i, d in
                "\(i): \(d.name), \(Int(d.frame.width))x\(Int(d.frame.height)) pt at (\(Int(d.frame.minX)), \(Int(d.frame.minY)))\(d.isMain ? ", main" : "")\(i == activeIndex ? ", ACTIVE" : "")"
            }
            return .text(call, lines.joined(separator: "\n"))

        case KitteTools.switchDisplay:
            guard let index = call.input["index"]?.intValue, displays.indices.contains(index) else {
                return .text(call, "Invalid display index. Call list_displays.", isError: true)
            }
            activeIndex = index
            emit(.displaySwitched(displays[index]))
            return ToolResult(toolUseID: call.id, toolset: nil, content: [.text("Active display is now \(index): \(displays[index].name).")] + (try await screenContent()))

        default:
            return .text(call, "Unknown tool \(call.name)", isError: true)
        }
    }

    /// Menu items that delete, send or quit go through a click (and approval).
    static func riskyMenuItem(_ title: String) -> Bool {
        let t = title.lowercased()
        return ["delete", "erase", "empty", "remove", "send", "quit", "log out", "shut down", "restart", "move to trash",
                "מחק", "מחיקה", "רוקן", "הסר", "שלח", "שליחה", "צא", "יציאה", "סיים", "התנתק", "כבה", "הפעל מחדש", "העבר לפח"]
            .contains { t.contains($0) }
    }

    public static func annotations(from input: JSONValue, geometry geo: ScreenshotGeometry) -> [Annotation] {
        (input["shapes"]?.arrayValue ?? []).compactMap { s in
            guard let kindText = s["kind"]?.stringValue,
                  let kind = Annotation.Kind(rawValue: kindText) ?? (kindText == "line" || kindText == "path" ? .freehand : nil) else { return nil }
            let text = s["text"]?.stringValue
            func pt(_ v: JSONValue?) -> CGPoint? {
                guard let (x, y) = v?.pointValue else { return nil }
                return geo.toGlobal(CGPoint(x: x, y: y))
            }
            let region = s["region"]?.arrayValue?.compactMap(\.doubleValue) ?? []
            let stroke = ScreenCard.color(s["color"]?.stringValue).flatMap { $0 == "none" ? nil : $0 }
            let fill = ScreenCard.color(s["fill"]?.stringValue).flatMap { $0 == "none" ? nil : $0 }
            let width = s["width"]?.doubleValue.map { min(30, max(1, $0)) }
            func styled(_ a: Annotation) -> Annotation {
                var a = a
                if let stroke { a.colorHex = stroke }
                a.fillHex = fill
                a.lineWidth = width
                return a
            }
            if kindText == "line" || kindText == "path" {
                let pts = (s["points"]?.arrayValue ?? []).compactMap { pt($0) }
                guard pts.count >= 2 else { return nil }
                var a = styled(Annotation(kind: .freehand, points: pts, text: text))
                a.closed = kindText == "path" && (s["closed"]?.boolValue ?? false)
                return a
            }
            switch kind {
            case .arrow:
                guard let a = pt(s["from"]), let b = pt(s["to"]) else { return nil }
                return styled(Annotation(kind: .arrow, points: [a, b], text: text))
            case .text:
                guard region.count >= 2 else { return nil }
                return styled(Annotation(kind: .text, points: [geo.toGlobal(CGPoint(x: region[0], y: region[1]))], text: text ?? ""))
            default:
                guard region.count == 4 else { return nil }
                let a = geo.toGlobal(CGPoint(x: region[0], y: region[1]))
                let b = geo.toGlobal(CGPoint(x: region[2], y: region[3]))
                return styled(Annotation(kind: kind, points: [a, b], text: text, colorHex: kind == .highlight ? "#FFD60A" : "#FF2D55"))
            }
        }
    }
}


public extension AgentDelegate {
    func strokeMoved(to global: CGPoint) {}
    func headOn(to global: CGPoint) {}
    func userIsSpeaking() -> Bool { false }
    func typingMissed(_ text: String) async -> Bool? { nil }
    func windowOwners() -> [WindowOwner] { [] }
    func userIsAddingWords() -> Bool { false }
    func research(_ question: String) async -> String? { nil }
}
