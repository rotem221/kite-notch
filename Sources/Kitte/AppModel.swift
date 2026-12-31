import AppKit
import ApplicationServices
import Observation
import KitteKit
import SwiftUI

/// App state and the bridge between the agent loop and the UI.
@Observable
final class AppModel: AgentDelegate {
    var settings: AppSettings {
        didSet {
            guard settings != oldValue else { return }
            if settings.language != oldValue.language {
                AppLanguage.current = settings.language
                settings.voiceLocale = settings.language.voiceLocale
                languageChanged()
            }
            saveSettings()
            if settings.listenShortcut != oldValue.listenShortcut { shortcutsChanged() }
        }
    }
    /// The shortcuts are registered again, and the menus show the new one.
    @ObservationIgnored var shortcutsChanged: () -> Void = {}
    /// While the user presses a new shortcut, the old ones do nothing.
    var choosingShortcut = false { didSet { if choosingShortcut != oldValue { shortcutsChanged() } } }
    /// Menus and window titles, which do not redraw by themselves.
    @ObservationIgnored var languageChanged: () -> Void = {}
    var tasks: [TaskRecord] = []
    var currentTaskID: UUID?
    var phase: AgentPhase = .idle
    var isRunning = false
    var draft = ""
    var pendingConfirmation: ConfirmationRequest? { didSet { if pendingConfirmation != nil { pillMinimized = false; bubble?.takeClicks() } } }
    var pendingQuestion: String? { didSet { if pendingQuestion != nil { pillMinimized = false; bubble?.takeClicks() } } }
    /// The current step, in a small glass drop that comes out of the pill.
    var statusLine: String?
    var activeDisplay: String = ""
    var permissionsVersion = 0
    var showHistory = false
    /// The task waits because the user took over or pressed Pause.
    var isPaused = false
    /// The input field under the pill is open (typing).
    var bubbleExpanded = false
    /// The user is saying something to Kitte at this moment.
    var hearing = false
    /// Hands held because the user said to stop or wait.
    var handsHeld = false
    /// A new instruction came in the middle, and Kitte is turning to it.
    var correcting = false
    @ObservationIgnored private var hearingTask: Task<Void, Never>?
    @ObservationIgnored private var correctingSince = Date.distantPast
    /// Something was really done in this run (waiting does not count).
    @ObservationIgnored private var acted = false
    /// The user said to stop, and nothing was done since.
    @ObservationIgnored private var toldToStop = false

    var workState: WorkState? {
        let at = plan.firstIndex { $0.status == .inProgress } ?? plan.firstIndex { $0.status == .pending }
        return WorkState.now(running: isRunning, paused: isPaused, yielding: userYielding, handsHeld: handsHeld,
                             hearing: hearing, correcting: correcting, learning: teaching, following: following, trouble: brainTrouble, step: at.map { $0 + 1 } ?? 0, of: plan.count)
    }

    /// The brain cannot be reached right now and tries again by itself.
    private var brainTrouble: BrainTrouble?

    private func hear() {
        hearing = true
        hearingTask?.cancel()
        hearingTask = Task { [weak self] in
            try? await Task.sleep(nanoseconds: 2_500_000_000)
            guard !Task.isCancelled else { return }
            self?.hearing = false
        }
    }

    private func turnToCorrection() {
        correcting = true
        correctingSince = Date()
    }

    /// The first real step after the instruction: it is work again. The word
    /// stays long enough to be read.
    private func correctionTaken() {
        guard correcting else { return }
        let since = correctingSince
        Task { [weak self] in
            try? await Task.sleep(nanoseconds: UInt64(max(0, 1.2 - Date().timeIntervalSince(since)) * 1_000_000_000))
            guard let self, self.correctingSince == since else { return }
            self.correcting = false
        }
    }

    /// What the assistant is doing right now, in its own short words.
    var liveLine: String?
    /// The pill folded into a small handle at the top.
    var pillMinimized = UserDefaults.standard.bool(forKey: "PillMinimized") {
        didSet {
            guard pillMinimized != oldValue else { return }
            UserDefaults.standard.set(pillMinimized, forKey: "PillMinimized")
            // The pill flies into the Kitte icon in the menu bar, and back out of it.
            if let minimizeAnimation { minimizeAnimation(pillMinimized) } else { bubble?.setMinimized(pillMinimized) }
        }
    }
    /// "✓ סיימתי" for a moment after a task.
    var doneLine: String?
    @ObservationIgnored private var doneTask: Task<Void, Never>?
    var bubbleFocusTick = 0
    /// The line the top bubble shows: the assistant's latest words.
    var bubbleLine: String?
    /// Hands-free conversation in progress: listen again after each utterance.
    var conversationActive = false
    /// Always-on listening is running (the microphone is open in the background).
    var ambientListening = false
    /// Talking with the user right now: speech counts without the wake word.
    var engaged = false
    var isEngaged: Bool { engaged || isRunning || pendingQuestion != nil || pendingConfirmation != nil || pendingMaybe != nil || micOffer != nil }
    /// Speech that might have been meant for Kitte: shown under the pill to confirm.
    var pendingMaybe: String? { didSet { if pendingMaybe != nil { pillMinimized = false } } }
    /// The microphone is turned down to this percent: "raise it?" waits for a yes.
    var micOffer: Int? { didSet { if micOffer != nil { pillMinimized = false } } }
    /// Another app holds the microphone (a call): only the wake word counts.
    var callApp: String?
    /// Any other app that has the microphone open, a call or not.
    @ObservationIgnored private var micApp: String?
    @ObservationIgnored private var engageTask: Task<Void, Never>?
    @ObservationIgnored private var maybeTask: Task<Void, Never>?
    @ObservationIgnored private var callWatch: Timer?
    /// The user turned always-on listening off for now (mic button).
    /// Listening starts only from the kite button (or the hotkey): Kitte
    /// opens with the microphone off.
    private(set) var ambientMuted = true
    @ObservationIgnored private var lastPartial = ""
    /// Dry run for this launch only (`--dry-run`), not saved.
    var dryRunOverride = false
    var isDryRun: Bool { settings.dryRun || dryRunOverride }
    /// `--no-takeover` (scripted checks): the user's own clicks don't pause the task.
    var takeoverPauseDisabled = false

    let overlayModel = OverlayModel()
    /// Cards on the screen: answers and the model's own cards.
    @ObservationIgnored let cards = CardWindows()
    /// Cards that have a ring around a result in the overlay.
    @ObservationIgnored private var ringCards: Set<String> = []
    let voice = VoiceController()

    @ObservationIgnored weak var panel: PanelController?
    @ObservationIgnored weak var bubble: BubbleController?
    @ObservationIgnored let sounds = SoundFX()
    /// Where the latest result is: the last zoom region, or the last target.
    @ObservationIgnored private var lastFocus: CGRect?
    @ObservationIgnored private var lastActionPoint: CGPoint?
    /// Where the cursor already set out for, and when.
    @ObservationIgnored private var headedTo: (to: CGPoint, at: Date)?
    @ObservationIgnored private var headTask: Task<Void, Never>?
    @ObservationIgnored private var lastInputWasVoice = false
    @ObservationIgnored private var collapseTask: Task<Void, Never>?
    @ObservationIgnored var overlay: OverlayController?
    @ObservationIgnored private var loop: AgentLoop?
    @ObservationIgnored private var runTask: Task<Void, Never>?
    @ObservationIgnored private var confirmWaiter: CheckedContinuation<ConfirmationDecision, Never>?
    @ObservationIgnored private var answerWaiter: CheckedContinuation<String?, Never>?
    @ObservationIgnored private let capturer = ScreenCapturer()
    @ObservationIgnored let live = LiveScreen()
    @ObservationIgnored private let axReader = AXElementReader()
    @ObservationIgnored private var liveStopTask: Task<Void, Never>?
    /// What of the current utterance the model already has (acting while speaking).
    @ObservationIgnored private var utterance = UtteranceTracker()
    /// Answered "do you hear me?": keep listening for what comes next.
    @ObservationIgnored private var relistenOnce = false
    @ObservationIgnored private var spokenEntryID: UUID?
    @ObservationIgnored private var partialTimer: Task<Void, Never>?
    /// The utterance already stopped the task (say("עצור", "Stop") heard mid-sentence).
    @ObservationIgnored private var stoppedByVoice = false
    /// A message that arrived as the loop was ending: run it next.
    @ObservationIgnored private var queuedMessage: (shown: String, model: String)?
    @ObservationIgnored private let realInput = InputController()
    func returnClipboard() { realInput.returnClipboard() }
    @ObservationIgnored private let dryInput = DryRunInput()
    @ObservationIgnored private let activity = ActivityMonitor()
    @ObservationIgnored private let store = JSONFileStore.applicationSupport()

    // MARK: Telling later, learning by watching

    /// What Kitte waits for on the screen (a few words each).
    private(set) var watching: [String] = []
    @ObservationIgnored private var watcher: ScreenWatcher?
    /// What Kitte told the user by itself since the last request.
    @ObservationIgnored private var news: [String] = []

    private func makeWatcher() -> ScreenWatcher {
        if let watcher { return watcher }
        let w = ScreenWatcher()
        w.mayLook = { [weak self] in self.map { !$0.blind && !Self.screenIsLocked } ?? false }
        w.config = { [weak self] in self?.fastConfig() ?? ProviderConfig() }
        w.onOutOfSight = { [weak self] watch in
            self?.flashLine(say("\(watch.title): לא מוצג עכשיו. אמשיך כשיחזור", "\(watch.title): not shown now. I’ll go on when it is back"), seconds: 7)
        }
        w.onEnd = { [weak self] watch, how in self?.watchEnded(watch, how) }
        watcher = w
        return w
    }

    func startWatching(event: String, title: String, region: CGRect?, minutes: Double?) async -> String? {
        let problem = await makeWatcher().start(event: event, title: title, region: region, minutes: minutes)
        watching = watcher?.watches.map(\.title) ?? []
        return problem
    }

    func stopWatching() -> String {
        guard !watching.isEmpty else { return "Nothing is being watched." }
        watcher?.stopAll()
        watching = []
        return "Stopped watching."
    }

    private func watchEnded(_ watch: ScreenWatch, _ how: ScreenWatcher.Ending) {
        watching = watcher?.watches.map(\.title) ?? []
        let text: String
        switch how {
        case .happened(let what): text = what.isEmpty ? say("\(watch.title): זה קרה", "\(watch.title): it happened") : what
        case .windowClosed: text = say("\(watch.title): החלון נסגר או הוסתר, אז הפסקתי לעקוב", "\(watch.title): the window was closed or hidden, so I stopped watching")
        case .timeUp: text = say("\(watch.title): עבר הזמן ועוד לא קרה, אז הפסקתי לעקוב", "\(watch.title): time is up and it has not happened, so I stopped watching")
        }
        news = Array((news + ["\(text) (the user had asked to be told: \(watch.event.prefix(300)))"]).suffix(3))
        sounds.play(.done)
        if !isRunning || pendingQuestion != nil { flashLine(text, seconds: 20) }
        // A question of Kitte's that waits for an answer stays on the screen.
        Task { [weak self] in
            while self?.pendingQuestion != nil { try? await Task.sleep(nanoseconds: 500_000_000) }
            self?.showOnScreen(text, anchor: nil, seconds: 120)
        }
    }

    /// The user is showing Kitte how they do something.
    var teaching = false
    @ObservationIgnored private var teacher: Teacher?
    /// The words it began with, until the sentence is over.
    @ObservationIgnored private var teachingBegan: String?
    /// The run that turns what was shown into a way to keep.
    @ObservationIgnored private var lessonRun = false

    func startTeaching(_ topic: String) -> String? {
        if isDryRun { return "Not in a dry run." }
        guard teacher == nil else { return "Already watching the user." }
        let t = Teacher(topic: topic)
        t.isPrivate = { [weak self] app in
            guard let self else { return true }
            return self.blind || self.settings.policy.isBlocked(RiskContext(frontmostBundleID: app?.bundleIdentifier, frontmostAppName: app?.localizedName))
        }
        t.picture = { [weak self] at in
            guard let self else { return nil }
            let capturer = self.capturer, place = CGRect(x: at.x - 210, y: at.y - 130, width: 420, height: 260)
            guard let image = try? await ScreenWatcher.answered({ try await capturer.captureImage(place) }) else { return nil }
            return try? ScreenCapturer.encode(image, quality: 0.75)
        }
        t.onFull = { [weak self] in self?.endTeaching() }
        teacher = t
        teaching = true
        t.start()
        sounds.play(.listen)
        VoiceLog.write("watching how the user does something")
        // Nothing done in a minute and a half: it was not meant.
        Task { [weak self, weak t] in
            try? await Task.sleep(nanoseconds: 90_000_000_000)
            guard let self, let t, self.teacher === t, t.demo.isEmpty else { return }
            self.endTeaching()
        }
        return nil
    }

    func endTeaching(keep: Bool = true, quietly: Bool = false) {
        guard let t = teacher else { return }
        teachingBegan = nil
        t.stop()
        teacher = nil
        teaching = false
        VoiceLog.write("the user finished showing: \(t.demo.steps.count) steps, \(t.pictures.count) pictures\(keep ? "" : " (dropped)")")
        if quietly { return }
        guard keep, !t.demo.isEmpty else {
            flashLine(keep ? say("לא ראיתי פעולות, אז לא למדתי כלום", "I saw no actions, so I learned nothing") : say("ביטלתי, לא נשמר כלום", "Cancelled, nothing was kept"), seconds: 5)
            return
        }
        Task { [weak self] in
            await t.settle()
            // Something is still being done, or a password field is open.
            let until = Date().addingTimeInterval(180)
            while let self, self.isRunning || self.blind, Date() < until { try? await Task.sleep(nanoseconds: 300_000_000) }
            guard let self else { return }
            guard !self.isRunning, !self.blind else {
                self.flashLine(say("לא הספקתי ללמוד את מה שהראית", "I did not get to learn what you showed"), seconds: 6)
                return
            }
            let topic = t.demo.topic
            self.start(topic.isEmpty ? say("הראיתי לך איך אני עושה משהו", "I showed you how I do something") : say("הראיתי לך: \(topic)", "I showed you: \(topic)"),
                       modelText: t.demo.lesson(pictures: t.pictures.count) + SpeechIntent.languageHint(topic.isEmpty ? say("תלמד", "Learn") : topic), lesson: t.pictures)
        }
    }

    /// While the user shows something, all they say belongs to it.
    private func heardWhileTeaching(_ text: String) {
        // It began with the first words; the whole sentence was a request
        // after all ("תראה איך אני… יכול לפנות מקום").
        let began = teachingBegan
        teachingBegan = nil
        if let topic = TeachingTalk.begins(text) { teacher?.setTopic(topic); return }
        if let began, SpeechIntent.normalized(text).hasPrefix(SpeechIntent.normalized(began)) {
            endTeaching(keep: false, quietly: true)
            handleUserText(text)
            return
        }
        // What the user says about their privacy comes first.
        if VoiceCommands.isStopListening(text) { handleUserText(text); return }
        if VoiceCommands.isStopLooking(text) { endTeaching(keep: false); handleUserText(text); return }
        switch TeachingTalk.read(text) {
        case .done: endTeaching()
        case .cancel: endTeaching(keep: false)
        case .explains(let t): teacher?.said(t)
        }
    }

    /// "תראה איך אני…": begins at once, without asking the brain.
    private func beginsTeaching(_ text: String) -> Bool {
        guard !isRunning, !isDryRun, let topic = TeachingTalk.begins(text), startTeaching(topic) == nil else { return false }
        Tour.shared.close()
        teachingBegan = text
        if bubbleExpanded { setBubbleExpanded(false, sound: false) }
        bubble?.resignFocus()
        panel?.returnFocusToFrontApp()
        return true
    }

    // MARK: Working along with a talk

    /// Kitte works along with what the user says to others: all of it goes to
    /// the brain while it is said, and nothing interrupts them.
    private(set) var following = false
    @ObservationIgnored private var runBegan = Date.distantPast

    private func followTalk(_ on: Bool) {
        following = on
        realInput.quick = on
        VoiceLog.write(on ? "following the talk" : "no longer following the talk")
        guard on, let loop else {
            // What was said until now is not said again to a next run. What
            // the brain heard of the sentence under way was part of the talk:
            // only its rest counts.
            runBegan = Date()
            talkEnded = voice.isListening ? (self.loop?.heardOfSentence ?? "") : ""
            utterance = UtteranceTracker()
            hearing = false
            releaseSpeechHold()
            return
        }
        talkEnded = ""
        if settings.smartModel, loopTier != .standard, loopProvider?.kind == settings.provider.kind {
            // The request may have looked small ("open a board") or weighty; a
            // talk takes the strong brain, thinking little: it has to keep up.
            loopTier = .standard
            let strong = RequestTier.standard.choice(base: settings.provider)
            loop.use(model: strong.model, effort: strong.effort)
        }
        if !isListeningSession { flashLine(say("ההאזנה כבויה · \(settings.shortcut(.listen).title) מפעיל", "Listening is off · \(settings.shortcut(.listen).title) turns it on"), seconds: 8) }
        else if !ambientListening { conversationActive = true } // not only until the first pause
        // What was said to others since they asked was not heard yet.
        for line in room.lines where line.at > runBegan && line.side != .kite { loop.heard(line.text) }
        // The sentence that asked for it goes on into the talk itself.
        let now = voice.partial
        if voice.isListening, !SpeechIntent.words(now).isEmpty { loop.hear(now, after: utterance.sent ?? "") }
        utterance = UtteranceTracker()
        spokenEntryID = nil
        partialTimer?.cancel()
        earlyTimer?.cancel()
        breathTimer?.cancel()
        early = nil
        pendingMaybe = nil
        releaseSpeechHold()
    }

    /// What was said around an approval that waits in the talk.
    @ObservationIgnored private var talkQuestion = TalkQuestion()

    /// True: these words belong to the talk. A stop said to Kitte, an answer it
    /// waits for and what the user says about their privacy do not.
    private func partOfTalk(_ text: String, whole: Bool) -> Bool {
        guard following, let loop, loop.isRunning, pendingQuestion == nil else { return false }
        if FollowTalk.isStop(text) {
            // Hands still at the first word; it is over once it was only that.
            if whole { stop() } else { holdForWords(text) }
            return true
        }
        // An approval waits: a sentence that is only a yes or a no answers it,
        // with the name or without it.
        let said = talkQuestion.read(text, whole: whole, asked: pendingConfirmation == nil ? nil : confirmationShown)
        if said == .toKitte { return false }
        if speechHold != nil { releaseSpeechHold() }
        if case .answer(let yes, let talk) = said {
            guard whole else { return true }
            VoiceLog.write("the approval was answered in the talk: \(yes ? "yes" : "no")")
            loop.heard(talk)
            resolveConfirmation(yes ? .approve : .deny(reason: nil))
            return true
        }
        if whole, VoiceCommands.isStopListening(text) || VoiceCommands.isStopLooking(text) { return false }
        if whole {
            loop.heard(text)
            // Said to others: when the work is over, words that go on from it
            // are read as part of that talk, not as requests.
            if Addressee.afterWakeWord(text) == nil { room.add(text, side: .others) }
        } else { loop.hear(text) }
        return true
    }

    /// The part of the sentence being said that the talk already had, when it ended.
    @ObservationIgnored private var talkEnded = ""
    /// Without the words that belonged to the talk; nil when nothing is left.
    private func afterTalk(_ text: String, whole: Bool) -> String? {
        guard !talkEnded.isEmpty else { return text }
        let rest = FollowTalk.rest(of: text, after: talkEnded)
        if whole { talkEnded = "" }
        return rest.isEmpty ? nil : rest
    }

    func saveWay(name: String, also: [String], steps: [String]) -> String {
        if let problem = Memory.teach(&memory, name: name, also: also, steps: steps) { return problem }
        saveMemory()
        VoiceLog.write("memory: saved a way the user showed (\(steps.count) steps)")
        return "Saved. It will come by itself when the user asks for it."
    }

    func recallWay(_ name: String) -> String {
        Memory.taught(name, in: memory).map(Memory.way) ?? "No such way. Known: \(Memory.taughtNames(memory) ?? "none")"
    }

    // MARK: The guide

    /// Asked for through the brain: opens when it ends.
    @ObservationIgnored private var guideNext: GuideTalk.Request?

    func showGuide(_ about: Ability?) { guideNext = about.map(GuideTalk.Request.one) ?? .all }

    /// From a menu. While Kitte works it would lie where Kitte clicks: it waits.
    func openGuideFromMenu() {
        guard isRunning else { return openGuide() }
        guideNext = .all
        flashLine(say("ההדרכה תיפתח כשאסיים", "The guide opens when I finish"), seconds: 4)
    }

    /// "What can you do?": the examples run on the screen.
    func openGuide(_ about: GuideTalk.Request = .all) {
        dismissCallout()
        if bubbleExpanded { setBubbleExpanded(false, sound: false) }
        Tour.shared.show(about, visibleInCapture: settings.showInScreenCapture)
        VoiceLog.write("guide opened")
    }

    /// Asks for the guide, or moves in it. Nothing goes to the brain.
    private func guided(_ text: String) -> Bool {
        guard !isRunning, pendingConfirmation == nil, pendingQuestion == nil else { return false }
        if Tour.shared.isOpen, let move = GuideTalk.move(text) { Tour.shared.move(move); return true }
        guard let about = GuideTalk.asks(text) else { return false }
        openGuide(about)
        return true
    }

    // MARK: Memory and learning

    /// What Kitte has learned: about the user, from its mistakes, and the paths that worked.
    var memory = MemoryState()
    /// The current request and how it is going, to learn a routine from it.
    @ObservationIgnored private var runRequest: String?
    @ObservationIgnored private var runStarted = Date()
    @ObservationIgnored private var runSteps: [String] = []
    @ObservationIgnored private var pendingStep: String?
    @ObservationIgnored private var runCorrected = false
    /// The request's text, kept until its reply is shown (for its language).
    @ObservationIgnored private var runRequestForLanguage: String?

    /// The conversation of the last half hour (survives pauses and restarts).
    var shortTerm = ShortTermMemory()
    /// What Kitte learned about when the user is talking to it.
    var addressLearning = AddressLearning()
    @ObservationIgnored private var maybeProfile = SpeechProfile()
    @ObservationIgnored private var lastVoiceStart: (text: String, profile: SpeechProfile, at: Date)?

    func clearShortTerm() {
        shortTerm = ShortTermMemory()
        try? store.save(shortTerm, to: ShortTermMemory.fileName)
    }

    func resetAddressLearning() {
        addressLearning = AddressLearning()
        try? store.save(addressLearning, to: AddressLearning.fileName)
    }

    func saveMemory() {
        try? store.save(memory, to: Memory.fileName)
        try? store.save(shortTerm, to: ShortTermMemory.fileName)
    }

    func remember(kind: MemoryItem.Kind, text: String) -> String {
        guard Memory.remember(&memory, kind: kind, text: text) else { return "Not saved: too short, too long, or sensitive." }
        saveMemory()
        VoiceLog.write("memory: saved a \(kind.rawValue)")
        return "Saved to memory."
    }

    func forget(_ text: String) -> String {
        let n = Memory.forget(&memory, matching: text)
        saveMemory()
        return n == 0 ? "Nothing matched." : "Forgot \(n) item(s)."
    }

    func learnAddress(_ text: String, profile: SpeechProfile, addressed: Bool) {
        addressLearning.learn(text, profile: profile, addressed: addressed)
        try? store.save(addressLearning, to: AddressLearning.fileName)
        VoiceLog.write("addressee learned from an answer (\(addressLearning.examples) so far)")
    }

    /// After each request: a success keeps (or speeds up) its routine; a
    /// failure, a stop or a correction counts against it.
    private func learnFromRun(success: Bool) {
        guard let request = runRequest else { return }
        runRequest = nil
        if lessonRun { lessonRun = false; return }
        let seconds = Date().timeIntervalSince(runStarted)
        // A corrected run is not a clean path to repeat.
        Memory.recordRun(&memory, request: request, steps: runSteps, seconds: seconds, success: success && !runCorrected)
        saveMemory()
    }

    private func endShortTerm(_ outcome: ShortTermMemory.Entry.Outcome, reply: String?) {
        shortTerm.end(outcome, lastStep: runSteps.last, reply: reply.map { Self.firstLine($0) })
        try? store.save(shortTerm, to: ShortTermMemory.fileName)
    }

    init() {
        defer {
            capturer.mayLook = { [weak self] in self?.blind != true }
            axReader.mayLook = capturer.mayLook
        }
        settings = store.load(AppSettings.self, from: "settings.json") ?? .firstRun
        AppLanguage.current = settings.language
        tasks = store.load([TaskRecord].self, from: "tasks.json") ?? []
        memory = store.load(MemoryState.self, from: Memory.fileName) ?? MemoryState()
        shortTerm = store.load(ShortTermMemory.self, from: ShortTermMemory.fileName) ?? ShortTermMemory()
        shortTerm.markInterrupted()
        addressLearning = store.load(AddressLearning.self, from: AddressLearning.fileName) ?? AddressLearning()
        for name in store.damagedFiles() { VoiceLog.write("a data file could not be read; kept as \(name)") }
        for i in tasks.indices where tasks[i].status == .running { tasks[i].status = .stopped }
        activity.onUserActivity = { [weak self] in self?.userTookOver() }
        activity.onEscape = { [weak self] in
            guard let self, self.isRunning, self.settings.escapeStops else { return }
            self.stop(reason: say("נעצר (Esc)", "Stopped (Esc)"))
        }
        NotificationCenter.default.addObserver(forName: .kitteEndDrawing, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.setDrawing(false) }
        }
        sounds.enabled = settings.soundsEnabled
        realInput.returnCursor = settings.returnCursor
    }

    // MARK: Bubble

    func setBubbleExpanded(_ on: Bool, focus: Bool = false, sound: Bool = true) {
        bubble?.show()
        collapseTask?.cancel()
        if on != bubbleExpanded, sound { sounds.play(on ? .open : .close) }
        withAnimation(.spring(response: 0.35, dampingFraction: 0.86)) { bubbleExpanded = on }
        if on, focus {
            bubble?.focus()
            bubbleFocusTick += 1
        } else if !on {
            bubble?.resignFocus()
        }
    }

    /// Shows "done" under the pill for a moment.
    /// The request was a question (or asked to see something): its answer
    /// pops up on the screen; a work order only gets "done".
    private var requestAsks = false

    /// say("סיימתי", "Done"), "נשלח בהצלחה": a status, not something to read.
    static func isJustStatus(_ text: String) -> Bool {
        let words = speakable(text).split(whereSeparator: { $0.isWhitespace || $0.isNewline })
        return words.count <= 4 && !text.contains(where: \.isNumber)
    }

    private func flashDone(_ text: String) {
        doneTask?.cancel()
        bubbleLine = text
        doneTask = Task { [weak self] in
            try? await Task.sleep(nanoseconds: 3_000_000_000)
            guard !Task.isCancelled, let self, self.bubbleLine == text, !self.isRunning else { return }
            withAnimation { self.bubbleLine = nil }
        }
    }

    /// Bubble colours the user asked for ("make the bubbles white").
    func setBubbleStyle(background: String?, text: String?) {
        settings.cardBackground = background
        settings.cardText = text
        saveSettings()
        cards.defaultBackground = background
        cards.defaultText = text
    }

    /// Brings the conversation up when the assistant needs the user.
    /// (The live window opens by itself for questions and confirmations.)
    func surface(focus: Bool = false) {
        bubble?.show()
        if focus { setBubbleExpanded(true, focus: true, sound: false) }
    }

    /// Applies the settings that change windows and input right away.
    func applyLiveSettings() {
        if settings.alwaysListen, !ambientMuted, !ambientListening, !voice.isListening { startAmbient() }
        if !settings.alwaysListen, ambientListening { stopAmbient(muted: false) }
        sounds.enabled = settings.soundsEnabled
        realInput.returnCursor = settings.returnCursor
        overlayModel.answerStyle = settings.answerStyle
        overlay?.setVisibleInCapture(settings.showInScreenCapture)
        panel?.panel.sharingType = settings.showInScreenCapture ? .readOnly : .none
        bubble?.setVisibleInCapture(settings.showInScreenCapture)
    }

    // MARK: Derived

    var currentTask: TaskRecord? {
        guard let id = currentTaskID else { return nil }
        return tasks.first { $0.id == id }
    }

    var transcript: [TranscriptEntry] { currentTask?.transcript ?? [] }
    var plan: [PlanStep] { currentTask?.plan ?? [] }

    var statusText: String {
        if voice.isListening { return say("מאזין…", "Listening…") }
        switch phase {
        case .idle: return isRunning ? say("עובד…", "Working…") : say("מוכן", "Ready")
        case .thinking: return say("חושב…", "Thinking…")
        case .acting: return say("פועל על המסך", "Working on the screen")
        case .paused: return say("מושהה – לקחת שליטה", "Paused: you took over")
        case .awaitingConfirmation: return say("ממתין לאישור שלך", "Waiting for your approval")
        case .awaitingAnswer: return say("ממתין לתשובה שלך", "Waiting for your answer")
        }
    }

    var missingPermissions: [String] {
        _ = permissionsVersion
        var missing: [String] = []
        if Permissions.screenRecording != .granted { missing.append(say("הקלטת מסך", "Screen Recording")) }
        if Permissions.accessibility != .granted && !isDryRun { missing.append(say("שליטה במחשב", "Computer Control")) }
        return missing
    }

    // MARK: User input

    func submitDraft() {
        let text = draft.trimmingCharacters(in: .whitespacesAndNewlines)
        draft = ""
        guard !text.isEmpty else { return }
        lastInputWasVoice = false
        handleUserText(text)
    }

    /// Typed or spoken text goes here: a new task, a follow-up, a correction,
    /// an answer, a yes/no, or "stop".
    func handleUserText(_ text: String) {
        if teaching, !VoiceCommands.isStopListening(text) { heardWhileTeaching(text); return }
        if guided(text) { return }
        if VoiceCommands.isStopWatching(text), !watching.isEmpty {
            _ = stopWatching()
            flashLine(say("הפסקתי לעקוב", "Stopped watching"), seconds: 3)
            return
        }
        // "תפסיק להקשיב": the microphone goes off (the task goes on).
        if VoiceCommands.isStopListening(text) {
            if isListeningSession { holdListening() }
            VoiceLog.write("listening stopped by voice")
            flashLine(say("המיקרופון כבוי · לחיצה על העפיפון מפעילה", "The microphone is off · click the kite to turn it on"), seconds: 4)
            return
        }
        // "תפסיק להסתכל": no screen until "אפשר להסתכל".
        if VoiceCommands.isStopLooking(text) {
            stopLooking()
            return
        }
        // (An answer to a question that is already open is taken; what it
        // allows waits with the rest of the task.)
        if blind, pendingConfirmation == nil || VoiceCommands.confirmation(text) == nil {
            if VoiceCommands.isLookAgain(text), isRunning || !blindForSecret { setBlind(false, reason: nil); return }
            if isRunning, VoiceCommands.isStop(text) { stop(); return }
            if blindForSecret {
                if Self.screenIsLocked {
                    replyBriefly(say("המסך נעול", "The screen is locked"))
                    return
                }
                // Held until the password field is left (within a minute), then carried out.
                heldForSecret = (text, Date())
                replyBriefly(say("שדה סיסמה פעיל · אעשה את זה כשתצא ממנו", "A password field is active · I’ll do it when you leave it"))
                return
            }
            replyBriefly(Self.notLookingReply)
            return
        }
        // Nothing is running: say("עצור", "Stop") only clears what is on the screen.
        if !isRunning, VoiceCommands.isStop(text) {
            dismissCallout()
            return
        }
        // While a task runs, what the user says goes to the brain with the
        // context, and the brain decides what it means (wait, go on, stop, a
        // correction). Kitte only held its hands while the words came in.
        if isRunning, isPaused, pendingConfirmation == nil, pendingQuestion == nil { togglePause() }
        // A few words to Kitte when nothing runs ("שומע?", "תודה"): the brain
        // answers them in context, briefly. (During a task they go to the task's brain.)
        if !isRunning, pendingConfirmation == nil, pendingQuestion == nil, SmallTalk.kind(text) != nil {
            brainBrief(text)
            return
        }
        if pendingConfirmation != nil {
            if let yes = VoiceCommands.confirmation(text) {
                resolveConfirmation(yes ? .approve : .deny(reason: VoiceCommands.isStop(text) ? text : nil))
            } else if VoiceCommands.isWait(text) {
                // "רגע": the question is already waiting.
                return
            } else if lastInputWasVoice, VoiceCommands.isUnclearYes(text) {
                // Neither a yes nor a no: the question stays open.
                VoiceLog.write("an unclear answer to the question: still waiting")
                return
            } else {
                // Anything else is a correction: deny and pass it on.
                append(.init(kind: .user, text: text))
                loop?.interject(text)
                resolveConfirmation(.deny(reason: text))
            }
            return
        }
        if pendingQuestion != nil {
            answer(text)
            return
        }
        if isRunning, let loop {
            append(.init(kind: .user, text: "↪︎ " + text))
            showHeardCorrection(text)
            runCorrected = true
            raiseTier(for: text)
            let lesson = text + "\n(The user spoke to you while you work. Understand from the context what they mean: a pause, going on, a stop, a correction, a question about something else (answer it and carry on), and act on it. If it shows a mistake to avoid or a lasting preference, call remember.)"
            if loop.isRunning { loop.interject(lesson); replyDue = true } else { queuedMessage = (text, lesson) }
            releaseSpeechHold()
            return
        }
        if beginsTeaching(text) { return }
        start(text)
    }

    /// `modelText` is what the model gets when it differs from what the
    /// transcript shows (a request that is still being spoken).
    func start(_ text: String, modelText: String? = nil, lesson: [ImagePayload]? = nil) {
        // Every task begins with a look.
        if blind { replyBriefly(Self.notLookingReply); return }
        if !isRunning { lessonRun = lesson != nil; guideNext = nil; Tour.shared.close() }
        if !isRunning { requestAsks = SpeechIntent.wantsAnswer(text) || lesson != nil } else if SpeechIntent.wantsAnswer(text) { requestAsks = true }
        liveLine = nil
        doneTask?.cancel()
        doneLine = nil
        guard missingPermissions.isEmpty else {
            if currentTaskID == nil { newTaskRecord(title: text) }
            append(.init(kind: .error, text: say("חסרות הרשאות: \(missingPermissions.joined(separator: ", ")). פתחתי את המסך להשלמה.", "Missing permissions: \(missingPermissions.joined(separator: ", ")). I opened the window to finish them.")))
            tellMissing([Permissions.Kind.screen, .control].filter { $0.state != .granted })
            return
        }
        var recap: String?
        if loop == nil || currentTaskID == nil {
            // A fresh conversation still knows what was just asked (the user
            // often goes on with "now send it to him").
            recap = shortTerm.recap()
            loop = makeLoop(for: text)  // the user's own words pick the tier, not Kitte's notes
            newTaskRecord(title: text)
        } else if !isRunning, loopProvider?.kind != settings.provider.kind {
            // Another brain was chosen since: it answers from this request on,
            // told what was asked before.
            recap = shortTerm.recap()
            loop = makeLoop(for: text)
        } else if !isRunning, loopProvider != settings.provider {
            let (config, limits) = providerChoice(for: text)
            loop?.use(model: config.model, effort: config.effort)
            loop?.options.limits.maxLongEdge = limits.maxLongEdge
            loopLimits = loop?.options.limits
            loopProvider = settings.provider
        } else {
            raiseTier(for: text)
        }
        guard let loop else { return }
        loop.policy = settings.policy
        if let lesson { loop.attachments = lesson }
        updateCurrent { $0.status = .running }
        append(.init(kind: .user, text: text))
        if !isRunning { isPaused = false; loop.pauseOnStart = false; runBegan = Date(); following = false }
        isRunning = true
        lastFocus = nil
        lastActionPoint = nil
        headedTo = nil
        relistenOnce = false
        // The blocks already on the screen stay: the brain sees them listed and
        // decides (move one aside, close it, or leave it to fade by itself).
        overlayModel.dismissCallout()
        // What the user said is not written back on the screen.
        bubbleLine = lastInputWasVoice ? say("עובד על זה…", "On it…") : text
        if bubbleExpanded, pendingQuestion == nil { setBubbleExpanded(false, sound: false) }
        bubble?.resignFocus()
        panel?.returnFocusToFrontApp()
        if settings.pauseOnUserInput || settings.escapeStops { activity.start() }
        // Typed or spoken, a Hebrew request gets Hebrew notes and answers;
        // what Kitte learned before (lessons, a known path) comes with it.
        if runRequest == nil {
            shortTerm.begin(text)
            runRequest = text
            runRequestForLanguage = text
            runStarted = Date()
            runSteps = []
            pendingStep = nil
            acted = false
            toldToStop = false
            correcting = false
            runCorrected = false
        } else {
            // A new instruction in the middle: this run's path is no longer clean.
            runCorrected = true
        }
        var message = modelText ?? (text + SpeechIntent.languageHint(text))
        if let brief = Memory.briefing(for: text, in: memory) { message += "\n\n" + brief }
        if let recap { message += "\n\n" + recap }
        if !news.isEmpty { message += "\n\n(Since then you told the user by yourself: \(news.joined(separator: "; ")))"; news = [] }
        // Kitte's own notes above are in English; the reply must still be in
        // the user's language, so that comes last.
        if !SpeechIntent.languageHint(text).isEmpty, message.count > (modelText ?? text).count + 60 {
            message += "\n\n(Anything you write to the user: in Hebrew.)"
        }
        runNumber += 1
        sentenceOver = false
        let mine = runNumber
        runTask = Task { [weak self] in
            async let live: Void? = self?.startLive()
            _ = await live
            loop.called = self?.calledByName ?? false
            self?.namedAt = nil // (for these words, not for the next ones)
            loop.beganAfterItsEnd = self?.sentenceOver == true && self?.queuedMessage == nil
            let outcome = await loop.run(message, said: text)
            // (A new task may have begun while this one was still stopping.)
            guard self?.runNumber == mine else { return }
            self?.finish(outcome)
        }
    }

    @ObservationIgnored private var runNumber = 0
    /// The sentence that began this run has ended.
    @ObservationIgnored private var sentenceOver = false
    /// The tier of the conversation now running (quick / standard / deep).
    @ObservationIgnored private(set) var loopTier: RequestTier = .standard
    /// Screenshot size of the running conversation; the live stream matches
    /// it, so its newest frame can go to the model as is.
    @ObservationIgnored private var loopLimits: ImageLimits?
    /// The brain in Settings when the running conversation began.
    @ObservationIgnored private var loopProvider: ProviderConfig?

    /// The model, thinking and screenshot size for a request (Settings ›
    /// "smart model"); the user's own model when it is off.
    private func providerChoice(for request: String) -> (ProviderConfig, ImageLimits) {
        var config = settings.provider
        var limits = settings.imageLimits
        var tier = settings.smartModel ? RequestTier.classify(request) : .standard
        if lessonRun, tier.rank < RequestTier.standard.rank { tier = .standard }
        loopTier = tier
        guard settings.smartModel else { return (config, limits) }
        let choice = tier.choice(base: config)
        config.model = choice.model
        config.effort = choice.effort
        limits.maxLongEdge = min(limits.maxLongEdge, choice.imageEdge)
        VoiceLog.write("tier: \(tier.rawValue) \(choice.model) \(choice.effort) \(limits.maxLongEdge)")
        return (config, limits)
    }

    /// More was said (the rest of the sentence, or a next request in the same
    /// conversation): when it needs a stronger brain than the first words
    /// did, that brain takes over, with the conversation as it is.
    private func raiseTier(for request: String) {
        guard settings.smartModel, let loop, loopProvider?.kind == settings.provider.kind else { return }
        let tier = RequestTier.classify(request)
        guard tier.rank > loopTier.rank else { return }
        let (config, limits) = providerChoice(for: request)
        loop.use(model: config.model, effort: config.effort)
        loop.options.limits.maxLongEdge = limits.maxLongEdge
        loopLimits = loop.options.limits
        if isRunning, settings.liveScreen, !blind { Task { await live.start(display: workDisplay(), limits: loop.options.limits) } }
    }

    /// The system prompt a task started now would get.
    private func currentSystemPrompt() -> String {
        let displays = ScreenCapturer.currentDisplays()
        let cursor = InputController.userCursor()
        let active = displays.firstIndex { $0.frame.contains(cursor) } ?? 0
        return SystemPrompt.build(
            contextNotes: settings.contextNotes.filter(\.enabled).map(\.text) + [Memory.profile(memory), Memory.taughtNames(memory)].compactMap { $0 },
            displays: displays,
            activeIndex: active
        )
    }

    /// Starts the model processes the next request will most likely use
    /// (the quick and the standard tier), so it answers about 2 s sooner.
    @ObservationIgnored private var prewarmTimer: Timer?

    /// Keeps a fresh model process waiting: now, and every five minutes.
    func startPrewarming() {
        warmedFor = settings.provider
        removeOldModelSessions()
        prewarmModels()
        prewarmTimer?.invalidate()
        prewarmTimer = Timer.scheduledTimer(withTimeInterval: 300, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated {
                guard let self, !self.isRunning else { return }
                self.removeOldModelSessions()
                self.prewarmModels()
            }
        }
    }

    /// Removes Kitte's own Claude Code sessions that are more than a day old
    /// (they hold screenshots; the user agreed).
    func removeOldModelSessions() {
        let dir = JSONFileStore.applicationSupport().directory.appendingPathComponent("claude-code", isDirectory: true)
        Task.detached(priority: .utility) {
            let n = await ClaudeCodeProcess.removeOldSessions(workingDirectory: dir, since: .distantPast)
            if n > 0 { await MainActor.run { VoiceLog.write("removed \(n) old model sessions") } }
        }
        // Quick questions (what the user said, who it was for) are not kept past an hour.
        let side = JSONFileStore.applicationSupport().directory.appendingPathComponent("side", isDirectory: true)
        Task.detached(priority: .utility) {
            _ = await ClaudeCodeProcess.removeOldSessions(workingDirectory: side, olderThan: 3600, since: .distantPast)
        }
    }

    func prewarmModels() {
        guard !isDryRun else { return }
        let system = currentSystemPrompt()
        var configs = [settings.provider]
        if settings.smartModel {
            configs = [RequestTier.quick, .standard, .deep].map { tier in
                var c = settings.provider
                let choice = tier.choice(base: c)
                c.model = choice.model
                c.effort = choice.effort
                return c
            }
        }
        for c in configs { SessionFactory.prewarm(config: c, system: system, tools: KitteTools.all) }
        // The quick questions (who was that for? a few words back): ready too.
        TextModel.prewarm(config: askingConfig(), system: AddresseeQuestion.system)
        TextModel.prewarm(config: fastConfig(), system: Self.briefSystem)
    }

    private func makeLoop(for request: String) -> AgentLoop {
        let (provider, limits) = providerChoice(for: request)
        loopLimits = limits
        loopProvider = settings.provider
        capturer.jpegQuality = settings.jpegQuality
        realInput.resetAgentCursor()
        realInput.returnCursor = settings.returnCursor
        var system = currentSystemPrompt()
        if isDryRun {
            dryInput.reset()
            system += "\n\nDRY RUN: the user is previewing you. Mouse and keyboard actions are shown on the screen but NOT performed, so screenshots will not change after them. Do not retry an action because the screen did not change; carry out the plan once and say what you would have done."
        }
        let session = SessionFactory.make(
            config: provider,
            system: system,
            tools: KitteTools.all
        )
        let options = AgentOptions(limits: limits, maxSteps: settings.maxSteps, settleDelay: 0.25)
        let loop = AgentLoop(
            session: session,
            screen: capturer,
            input: isDryRun ? dryInput : realInput,
            delegate: self,
            policy: settings.policy,
            options: options
        )
        loop.elements = axReader
        Pace.note = { VoiceLog.write($0) }
        return loop
    }

    private func finish(_ outcome: AgentOutcome) {
        liveLine = nil
        cards.close(id: "status")
        withAnimation(.spring(response: 0.45, dampingFraction: 0.82)) { statusLine = nil }
        // say("עובד על זה…", "On it…") from the start never outlives the work (a reply of "-" sets nothing else).
        // The bubble is for the work: the working notes in it end with the work
        // (the final words, when they belong there, are flashed below).
        withAnimation { bubbleLine = nil }
        replyDue = false
        if bubbleExpanded, pendingQuestion == nil, draft.isEmpty { setBubbleExpanded(false, sound: false) }
        isRunning = false
        isPaused = false
        correcting = false
        phase = .idle
        activity.stop()
        overlayModel.preview = nil
        overlayModel.confirmTarget = nil
        headTask?.cancel()
        overlayModel.retireCursor(after: 3.5, home: cursorHome)
        runTask = nil
        scheduleLiveStop()
        // Ready for the next request (a process for it starts in the background).
        Task { @MainActor [weak self] in
            try? await Task.sleep(nanoseconds: 1_500_000_000)
            guard let self, !self.isRunning else { return }
            self.prewarmModels()
        }
        if let queued = queuedMessage, case .completed = outcome {
            // Words that arrived as the task was ending: carry on with them.
            queuedMessage = nil
            start(queued.shown, modelText: queued.model)
            return
        }
        queuedMessage = nil
        let anchor = lastFocus ?? lastActionPoint.map { CGRect(x: $0.x - 3, y: $0.y - 3, width: 6, height: 6) }
        if case .completed = outcome, let about = guideNext { acted = true; openGuide(about) }
        if teaching { acted = true } // the user shows something now
        guideNext = nil
        switch outcome {
        case .completed(let text):
            // The final reply (say("סיימתי", "Done")) is not a step of the path.
            let final = Self.firstLine(text)
            while let last = runSteps.last, last == final || last.count <= 2 { runSteps.removeLast() }
            endShortTerm(.done, reply: text)
            learnFromRun(success: true)
            updateCurrent { $0.status = .completed }
            // Words that were not for Kitte end in silence, and the talk they
            // belong to is remembered as a talk with someone else.
            if text.isEmpty, !acted, let said = lastForKitte {
                room.add(said, side: .others)
                engageTask?.cancel()
                engaged = false
            }
            lastForKitte = nil
            if !text.isEmpty || acted { sounds.play(.done) }
            if loop?.endedWithStep == true, !text.isEmpty {
                // "Done", "I'll tell you": a word in the pill, whatever was asked.
                flashDone(Self.firstLine(text))
            } else if loop?.shownCards == true, !cards.isEmpty, !text.isEmpty {
                // The model laid out (or moved) its own blocks: they stay as they
                // are, and its last words come apart, briefly, on the screen.
                if !Self.isJustStatus(text) { replyBriefly(Self.firstLine(Self.speakable(text))) } else { flashDone(Self.firstLine(text)) }
            } else if !text.isEmpty, !acted, !toldToStop, text != "-", SpeechIntent.words(text).count <= 10 {
                // Only conversation, no work ("היי, אתה פה?"): a few words, big on the screen.
                replyBriefly(Self.firstLine(text))
            } else if !text.isEmpty, !requestAsks, Self.isJustStatus(text) || Self.inLanguage(text, of: runRequestForLanguage) == nil {
                // Work orders end quietly: a word in the pill, no message.
                flashDone(Self.firstLine(text))
            } else if settings.resultCallouts, !text.isEmpty {
                // The answer goes on the screen, by the result; the pill only says it is done.
                flashDone(toldToStop ? say("נעצר", "Stopped") : say("סיימתי", "Done"))
                showOnScreen(Self.cardText(text), anchor: anchor)
            } else if !text.isEmpty {
                flashLine(Self.firstLine(text), seconds: min(9, ScreenCard.readingTime(text)))
            }
            resumeConversation()
        case .stopped:
            endShortTerm(.stopped, reply: nil)
            learnFromRun(success: false)
            updateCurrent { $0.status = .stopped }
            flashLine(say("נעצר", "Stopped"), seconds: 3)
        case .failed(let message):
            endShortTerm(.failed, reply: nil)
            learnFromRun(success: false)
            updateCurrent { $0.status = .failed }
            append(.init(kind: .error, text: message))
            sounds.play(.error)
            flashLine("⚠︎ " + message, seconds: 8)
            showOnScreen(message, anchor: nil, isError: true)
        case .stepLimit:
            updateCurrent { $0.status = .stopped }
            append(.init(kind: .notice, text: say("הגעתי למגבלת הצעדים (\(settings.maxSteps)). אפשר להמשיך בהודעה נוספת.", "I reached the step limit (\(settings.maxSteps)). Send another message to go on.")))
        }
        saveTasks()
    }

    /// Stops immediately: cancels the request, releases keys, clears prompts.
    func stop(reason: String = say("נעצר", "Stopped")) {
        partialTimer?.cancel()
        // Words from before the stop start nothing after it.
        earlyTimer?.cancel()
        breathTimer?.cancel()
        early = nil
        sentence += 1
        if teaching { endTeaching(keep: false) }
        if let v = lastVoiceStart, Date().timeIntervalSince(v.at) < 4, isRunning {
            learnAddress(v.text, profile: v.profile, addressed: false)
        }
        lastVoiceStart = nil
        queuedMessage = nil
        guard isRunning else { return }
        loop?.stop()
        runTask?.cancel()
        resolveConfirmation(.deny(reason: "stopped"))
        if let w = answerWaiter { answerWaiter = nil; pendingQuestion = nil; cards.close(id: "answer"); w.resume(returning: nil) }
        append(.init(kind: .notice, text: reason))
    }

    func togglePause() {
        guard let loop, isRunning else { return }
        // (The loop also holds still while the user's hands are busy; that is
        // not a pause, and pausing then must not become "go on".)
        if isPaused {
            loop.pauseOnStart = false
            loop.resume()
            isPaused = false
            append(.init(kind: .notice, text: say("ממשיך", "Going on")))
        } else {
            // (Before its first look the loop has not begun: it begins paused.)
            if loop.isRunning { loop.pause() } else { loop.pauseOnStart = true }
            isPaused = true
            append(.init(kind: .notice, text: say("מושהה", "Paused")))
        }
    }

    /// Working together: when the user clicks, scrolls or types while Kitte
    /// works, Kitte gives them the moment. It holds its next action until the
    /// user has been still for a short while, then looks at the screen again
    /// (they may have fixed or changed something) and carries on by itself.
    /// No "continue" button; Esc, say("עצור", "Stop") and ■ still stop it.
    private func userTookOver() {
        guard isRunning, !takeoverPauseDisabled, let loop, !isPaused else { return }
        if !userYielding {
            userYielding = true
            loop.yieldToUser()
            VoiceLog.write("user working: holding the next action")
        }
        yieldTask?.cancel()
        yieldTask = Task { [weak self] in
            try? await Task.sleep(nanoseconds: UInt64(Self.userQuietSeconds * 1_000_000_000))
            guard !Task.isCancelled, let self, self.userYielding else { return }
            self.userYielding = false
            self.loop?.endYield()
            VoiceLog.write("user still: carrying on")
        }
    }

    /// How long the user's hands must be still before Kitte acts again.
    static let userQuietSeconds = 1.5
    var userYielding = false
    private var yieldTask: Task<Void, Never>?


    func newTask() {
        if isRunning {
            stop(reason: say("נעצר – משימה חדשה", "Stopped: new task"))
            // (Its end may come when it is no longer the current one.)
            updateCurrent { $0.status = .stopped }
        }
        loop = nil
        currentTaskID = nil
        overlayModel.clearAll()
        realInput.resetAgentCursor()
        bubbleLine = nil
        draft = ""
    }

    func selectTask(_ id: UUID) {
        guard !isRunning else { return }
        // Past transcripts are shown read-only; a new message starts a fresh conversation.
        loop = nil
        currentTaskID = id
        showHistory = false
    }

    func deleteTask(_ id: UUID) {
        tasks.removeAll { $0.id == id }
        if currentTaskID == id { newTask() }
        saveTasks()
    }

    // MARK: Confirmation and questions

    func resolveConfirmation(_ decision: ConfirmationDecision) {
        guard let waiter = confirmWaiter else { return }
        confirmWaiter = nil
        if let req = pendingConfirmation {
            let approved = decision == .approve
            append(.init(kind: .notice, text: (approved ? say("✓ אושר: ", "✓ Approved: ") : say("✕ נדחה: ", "✕ Denied: ")) + req.title))
        }
        pendingConfirmation = nil
        overlayModel.confirmTarget = nil
        waiter.resume(returning: decision)
    }

    func answer(_ text: String) {
        guard let waiter = answerWaiter else { return }
        answerWaiter = nil
        pendingQuestion = nil
        cards.close(id: "answer")
        append(.init(kind: .user, text: text))
        waiter.resume(returning: text)
    }

    // MARK: Voice

    // MARK: Always-on listening

    /// Opens the microphone in the background (setting "always listen").
    func startAmbient() {
        guard settings.alwaysListen, !ambientMuted, !ambientListening, !voice.isListening else { return }
        // The apps on this Mac, so their names are heard right.
        let running = NSWorkspace.shared.runningApplications.filter { $0.activationPolicy == .regular }.compactMap(\.localizedName)
        VoiceController.vocabulary = Array((VoiceController.commonNames + running).prefix(90))
        let voice = voice
        let locale = settings.voiceLocale
        ambientListening = true
        watchCalls()
        Task { [weak self] in
            VoiceLog.write("ambient listening on")
            await voice.startContinuous(localeID: locale, onPartial: { text in
                self?.ambientPartial(text)
            }, onUtterance: { text in
                self?.ambientUtterance(text)
            }, onEnd: {
                guard let self else { return }
                self.ambientListening = false
                VoiceLog.write("ambient listening off")
                if let err = self.voice.lastError {
                    // It would only fail again: off, with the reason, until turned on.
                    self.ambientMuted = true
                    self.tellNotHearing(err)
                    return
                }
                // Ended by itself (not muted): open again shortly.
                if self.settings.alwaysListen, !self.ambientMuted {
                    Task { [weak self] in
                        try? await Task.sleep(nanoseconds: 1_000_000_000)
                        self?.startAmbient()
                    }
                }
            })
            if let err = voice.lastError, !voice.isListening {
                self?.ambientListening = false
                self?.ambientMuted = true
                let missing = [Permissions.Kind.microphone, .speech].filter { $0.state != .granted }
                let busy = self?.micApp.map { say("\($0) תופסת את המיקרופון ולא הצלחתי לפתוח אותו. אפשר לכתוב לי, או להפעיל אותי שוב אחר כך.", "\($0) is holding the microphone and I could not open it. Type to me, or turn me on again later.") }
                if missing.isEmpty { self?.tellNotHearing(busy ?? err) } else { self?.tellMissing(missing) }
                VoiceLog.write("ambient failed: \(err)")
            }
        }
    }

    func stopAmbient(muted: Bool) {
        ambientMuted = muted
        engaged = false
        if muted, bubbleLine == Self.greeting { bubbleLine = nil }
        callWatch?.invalidate()
        callWatch = nil
        if ambientListening { voice.stopListening() }
        ambientListening = false
        earlyTimer?.cancel()
        breathTimer?.cancel()
        early = nil
        utteranceCleared = false
        judgedInFlow = false
        judgedForOther = false
        hearing = false
        room = RoomTalk()
        calledAt = nil
    }

    /// Talking with the user: speech counts without the wake word for a while.
    func engage(seconds: Double = 8) {
        if !engaged { VoiceLog.write("engaged") }
        engaged = true
        engageTask?.cancel()
        engageTask = Task { [weak self] in
            while true {
                try? await Task.sleep(nanoseconds: UInt64(seconds * 1_000_000_000))
                guard !Task.isCancelled, let self else { return }
                // Stays open while a task runs (for corrections), not while
                // others keep talking in the room.
                if !self.isRunning { break }
            }
            guard let self, !Task.isCancelled else { return }
            withAnimation { self.engaged = false }
            VoiceLog.write("disengaged")
        }
    }

    /// Said out loud on the screen, and the window to fix it opens: without
    /// this Kitte only looks deaf, or does nothing.
    func tellMissing(_ kinds: [Permissions.Kind]) {
        let names = kinds.map(\.title).joined(separator: ", ")
        VoiceLog.write("missing permissions: \(kinds)")
        bubbleLine = nil
        let deaf = kinds.contains(.microphone) || kinds.contains(.speech)
        showOnScreen(deaf ? say("אני לא שומע: חסרה הרשאה (\(names)). פתחתי חלון להשלמה.", "I can't hear you: a permission is missing (\(names)). I opened a window to finish it.")
                          : say("חסרה לי הרשאה: \(names). פתחתי חלון להשלמה.", "I'm missing a permission: \(names). I opened a window to finish it."),
                     anchor: nil, isError: true, seconds: 20)
        AppDelegate.shared?.showWelcome(at: .permissions)
    }

    private func tellNotHearing(_ text: String, seconds: Double = 15) {
        bubbleLine = nil
        showOnScreen(text, anchor: nil, isError: true, seconds: seconds)
    }

    /// The microphone is open and nothing is heard: opened again once, and if
    /// that does not help the user is told, not left talking to nobody.
    private var hearingChecks = 0
    private func checkHearing() {
        hearingChecks += 1
        if hearingChecks == 2 { VoiceLog.write(voice.channelsLine + micLevelLine) }
        if voice.trouble == .notOpening {
            guard !toldNotOpening else { return }
            toldNotOpening = true
            tellNotHearing(micApp.map { say("קשה לי לשמוע: \($0) תופסת את המיקרופון. מנסה שוב.", "It’s hard for me to hear: \($0) is holding the microphone. Trying again.") }
                           ?? say("המיקרופון עוד לא נפתח. מנסה שוב.", "The microphone has not opened yet. Trying again."), seconds: 6)
            return
        }
        checkHardToHear()
        guard let trouble = voice.trouble, hearingTold < 2 else { return }
        hearingTold += 1
        VoiceLog.write("not hearing (\(trouble)); \(voice.channelsLine)")
        guard hearingTold == 2 else { voice.reopen(); return }
        if trouble != .notOpening, offerLouder() { return }
        switch trouble {
        case .silent: tellNotHearing(say("המיקרופון פתוח, אבל לא מגיע ממנו קול. כדאי לבדוק איזה מיקרופון נבחר בהגדרות המערכת › צליל.", "The microphone is open but no sound comes from it. Check which one is chosen in System Settings › Sound."))
        case .noWords where voice.isNoisy: tellHardToHear(.noise)
        case .notOpening, .noise, .faint: break
        case .noWords: tellNotHearing(micApp.map { say("אני שומע קול, אבל לא מצליח לזהות מילים. ייתכן ש-\($0) תופסת את המיקרופון.", "I hear a voice but can't make out words. \($0) may be holding the microphone.") }
                                      ?? say("אני שומע קול, אבל לא מצליח לזהות מילים. כדאי לכבות ולהדליק את המיקרופון שלי.", "I hear a voice but can't make out words. Try turning my microphone off and on."))
        }
    }
    private var hearingTold = 0
    private var toldNotOpening = false

    /// Words came before, and now there is only noise: the recognition begins
    /// afresh, and if that does not help it is said, once in a while.
    private func checkHardToHear() {
        let toKitte = justCalled || isEngaged && !isRunning || pendingQuestion != nil || pendingConfirmation != nil
        guard let trouble = voice.laterTrouble(toKitte: toKitte) else { hardChecks = 0; return }
        hardChecks += 1
        guard hardChecks > 1 else { voice.refresh(); return }
        // Music or a video in the room: once, until the microphone is opened again.
        guard toKitte ? Date().timeIntervalSince(hardToldAt) > 60 : !hardTold else { return }
        hardTold = true
        VoiceLog.write("hard to hear (\(trouble))" + micLevelLine)
        if trouble == .faint, toKitte, offerLouder() { hardToldAt = Date(); return }
        tellHardToHear(trouble)
    }
    private var hardChecks = 0
    private var hardTold = false
    private var hardToldAt = Date.distantPast

    // MARK: The loudness of the microphone

    /// For the log: a number only.
    private var micLevelLine: String { MicInput.level.map { ", microphone level \(MicVolume.percent($0))%" } ?? "" }

    /// Another app turned the microphone down: Kitte asks to raise it. False
    /// when that is not the trouble, or something else waits for a yes.
    private func offerLouder() -> Bool {
        guard let level = MicInput.level, MicVolume.isLow(level), !micOfferRefused, !isRunning,
              pendingConfirmation == nil, pendingQuestion == nil, pendingMaybe == nil else { return false }
        VoiceLog.write("microphone level \(MicVolume.percent(level))%: offering to raise it")
        bubbleLine = nil
        micOffer = MicVolume.percent(level)
        engage(seconds: 20)
        sounds.play(.wait)
        micOfferTask?.cancel()
        micOfferTask = Task { [weak self] in
            try? await Task.sleep(nanoseconds: 20_000_000_000)
            guard !Task.isCancelled else { return }
            withAnimation { self?.micOffer = nil }
        }
        return true
    }
    private var micOfferTask: Task<Void, Never>?
    /// "No" holds until the microphone is turned on again.
    private var micOfferRefused = false

    func resolveMicOffer(_ yes: Bool) {
        guard micOffer != nil else { return }
        dropMicOffer()
        guard yes else { micOfferRefused = true; return }
        engage()
        let now = setMicrophone(to: MicVolume.good)
        voice.refresh()
        if let now {
            showOnScreen(say("העליתי את המיקרופון ל־\(now)%.", "I raised the microphone to \(now)%."), anchor: nil, seconds: 4)
        } else {
            tellNotHearing(say("לא הצלחתי להעלות את המיקרופון. אפשר לעשות את זה בהגדרות המערכת › צליל › קלט.", "I could not raise the microphone. You can do it in System Settings › Sound › Input."))
        }
    }

    /// Another question came up: a "yes" now is for that one.
    private func dropMicOffer() {
        micOfferTask?.cancel()
        micOffer = nil
    }

    /// The percent it is at now, or nil when this microphone can't be set.
    private func setMicrophone(to level: Double) -> Int? {
        guard MicInput.set(level), let now = MicInput.level.map(MicVolume.percent) else { return nil }
        VoiceLog.write("microphone level set to \(now)%")
        return now
    }

    func microphoneVolume(_ level: Double?) -> String {
        guard let before = MicInput.level else { return "The Mac does not control how loud this microphone is; it may have a button of its own." }
        guard let level else { return "The microphone is at \(MicVolume.percent(before))%." }
        guard let now = setMicrophone(to: level) else { return "It could not be changed; it is at \(MicVolume.percent(before))%." }
        return "The microphone was at \(MicVolume.percent(before))% and is now at \(now)%."
    }

    private func tellHardToHear(_ trouble: HearingTrouble) {
        hardToldAt = Date()
        let why = trouble == .noise ? say("קצת קשה לי לשמוע, יש הרבה רעש ברקע.", "It’s a little hard for me to hear, there is a lot of noise.")
            : micApp.map { say("קצת קשה לי לשמוע, גם \($0) משתמשת במיקרופון.", "It’s a little hard for me to hear, \($0) is using the microphone too.") }
            ?? say("קצת קשה לי לשמוע.", "It’s a little hard for me to hear.")
        tellNotHearing(why + " " + say("כדאי לדבר קרוב יותר, או לכתוב לי.", "Speak closer, or type to me."), seconds: 8)
    }

    private func watchCalls() {
        hearingChecks = 0
        hearingTold = 0
        hardChecks = 0
        toldNotOpening = false
        hardTold = false
        micOfferRefused = false
        callWatch?.invalidate()
        callWatch = Timer.scheduledTimer(withTimeInterval: 3, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated {
                guard let self else { return }
                let apps = MicUsage.otherAppsUsingInput()
                let call = apps.first(where: CallApps.isCall)
                if call != self.callApp { self.callApp = call }
                let app = call ?? apps.first
                if app != self.micApp { self.micApp = app; VoiceLog.write("microphone also used by: \(app ?? "nobody")\(call == nil ? "" : " (a call)")") }
                self.checkHearing()
            }
        }
    }

    /// The user pressed the microphone (or the hotkey) to talk to Kitte: until
    /// they have said something, or half a minute has passed, it is for Kitte,
    /// whatever was said in the room before.
    private var calledAt: Date?
    /// When its name was last heard.
    @ObservationIgnored private var namedAt: Date?
    private var calledByName: Bool { !lastInputWasVoice || !ambientListening || justCalled || namedAt.map { Date().timeIntervalSince($0) < 12 } == true }
    private var justCalled: Bool { calledAt.map { Date().timeIntervalSince($0) < 30 } ?? false }
    private func called() {
        calledAt = Date()
        room = RoomTalk()
    }

    /// The words right after the press, unless they are plainly for someone else.
    private func calledFor(_ text: String) -> Bool {
        guard justCalled else { return false }
        if case .addressed = Addressee.decide(text, context: AddressContext(inCall: callApp != nil, justCalled: true)) { return true }
        return false
    }

    /// The user is in a chat (with people or with another AI): what they say is
    /// often dictated into it, also when it sounds like a request.
    private var inChat: Bool {
        guard !justCalled, pendingConfirmation == nil, pendingQuestion == nil, pendingMaybe == nil, micOffer == nil else { return false }
        return Addressee.isChatApp(NSWorkspace.shared.frontmostApplication?.bundleIdentifier)
    }

    /// Live words in the background: shown and acted on only when they are for us.
    private func ambientPartial(_ said: String) {
        if toldAboutLooking(said, whole: false) { return }
        guard let text = afterTalk(said, whole: false) else { return }
        if teaching || partOfTalk(text, whole: false) { return }
        let wake = Addressee.afterWakeWord(text)
        if wake != nil { namedAt = Date() }
        if wake != nil, !engaged {
            engage()
            sounds.play(.listen)
        }
        // It hears: said at the first word, before it is known who it is for.
        // Once it is understood to be for someone else, the word goes away.
        let others = room.withOthers()
        if !judgedForOther, WorkState.showsListening(toKitte: wake != nil || justCalled || utteranceCleared || (engaged && !others), running: isRunning,
                                                     withOthers: others || (inChat && !isRunning), inCall: callApp != nil,
                                                     score: Addressee.score(text), words: SpeechIntent.words(text).count) { hear() } else { hearing = false }
        holdForWords(text)
        judgeInFlow(text)
        if Pace.quick { judgeAtBreath(text) }
        // Talking with someone else: the brain says whether this is for Kitte.
        // say("עצור", "Stop") still acts at once.
        let calledNow = wake != nil
        if room.withOthers() || inChat, !calledNow, !utteranceCleared, SmallTalk.kind(text) != .hearingCheck, !(isRunning && VoiceCommands.isStop(text)) {
            judgeWhileSpoken(text)
            return
        }
        guard isEngaged else { return }
        let t = wake ?? text
        guard !t.trimmingCharacters(in: .whitespaces).isEmpty else { return }
        // Act while speaking only on words that clearly read as a request (or
        // follow the name). Other talk waits for the whole sentence and the
        // addressee check, so room conversation never starts a task.
        let named = wake != nil
        // ("Stop" and "wait" during a task are held to nothing: hands still first.)
        guard named || utteranceCleared || calledFor(t) || Addressee.score(t) >= 2 || (isRunning && (VoiceCommands.isStop(t) || VoiceCommands.isWait(t))) else { return }
        heardPartial(t)
    }

    #if KITTE_TEST_HOOKS
    /// Test hook (`--glide-demo`): a card appears, then Kitte moves it aside.
    func testGlide() {
        let d = workDisplay().frame
        showCard(ScreenCard(id: "answer", text: say("# סיימתי את המיילים\n- 12 מיילים סווגו\n- 4 משימות נוספו ל־To Do", "# The emails are done\n- 12 emails sorted\n- 4 tasks added to To Do"),
                            placement: .place(.top), display: d, seconds: 12))
        Task { [weak self] in
            try? await Task.sleep(nanoseconds: 2_500_000_000)
            self?.showCard(ScreenCard(id: "answer", text: say("# סיימתי את המיילים\n- 12 מיילים סווגו\n- 4 משימות נוספו ל־To Do", "# The emails are done\n- 12 emails sorted\n- 4 tasks added to To Do"),
                                      placement: .at(CGPoint(x: d.minX + 140, y: d.maxY - 330)), display: d, seconds: 8))
        }
    }

    /// Test hook (`--look-demo`): how long the first look takes, cold and
    /// after the first words of a request. Nothing is kept or sent.
    func testLook() {
        Task {
            @MainActor func look(_ name: String) async {
                let t = Date()
                loopLimits = settings.imageLimits
                loopLimits?.maxLongEdge = 1440
                await startLive()
                let a = Date()
                async let list = axReader.snapshot()
                let shot = try? await capturer.capture(display: workDisplay(), limits: loopLimits!, marks: [])
                let b = Date()
                let n = await list?.elements.count ?? -1
                VoiceLog.write(String(format: "look %@: view %.0f ms, picture %.0f ms, all %.0f ms, %d px, %d controls, live %d, early %d", name,
                                      a.timeIntervalSince(t) * 1000, b.timeIntervalSince(a) * 1000, Date().timeIntervalSince(t) * 1000,
                                      shot?.width ?? 0, n, capturer.liveFramesUsed, axReader.earlyUsed))
            }
            for i in 1...3 {
                await live.stop()
                axReader.dropPrepared()
                await look("cold \(i)")
                await live.stop()
                heardPartial(say("תפתח", "open"))
                try? await Task.sleep(nanoseconds: 700_000_000)
                heardPartial(say("תפתח את", "open the"))
                try? await Task.sleep(nanoseconds: 660_000_000)
                await look("ahead \(i)")
            }
            scheduleLiveStop(after: 1)
            try? await Task.sleep(nanoseconds: 2_000_000_000)
            VoiceLog.write("look: view closed \(!live.isRunning)")
        }
    }

    /// Test hook (`--heard <sec> <text>`): as if the background listener heard it.
    func testHeard(_ text: String) { ambientUtterance(text) }
    #endif

    /// One utterance heard in the background: is it for us?
    private func ambientUtterance(_ said: String) {
        if toldAboutLooking(said, whole: true) {
            partialTimer?.cancel()
            earlyTimer?.cancel()
            breathTimer?.cancel()
            early = nil
            utteranceCleared = false
            judgedInFlow = false
            judgedForOther = false
            utterance = UtteranceTracker()
            spokenEntryID = nil
            return
        }
        guard let text = afterTalk(said, whole: true) else { return }
        partialTimer?.cancel()
        earlyTimer?.cancel()
        breathTimer?.cancel()
        let cleared = utteranceCleared, judged = judgedWords
        utteranceCleared = false
        judgedInFlow = false
        judgedWords = 0
        sentence += 1
        judgedForOther = false
        defer { early = nil }
        if teaching { utterance = UtteranceTracker(); spokenEntryID = nil; heardWhileTeaching(text); return }
        if partOfTalk(text, whole: true) { utterance = UtteranceTracker(); hearing = false; return }
        if saidBeforeAsked(text) { utterance = UtteranceTracker(); return }
        if Tour.shared.isOpen, callApp == nil, GuideTalk.move(text) != nil, guided(text) { utterance = UtteranceTracker(); hearing = false; return }
        let named = Addressee.afterWakeWord(text) != nil
        let context = AddressContext(
            engaged: isEngaged,
            inCall: callApp != nil,
            awaitingAnswer: pendingQuestion != nil || pendingConfirmation != nil || pendingMaybe != nil || micOffer != nil,
            appNames: NSWorkspace.shared.runningApplications.filter { $0.activationPolicy == .regular }.compactMap { $0.localizedName?.lowercased() },
            awaitingYesNo: pendingConfirmation != nil,
            afterTask: !isRunning && lastFinishedAt.map { Date().timeIntervalSince($0) < 120 } == true,
            working: isRunning,
            justCalled: justCalled
        )
        var verdict = Addressee.decideWithTail(text, context: context)
        // How it was said (loudness, pitch): learned from the user's answers.
        let profile = voice.takeSpeechProfile()
        // In a talk with someone else words are not enough, a "כן" that would
        // approve something least of all: the brain reads it in context.
        if cleared {
            verdict = .addressed(text)
        } else if room.withOthers() || inChat, !named, SmallTalk.kind(text) != .hearingCheck, !(isRunning && VoiceCommands.isStop(text)) {
            switch verdict {
            case .addressed(let t): verdict = .maybe(t)
            case .endConversation: verdict = .ignore(reason: "talking to someone else")
            default: break
            }
        }
        if case .addressed(let t) = verdict {
            lastVoiceStart = (t, profile, Date())
            if justCalled { namedAt = Date() }
            // "Do you hear me?" is not yet what they called it for.
            calledAt = justCalled && SmallTalk.kind(t) != nil ? Date() : nil
        }
        if case .ignore(let reason) = verdict {
            // Room talk stays off disk, unless debugging is turned on by hand
            // (defaults write app.kitenotch.kite VoiceDebug -bool YES).
            VoiceLog.write("heard: \(VoiceLog.said(text)) → ignored (\(reason))")
        } else {
            VoiceLog.write("heard: \(VoiceLog.said(text)) → \(VoiceLog.described(verdict))")
        }
        switch verdict {
        case .addressed(let t):
            if micOffer != nil, let yes = VoiceCommands.confirmation(t) {
                resolveMicOffer(yes)
                utterance = UtteranceTracker()
                return
            }
            if let maybe = pendingMaybe, let yes = VoiceCommands.confirmation(t) {
                resolveMaybe(yes ? maybe : nil)
                utterance = UtteranceTracker()
                return
            }
            // Begun on its first words, in a chat or among people: is the whole
            // sentence for Kitte too?
            let among = room.withOthers() || inChat
            // (Out of a chat: when much was said after the words that were judged.)
            let grew = Pace.quick && SpeechIntent.words(text).count >= judged + 6 && judged > 0
            let doubt = cleared && !named && utterance.sent != nil && (among || grew)
            let whole = doubt ? askAddressee(text) : nil
            let opening = saysOpening
            defer { if let whole { takeBackUnlessForKitte(text, whole, began: opening, profile: profile, hold: among) } }
            engage()
            room.add(text, side: .kite)
            lastForKitte = text
            if t.trimmingCharacters(in: .whitespaces).isEmpty {
                // Only the name: show that it hears.
                utterance = UtteranceTracker()
                replyBriefly(say("כן? 👂", "Yes? 👂"))
                return
            }
            heard(t)
        case .maybe(let t):
            utterance = UtteranceTracker()
            // The brain reads it in context; it asks only if it is still unsure.
            judgeAddressee(t, profile: profile, askIfUnsure: pendingConfirmation == nil && pendingQuestion == nil)
        case .ignore:
            utterance = UtteranceTracker()
            hearing = false
            // In a conversation with Kitte (or while it works), word rules do
            // not get the last say: the brain reads the sentence in context.
            let n = SpeechIntent.words(text).count
            let score = Addressee.score(text, appNames: context.appNames)
            if (isEngaged || context.afterTask) && n >= 2 || n >= 2 && n <= 5 && score >= 0 || score >= 1 {
                judgeAddressee(text, profile: profile, askIfUnsure: false)
            } else {
                releaseSpeechHold()
                if n >= 3 { room.add(text, side: .others) }
            }
        case .endConversation:
            utterance = UtteranceTracker()
            engageTask?.cancel()
            engaged = false
            if !isRunning { replyBriefly(say("בכיף 🙂", "Anytime 🙂")) }
            engaged = false
        }
    }

    /// The last words taken as a request without asking the brain.
    private var lastForKitte: String?
    /// The talk around the Mac in the last minutes (memory only, never saved).
    private var room = RoomTalk()
    /// The words being said now were already found to be for Kitte.
    private var utteranceCleared = false
    /// A sentence being judged while it is still said.
    private var early: (text: String, answer: Task<AddresseeQuestion.Answer, Never>)?
    private var earlyTimer: Task<Void, Never>?

    /// Is this sentence for Kitte? Decided by the (fast) brain from the talk
    /// around it, what Kitte is doing and the app in front, not by words.
    private func askAddressee(_ text: String) -> Task<AddresseeQuestion.Answer, Never> {
        if let early, !SpeechIntent.hasNews(sent: early.text, now: text) { return early.answer }
        let recent = (currentTask?.transcript ?? []).suffix(6).filter { [.user, .assistant].contains($0.kind) }
        let ago = recent.last.map { Date().timeIntervalSince($0.date) }
        let front = (NSWorkspace.shared.frontmostApplication?.localizedName ?? "?")
            + (WindowLookup.caretPoint() != nil ? " (a text field is focused there: the user may be dictating into it)" : "")
            + " (if it is a chat, messaging, mail or AI app, the user may be dictating into it)"
            + (callApp == nil && micApp != nil ? ". \(micApp!) also has the microphone open: the user may be dictating into it" : "")
        let question = AddresseeQuestion(
            sentence: text,
            withKitte: (ago ?? .infinity) < 1800 ? recent.map { "\($0.kind == .user ? "User" : "Kitte"): \($0.text.prefix(160))" } : [],
            secondsSinceKitte: ago,
            room: room.described(except: text),
            workingOn: isRunning ? currentTaskRequest : nil,
            kitteAsked: pendingQuestion ?? pendingConfirmation.map { "an approval, yes or no: \($0.title) \($0.detail)" }
                ?? pendingMaybe.map { "\"Did you mean me?\", yes or no, about: \($0)" }
                ?? micOffer.map { "\"The microphone is turned down to \($0)%. Raise it?\", yes or no" },
            front: front, inCall: callApp != nil)
        VoiceLog.write("addressee: asking the brain")
        return Task { [weak self] in
            guard let me = self else { return .unsure }
            let asked = Date(), config = me.askingConfig()
            var reply = await TextModel.complete(config: config, system: AddresseeQuestion.system, prompt: question.prompt, timeout: 15)
            // An account without this model: the one that answers short requests, from now on.
            if reply == nil, config.model != me.fastConfig().model, Date().timeIntervalSince(asked) < 10 {
                reply = await TextModel.complete(config: me.fastConfig(), system: AddresseeQuestion.system, prompt: question.prompt, timeout: 15)
                if reply != nil { me.askFastModel = true }
            }
            let answer = AddresseeQuestion.parse(reply)
            VoiceLog.write("addressee by the brain: \(answer == .kite ? "for Kitte" : answer == .other ? "not for Kitte" : "unsure")")
            return answer
        }
    }

    private func judgeAddressee(_ text: String, profile: SpeechProfile, askIfUnsure: Bool) {
        let asked = askAddressee(text)
        let shown = confirmationShown
        Task { [weak self] in
            let answer = await asked.value
            guard let self else { return }
            // In the middle of a talk with others nothing is asked.
            let askIfUnsure = askIfUnsure && !self.room.withOthers()
            // A question that came up meanwhile was not what this "yes" answered.
            if self.pendingConfirmation != nil, self.confirmationShown != shown, VoiceCommands.confirmation(text) == true { return }
            self.room.add(text, side: answer == .kite ? .kite : answer == .other ? .others : .unclear)
            switch answer {
            case .kite:
                if self.micOffer != nil, let yes = VoiceCommands.confirmation(text) {
                    self.resolveMicOffer(yes)
                    return
                }
                if let maybe = self.pendingMaybe, let yes = VoiceCommands.confirmation(text) {
                    self.resolveMaybe(yes ? maybe : nil)
                    return
                }
                self.engage()
                self.lastForKitte = text
                // Newer words are already being worked on: this sentence goes in by itself.
                if self.utterance.sent != nil { self.lastInputWasVoice = true; self.handleUserText(text) } else { self.heard(text) }
            case .unsure where askIfUnsure && self.addressLearning.settle(text, profile: profile) != false:
                self.releaseSpeechHold()
                self.maybeProfile = profile
                self.askMaybe(text)
            default:
                self.hearing = false
                self.releaseSpeechHold()
            }
        }
    }

    /// Work began while the sentence was still said, and the whole of it may
    /// show it was meant for someone else (dictated to another app, said to
    /// a person): the hands wait for the answer, about a second.
    private func takeBackUnlessForKitte(_ text: String, _ asked: Task<AddresseeQuestion.Answer, Never>, began: Bool, profile: SpeechProfile, hold: Bool = true) {
        guard isRunning else { return }
        let working = loop, mine = runNumber
        if hold { working?.yieldToUser() }
        Task { [weak self] in
            let answer = await asked.value
            guard let self, self.loop === working else { return }
            // (By now this work may be over, and the next one is another matter.)
            if self.isRunning, self.runNumber == mine, answer == .other || (answer == .unsure && began && hold) {
                VoiceLog.write("taken back: the whole sentence was not for Kitte")
                self.lastForKitte = nil
                if began {
                    self.stop(reason: say("זה לא היה בשבילי, עצרתי", "That was not for me, so I stopped"))
                    if answer == .unsure { self.maybeProfile = profile; self.askMaybe(text) }
                } else {
                    working?.interject("[Kitte]: The user's last words (\"\(text.prefix(300))\") were said to someone else, not to you. Leave them, undo nothing, and carry on with the task as it was before them.")
                }
            }
            if hold, !self.userYielding { working?.endYield() }
        }
    }

    /// Asked once in a sentence, while it is still said without a pause: is it
    /// for Kitte? The answer comes in about a second, so the work can start
    /// before the sentence ends.
    private var judgedInFlow = false
    /// How many words the answer that cleared the sentence was about.
    private var judgedWords = 0
    /// Changes with every sentence, and when Kitte is stopped: an answer about
    /// words that are over clears nothing.
    @ObservationIgnored private var sentence = 0
    /// Something on the screen waits for the user's word.
    private var asksUser: Bool { pendingConfirmation != nil || pendingQuestion != nil || pendingMaybe != nil || micOffer != nil }
    /// The words being said now were found to be for someone else.
    private var judgedForOther = false
    private func judgeInFlow(_ text: String) {
        guard settings.actWhileSpeaking, !judgedInFlow, !utteranceCleared, !justCalled, pendingConfirmation == nil, pendingQuestion == nil, pendingMaybe == nil, micOffer == nil,
              Addressee.afterWakeWord(text) == nil, SpeechIntent.words(text).count >= (Pace.quick ? 4 : 5) else { return }
        // In a chat (often dictation) or among people a few words are not
        // enough: those are judged at a breath, and again at the end.
        // (While Kitte works, a change to the work is likely: judged right away.)
        let score = Addressee.score(text)
        if room.withOthers() || inChat {
            guard isRunning, callApp == nil, score >= 1 else { return }
        } else {
            // Already clear by its words, or no sign at all of a request.
            // (Out of a conversation clear words are judged too, or the first
            // request of the day would wait for the end of its sentence.)
            guard score == 1 || (isEngaged && score == 0) || Pace.quick && !isEngaged && score >= 2 else { return }
        }
        judgedInFlow = true
        judgedWords = SpeechIntent.words(text).count
        let asked = askAddressee(text)
        // (A breath, or the end, right after the same words asks nothing again.)
        if Pace.quick { early = (text, asked) }
        let mine = sentence
        Task { [weak self] in
            let answer = await asked.value
            // (A question that came up meanwhile is answered by the whole sentence.)
            guard let self, self.judgedInFlow, self.sentence == mine, !self.asksUser, self.voice.isListening else { return }
            if answer == .other, !self.utteranceCleared { self.judgedForOther = true; self.releaseSpeechHold() }
            guard answer == .kite else { return }
            VoiceLog.write("cleared while speaking")
            self.utteranceCleared = true
            self.engage()
            // Not at the next word: now, with what was said meanwhile.
            if Pace.quick { self.ambientPartial(self.voice.partial) }
        }
    }

    /// Out of a chat, words that are not yet known to be for Kitte are judged at
    /// the first breath and not after the silence that ends a sentence. The same
    /// answer serves the end of the sentence, so nothing is asked twice.
    @ObservationIgnored private var breathTimer: Task<Void, Never>?
    private func judgeAtBreath(_ text: String) {
        breathTimer?.cancel()
        guard settings.actWhileSpeaking, !utteranceCleared, !justCalled, callApp == nil, !room.withOthers(), !inChat,
              pendingConfirmation == nil, pendingQuestion == nil, pendingMaybe == nil, micOffer == nil,
              Addressee.afterWakeWord(text) == nil, SpeechIntent.words(text).count >= 2, SmallTalk.kind(text) == nil,
              !VoiceCommands.isStop(text), !VoiceCommands.isWait(text) else { return }
        let score = Addressee.score(text)
        // In a conversation clear words start without being judged.
        guard isEngaged ? (0...1).contains(score) : score >= 1 else { return }
        let mine = sentence
        breathTimer = Task { [weak self] in
            try? await Task.sleep(nanoseconds: 400_000_000)
            guard !Task.isCancelled, let self, !self.utteranceCleared else { return }
            if !self.isRunning { self.prewarmModels() }
            let asked = self.askAddressee(text)
            self.early = (text, asked)
            let answer = await asked.value
            guard !Task.isCancelled, answer == .kite, self.sentence == mine, !self.asksUser, self.early?.text == text, self.voice.isListening, !self.utteranceCleared else { return }
            VoiceLog.write("cleared at a breath")
            self.judgedWords = SpeechIntent.words(text).count
            self.utteranceCleared = true
            self.engage()
            self.lastPartial = text
            self.lookAhead()
            self.actOnPause(text)
        }
    }

    /// In a talk with someone else, a sentence that sounds like a request is
    /// judged at the first breath, so one for Kitte starts right away.
    private func judgeWhileSpoken(_ text: String) {
        earlyTimer?.cancel()
        guard Addressee.score(text) >= 2 else { return }
        let mine = sentence, asking = asksUser
        earlyTimer = Task { [weak self] in
            try? await Task.sleep(nanoseconds: Pace.quick ? 300_000_000 : 500_000_000)
            guard !Task.isCancelled, let self else { return }
            let asked = self.askAddressee(text)
            self.early = (text, asked)
            let answer = await asked.value
            // Not yet handed over by the end of the sentence. (More of the same
            // sentence takes nothing from the answer: the whole of it is judged
            // again at the end, and what is not for Kitte is taken back.)
            let now = self.voice.partial
            let goesOn = Pace.quick && SpeechIntent.words(text).count >= 4 && !SpeechIntent.words(now).isEmpty
                && Array(SpeechIntent.words(now).prefix(SpeechIntent.words(text).count)) == SpeechIntent.words(text)
            guard self.sentence == mine, asking || !self.asksUser, !Task.isCancelled || goesOn, answer == .kite, self.early?.text == text || goesOn, self.voice.isListening, !self.utteranceCleared else { return }
            self.judgedWords = SpeechIntent.words(text).count
            self.utteranceCleared = true
            self.room.add(text, side: .kite)
            if goesOn, now != text {
                VoiceLog.write("cleared while the sentence goes on")
                self.lastForKitte = text
                self.engage()
                self.ambientPartial(now)
                return
            }
            self.lastForKitte = text
            self.engage()
            self.lastPartial = text
            self.lookAhead()
            self.actOnPause(text)
        }
    }

    static let briefSystem = "You are Kitte, the user's voice assistant on their Mac. \(SystemPrompt.name) The user said a few words to you, not a task. Answer like a friendly person beside them, in their language, in at most 8 words. If it actually asks you to do something, reply only TASK."

    private func judgeAddressee(_ text: String, system: String, prompt: String, askIfUnsure: Bool) {
        VoiceLog.write("addressee: asking the brain")
        Task { [weak self] in
            guard let me = self else { return }
            let reply = await TextModel.complete(config: me.fastConfig(), system: system, prompt: prompt,
                                                 timeout: 15)
            guard let self else { return }
            let r = (reply ?? "").uppercased()
            VoiceLog.write("addressee by the brain: \(r.contains("KITE") ? "for Kitte" : r.contains("OTHER") ? "not for Kitte" : "unsure")")
            if r.contains("KITE") {
                self.engage()
                self.heard(text)
            } else if !r.contains("OTHER"), askIfUnsure {
                self.askMaybe(text)
            }
        }
    }

    /// "Did you mean me?" under the pill, for a few seconds.
    private func askMaybe(_ text: String) {
        dropMicOffer()
        pendingMaybe = text
        engage(seconds: 10)
        maybeTask?.cancel()
        maybeTask = Task { [weak self] in
            try? await Task.sleep(nanoseconds: 10_000_000_000)
            guard !Task.isCancelled, let self else { return }
            // No answer: most likely it was not for Kitte.
            if let t = self.pendingMaybe { self.learnAddress(t, profile: self.maybeProfile, addressed: false) }
            withAnimation { self.pendingMaybe = nil }
        }
    }

    /// The user answered "did you mean me?": run it (text) or drop it (nil).
    func resolveMaybe(_ text: String?) {
        maybeTask?.cancel()
        if let asked = pendingMaybe { learnAddress(asked, profile: maybeProfile, addressed: text != nil) }
        pendingMaybe = nil
        guard let text else { return }
        engage()
        lastInputWasVoice = true
        handleUserText(text)
    }

    /// Push to talk, or (with hands-free on) start and end a conversation.
    func toggleListening() {
        if settings.alwaysListen {
            if ambientListening {
                if engaged || isRunning {
                    stopAmbient(muted: true)
                    sounds.play(.close)
                } else {
                    // Hotkey or mic while listening in the background: "I'm talking to you".
                    called()
                    engage()
                    sounds.play(.listen)
                }
            } else {
                ambientMuted = false
                startAmbient()
                called()
                engage()
                sounds.play(.listen)
                if !looksAgain() { greet() }
            }
            return
        }
        if voice.isListening || conversationActive {
            conversationActive = false
            voice.stopListening()
            return
        }
        conversationActive = settings.handsFree
        beginListening(quiet: false)
        if !looksAgain() { greet() }
    }

    /// Said under the notch only when the user turns the microphone on.
    static var greeting: String { say("מה עושים היום?", "What can I do for you?") }

    /// Told not to look, then turned off and on by the user: a fresh start, and nobody has to
    /// say "you can look" first. (A password field still holds it.)
    private func looksAgain() -> Bool {
        guard notLooking else { return false }
        setBlind(false, reason: say("מסתכל שוב", "Looking again"))
        return true
    }

    private func greet() {
        guard !isRunning, pendingQuestion == nil, pendingConfirmation == nil, pendingMaybe == nil, micOffer == nil else { return }
        flashLine(Self.greeting, seconds: 5)
    }

    /// The kite in the notch: play starts listening (and stays listening,
    /// acting on what is said to Kitte); stop closes the microphone.
    var isListeningSession: Bool { ambientListening || voice.isListening || conversationActive }

    func toggleListeningSession(byUser: Bool = true) {
        if isListeningSession {
            holdListening()
            VoiceLog.write("listening stopped by the user")
        } else {
            let missing = Permissions.Kind.allCases.filter { $0.state == .denied }
            resumeListening()
            called()
            engage(seconds: 20)
            let looks = byUser && looksAgain()
            if !missing.isEmpty { tellMissing(missing) } else if byUser, !looks { greet() }
            VoiceLog.write("listening started by the user")
        }
    }

    /// The shortcut, wherever the user is: off when listening, on when not.
    func switchListening() {
        if !isListeningSession, WindowLookup.focusedIsSecure() {
            // Pressed again in the field: it stays off after it too.
            micOffForSecret.toggle()
            flashLine(micOffForSecret ? say("שדה סיסמה · ההאזנה תופעל אחריו", "Password field · listening starts after it") : say("ההאזנה כבויה", "Listening is off"), seconds: 3)
            return
        }
        toggleListeningSession()
    }

    /// The white stop button: on hold, not listening at all.
    func holdListening() {
        if ambientListening { stopAmbient(muted: true) }
        conversationActive = false
        if voice.isListening { voice.stopListening() }
        if bubbleLine == Self.greeting { bubbleLine = nil }
        sounds.play(.close)
    }

    /// The white microphone button: listening again.
    func resumeListening() {
        if settings.alwaysListen {
            ambientMuted = false
            startAmbient()
            sounds.play(.listen)
        } else {
            conversationActive = settings.handsFree
            beginListening(quiet: false)
        }
    }

    private func beginListening(quiet: Bool) {
        bubble?.show()
        if !quiet { sounds.play(.listen) }
        let voice = voice
        let locale = settings.voiceLocale
        Task { [weak self] in
            self?.utterance = UtteranceTracker()
            self?.stoppedByVoice = false
            VoiceLog.write("listening")
            await voice.startListening(localeID: locale, onPartial: { text in
                self?.heardPartial(text)
            }, onFinal: { text in
                guard self?.saidBeforeAsked(text) != true else { return }
                self?.heard(text)
            }, onEnd: {
                self?.listeningEnded()
            })
            if let err = voice.lastError, !voice.isListening {
                self?.conversationActive = false
                self?.append(.init(kind: .error, text: err))
                self?.bubbleLine = err
            }
        }
    }

    /// The utterance ended. Whatever was not handled during it goes through
    /// the same routing as typed text (task, follow-up, correction, answer,
    /// yes/no, stop).
    private func heard(_ said: String) {
        if !ambientListening, toldAboutLooking(said, whole: true) { partialTimer?.cancel(); utterance = UtteranceTracker(); spokenEntryID = nil; return }
        guard let text = ambientListening ? said : afterTalk(said, whole: true) else { return }
        partialTimer?.cancel()
        VoiceLog.write("final: \(VoiceLog.said(text))")
        if stoppedByVoice { stoppedByVoice = false; utterance = UtteranceTracker(); return }
        if teaching { utterance = UtteranceTracker(); spokenEntryID = nil; heardWhileTeaching(text); return }
        // (In the background this was already asked, with the name still there.)
        if !ambientListening, partOfTalk(text, whole: true) { utterance = UtteranceTracker(); spokenEntryID = nil; return }
        if Tour.shared.isOpen, utterance.sent == nil, GuideTalk.move(text) != nil, guided(text) { utterance = UtteranceTracker(); spokenEntryID = nil; return }
        let begun = utterance.sent != nil
        let step = utterance.end(text)
        VoiceLog.write("end → \(VoiceLog.described(step))")
        // (Also when there is nothing new: the brain may be waiting for more.)
        if begun { sentenceOver = true; loop?.finishedSpeaking() }
        switch step {
        case .none, .stillSpeaking:
            break
        case .smallTalk:
            if isRunning { deliverSpoken(text, final: true) } else { brainBrief(text) }
        case .startTask(let t):
            startSpoken(t)
        case .finished(let t):
            deliverSpoken(t, final: true)
        case .complete(let t):
            if conversationActive, !isRunning, VoiceCommands.isEndConversation(t) {
                conversationActive = false
                sounds.play(.close)
                replyBriefly(say("להתראות 👋", "Bye 👋"))
                return
            }
            lastInputWasVoice = true
            handleUserText(t)
        }
        spokenEntryID = nil
        releaseSpeechHold()
    }

    /// Live words while the user talks. "Stop" acts at once; at each short
    /// pause small talk is answered, and a clear request starts working.
    private func heardPartial(_ said: String) {
        if !ambientListening, toldAboutLooking(said, whole: false) { return }
        // (In the background the words were already told apart.)
        guard let text = ambientListening ? said : afterTalk(said, whole: false) else { return }
        if teaching || !ambientListening && partOfTalk(text, whole: false) { return }
        if !isRunning, SpeechIntent.words(text).count <= 2 { prewarmModels() }
        hear()
        lookAhead()
        if !ambientListening { holdForWords(text) }
        partialTimer?.cancel()
        lastPartial = text
        guard !stoppedByVoice, pendingConfirmation == nil, pendingQuestion == nil else { return }
        actInFlow(text)
        partialTimer = Task { [weak self] in
            // A breath: probably the end. Read the controls meanwhile.
            try? await Task.sleep(nanoseconds: 150_000_000)
            guard !Task.isCancelled else { return }
            if let self, !self.isRunning, !self.blind, !self.isDryRun { self.axReader.prepare() }
            // Words that already say what to do need no longer breath, when the
            // microphone too hears that they stopped (and not only that the
            // next word is late).
            var left = 0.5
            if Pace.quick, self?.isRunning == false || self?.utterance.sent != nil, FirstStep.clarity(text) == .clear {
                while left > 0, !Task.isCancelled, MicLevel.shared.sinceVoice < 0.45 { try? await Task.sleep(nanoseconds: 50_000_000); left -= 0.05 }
                left = 0
            }
            if left > 0 { try? await Task.sleep(nanoseconds: UInt64(left * 1e9)) }
            guard !Task.isCancelled, let self, self.voice.isListening, self.lastPartial == text else { return }
            self.actOnPause(text)
        }
    }

    /// A reflex, not a decision: "תעצור", "רגע", "אל תפרסם" anywhere in what is
    /// being said, and Kitte's hands stop at once. The whole sentence then goes
    /// to the brain, which decides.
    private func holdForWords(_ text: String) {
        lastWordsAt = Date()
        guard isRunning, !isPaused, speechHold == nil, pendingConfirmation == nil, pendingQuestion == nil,
              let kind = VoiceCommands.holdsHands(text) else { return }
        // "תפתח רגע את…" in the sentence that began the work is only a filler,
        // and among people it is said to them.
        if kind == .soft, saysOpening || room.withOthers() { return }
        VoiceLog.write("hands held while the user speaks")
        handsHeld = true
        if kind == .strong { toldToStop = true }
        hear()
        loop?.yieldToUser()
        speechHold = Task { [weak self] in
            // Nothing came of it (not for Kitte): carry on.
            let began = Date()
            while let last = self?.lastWordsAt, Date().timeIntervalSince(last) < 8, Date().timeIntervalSince(began) < 30 {
                try? await Task.sleep(nanoseconds: 300_000_000)
                guard !Task.isCancelled else { return }
            }
            self?.releaseSpeechHold()
        }
    }
    @ObservationIgnored private var lastWordsAt = Date.distantPast

    /// The words being said now are the ones that began the task.
    private var saysOpening: Bool {
        spokenEntryID.flatMap { id in transcript.first { $0.id == id } }?.text.hasPrefix("↪︎ ") == false
    }

    /// No pause needed: the first clear words of a request start the work.
    private func actInFlow(_ text: String) {
        guard settings.actWhileSpeaking, !mayAskForGuide(text) else { return }
        let step = utterance.flow(text, waited: loop?.wantsWords == true)
        guard step != .none else { return }
        VoiceLog.write("flow: \(VoiceLog.said(text)) → \(VoiceLog.described(step))")
        switch step {
        case .startTask(let t):
            utteranceCleared = ambientListening
            startSpoken(t)
        case .stillSpeaking(let t): deliverSpoken(t, final: false)
        default: break
        }
    }

    /// "What can you do… about this error?": known only at the end.
    private func mayAskForGuide(_ text: String) -> Bool { !isRunning && utterance.sent == nil && (GuideTalk.maybe(text) || Tour.shared.isOpen && GuideTalk.move(text) != nil) }

    private func actOnPause(_ text: String) {
        if mayAskForGuide(text) { return }
        let step = utterance.pause(text, minWords: settings.actWhileSpeaking ? 3 : Int.max)
        if step != .none { VoiceLog.write("pause: \(VoiceLog.said(text)) → \(VoiceLog.described(step))") }
        switch step {
        case .smallTalk: if !isRunning { brainBrief(text) }
        case .startTask(let t): startSpoken(t)
        case .stillSpeaking(let t): deliverSpoken(t, final: false)
        case .none, .finished, .complete: break
        }
    }

    /// Words taken as a correction mid-task are shown at once in the status
    /// bubble, so speech that was not meant for Kitte never changes a task
    /// unseen (the user can say say("עצור", "Stop") or press Esc).
    private func showHeardCorrection(_ text: String) {
        turnToCorrection()
        guard lastInputWasVoice else { return }
        _ = text
        showStatus(say("↪︎ מעדכן לפי מה שאמרת", "↪︎ Adjusting to what you said"))
    }

    /// The first words of a spoken request: start now (or correct the task in progress).
    private func startSpoken(_ text: String) {
        lastInputWasVoice = true
        if beginsTeaching(text) { return }
        if VoiceCommands.isStopListening(text) || VoiceCommands.isStopLooking(text) || VoiceCommands.isStopWatching(text) && !watching.isEmpty || blind {
            handleUserText(text)
            return
        }
        if isRunning, let loop, loop.isRunning {
            append(.init(kind: .user, text: "↪︎ " + text))
            spokenEntryID = transcript.last?.id
            showHeardCorrection(text)
            raiseTier(for: text)
            loop.interject(text)
            replyDue = true
        } else if !isRunning {
            start(text, modelText: SpeechIntent.earlyTask(text))
            spokenEntryID = transcript.last { $0.kind == .user }?.id
        } else {
            queuedMessage = (text, text)
        }
    }

    /// More of the same utterance: update the transcript line and tell the
    /// model without stopping the step it is on.
    /// The words being said now are a side question (not for the task).
    private var sideUtterance = false

    private func deliverSpoken(_ text: String, final: Bool) {
        if sideUtterance {
            if final { sideUtterance = false; answerOnSide(text) }
            return
        }
        if let id = spokenEntryID {
            updateCurrent { task in
                if let i = task.transcript.firstIndex(where: { $0.id == id }) {
                    task.transcript[i].text = task.transcript[i].text.hasPrefix("↪︎ ") ? "↪︎ " + text : text
                }
            }
        }
        let message = final ? SpeechIntent.finished(text) : SpeechIntent.stillSpeaking(text)
        raiseTier(for: text)
        // What is remembered of the request is all of it, not its first words.
        let opening = spokenEntryID.flatMap { id in transcript.first { $0.id == id } }?.text.hasPrefix("↪︎ ") == false
        if opening, runRequest != nil {
            runRequest = text
            runRequestForLanguage = text
            shortTerm.said(text)
        }
        if let loop, loop.isRunning {
            // Lessons that fit the whole request (the first words had fewer).
            let brief = final && opening ? Memory.briefing(for: text, in: memory).map { "\n\n" + $0 } ?? "" : ""
            loop.note(message + brief, said: text)
        } else if isRunning {
            queuedMessage = (text, message)
        } else if final {
            start(text, modelText: message)
        }
    }

    /// Not looking at the screen (asked by the user, or a password field).
    private(set) var blind = false
    private var pausedForBlind = false

    /// Asked by the user, and not only a password field: said until it ends.
    var notLooking: Bool { blind && !blindForSecret }
    static var notLookingLine: String { say("לא מסתכל על המסך · אמור ״אפשר להסתכל״", "Not looking at the screen · say “you can look”") }
    static var notLookingReply: String { say("אני לא מסתכל עכשיו · אמור ״אפשר להסתכל״", "I’m not looking right now · say “you can look”") }

    private func stopLooking() {
        // Asked for in a password field: it lasts after the field too.
        blindForSecret = false
        toldToStop = false
        if blind { VoiceLog.write("not looking at the screen, as asked") }
        setBlind(true, reason: nil)
        bubbleLine = nil
        releaseSpeechHold()
    }

    /// The words that stopped the looking before the sentence was over.
    @ObservationIgnored private var stoppedInFlow: String?

    /// "Stop looking" and "you can look" come before anything else, also in a
    /// call and among people: nobody waits for the end of a sentence, or for
    /// the brain, with a card number on the screen. True when the words were that.
    private func toldAboutLooking(_ text: String, whole: Bool) -> Bool {
        guard !teaching else { return false }
        let toKitte = Addressee.afterWakeWord(text) != nil || !ambientListening || justCalled || isEngaged && callApp == nil && !room.withOthers()
        if VoiceCommands.isStopLooking(text, plainly: !toKitte) {
            if !notLooking { stoppedInFlow = text; stopLooking() }
            if whole { stoppedInFlow = nil }
            return true
        }
        guard whole else { return false }
        // The same sentence went on to be about something else ("stop looking for
        // flights"). Any other one, or one heard differently, leaves it as it is.
        let before = stoppedInFlow
        stoppedInFlow = nil
        if let before, notLooking, text.hasPrefix(before) {
            setBlind(false, reason: nil)
        } else if notLooking, VoiceCommands.isLookAgainPlainly(text) {
            setBlind(false, reason: say("מסתכל שוב", "Looking again"))
            return true
        }
        return false
    }

    func setBlind(_ on: Bool, reason: String?) {
        guard on != blind else { return }
        blind = on
        VoiceLog.write(on ? "not looking at the screen" : "looking again")
        if on {
            axReader.dropPrepared()
            if isRunning, !isPaused { togglePause(); pausedForBlind = true }
            Task { await live.stop() }
        } else if pausedForBlind {
            pausedForBlind = false
            if isRunning, isPaused { togglePause() }
        }
        if let reason { flashLine(reason, seconds: 4) }
    }

    /// A password field has focus: Kitte neither looks nor listens until it is left.
    private var secureTimer: Timer?
    private var micOffForSecret = false
    private var heldForSecret: (text: String, at: Date)?

    static var screenIsLocked: Bool {
        (CGSessionCopyCurrentDictionary() as? [String: Any])?["CGSSessionScreenIsLocked"] as? Bool == true
    }
    private var blindForSecret = false
    private var toldOfSecret = false

    func watchPasswordFields() {
        secureTimer?.invalidate()
        secureTimer = Timer.scheduledTimer(withTimeInterval: 0.6, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.checkPasswordField() }
        }
    }

    private func checkPasswordField() {
        let secure = WindowLookup.focusedIsSecure()
        if !secure { toldOfSecret = false }
        if secure, !blindForSecret {
            // Told not to look anyway: said once, not over and over.
            if toldOfSecret, blind, !isListeningSession { return }
            toldOfSecret = true
            blindForSecret = !blind
            if blindForSecret { setBlind(true, reason: nil) }
            if isListeningSession { micOffForSecret = true; holdListening() }
            flashLine(say("שדה סיסמה · Kitte לא מסתכל ולא מקשיב", "Password field · Kitte is not looking or listening"), seconds: 3)
            VoiceLog.write("password field: not looking or listening")
        } else if !secure, blindForSecret || micOffForSecret {
            if blindForSecret { blindForSecret = false; setBlind(false, reason: nil) }
            if micOffForSecret {
                micOffForSecret = false
                if !isListeningSession { toggleListeningSession(byUser: false) }
                calledAt = nil // Opened by itself, not by the user.
            }
            VoiceLog.write("password field left")
            if let held = heldForSecret {
                heldForSecret = nil
                if Date().timeIntervalSince(held.at) < 60, !Self.screenIsLocked { handleUserText(held.text) }
            }
        }
    }

    #if KITTE_TEST_HOOKS
    /// Test hook: the first words of a spoken request, then the whole of it.
    func testSpoken(first: String, full: String, after seconds: Double) {
        VoiceLog.write("test: spoken start")
        startSpoken(first)
        Task { @MainActor [weak self] in
            try? await Task.sleep(nanoseconds: UInt64(seconds * 1_000_000_000))
            VoiceLog.write("test: spoken end")
            self?.deliverSpoken(full, final: true)
            self?.spokenEntryID = nil
        }
    }
    #endif

    /// The request the running task started with.
    private var currentTaskRequest: String {
        transcript.first { $0.kind == .user }?.text ?? ""
    }

    /// A quick question during a task: its own short model call, its own
    /// card; the task is not touched.
    func answerOnSide(_ question: String) {
        VoiceLog.write("side question while working: \(VoiceLog.said(question))")
        let task = currentTaskRequest
        let display = workDisplay().frame
        showCard(ScreenCard(id: "side", text: "… " + question, fontSize: 17, maxWidth: 380, placement: .place(.bottom), display: display, ring: false, seconds: 30, isError: false))
        Task { [weak self] in
            guard let me = self else { return }
            let reply = await TextModel.complete(config: me.fastConfig(), system: SideQuestion.systemPrompt(task: task), prompt: question,
                                                 timeout: 30)
            guard let self else { return }
            let text = reply ?? say("לא הצלחתי לענות על זה עכשיו", "I couldn’t answer that right now")
            VoiceLog.write("side answer: \(VoiceLog.said(text))")
            self.showCard(ScreenCard(id: "side", text: text, fontSize: 19, maxWidth: 420, placement: .place(.bottom), display: display, ring: false, seconds: ScreenCard.readingTime(text) + 2, isError: reply == nil))
        }
    }

    /// A few words said to Kitte with nothing running: the fast brain answers,
    /// knowing the recent conversation.
    private func brainBrief(_ text: String) {
        let recent = (currentTask?.transcript ?? []).suffix(4)
            .filter { [.user, .assistant].contains($0.kind) }
            .map { "\($0.kind == .user ? "User" : "Kitte"): \($0.text.prefix(160))" }.joined(separator: "\n")
        let system = Self.briefSystem
        Task { [weak self] in
            guard let me = self else { return }
            let reply = await TextModel.complete(config: me.fastConfig(), system: system,
                                                 prompt: (recent.isEmpty ? "" : "Recent conversation:\n\(recent)\n\n") + "The user said: \(text)",
                                                 timeout: 15)
            guard let self else { return }
            let r = (reply ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
            if r.isEmpty { self.replyBriefly("👂"); return }
            if r.uppercased().hasPrefix("TASK") { self.start(text); return }
            self.replyBriefly(r)
        }
    }

    /// A few words, right away, on the screen: no model, no screen work.
    func replyBriefly(_ text: String) {
        VoiceLog.write("brief reply: \(VoiceLog.said(text))")
        if ambientListening { engage(seconds: 12) }
        relistenOnce = lastInputWasVoice || voice.isListening
        // Once, in the message under the notch (a card on the screen as well
        // used to cover it).
        let display = workDisplay().frame
        // Still drawing on the screen: the words come once the drawing is done.
        let drawingLeft = max(overlayModel.scheduleEnd.timeIntervalSinceNow, cards.drawingLeft)
        if drawingLeft > 0.1 {
            Task { @MainActor [weak self] in
                try? await Task.sleep(nanoseconds: UInt64((drawingLeft + 0.2) * 1_000_000_000))
                self?.showBrief(text, display: display)
            }
            return
        }
        showBrief(text, display: display)
    }

    private func showBrief(_ text: String, display: CGRect) {
        showCard(ScreenCard(id: "brief", text: text, fontSize: 20, bold: true, maxWidth: 460, placement: .place(.top),
                            display: display, ring: false, seconds: SpeechIntent.words(text).count <= 6 ? 4.5 : min(9, ScreenCard.readingTime(text)), isError: false))
    }

    /// A short line in the message under the notch, gone after a moment.
    func flashLine(_ text: String, seconds: Double) {
        doneTask?.cancel()
        bubbleLine = text
        doneTask = Task { [weak self] in
            try? await Task.sleep(nanoseconds: UInt64(seconds * 1_000_000_000))
            guard !Task.isCancelled, let self, self.bubbleLine == text, !self.isRunning else { return }
            withAnimation { self.bubbleLine = nil }
        }
    }

    private func listeningEnded() {
        if settings.alwaysListen, !ambientMuted {
            // Push-to-talk ended: go back to listening in the background.
            Task { [weak self] in
                try? await Task.sleep(nanoseconds: 300_000_000)
                self?.startAmbient()
            }
            return
        }
        if relistenOnce, !conversationActive {
            // After a quick "yes, I hear you" the user usually goes on talking.
            relistenOnce = false
            if utterance.sent == nil, !isRunning {
                Task { [weak self] in
                    try? await Task.sleep(nanoseconds: 250_000_000)
                    guard let self, !self.voice.isListening else { return }
                    self.beginListening(quiet: true)
                }
            }
            return
        }
        guard conversationActive else { return }
        Task { [weak self] in
            try? await Task.sleep(nanoseconds: 400_000_000)
            guard let self, self.conversationActive, !self.voice.isListening else { return }
            self.beginListening(quiet: true)
        }
    }

    /// No spoken replies: answers are shown on the screen. In a hands-free
    /// conversation, listening simply starts again.
    /// When the last task ended: a "go on" soon after belongs to it.
    private var lastFinishedAt: Date?

    private func resumeConversation() {
        lastFinishedAt = Date()
        // The user started listening: the talk goes on after the answer.
        if ambientListening { engage(seconds: 30); return }
        guard conversationActive, !isRunning, !voice.isListening else { return }
        beginListening(quiet: true)
    }

    // MARK: Live screen and on-screen replies

    /// Starts the live view of the display the task works on.
    private func startLive() async {
        liveStopTask?.cancel()
        guard settings.liveScreen else {
            capturer.live = nil
            await live.stop()
            return
        }
        capturer.live = live
        await lookingAhead?.value
        await live.start(display: workDisplay(), limits: loopLimits ?? settings.imageLimits)
    }

    @ObservationIgnored private var lookingAhead: Task<Void, Never>?

    /// The user is saying something to Kitte: open the live view now, so the
    /// task starts with a picture in hand. It stays in memory on this Mac, and
    /// closes shortly if no task comes of it.
    private func lookAhead() {
        guard !isRunning, !blind, !isDryRun, settings.liveScreen, missingPermissions.isEmpty, !Self.screenIsLocked else { return }
        scheduleLiveStop(after: 10)
        guard lookingAhead == nil else { return }
        var limits = settings.imageLimits
        if settings.smartModel { limits.maxLongEdge = min(limits.maxLongEdge, RequestTier.standard.choice(base: settings.provider).imageEdge) }
        axReader.lastChange = { [weak self] in
            guard let self, self.live.isRunning else { return nil }
            return self.live.box.lastChange(area: EarlyLook.smallChange)
        }
        let display = workDisplay()
        lookingAhead = Task { [weak self] in
            await self?.live.start(display: display, limits: limits)
            guard let self else { return }
            self.lookingAhead = nil
            if self.blind { await self.live.stop() }
        }
    }

    /// The display the agent works on (or the one with the user's pointer).
    private func workDisplay() -> DisplayInfo {
        if let loop, !loop.displays.isEmpty, loop.displays.indices.contains(loop.activeIndex) {
            return loop.displays[loop.activeIndex]
        }
        let displays = ScreenCapturer.currentDisplays()
        let cursor = InputController.userCursor()
        return displays.first { $0.frame.contains(cursor) } ?? displays.first { $0.isMain } ?? displays[0]
    }

    /// Keeps the stream for a short while (a follow-up is likely), then stops it.
    private func scheduleLiveStop(after seconds: Double = 30) {
        liveStopTask?.cancel()
        liveStopTask = Task { [weak self] in
            try? await Task.sleep(nanoseconds: UInt64(seconds * 1_000_000_000))
            guard !Task.isCancelled, let self, !self.isRunning else { return }
            self.axReader.dropPrepared()
            await self.live.stop()
        }
    }

    /// The reply, as a card on the screen by the result (or at the top of
    /// the work display). A click elsewhere or Esc closes it unless the user
    /// pinned or moved it.
    private func showOnScreen(_ text: String, anchor: CGRect?, isError: Bool = false, seconds: Double? = nil) {
        let display = workDisplay().frame
        let card = ScreenCard(
            id: "answer",
            text: text,
            fontSize: anchor == nil ? 21 : 19,
            maxWidth: anchor == nil ? 480 : 420,
            placement: anchor.map { .near($0) } ?? answerPlace.flatMap { $0.until > Date() ? $0.placement : nil } ?? .place(.top),
            display: display,
            ring: false,
            seconds: seconds ?? ScreenCard.readingTime(text),
            isError: isError
        )
        showCard(card)
    }

    /// What the assistant is doing, in a small bubble under the pill (the
    /// agent's own bubble "status": it moves away when the agent works there).
    private func showStatus(_ text: String) {
        withAnimation(.spring(response: 0.45, dampingFraction: 0.82)) { statusLine = Self.shortStatus(text) }
    }

    /// A few words for the step bubble: the first clause, at most ~32 letters.
    static func shortStatus(_ text: String) -> String {
        let line = firstLine(text).trimmingCharacters(in: .whitespaces)
        let clause = line.split(whereSeparator: { ".:;–—,".contains($0) }).first.map(String.init) ?? line
        let short = clause.trimmingCharacters(in: .whitespaces)
        return short.count > 32 ? String(short.prefix(31)).trimmingCharacters(in: .whitespaces) + "…" : short
    }

    /// The pill is folded into a glass circle holding the kite (arriving or leaving).
    var pillAsKitte = false

    /// Plays minimise / restore: the kite flies between the Dock and the pill.
    var minimizeAnimation: ((Bool) -> Void)?

    func dismissCallout() {
        cards.closeLoose()
        overlayModel.dismissCallout()
    }

    /// "לחיצה (700, 619)" → "לחיצה": the cursor already shows where.
    static func cursorLabel(_ summary: String) -> String {
        summary.replacingOccurrences(of: #"\s*\(-?\d+, ?-?\d+\)"#, with: "", options: .regularExpression)
    }

    /// What of the model's words goes on the screen: lines about positions
    /// ("icon at ~700,1200") are left out.
    static func screenNote(_ text: String) -> String? {
        let lines = speakable(text).split(whereSeparator: \.isNewline).map { $0.trimmingCharacters(in: .whitespaces) }
        let kept = lines.filter { !$0.isEmpty && $0.range(of: #"\d{2,4}\s*,\s*\d{2,4}"#, options: .regularExpression) == nil }
        return kept.isEmpty ? nil : kept.joined(separator: "\n")
    }

    /// A Hebrew request gets Hebrew step messages only: a stray English
    /// thought of the model ("now bring TextEdit forward") stays off screen.
    static func inLanguage(_ note: String, of request: String?) -> String? {
        guard let request, request.range(of: #"\p{Hebrew}"#, options: .regularExpression) != nil else { return note }
        let lines = note.split(whereSeparator: \.isNewline).filter { $0.range(of: #"\p{Hebrew}"#, options: .regularExpression) != nil }
        return lines.isEmpty ? nil : lines.joined(separator: "\n")
    }

    static func firstLine(_ text: String) -> String {
        let line = text.split(whereSeparator: \.isNewline).first.map(String.init) ?? text
        return line.replacingOccurrences(of: #"[*_`#>]"#, with: "", options: .regularExpression)
    }

    /// The final reply for its bubble: Markdown kept (headings, bullets), only
    /// quote marks and emphasis characters the card does not draw are removed.
    static func cardText(_ text: String) -> String {
        text.replacingOccurrences(of: #"(?m)^>\s?"#, with: "", options: .regularExpression)
            .replacingOccurrences(of: "__", with: "")
    }

    static func speakable(_ text: String) -> String {
        let plain = text.replacingOccurrences(of: #"[*_`#>]"#, with: "", options: .regularExpression)
        return plain.count > 600 ? String(plain.prefix(600)) : plain
    }

    // MARK: Drawing

    func setDrawing(_ on: Bool) {
        overlay?.setDrawing(on)
        if !on, !overlayModel.userMarks.isEmpty {
            append(.init(kind: .notice, text: say("סימנת \(overlayModel.userMarks.count) סימונים – הם יופיעו בצילומי המסך שהעוזר מקבל.", "You made \(overlayModel.userMarks.count) marks. Kitte will see them on the screen.")))
        }
    }

    func clearMarks() {
        overlayModel.userMarks = []
        overlayModel.assistantMarks = []
    }

    // MARK: AgentDelegate

    func agentEvent(_ event: AgentEvent) {
        switch event {
        case .brainTrouble(let trouble):
            if brainTrouble != trouble { VoiceLog.write("brain out of reach: \(trouble.map { "\($0)" } ?? "answers again")") }
            brainTrouble = trouble
        case .following(let on): followTalk(on)
        case .phase(let p):
            phase = p
            brainTrouble = nil
            if p == .thinking { VoiceLog.write("brain asked") }
        case .assistantText(let raw):
            // The "@x1,y1,x2,y2" place of the answer is for Kitte, not for reading.
            let t = AgentLoop.splitAnchor(raw).1.trimmingCharacters(in: .whitespacesAndNewlines)
            VoiceLog.write("model: \(VoiceLog.said(t))")
            // On the screen only in the user's language: a Hebrew user never
            // sees an English working note ("Enough to summarize..."), not even
            // in the task history, where it is kept as a hidden thought.
            let shown = settings.language != .hebrew || t.contains(where: { ("\u{05D0}"..."\u{05EA}").contains($0) })
            if (shown && Self.inLanguage(t, of: runRequest) != nil) || !isRunning {
                append(.init(kind: .assistant, text: t))
            } else if settings.provider.showThinking {
                append(.init(kind: .thinking, text: t))
            }
            // (While the user still talks it is not an answer yet.)
            if replyDue, isRunning, shown, !hearing, !following, SpeechIntent.words(t).count >= 4 {
                // Its answer to what the user just said: on the screen, as an answer.
                replyDue = false
                showOnScreen(Self.cardText(t), anchor: nil)
                break
            }
            if shown, !isRunning { bubbleLine = Self.firstLine(t) }
            if SystemPrompt.stepNotes, isRunning, shown, let note = Self.screenNote(t).flatMap({ Self.inLanguage($0, of: runRequest) }) {
                liveLine = Self.firstLine(note)
                // A step of the path only once an action follows it; the
                // final reply ("21.6 GB פנויים") is an answer, not a step.
                pendingStep = liveLine
                shortTerm.step(liveLine!)
                try? store.save(shortTerm, to: ShortTermMemory.fileName)
                showStatus(liveLine!)
            }
            // The step is shown once, in the status bubble under the bar (not
            // again next to the cursor, which keeps only its short label).
        case .thinking(let t):
            if settings.provider.showThinking { append(.init(kind: .thinking, text: t)) }
        case .actionStarted(let id, let summary, let symbol, let risk):
            if symbol != "hourglass" { // not only a wait
                acted = true
                toldToStop = false
                correctionTaken()
            }
            // The path to remember: which apps, sites and menus, never what was typed.
            if !SystemPrompt.stepNotes, isRunning, ["app.badge", "safari", "filemenu.and.selection"].contains(symbol) {
                pendingStep = summary
                shortTerm.step(summary)
                try? store.save(shortTerm, to: ShortTermMemory.fileName)
            }
            if let step = pendingStep, isRunning {
                if runSteps.last != step { runSteps.append(step) }
                pendingStep = nil
            }
            VoiceLog.write("action: \(LogPrivacy.action(summary, debug: VoiceLog.debug))")
            append(.init(kind: .action, text: summary, symbol: symbol, risk: risk.rawValue, ref: id))
        case .actionFinished(let id, let success, let message):
            updateCurrent { task in
                if let i = task.transcript.lastIndex(where: { $0.ref == id }) {
                    task.transcript[i].success = success
                    if let message { task.transcript[i].text += " – \(message)" }
                }
            }
        case .plan(let steps):
            updateCurrent { $0.plan = steps }
        case .screenshot(let display, _, _):
            VoiceLog.write("looked")
            activeDisplay = display
        case .displaySwitched(let d):
            append(.init(kind: .notice, text: say("עובר למסך: \(d.name)", "Switching to display: \(d.name)")))
            if settings.liveScreen { Task { await live.start(display: d, limits: self.loopLimits ?? self.settings.imageLimits) } }
        case .usage(let u):
            updateCurrent { $0.inputTokens = u.inputTokens; $0.outputTokens = u.outputTokens }
        case .notice(let t):
            append(.init(kind: .notice, text: t))
        case .focusRegion(let rect):
            lastFocus = rect
        }
    }

    /// When the approval now waiting came up.
    private var confirmationShown = Date.distantPast

    /// A "yes" that began before the question was on the screen answered
    /// something else: it approves nothing.
    private func saidBeforeAsked(_ text: String) -> Bool {
        guard pendingConfirmation != nil, VoiceCommands.confirmation(text) == true, let began = voice.lastSpeechBegan,
              began < confirmationShown.addingTimeInterval(0.3) else { return false }
        VoiceLog.write("a yes from before the question: left out")
        return true
    }

    func confirm(_ request: ConfirmationRequest) async -> ConfirmationDecision {
        VoiceLog.write("asking the user to approve (\(request.risk)): \(request.reasons.joined(separator: "; ")) · front \(FrontApp.context().frontmostBundleID ?? "?")")
        if let waiter = confirmWaiter { waiter.resume(returning: .deny(reason: "superseded")) }
        dropMicOffer()
        pendingConfirmation = request
        confirmationShown = Date()
        overlayModel.confirmTarget = request.target
        surface()
        sounds.play(.wait)
        return await withCheckedContinuation { confirmWaiter = $0 }
    }

    /// The user spoke while Kitte works: the brain's next words to them are an
    /// answer, shown on the screen, not a step in the notch.
    private var replyDue = false

    func ask(_ question: String) async -> String? {
        // They are talking to someone: a question waits for a quiet moment.
        var waited = 0.0
        while waited < 20, isRunning, loop?.isStopping != true, room.withOthers(), !voice.partial.trimmingCharacters(in: .whitespaces).isEmpty {
            try? await Task.sleep(nanoseconds: 300_000_000)
            waited += 0.3
        }
        guard isRunning, loop?.isStopping != true else { return nil }
        dropMicOffer()
        pendingQuestion = question
        // The question itself goes on the screen, like any answer; the notch only waits.
        showOnScreen("❓ " + question, anchor: nil, seconds: 600)
        append(.init(kind: .assistant, text: "❓ " + question))
        surface(focus: true)
        sounds.play(.wait)
        if conversationActive, !voice.isListening { beginListening(quiet: true) }
        answerWaiter?.resume(returning: nil)
        return await withCheckedContinuation { answerWaiter = $0 }
    }

    // MARK: Cards and opening things

    func showCard(_ card: ScreenCard) {
        var card = card
        // Kitte's own answer blocks stay short; a card the brain laid out itself
        // (a table, a list with its total) is shown as it chose, within reason.
        if ["answer", "brief"].contains(card.id) {
            card.text = ScreenCard.condense(card.text, maxLines: 8, maxChars: 480)
        } else if card.id != "status" {
            card.text = ScreenCard.condense(card.text, maxLines: 18, maxChars: 1400)
        }
        cards.style = settings.answerStyle
        cards.defaultBackground = settings.cardBackground
        cards.defaultText = settings.cardText
        cards.isBusy = { [weak self] in self?.isRunning ?? false }
        cards.onClose = { [weak self] id in
            guard let self, self.ringCards.remove(id) != nil else { return }
            self.overlayModel.dismissCallout()
        }
        if card.ring, case .near(let rect) = card.placement {
            ringCards.insert(card.id)
            overlayModel.answerStyle = settings.answerStyle
            overlayModel.showCallout("", at: rect, display: card.display, seconds: card.seconds > 0 ? card.seconds : 3600)
        }
        VoiceLog.write("card \(card.id) size \(card.fontSize) bg \(card.backgroundHex ?? "-") seconds \(card.seconds) \(card.placement): \(VoiceLog.said(card.text))")
        cards.show(card)
    }

    func saveDrawing(id: String?, name: String?, folder: String?) -> Result<String, DrawingFile.SaveError> {
        guard !isDryRun else { return .failure(.init("Nothing is saved in a simulation.")) }
        let result = cards.save(id: id, name: name, folder: folder)
        VoiceLog.write("save drawing: \((try? result.get()) == nil ? "failed" : "saved")")
        return result.map { DrawingFile.shown($0, home: .homeDirectory) }
    }

    func drawnCard(id: String?) -> ScreenCard? { cards.drawn(id: id) }
    func look(at drawing: ScreenCard) -> ImagePayload? { DrawingPicture.look(drawing) }

    func clearCards(id: String?) {
        cards.close(id: id)
    }

    func screenCards() -> [ScreenCardInfo] { cards.infos }

    /// The strip the Dock keeps on a screen (global, top-left points), when it is shown.
    func dockFrame() -> CGRect? {
        guard let primary = NSScreen.screens.first?.frame.height else { return nil }
        for screen in NSScreen.screens {
            let f = screen.frame, v = screen.visibleFrame
            var r: CGRect?
            if v.minY - f.minY > 8 { r = CGRect(x: f.minX, y: f.minY, width: f.width, height: v.minY - f.minY) }
            else if v.minX - f.minX > 8 { r = CGRect(x: f.minX, y: f.minY, width: v.minX - f.minX, height: f.height) }
            else if f.maxX - v.maxX > 8 { r = CGRect(x: v.maxX, y: f.minY, width: f.maxX - v.maxX, height: f.height) }
            if let r { return CGRect(x: r.minX, y: primary - r.maxY, width: r.width, height: r.height) }
        }
        return nil
    }

    /// Where the user wanted Kitte's blocks, for the next ones too: a question
    /// closes when it is answered, so "move it" often comes to a closed block.
    private var answerPlace: (placement: ScreenCard.Placement, until: Date)?

    func moveCard(id: String, to placement: ScreenCard.Placement) -> Bool {
        let moved = cards.move(id: id, to: placement)
        if id == "answer" { answerPlace = (placement, Date().addingTimeInterval(15 * 60)) }
        VoiceLog.write("move card \(id): \(moved ? "moved" : id == "answer" ? "closed; the next ones go there" : "not found")")
        return moved || id == "answer"
    }

    private static func isKeyboard(_ action: ComputerAction) -> Bool {
        switch action {
        case .type, .key, .holdKey: return true
        default: return false
        }
    }

    /// Where Kitte's cursor lives between tasks: the kite in the notch.
    var cursorHome: CGPoint { bubble?.homeQuartzPoint() ?? InputController.userCursor() }

    /// Kitte's cursor flies to `point` before a step that has no click (open,
    /// close, address), so the user always sees it at work.
    func glideCursor(to point: CGPoint?, label: String) async {
        guard settings.showAgentCursor, !isDryRun else { return }
        let target = point ?? Self.screenMiddle()
        overlayModel.moveCursor(to: target, from: cursorHome, label: label)
        try? await Task.sleep(nanoseconds: 330_000_000)
    }

    private static func screenMiddle() -> CGPoint {
        guard let s = NSScreen.main ?? NSScreen.screens.first, let primary = NSScreen.screens.first else { return .zero }
        return CGPoint(x: s.frame.midX, y: primary.frame.height - s.frame.midY)
    }

    func openApp(named name: String) async -> String? {
        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return "No app name." }
        let running = Self.runningApp(named: trimmed)
        let shown = running?.localizedName ?? trimmed
        let file = running?.bundleURL ?? Self.findApp(named: trimmed)
        await glideCursor(to: WindowLookup.dockIcon(named: shown, app: file), label: say("פותח את \(shown)", "Opening \(shown)"))
        overlayModel.click()
        let me = Bundle.main.bundleIdentifier
        let key = trimmed.lowercased()
        // Already running: bring it to the front.
        if let app = NSWorkspace.shared.runningApplications.first(where: {
            $0.bundleIdentifier != me && $0.activationPolicy == .regular &&
            ($0.localizedName?.lowercased() == key || $0.bundleURL?.deletingPathExtension().lastPathComponent.lowercased() == key)
        }) {
            var patience: TimeInterval?
            if app.isHidden { app.unhide() }
            if !WindowLookup.hasWindow(pid: app.processIdentifier), let bundle = app.bundleURL {
                // Running with no window: open it again, as a click in the
                // Dock does, so it shows a window (or restores a minimised one).
                let config = NSWorkspace.OpenConfiguration()
                config.activates = true
                _ = try? await NSWorkspace.shared.openApplication(at: bundle, configuration: config)
            } else {
                app.activate(from: NSRunningApplication.current, options: [])
                if !app.isActive { app.activate() }
                patience = FrontWait.ignored
            }
            if await Self.waitUntilFront(app, orGiveUpAfter: patience) { return nil }
            // The system did not let it come forward: open it as a click in
            // the Dock does, and wait again.
            if let bundle = app.bundleURL {
                let config = NSWorkspace.OpenConfiguration()
                config.activates = true
                _ = try? await NSWorkspace.shared.openApplication(at: bundle, configuration: config)
                if await Self.waitUntilFront(app) { return nil }
            }
            let front = NSWorkspace.shared.frontmostApplication?.localizedName ?? "another app"
            return "\(shown) did not come to the front (\(front) is still in front): keys now would go to \(front). Click \(shown)'s window or its Dock icon, then look."
        }
        guard let url = Self.findApp(named: trimmed) else {
            return "No app named \"\(trimmed)\" was found. Try its English name, or look in the Dock or Finder › Applications."
        }
        let config = NSWorkspace.OpenConfiguration()
        config.activates = true
        do {
            let app = try await NSWorkspace.shared.openApplication(at: url, configuration: config)
            if await Self.waitUntilFront(app, justLaunched: running == nil) { return nil }
            let front = NSWorkspace.shared.frontmostApplication?.localizedName ?? "another app"
            return "\(trimmed) opened but is not in front yet (\(front) is): look before typing."
        } catch {
            return "Could not open \(trimmed): \(error.localizedDescription)"
        }
    }

    /// Typing before the app is in front would land in whatever was there
    /// before: wait (up to 3 s) until it is frontmost with a window on screen.
    @discardableResult
    static func waitUntilFront(_ app: NSRunningApplication, justLaunched: Bool = false, orGiveUpAfter patience: TimeInterval? = nil) async -> Bool {
        let start = Date()
        var front: Date?
        for i in 0..<60 {
            if NSWorkspace.shared.frontmostApplication?.processIdentifier == app.processIdentifier { front = front ?? Date() } else { front = nil }
            let hasWindow = front != nil && WindowLookup.hasWindow(pid: app.processIdentifier)
            let since = front.map { Date().timeIntervalSince($0) }
            // (Asked only when it matters: the question itself takes time.)
            let windows = !hasWindow && (since ?? 0) >= 0.6 ? windowCount(pid: app.processIdentifier) : nil
            if FrontWait.ready(inFrontFor: since, hasWindow: hasWindow, launched: app.isFinishedLaunching, windows: windows, justLaunched: justLaunched) {
                VoiceLog.write(String(format: "in front after %.1f s%@", Date().timeIntervalSince(start), hasWindow ? "" : ", no window"))
                return true
            }
            if front == nil, let patience, Date().timeIntervalSince(start) >= patience {
                VoiceLog.write("request to come forward ignored")
                return false
            }
            // Still no window after a moment: it may only have minimised
            // windows (the reopen event does not restore them in every app).
            if i == 12 || i == 40 { unminimize(pid: app.processIdentifier) }
            try? await Task.sleep(nanoseconds: 50_000_000)
        }
        // In front with no window (Finder over the desktop) is in front.
        return NSWorkspace.shared.frontmostApplication?.processIdentifier == app.processIdentifier
    }

    /// The app's windows, minimised ones too; nil when it does not answer.
    private static func windowCount(pid: pid_t) -> Int? {
        let ax = AXUIElementCreateApplication(pid)
        AXUIElementSetMessagingTimeout(ax, 0.2)
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(ax, kAXWindowsAttribute as CFString, &value) == .success else { return nil }
        // Finder counts the desktop itself (a scroll area, not a window).
        return (value as? [AXUIElement])?.filter { AXElementReader.string($0, kAXRoleAttribute) == kAXWindowRole }.count
    }

    /// Restores the app's minimised windows (most recent first) through
    /// Accessibility, as a click on its window in the Dock does.
    static func unminimize(pid: pid_t) {
        let ax = AXUIElementCreateApplication(pid)
        AXUIElementSetMessagingTimeout(ax, 0.3)
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(ax, kAXWindowsAttribute as CFString, &value) == .success,
              let windows = value as? [AXUIElement] else { return }
        for w in windows {
            var m: CFTypeRef?
            if AXUIElementCopyAttributeValue(w, kAXMinimizedAttribute as CFString, &m) == .success, (m as? Bool) == true {
                AXUIElementSetAttributeValue(w, kAXMinimizedAttribute as CFString, kCFBooleanFalse)
                AXUIElementPerformAction(w, kAXRaiseAction as CFString)
                return
            }
        }
    }

    /// Finds an app bundle by bundle name or localized (Dock) name.
    static func findApp(named name: String) -> URL? {
        let key = name.lowercased().replacingOccurrences(of: ".app", with: "")
        let fm = FileManager.default
        let dirs = ["/Applications", "/System/Applications", "/System/Applications/Utilities", "/Applications/Utilities",
                    NSHomeDirectory() + "/Applications", "/System/Library/CoreServices", "/System/Cryptexes/App/System/Applications"]
        var candidates: [URL] = []
        for dir in dirs {
            guard let items = try? fm.contentsOfDirectory(atPath: dir) else { continue }
            candidates += items.filter { $0.hasSuffix(".app") }.map { URL(fileURLWithPath: dir).appendingPathComponent($0) }
        }
        if let exact = candidates.first(where: { $0.deletingPathExtension().lastPathComponent.lowercased() == key }) { return exact }
        for url in candidates {
            let display = fm.displayName(atPath: url.path).lowercased().replacingOccurrences(of: ".app", with: "")
            if display == key { return url }
        }
        return candidates.first { $0.deletingPathExtension().lastPathComponent.lowercased().contains(key) }
    }

    /// A running regular app by Dock name or bundle file name ("Notes" or "פתקים").
    static func runningApp(named name: String) -> NSRunningApplication? {
        let key = name.trimmingCharacters(in: .whitespacesAndNewlines).lowercased().replacingOccurrences(of: ".app", with: "")
        guard !key.isEmpty else { return nil }
        let me = Bundle.main.bundleIdentifier
        let apps = NSWorkspace.shared.runningApplications.filter { $0.bundleIdentifier != me && $0.activationPolicy == .regular }
        return apps.first { $0.localizedName?.lowercased() == key || $0.bundleURL?.deletingPathExtension().lastPathComponent.lowercased() == key }
            ?? apps.first { ($0.localizedName?.lowercased().contains(key) ?? false) && key.count >= 4 }
    }

    func runningAppContext(named name: String) -> RiskContext? {
        guard let app = Self.runningApp(named: name) else { return nil }
        return RiskContext(frontmostBundleID: app.bundleIdentifier, frontmostAppName: app.localizedName)
    }

    func quitApp(named name: String) async -> String? {
        guard let app = Self.runningApp(named: name) else { return "\(name) is not running." }
        // To the window's close button (or its Dock icon).
        let close = WindowLookup.frontWindow(pid: app.processIdentifier).map { CGPoint(x: $0.minX + 20, y: $0.minY + 16) }
        await glideCursor(to: close ?? WindowLookup.dockIcon(named: app.localizedName ?? name, app: app.bundleURL), label: say("סוגר את \(app.localizedName ?? name)", "Closing \(app.localizedName ?? name)"))
        overlayModel.click()
        if app.bundleIdentifier == "com.apple.finder" {
            Self.closeWindows(pid: app.processIdentifier)
            return nil
        }
        app.terminate()
        for _ in 0..<40 where !app.isTerminated { try? await Task.sleep(nanoseconds: 50_000_000) }
        if app.isTerminated { return nil }
        return "\(app.localizedName ?? name) did not quit yet: it is probably asking about unsaved work. Look at the screenshot; ask the user before choosing Delete or Don't Save."
    }

    /// Closes every window of an app by pressing its close button.
    static func closeWindows(pid: pid_t) {
        let ax = AXUIElementCreateApplication(pid)
        AXUIElementSetMessagingTimeout(ax, 0.3)
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(ax, kAXWindowsAttribute as CFString, &value) == .success,
              let windows = value as? [AXUIElement] else { return }
        for w in windows {
            var b: CFTypeRef?
            if AXUIElementCopyAttributeValue(w, kAXCloseButtonAttribute as CFString, &b) == .success, let button = b,
               CFGetTypeID(button) == AXUIElementGetTypeID() {
                AXUIElementPerformAction(button as! AXUIElement, kAXPressAction as CFString)
            }
        }
    }

    func openURL(_ url: URL, app: String?) async -> String? {
        // To the address bar of the browser in front, else the middle of the screen.
        let bar = WindowLookup.windowInUse().map { CGPoint(x: $0.minX + min(320, $0.width / 2), y: $0.minY + 52) }
        await glideCursor(to: bar, label: say("פותח \(url.host() ?? "כתובת")", "Opening \(url.host() ?? "a page")"))
        overlayModel.click()
        let config = NSWorkspace.OpenConfiguration()
        config.activates = true
        do {
            if let app, let appURL = Self.findApp(named: app) {
                _ = try await NSWorkspace.shared.open([url], withApplicationAt: appURL, configuration: config)
            } else {
                _ = try await NSWorkspace.shared.open(url, configuration: config)
            }
            return nil
        } catch {
            return "Could not open \(url.absoluteString): \(error.localizedDescription)"
        }
    }

    func showAnnotations(_ annotations: [Annotation], clearPrevious: Bool, seconds: Double) {
        overlayModel.showAssistant(annotations, clearPrevious: clearPrevious, seconds: seconds)
    }

    /// The fast model of the chosen provider (side answers, quick questions).
    @ObservationIgnored private var askFastModel = false
    func askingConfig() -> ProviderConfig {
        var c = fastConfig()
        if !askFastModel { c.model = c.askingModel }
        return c
    }

    func fastConfig() -> ProviderConfig {
        var c = settings.provider
        c.model = c.quickModel
        c.effort = "low"
        return c
    }

    /// Web research with the chosen brain, which searches and reads by itself.
    /// If that fails, it answers from pages Kitte read for it.
    func research(_ question: String) async -> String? {
        let started = Date()
        var how = "its own web search"
        var found = await TextModel.complete(config: fastConfig(), system: WebResearch.system, prompt: question, webTools: true, timeout: 180)
        if found == nil {
            found = await WebResearch.run(question, config: fastConfig())
            how = "pages read by Kitte"
        }
        VoiceLog.write("research (\(how)): \(found == nil ? "failed" : "done") in \(Int(Date().timeIntervalSince(started))) s")
        return found
    }

    func userIsSpeaking() -> Bool {
        // The words that started this task are still coming, or the user is
        // talking to Kitte in the middle of it.
        guard !voice.partial.trimmingCharacters(in: .whitespaces).isEmpty else { return false }
        return spokenEntryID != nil || isEngaged
    }

    func userIsAddingWords() -> Bool {
        spokenEntryID != nil && !sideUtterance && voice.isListening && utterance.hasUnsent(afterTalk(voice.partial, whole: false) ?? "")
    }

    func headOn(to global: CGPoint) {
        guard settings.showAgentCursor, overlayModel.cursorVisible, headedTo?.to != global else { return }
        headTask?.cancel()
        // (A moment for the click to be seen where it was made.)
        headTask = Task { [weak self] in
            try? await Task.sleep(nanoseconds: 90_000_000)
            guard let self, !Task.isCancelled, self.overlayModel.cursorVisible else { return }
            self.overlayModel.moveCursor(to: global, from: self.cursorHome, label: self.overlayModel.cursorLabel)
            self.headedTo = (global, Date())
        }
    }

    func strokeMoved(to global: CGPoint) {
        lastActionPoint = global
        if settings.showAgentCursor { overlayModel.followCursor(to: global) }
    }

    func willPerform(_ action: ComputerAction, at global: CGPoint?, display: DisplayInfo) async {
        let point = global ?? (isDryRun ? dryInput.cursorLocation() : realInput.cursorLocation())
        // Watch where this action lands when waiting for the screen to react.
        switch action {
        case .key, .type, .holdKey: capturer.focus = WindowLookup.frontWindowRect()
        default: capturer.focus = global.flatMap { WindowLookup.focusRect(at: $0) }
        }
        if Self.isKeyboard(action) { await giveBackKeyboard() } else {
            // (Keys land in no place: where the pointer was left has no part in them.)
            panel?.avoid(point)
            bubble?.avoid(point)
        }
        if global != nil { cards.avoid(point) } // never click through a bubble
        // The cursor shows where it acts: only its way there takes time.
        // (Without the live picture nothing says when the screen is ready.)
        var delay = following || settings.showAgentCursor && settings.liveScreen ? 0 : settings.previewDelay
        var glide = following || Pace.quick ? 0.12 : 0.18
        headTask?.cancel()
        if let global, let headed = headedTo, overlayModel.cursorVisible, hypot(headed.to.x - global.x, headed.to.y - global.y) < 2 {
            glide = max(0, glide - Date().timeIntervalSince(headed.at)) // it is on its way, or there
        }
        headedTo = nil
        if settings.showAgentCursor {
            if let global {
                overlayModel.moveCursor(to: global, from: cursorHome, label: Self.cursorLabel(action.summary), quick: following)
                lastActionPoint = global
                delay = max(delay, glide) // let the (quick) glide land before acting
            } else if Self.isKeyboard(action) {
                // The cursor goes to where the keys land (the address bar, the
                // field), so the user always sees where Kitte works.
                let spot = WindowLookup.focusedPoint() ?? (overlayModel.cursorVisible ? nil : WindowLookup.windowInUse().map({ CGPoint(x: $0.midX, y: $0.midY) }))
                if let spot, !overlayModel.cursorVisible || (overlayModel.agentCursor.map { hypot($0.x - spot.x, $0.y - spot.y) > 40 } ?? true) {
                    overlayModel.moveCursor(to: spot, from: cursorHome, label: Self.cursorLabel(action.summary))
                    delay = max(delay, glide)
                } else {
                    overlayModel.setCursorLabel(Self.cursorLabel(action.summary))
                }
            } else if !isDryRun {
                // A click or scroll "here": where the real pointer is.
                overlayModel.moveCursor(to: point, from: cursorHome, label: Self.cursorLabel(action.summary))
            } else {
                overlayModel.setCursorLabel(Self.cursorLabel(action.summary))
            }
        } else {
            overlayModel.showPreview(point, label: action.summary, symbol: action.symbolName)
            if global != nil { lastActionPoint = point }
        }
        if delay > 0 {
            try? await Task.sleep(nanoseconds: UInt64(delay * 1_000_000_000))
        }
        if case .type(let text) = action, settings.showAgentCursor, !isDryRun { followWriting(chars: text.count) }
        switch action {
        case .click, .drag, .leftMouseDown: overlayModel.click()
        default: break
        }
    }

    /// Keys must reach the app being worked in. One of Kitte's own windows can
    /// still hold the keyboard (its text box was open, a click landed on it)
    /// although the other app is in front.
    private func giveBackKeyboard() async {
        guard !isDryRun, let mine = NSApp.keyWindow, mine is BubblePanel || mine is FloatingPanel || mine is CardPanel else { return }
        VoiceLog.write("Kitte's own window had the keyboard: giving it back")
        mine.makeFirstResponder(nil)
        mine.resignKey()
        try? await Task.sleep(nanoseconds: 60_000_000)
    }

    func typingMissed(_ text: String) async -> Bool? {
        guard !isDryRun, TypingCheck.missed(typed: text, fieldValue: WindowLookup.focusedFieldText()) == true else { return nil }
        // A slow app: look once more before saying so.
        try? await Task.sleep(nanoseconds: 350_000_000)
        guard TypingCheck.missed(typed: text, fieldValue: WindowLookup.focusedFieldText()) == true else { return nil }
        VoiceLog.write("typed text is not in the focused field")
        return true
    }

    // MARK: Menus, camera, screen areas

    func chooseMenu(path: [String]) async -> String? {
        guard let app = NSWorkspace.shared.frontmostApplication, app.bundleIdentifier != Bundle.main.bundleIdentifier else {
            return "No app is in front."
        }
        let ax = AXUIElementCreateApplication(app.processIdentifier)
        AXUIElementSetMessagingTimeout(ax, 0.6)
        func attr(_ e: AXUIElement, _ name: String) -> CFTypeRef? {
            var v: CFTypeRef?
            return AXUIElementCopyAttributeValue(e, name as CFString, &v) == .success ? v : nil
        }
        func kids(_ e: AXUIElement) -> [AXUIElement] { (attr(e, kAXChildrenAttribute) as? [AXUIElement]) ?? [] }
        func title(_ e: AXUIElement) -> String { (attr(e, kAXTitleAttribute) as? String) ?? "" }
        func norm(_ t: String) -> String {
            t.lowercased().replacingOccurrences(of: "…", with: "").replacingOccurrences(of: "...", with: "")
                .trimmingCharacters(in: .whitespaces)
        }
        func center(_ e: AXUIElement) -> CGPoint? {
            var p = CGPoint.zero, z = CGSize.zero
            guard let pv = attr(e, kAXPositionAttribute), let sv = attr(e, kAXSizeAttribute),
                  axGet(pv, .cgPoint, &p), axGet(sv, .cgSize, &z), z.width > 0 else { return nil }
            return CGPoint(x: p.x + z.width / 2, y: p.y + z.height / 2)
        }
        guard let barRef = attr(ax, kAXMenuBarAttribute) else { return "\(app.localizedName ?? "The app") has no menu bar." }
        guard let bar = axElement(barRef) else { return "\(app.localizedName ?? "The app") has no menu bar." }
        var items = kids(bar)
        var opened: AXUIElement?
        for (i, want) in path.enumerated() {
            let key = norm(want)
            let named = items.filter { !title($0).isEmpty }
            guard let item = named.first(where: { norm(title($0)) == key }) ?? named.first(where: { norm(title($0)).contains(key) }) else {
                if let opened { AXUIElementPerformAction(opened, kAXCancelAction as CFString) }
                let list = named.map { title($0) }.prefix(30).joined(separator: ", ")
                return "No \"\(want)\" in this menu. Items: \(list)"
            }
            if (attr(item, kAXEnabledAttribute) as? Bool) == false {
                if let opened { AXUIElementPerformAction(opened, kAXCancelAction as CFString) }
                return "\"\(want)\" is greyed out (not available now)."
            }
            if settings.showAgentCursor, let c = center(item) {
                overlayModel.moveCursor(to: c, from: cursorHome, label: want)
                try? await Task.sleep(nanoseconds: 220_000_000)
            }
            if i == path.count - 1 {
                overlayModel.click()
                AXUIElementPerformAction(item, kAXPressAction as CFString)
                return nil
            }
            if i == 0 {
                AXUIElementPerformAction(item, kAXPressAction as CFString) // opens the menu, as a click does
                opened = item
                try? await Task.sleep(nanoseconds: 250_000_000)
            }
            // The items of this menu (or submenu).
            items = kids(item).flatMap { kids($0) }
        }
        return nil
    }

    func appCommands(find: String?) async -> String {
        guard !blind else { return "Not read: the user asked Kitte not to look now." }
        guard let app = NSWorkspace.shared.frontmostApplication, app.bundleIdentifier != Bundle.main.bundleIdentifier else { return "No app is in front." }
        let pid = app.processIdentifier, name = app.localizedName ?? "The app"
        return await Task.detached(priority: .userInitiated) { MenuReader.list(pid: pid, app: name, find: find) }.value
    }

    func cameraPhoto(countdown: Double) async -> Result<ImagePayload, CameraError> {
        guard !isDryRun else { return .failure(CameraError("No camera in a test run.")) }
        return await CameraLook.photo(countdown: countdown)
    }

    func copyScreenArea(_ rect: CGRect) async -> String? {
        // Visibly mark the area: the cursor goes corner to corner and a frame shows.
        if settings.showAgentCursor {
            overlayModel.moveCursor(to: CGPoint(x: rect.minX, y: rect.minY), from: cursorHome, label: say("מסמן אזור", "Selecting an area"))
            try? await Task.sleep(nanoseconds: 250_000_000)
            showAnnotations([Annotation(kind: .rect, points: [CGPoint(x: rect.minX, y: rect.minY), CGPoint(x: rect.maxX, y: rect.maxY)], colorHex: "#3A7BFF")], clearPrevious: true, seconds: 2)
            withAnimation(.easeInOut(duration: 0.35)) { overlayModel.agentCursor = CGPoint(x: rect.maxX, y: rect.maxY) }
            try? await Task.sleep(nanoseconds: 450_000_000)
        }
        do {
            let image = try await capturer.captureImage(rect)
            let rep = NSBitmapImageRep(cgImage: image)
            // Real data (not a promise), so it stays on the clipboard whatever happens to Kitte.
            let pb = NSPasteboard.general
            pb.clearContents()
            pb.declareTypes([.png, .tiff], owner: nil)
            if let png = rep.representation(using: .png, properties: [:]) { pb.setData(png, forType: .png) }
            if let tiff = rep.tiffRepresentation { pb.setData(tiff, forType: .tiff) }
            overlayModel.click()
            return nil
        } catch {
            return "Could not copy the area: \(error.localizedDescription)"
        }
    }

    @ObservationIgnored private var writingTask: Task<Void, Never>?

    /// While text is typed, the cursor becomes a dot that follows the caret
    /// (where the caret can be read), as if Kitte were writing.
    private func followWriting(chars: Int) {
        writingTask?.cancel()
        let total = Double(chars) * (chars <= 200 ? InputController.charDelay(count: chars, quick: following) : 0.0006) + 0.35
        writingTask = Task { [weak self] in
            guard let self else { return }
            let end = Date().addingTimeInterval(total)
            var moved = false
            while Date() < end, !Task.isCancelled {
                try? await Task.sleep(nanoseconds: 60_000_000)
                if let p = WindowLookup.caretPoint() {
                    if !moved { withAnimation(.easeOut(duration: 0.15)) { self.overlayModel.writing = true } }
                    moved = true
                    withAnimation(.linear(duration: 0.06)) { self.overlayModel.agentCursor = p }
                }
            }
            withAnimation(.easeOut(duration: 0.2)) { self.overlayModel.writing = false }
        }
    }

    @ObservationIgnored private var speechHold: Task<Void, Never>?

    private func releaseSpeechHold() {
        hearing = false
        handsHeld = false
        guard let hold = speechHold else { return }
        hold.cancel()
        speechHold = nil
        loop?.endYield()
    }

    func riskContext() -> RiskContext { FrontApp.context() }

    func windowOwners() -> [WindowOwner] { WindowLookup.owners() }

    func riskContext(at point: CGPoint?) -> RiskContext {
        guard let point, let pid = WindowLookup.owner(at: point),
              let app = NSRunningApplication(processIdentifier: pid), let id = app.bundleIdentifier else { return FrontApp.context() }
        return RiskContext(frontmostBundleID: id, frontmostAppName: app.localizedName, targetLabel: Self.label(at: point, under: pid))
    }

    /// The name of the button or link at a screen point (top-left global
    /// coordinates), read through Accessibility: the element itself or, for
    /// text inside a button, the nearest pressable parent.
    /// Kitte's own windows step aside for the click, so they do not count: then
    /// the app `under` them is asked.
    nonisolated static func label(at point: CGPoint, under pid: pid_t? = nil) -> String? {
        // Off the main thread only the app under is asked: the whole screen may
        // answer with Kitte's own drawing there, and Kitte's windows may only be
        // read on the main thread (it would crash).
        let system: AXUIElement
        if Thread.isMainThread { system = AXUIElementCreateSystemWide() } else {
            guard let pid, pid != ProcessInfo.processInfo.processIdentifier else { return nil }
            system = AXUIElementCreateApplication(pid)
        }
        AXUIElementSetMessagingTimeout(system, 0.25)
        var hit: AXUIElement?
        guard AXUIElementCopyElementAtPosition(system, Float(point.x), Float(point.y), &hit) == .success, var e = hit else { return nil }
        var owner: pid_t = 0
        if let pid, AXUIElementGetPid(e, &owner) == .success, owner == ProcessInfo.processInfo.processIdentifier {
            let app = AXUIElementCreateApplication(pid)
            AXUIElementSetMessagingTimeout(app, 0.25)
            var below: AXUIElement?
            guard AXUIElementCopyElementAtPosition(app, Float(point.x), Float(point.y), &below) == .success, let b = below else { return nil }
            e = b
        }
        func str(_ el: AXUIElement, _ name: String) -> String? {
            var v: CFTypeRef?
            guard AXUIElementCopyAttributeValue(el, name as CFString, &v) == .success, let s = v as? String else { return nil }
            let t = s.trimmingCharacters(in: .whitespacesAndNewlines)
            return t.isEmpty ? nil : t
        }
        let pressable: Set<String> = ["AXButton", "AXLink", "AXMenuItem", "AXMenuButton", "AXPopUpButton", "AXCheckBox", "AXRadioButton"]
        var fallback: String?
        for _ in 0..<4 {
            let role = str(e, kAXRoleAttribute) ?? ""
            let name = str(e, kAXTitleAttribute) ?? str(e, kAXDescriptionAttribute)
                ?? (role == "AXStaticText" || pressable.contains(role) ? str(e, kAXValueAttribute) : nil)
            if pressable.contains(role) { return name ?? fallback }
            if fallback == nil { fallback = name }
            var parent: CFTypeRef?
            guard AXUIElementCopyAttributeValue(e, kAXParentAttribute as CFString, &parent) == .success,
                  let p = parent, CFGetTypeID(p) == AXUIElementGetTypeID() else { break }
            e = p as! AXUIElement
        }
        return nil
    }

    func userMarks() -> [Annotation] { overlayModel.userMarks }

    // MARK: Records

    private func newTaskRecord(title: String) {
        let t = TaskRecord(title: String(title.prefix(80)))
        tasks.insert(t, at: 0)
        if tasks.count > 200 { tasks.removeLast(tasks.count - 200) }
        currentTaskID = t.id
    }

    private func updateCurrent(_ change: (inout TaskRecord) -> Void) {
        guard let id = currentTaskID, let i = tasks.firstIndex(where: { $0.id == id }) else { return }
        change(&tasks[i])
    }

    func append(_ entry: TranscriptEntry) {
        if currentTaskID == nil { newTaskRecord(title: entry.text) }
        updateCurrent { $0.transcript.append(entry) }
    }

    /// The brain the waiting model processes were started for.
    @ObservationIgnored private var warmedFor: ProviderConfig?

    func saveSettings() {
        try? store.save(settings, to: "settings.json")
        // Another brain or model: drop what waits for the old one, warm the new.
        if let old = warmedFor, old != settings.provider, !isRunning {
            SessionFactory.dropWarm()
            prewarmModels()
        }
        warmedFor = settings.provider
        applyLiveSettings()
        capturer.jpegQuality = settings.jpegQuality
        loop?.policy = settings.policy
    }

    /// Another key (or none): what waits was started with the old one.
    func brainKeyChanged() {
        guard !isRunning else { return }
        SessionFactory.dropWarm(newKey: true)
        prewarmModels()
    }

    func saveTasks() {
        try? store.save(tasks, to: "tasks.json")
    }

    func refreshPermissions() { permissionsVersion += 1 }
}
