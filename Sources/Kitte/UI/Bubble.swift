import AppKit
import KitteKit
import SwiftUI

/// Kitte lives in the notch. A small black island grows out of the notch: on
/// the right wing the kite, on the left the microphone / Stop button. A soft
/// blue light runs around it while the user talks to Kitte (with the voice's
/// loudness) and breathes while it works. Under the notch a message comes out
/// of it with a small arrow pointing up: a greeting when the user turns the
/// microphone on, a text box, the current step while working, short answers,
/// questions and approvals. The message is Liquid Glass or black (Settings › Look).
/// Answers drawn elsewhere on the screen are not part of this.
final class BubblePanel: NSPanel {
    /// Between the top of the screen and the island.
    var gap: CGFloat = 0

    override func sendEvent(_ event: NSEvent) { super.sendEvent(Self.onIsland(event, height: frame.height, gap: gap)) }

    init() {
        super.init(contentRect: NSRect(origin: .zero, size: BubbleController.canvas),
                   styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        isFloatingPanel = true
        level = .statusBar // over the menu bar, under menus
        collectionBehavior = [.canJoinAllSpaces, .stationary, .fullScreenAuxiliary, .ignoresCycle]
        isOpaque = false
        backgroundColor = .clear
        hasShadow = false
        isMovableByWindowBackground = false
        hidesOnDeactivate = false
        becomesKeyOnlyIfNeeded = true
        isReleasedWhenClosed = false
        ignoresMouseEvents = true // until the pointer is on the island or the message
    }

    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { false }
}

/// The notch's size on its screen. On a screen without one (an iMac, a Mac mini, an
/// older MacBook, a display beside a closed one) there is nothing to grow out of, and the
/// island is a capsule of its own that floats at the top. The screen itself is asked,
/// not the model of the Mac: the same Mac has both when a display is connected.
struct NotchSize: Equatable {
    var width: CGFloat
    var height: CGFloat
    var real: Bool

    static let none = NotchSize(width: 0, height: 28, real: false)
    /// Between the top of the screen and the island.
    var gap: CGFloat { real ? 0 : 3 }
    /// The island's corners: all four of a capsule, or the two at the bottom.
    var radius: CGFloat { real ? 13 : height / 2 }
}

/// The island's buttons work on the first click, without activating Kitte.
extension BubblePanel {
    /// A click at the very edge of the screen is on the island, also where it floats a
    /// little lower: the pointer pushed all the way up is the easiest to aim.
    static func onIsland(_ event: NSEvent, height: CGFloat, gap: CGFloat) -> NSEvent {
        let over = event.locationInWindow.y - (height - gap - 1)
        guard gap > 0, over > 0, [.leftMouseDown, .leftMouseUp, .leftMouseDragged, .rightMouseDown, .rightMouseUp].contains(event.type) else { return event }
        return NSEvent.mouseEvent(with: event.type, location: CGPoint(x: event.locationInWindow.x, y: event.locationInWindow.y - over), modifierFlags: event.modifierFlags,
                                  timestamp: event.timestamp, windowNumber: event.windowNumber, context: nil, eventNumber: event.eventNumber, clickCount: event.clickCount, pressure: event.pressure) ?? event
    }
}

private final class FirstClickHost<V: View>: NSHostingView<V> {
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
}

@Observable
final class NotchState {
    var notch = NotchSize(width: 185, height: 32, real: true)
    var hover = false
    /// The pointer rests on the island: the place to write shows itself.
    var near = false
    /// Where the island and the message are, in the window (top-left origin):
    /// only there does the window take the mouse.
    var islandRect: CGRect = .zero
    var messageRect: CGRect = .zero
    /// The rectangle outlives its message: without one, no click is taken there.
    var hasMessage = false { didSet { if hasMessage != oldValue { messageChanged?() } } }
    var message: CGRect { hasMessage ? messageRect : .zero }
    @ObservationIgnored weak var window: NSWindow?
    @ObservationIgnored var messageChanged: (() -> Void)?
    /// The window has the keyboard (the user is typing to Kitte).
    var isKey = false
    /// The light of arriving or leaving, while it runs.
    var pulse: NotchPulse?
    /// The kite is on its way here (the welcome): its place is empty until it lands.
    var kiteAway = false
}

struct NotchPulse: Equatable {
    let motion: NotchMotion
    var start = Date()
}

final class BubbleController {
    /// The window: top-centre of the notch's screen, room for the island, its
    /// light and the tallest message (it takes clicks only on them).
    static let canvas = NSSize(width: 620, height: 340)
    /// One wing of the island beside the notch.
    static let wing: CGFloat = 46

    let panel = BubblePanel()
    let model: AppModel
    let state = NotchState()
    private var monitors: [Any] = []
    /// Until then Kitte is acting under the island: clicks go through it, also
    /// while its own pointer passes over (which would make it take clicks again).
    var asideUntil = Date.distantPast
    private var nearTask: Task<Void, Never>?
    private var screenObserver: Any?

    init(model: AppModel) {
        self.model = model
        let host = FirstClickHost(rootView: NotchView(model: model, state: state).inLanguage(of: model))
        host.frame = NSRect(origin: .zero, size: Self.canvas)
        // A window at the top of a notched screen gets a safe area under the
        // menu bar; the island must ignore it to sit beside the notch.
        host.safeAreaRegions = []
        // The frame is set here, never by the content.
        host.sizingOptions = []
        panel.contentView = host
        model.bubble = self
        state.window = panel
        state.messageChanged = { [weak self] in self?.track() }
        place()
        screenObserver = NotificationCenter.default.addObserver(forName: NSApplication.didChangeScreenParametersNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.place() }
        }
        for name in [NSWindow.didBecomeKeyNotification, NSWindow.didResignKeyNotification] {
            NotificationCenter.default.addObserver(forName: name, object: panel, queue: .main) { [weak self] _ in
                MainActor.assumeIsolated {
                    guard let self else { return }
                    self.state.isKey = self.panel.isKeyWindow
                    // Clicked away with nothing typed: the box goes back into the notch.
                    if !self.state.isKey, self.model.bubbleExpanded, self.model.pendingQuestion == nil,
                       self.model.draft.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                        self.model.setBubbleExpanded(false)
                    }
                }
            }
        }
        let kinds: NSEvent.EventTypeMask = [.mouseMoved, .leftMouseDragged, .leftMouseDown]
        if let g = NSEvent.addGlobalMonitorForEvents(matching: kinds, handler: { [weak self] _ in
            MainActor.assumeIsolated { self?.track() }
        }) { monitors.append(g) }
        if let l = NSEvent.addLocalMonitorForEvents(matching: kinds, handler: { [weak self] e in
            MainActor.assumeIsolated { self?.track() }
            return e
        }) { monitors.append(l) }
    }

    /// The screen with the notch (the MacBook's own), else the one with the menu bar.
    /// (Not the one that is worked in: the island would jump between displays.)
    private var screen: NSScreen? {
        NSScreen.screens.first { $0.safeAreaInsets.top > 0 } ?? NSScreen.screens.first
    }

    private func place() {
        guard let screen else { return }
        let f = screen.frame
        if let l = screen.auxiliaryTopLeftArea, let r = screen.auxiliaryTopRightArea, screen.safeAreaInsets.top > 0 {
            state.notch = NotchSize(width: r.minX - l.maxX, height: screen.safeAreaInsets.top, real: true)
        } else {
            state.notch = .none
        }
        panel.gap = state.notch.gap
        panel.setFrame(NSRect(x: f.midX - Self.canvas.width / 2, y: f.maxY - Self.canvas.height,
                              width: Self.canvas.width, height: Self.canvas.height), display: true)
    }

    /// Clicks reach the window only on the island and the message.
    private func track() {
        guard panel.isVisible, Date() >= asideUntil else { return }
        let p = NSEvent.mouseLocation
        let f = panel.frame
        guard f.contains(p) || state.hover || !panel.ignoresMouseEvents else { return }
        let local = CGPoint(x: p.x - f.minX, y: f.maxY - p.y)
        let onIsland = state.islandRect.insetBy(dx: -4, dy: -4).contains(local)
        let onMessage = state.hasMessage && state.message.insetBy(dx: -2, dy: -2).contains(local)
        if state.hover != onIsland { withAnimation(.spring(response: 0.32, dampingFraction: 0.8)) { state.hover = onIsland } }
        // (From the island down to its message there is a gap to cross.)
        rest(on: onIsland || state.near && state.islandRect.union(state.message).insetBy(dx: -8, dy: -8).contains(local))
        let take = onIsland || onMessage
        if panel.ignoresMouseEvents == take { panel.ignoresMouseEvents = !take }
    }

    /// Resting on the island, and not only passing on the way to a menu.
    private func rest(on: Bool) {
        guard on != state.near else { nearTask?.cancel(); nearTask = nil; return }
        guard nearTask == nil else { return }
        nearTask = Task { [weak self] in
            try? await Task.sleep(for: .seconds(on ? 0.35 : 0.25))
            guard !Task.isCancelled, let self else { return }
            self.state.near = on
            self.nearTask = nil
        }
    }

    func show(restoring: Bool = true) {
        if model.pillMinimized {
            if restoring { model.pillMinimized = false }
            return
        }
        place()
        panel.alphaValue = 1
        panel.orderFrontRegardless()
    }

    /// The kite's place, in points from the top middle of the screen.
    var kiteHome: CGPoint {
        place()
        let side = state.notch.width / 2 + Self.wing / 2
        return CGPoint(x: AppLanguage.current == .hebrew ? side : -side, y: state.notch.gap + state.notch.height / 2)
    }

    // Arriving and leaving: the wings grow out of the notch, or fold back in.

    func prepareArrival() {
        model.pillAsKitte = true
        place()
        panel.alphaValue = 1
        panel.orderFrontRegardless()
    }

    func arrive(completion: @escaping @MainActor () -> Void) {
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.05) { [weak self] in
            self?.light(.arriving)
            self?.model.pillAsKitte = false
            DispatchQueue.main.asyncAfter(deadline: .now() + NotchMotion.unfold) { completion() }
        }
    }

    func depart(completion: @escaping @MainActor () -> Void) {
        light(.leaving)
        model.pillAsKitte = true
        let mine = state.pulse
        DispatchQueue.main.asyncAfter(deadline: .now() + NotchMotion.leaving.length) { [weak self] in
            completion()
            // (Unless it was called back meanwhile.)
            if self?.state.pulse == nil || self?.state.pulse == mine, self?.model.pillAsKitte == true { self?.panel.orderOut(nil) }
        }
    }

    private func light(_ motion: NotchMotion) {
        let pulse = NotchPulse(motion: motion)
        state.pulse = pulse
        DispatchQueue.main.asyncAfter(deadline: .now() + motion.length + 0.1) { [weak self] in
            if self?.state.pulse == pulse { self?.state.pulse = nil }
        }
    }

    /// Quitting: Kitte folds into the notch first. Returns how long that takes.
    func leaveForGood() -> TimeInterval {
        guard panel.isVisible, !model.pillMinimized, !model.pillAsKitte else { return 0 }
        depart {}
        return NotchMotion.leaving.length
    }

    func setMinimized(_ minimized: Bool, completion: (@MainActor () -> Void)? = nil) {
        if minimized {
            depart { completion?() }
        } else {
            prepareArrival()
            arrive { completion?() }
        }
    }

    var isVisible: Bool { panel.isVisible }

    /// (The window keeps its size; kept for callers.)
    func fit(height: CGFloat) {}

    /// The island and the message under it, in global (Quartz) points:
    /// bubbles on the screen open below them.
    func pillQuartzFrame() -> CGRect? {
        guard panel.isVisible, !model.pillMinimized, let primary = NSScreen.screens.first else { return nil }
        let f = panel.frame
        let r = state.islandRect.union(state.message.isEmpty ? state.islandRect : state.message)
        return CGRect(x: f.minX + r.minX, y: primary.frame.height - f.maxY + r.minY, width: r.width, height: r.height)
    }

    /// The kite in the notch (global Quartz points): Kitte's cursor sets off
    /// from here and comes back here.
    func homeQuartzPoint() -> CGPoint? {
        guard panel.isVisible, let primary = NSScreen.screens.first else { return nil }
        let f = panel.frame
        let r = state.islandRect
        let top = primary.frame.height - f.maxY
        guard !r.isEmpty else { return CGPoint(x: f.midX, y: top + 16) }
        // (The kite is where reading starts: right in Hebrew, left in English.)
        let side = BubbleController.wing / 2
        let x = model.pillAsKitte || model.pillMinimized ? r.midX : AppLanguage.current == .hebrew ? r.maxX - side : r.minX + side
        return CGPoint(x: f.minX + x, y: top + r.midY)
    }

    /// Lets the text box take typing without activating the app.
    func focus() {
        show()
        panel.ignoresMouseEvents = false
        panel.makeKey()
    }

    func resignFocus() {
        panel.makeFirstResponder(nil)
        panel.resignKey()
    }

    func setVisibleInCapture(_ visible: Bool) {
        panel.sharingType = visible ? .readOnly : .none
    }

    /// The agent acts under the island or the message: for a moment its clicks go
    /// through them. They stay in sight, so the user never loses Kitte while it works.
    func avoid(_ global: CGPoint) {
        guard panel.isVisible, let r = pillQuartzFrame() else { return }
        guard r.insetBy(dx: -12, dy: -12).contains(global) else { return }
        panel.ignoresMouseEvents = true
        asideUntil = Date().addingTimeInterval(1.6)
    }

    /// Kitte waits for the user: a click on the message is for the message again.
    func takeClicks() {
        guard asideUntil != .distantFuture else { return } // (one that only shows)
        asideUntil = .distantPast
        track()
    }
}

// MARK: - The view

struct NotchView: View {
    @Bindable var model: AppModel
    let state: NotchState
    @FocusState private var inputFocused: Bool
    @Environment(\.accessibilityReduceMotion) private var still

    private let spring = Animation.spring(response: 0.45, dampingFraction: 0.78)

    var body: some View {
        VStack(spacing: 0) {
            island.padding(.top, state.notch.gap)
            if showsMessage {
                message
                    .padding(.top, 9)
                    .transition(.asymmetric(
                        insertion: .scale(scale: 0.4, anchor: .top).combined(with: .opacity).combined(with: .offset(y: -14)),
                        removal: .scale(scale: 0.6, anchor: .top).combined(with: .opacity).combined(with: .offset(y: -10))))
            }
        }
        .frame(width: BubbleController.canvas.width, height: BubbleController.canvas.height, alignment: .top)
        .coordinateSpace(.named("notch"))
        .animation(spring, value: showsMessage)
        .animation(spring, value: messageKey)
        .animation(spring, value: state.hover)
        .animation(folding, value: model.pillAsKitte)
        .onChange(of: model.bubbleFocusTick) { inputFocused = true }
        .onChange(of: showsMessage, initial: true) { state.hasMessage = showsMessage }
    }

    /// The wings: out softly, slowing to the end; back in smoothly.
    private var folding: Animation {
        if still { return .easeInOut(duration: 0.2) }
        return model.pillAsKitte ? .easeIn(duration: NotchMotion.fold).delay(NotchMotion.foldDelay) : .smooth(duration: NotchMotion.unfold)
    }

    /// What is on the wings comes when there is room for it, and goes with them.
    private var filling: Animation { collapsed || still ? folding : .easeOut(duration: 0.45).delay(0.3) }

    // MARK: Island

    private var collapsed: Bool { model.pillAsKitte }
    /// Both wings are always the same width, so the notch stays in the
    /// middle; they widen only for play + stop while paused.
    private var extra: CGFloat { model.isRunning && model.isPaused ? 26 : 0 }
    private var wing: CGFloat { collapsed ? 0 : BubbleController.wing + extra }
    private var islandWidth: CGFloat { max(2 * wing + state.notch.width, floats ? state.notch.height : 0) }
    /// Not beside a notch: a capsule of its own.
    private var floats: Bool { !state.notch.real }

    private var island: some View {
        HStack(spacing: 0) {
            // Right wing (Hebrew starts there): the kite; while working, Stop
            // (and Play when paused) take its place.
            Group {
                if model.isRunning {
                    HStack(spacing: 6) { taskControls }
                } else {
                    KitteBadge(listening: listening, hover: false) { model.toggleListeningSession() }
                        .opacity(state.kiteAway ? 0 : 1)
                }
            }
            .opacity(collapsed ? 0 : 1).animation(filling, value: collapsed)
            .frame(width: wing)
            Spacer(minLength: state.notch.width)
            // Left wing: always the sound meter, so Stop never covers it; under
            // the pointer it becomes the microphone switch. (The menu: right click.)
            HStack(spacing: 6) { soundSide }
                .opacity(collapsed ? 0 : 1).animation(filling, value: collapsed)
                .frame(width: wing)
        }
        .frame(width: islandWidth, height: state.notch.height)
        .clipped()
        .contentShape(Rectangle())
        .onTapGesture { model.setBubbleExpanded(true, focus: true) }
        .background {
            NotchGlow(mode: glowMode, radius: state.notch.radius, floats: floats)
            if let pulse = state.pulse { NotchPulseLight(pulse: pulse, radius: state.notch.radius, floats: floats, still: still) }
            if floats {
                // (With no notch to fold into, it draws in to its middle and is gone.)
                Capsule().fill(Color.black)
                    .overlay { Capsule().strokeBorder(.white.opacity(0.16), lineWidth: 0.7) }
                    .shadow(color: .black.opacity(0.28), radius: 5, y: 2)
                    .scaleEffect(collapsed ? 0.6 : 1)
                    .opacity(collapsed ? 0 : 1)
            } else {
                NotchShape(bottom: collapsed ? 8 : 13, flare: 7)
                    .fill(Color.black)
                    .padding(.horizontal, -7)
            }
        }
        .onGeometryChange(for: CGRect.self) { $0.frame(in: .named("notch")) } action: { state.islandRect = $0 }
        .contextMenu { menuItems }
        // (Otherwise the place to write shows there, and the words would cover it.)
        .help(model.isRunning ? say("לחיצה לכתיבה · לחיצה ימנית לתפריט · לעצירה:", "Click to write · right-click for the menu · to stop:") + keys(.stop) : "")
    }

    private var glowMode: NotchGlow.Mode {
        if collapsed { return .off }
        if heardLive { return .listening }
        if model.isRunning && !model.isPaused { return .working }
        return .off
    }

    private var listening: Bool { model.ambientListening || model.voice.isListening }

    /// Stop, and Play when paused: in the kite's place while working.
    @ViewBuilder private var taskControls: some View {
        if model.isPaused {
            circleButton("play.fill", say("המשך", "Continue"), tint: Color(hex: "#3A7BFF"), fg: .white) { model.togglePause() }
        }
        circleButton("stop.fill", model.isPaused ? say("עצור", "Stop") : say("עצור", "Stop") + keys(.stop), tint: .white, fg: .black) { model.stop(reason: say("נעצר", "Stopped")) }
    }

    /// The sound meter (or a muted microphone); under the pointer, the
    /// microphone switch.
    @ViewBuilder private var soundSide: some View {
        if state.hover && !collapsed {
            Button { model.toggleListeningSession() } label: {
                Image(systemName: "mic.slash.fill") // to mute, and then (red) muted
                    .font(.system(size: 10, weight: .bold))
                    .foregroundStyle(listening ? Color.black : Color.white)
                    .frame(width: 22, height: 22)
                    .background(listening ? Color.white : Color.muted, in: .circle)
            }
            .buttonStyle(.plain)
            .help(listening ? say("הפסק להקשיב (המיקרופון נסגר)", "Stop listening (the microphone closes)") : say("התחל להקשיב", "Start Listening"))
            .accessibilityLabel(listening ? say("הפסק להקשיב", "Stop Listening") : say("התחל להקשיב", "Start Listening"))
            .transition(.scale(scale: 0.6).combined(with: .opacity))
        } else if listening {
            ListeningLight(active: true, engaged: heardLive)
                .frame(width: 22, height: 22)
                .transition(.opacity)
        } else {
            Image(systemName: "mic.slash.fill")
                .font(.system(size: 11, weight: .semibold))
                .foregroundStyle(Color.muted)
                .frame(width: 22, height: 22)
                .help(say("מושתק", "Muted")).accessibilityLabel(say("מושתק", "Muted"))
        }
    }

    @ViewBuilder private var menuItems: some View {
        Button(listening ? say("הפסק להקשיב", "Stop Listening") : say("התחל להקשיב", "Start Listening"), systemImage: listening ? "mic.slash" : "mic") { model.toggleListeningSession() }
        Button(say("כתוב ל-Kitte", "Write to Kitte"), systemImage: "character.cursor.ibeam") { model.setBubbleExpanded(true, focus: true) }
        Button(say("משימה חדשה", "New Task"), systemImage: "plus") { model.newTask() }
        Button(say("סמן על המסך", "Mark the Screen"), systemImage: "pencil.tip") { model.setDrawing(!model.overlayModel.drawing) }
        if model.isRunning {
            Button(model.isPaused ? say("המשך", "Continue") : say("השהה", "Pause"), systemImage: model.isPaused ? "play" : "pause") { model.togglePause() }
        }
        if model.teaching {
            Button(say("סיימתי להראות", "Done Showing"), systemImage: "checkmark") { model.endTeaching() }
        }
        if !model.watching.isEmpty {
            Button(say("הפסק לעקוב: \(model.watching.joined(separator: ", "))", "Stop Watching: \(model.watching.joined(separator: ", "))"), systemImage: "eye.slash") { _ = model.stopWatching() }
        }
        Divider()
        Button(say("היסטוריה ופעולות", "History and Actions"), systemImage: "sidebar.right") { model.panel?.toggle() }
        Button(say("הגדרות…", "Settings…"), systemImage: "gearshape") { AppDelegate.shared?.showSettings() }
        Button(say("הסתר את Kitte", "Hide Kitte"), systemImage: "eye.slash") { model.pillMinimized = true }
    }

    private func circleButton(_ symbol: String, _ help: String, tint: Color, fg: Color, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Image(systemName: symbol)
                .font(.system(size: 9.5, weight: .bold))
                .foregroundStyle(fg)
                .frame(width: 22, height: 22)
                .background(tint, in: .circle)
                .contentShape(Circle())
        }
        .buttonStyle(.plain)
        .help(help)
        .accessibilityLabel(help)
    }

    // MARK: Message under the notch

    private var black: Bool { model.settings.notchLook == "black" }

    /// Only when there is something to say: the user just turned the microphone
    /// on, Kitte works, answers or asks, or the user opened it to type.
    private var showsMessage: Bool { !collapsed && !model.pillMinimized && (showsLive || messageText != nil || offersWriting) }

    private var messageKey: String { showsLive || offersWriting ? "live" : (messageText ?? "") }

    /// Nothing else to show, and the pointer rests on the island: where to
    /// write, and the keys that open it from anywhere.
    private var offersWriting: Bool { state.near && !showsLive && messageText == nil && !model.isRunning }

    private var message: some View {
        VStack(alignment: .leading, spacing: 10) {
            if showsLive {
                live
            } else if offersWriting {
                Button { model.setBubbleExpanded(true, focus: true) } label: {
                    HStack(spacing: 8) {
                        Text(hint).font(.system(size: 13, weight: .medium))
                        Spacer(minLength: 0)
                        Text(model.settings.shortcut(.write).title).font(.system(size: 11, weight: .medium))
                    }
                    .foregroundStyle(.secondary)
                    .frame(width: 250)
                    .padding(10).contentShape(.rect).padding(-10)
                }
                .buttonStyle(.plain)
                .accessibilityLabel(say("כתוב ל-Kitte", "Write to Kitte"))
            } else if let text = messageText {
                AtMost(width: 320) {
                    HStack(alignment: .center, spacing: 8) {
                        switch model.workState {
                        case .working, .correcting, .trouble: WorkingDots()
                        case .listening: Image(systemName: "waveform").font(.system(size: 12, weight: .semibold)).foregroundStyle(Color(hex: "#5B95FF"))
                        case .following: Image(systemName: "waveform").font(.system(size: 12, weight: .semibold)).foregroundStyle(Color(hex: "#5B95FF"))
                        case .learning: Image(systemName: "eye").font(.system(size: 12, weight: .semibold)).foregroundStyle(Color(hex: "#5B95FF"))
                        case .stopping: Image(systemName: "hand.raised.fill").font(.system(size: 11, weight: .semibold))
                        default: EmptyView()
                        }
                        Text(text.rtlLines)
                            .font(.system(size: 13, weight: .medium))
                            .lineLimit(3)
                            .multilineTextAlignment(.leading)
                            .fixedSize(horizontal: false, vertical: true)
                            .contentTransition(.opacity)
                    }
                }
                .contentShape(Rectangle())
                .onTapGesture { if model.teaching { model.endTeaching() } else { model.setBubbleExpanded(true, focus: true) } }
            }
        }
        .foregroundStyle(black ? Color.white : Color.primary)
        .padding(.horizontal, 15)
        .padding(.top, 10 + MessageShape.tip)
        .padding(.bottom, 10)
        .modifier(MessageLook(black: black))
        // Typing: a soft frame of light around the whole message, its arrow too.
        .overlay {
            MessageShape(radius: 17)
                .stroke(LinearGradient(colors: [Color(hex: "#8FB8FF"), Color(hex: "#3A6BFF")], startPoint: .top, endPoint: .bottom), lineWidth: 1.6)
                .shadow(color: Color(hex: "#3A6BFF").opacity(0.55), radius: 5)
                .opacity(typing ? 1 : 0)
                .allowsHitTesting(false)
        }
        .shadow(color: .black.opacity(black ? 0.25 : 0.1), radius: 8, y: 3)
        .environment(\.colorScheme, black ? .dark : .light)
        .onGeometryChange(for: CGRect.self) { $0.frame(in: .named("notch")) } action: { state.messageRect = $0 }
        .animation(.easeInOut(duration: 0.2), value: typing)
    }

    private var typing: Bool { state.isKey && inputFocused && model.bubbleExpanded }

    private var heardLive: Bool {
        model.voice.isListening && (!model.ambientListening || model.isEngaged)
    }

    /// The words in the message: never what the user said.
    private var messageText: String? {
        // Told not to look: it stays there for as long as it is so.
        // (With the pointer there it gives way to the writing box.)
        if model.notLooking, model.isRunning || model.bubbleLine == nil && !state.near { return AppModel.notLookingLine }
        if let state = model.workState { return state.text }
        if let line = model.bubbleLine { return line }
        return nil
    }

    // Live: a question, an approval, "for me?", or the typing box.

    private var showsLive: Bool {
        model.pendingQuestion != nil || model.pendingConfirmation != nil || model.pendingMaybe != nil || model.micOffer != nil || model.bubbleExpanded
    }

    private var live: some View {
        VStack(alignment: .leading, spacing: 10) {
            if let req = model.pendingConfirmation {
                CompactConfirmation(request: req, model: model)
            } else if let maybe = model.pendingMaybe {
                VStack(alignment: .leading, spacing: 8) {
                    Text(say("בשבילי?", "For me?")).font(.system(size: 11)).foregroundStyle(.secondary)
                    Text(say("״\(maybe)״", "“\(maybe)”").rtlLines).font(.system(size: 13, weight: .medium)).lineLimit(3)
                    HStack(spacing: 8) {
                        Button(say("כן, בצע", "Yes, Do It")) { model.resolveMaybe(maybe) }.buttonStyle(SolidButton(fill: SolidButton.blue))
                        Button(say("לא", "No")) { model.resolveMaybe(nil) }.buttonStyle(SolidButton())
                        Spacer(minLength: 0)
                        Text(say("או אמור ״כן״", "or say “yes”")).font(.system(size: 10.5)).foregroundStyle(.secondary)
                    }
                }
            } else if let percent = model.micOffer {
                VStack(alignment: .leading, spacing: 8) {
                    Text(say("קשה לי לשמוע: המיקרופון מונמך ל־\(percent)%.", "It’s hard for me to hear: the microphone is turned down to \(percent)%.").rtlLines)
                        .font(.system(size: 13, weight: .medium)).fixedSize(horizontal: false, vertical: true)
                    HStack(spacing: 8) {
                        Button(say("להעלות ל־\(MicVolume.percent(MicVolume.good))%", "Raise to \(MicVolume.percent(MicVolume.good))%")) { model.resolveMicOffer(true) }.buttonStyle(SolidButton(fill: SolidButton.blue))
                        Button(say("לא", "No")) { model.resolveMicOffer(false) }.buttonStyle(SolidButton())
                        Spacer(minLength: 0)
                        Text(say("או אמור ״כן״", "or say “yes”")).font(.system(size: 10.5)).foregroundStyle(.secondary)
                    }
                }
            } else if model.pendingQuestion != nil {
                // The question is on the screen; here only the place to answer.
                Text(say("❓ מחכה לתשובה שלך", "❓ Waiting for your answer"))
                    .font(.system(size: 13.5, weight: .semibold))
                    .fixedSize(horizontal: false, vertical: true)
            } else if model.isRunning, let text = messageText {
                Text(text.rtlLines).font(.system(size: 12)).foregroundStyle(.secondary).lineLimit(1)
            }
            if model.bubbleExpanded || model.pendingQuestion != nil {
                inputRow
            }
        }
        .frame(width: model.bubbleExpanded && !model.isRunning && model.pendingQuestion == nil && model.pendingConfirmation == nil ? 250 : 300, alignment: .leading)
    }

    private var hint: String {
        model.pendingQuestion != nil ? say("התשובה שלך…", "Your answer…") : (model.isRunning ? say("תיקון או הוראה…", "A correction or instruction…") : say("לכתוב ל־Kitte…", "Write to Kitte…"))
    }

    /// After what was already written, and not over it (macOS marks it all).
    private func takeCursor() {
        Task {
            inputFocused = true
            guard !model.draft.isEmpty else { return }
            for _ in 0..<25 {
                try? await Task.sleep(for: .milliseconds(20))
                guard let text = state.window?.firstResponder as? NSTextView, text.selectedRange().length > 0 else { continue }
                return text.moveToEndOfDocument(nil)
            }
        }
    }

    private var inputRow: some View {
        HStack(spacing: 8) {
            TextField(hint, text: $model.draft, axis: .vertical)
                .textFieldStyle(.plain)
                .typedByLanguage()
                .accessibilityLabel(hint)
                .font(.system(size: 13, weight: .medium))
                .lineLimit(1...3)
                .focused($inputFocused)
                // Opened to write: the box is only being made when it is asked
                // to take the cursor, so it takes it once it is there.
                .onAppear { if model.bubbleExpanded { takeCursor() } }
                .onSubmit { model.submitDraft() }
                .onExitCommand { model.setBubbleExpanded(false) }
            if !model.draft.trimmingCharacters(in: .whitespaces).isEmpty {
                Button { model.submitDraft() } label: {
                    Image(systemName: "arrow.up").font(.system(size: 11, weight: .bold)).foregroundStyle(.white)
                        .frame(width: 22, height: 22).background(Color(hex: "#3A7BFF"), in: .circle)
                }
                .buttonStyle(.plain)
                .help(say("שליחה", "Send")).accessibilityLabel(say("שליחה", "Send"))
                .transition(.scale.combined(with: .opacity))
            }
        }
    }
}

/// As narrow as its words, up to a width; past it the words wrap and it
/// grows downwards.
private struct AtMost: Layout {
    let width: CGFloat
    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        guard let content = subviews.first else { return .zero }
        let one = content.sizeThatFits(.unspecified)
        return one.width <= width ? one : content.sizeThatFits(.init(width: width, height: nil))
    }
    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        subviews.first?.place(at: bounds.origin, proposal: .init(bounds.size))
    }
}

/// The message's surface: real Liquid Glass, or black with no frame.
private struct MessageLook: ViewModifier {
    let black: Bool
    func body(content: Content) -> some View {
        if black {
            content.background(MessageShape(radius: 17).fill(Color(hex: "#0B0B0C").opacity(0.95)))
        } else {
            content.glassEffect(.regular, in: MessageShape(radius: 17))
        }
    }
}

// MARK: - Pieces

/// The kite on the island, and the listening switch: blue while Kitte
/// listens, dim when the microphone is off; under the pointer it becomes
/// a microphone switch.
private struct KitteBadge: View {
    let listening: Bool
    let hover: Bool
    let toggle: () -> Void

    var body: some View {
        Button(action: toggle) {
            ZStack {
                if hover {
                    // A microphone, not stop / play: stop and play belong to
                    // the task (on the other side), and two stops confused.
                    Image(systemName: listening ? "mic.slash.fill" : "mic.fill")
                        .font(.system(size: 10, weight: .bold))
                        .foregroundStyle(listening ? Color.black : Color.white)
                        .frame(width: 22, height: 22)
                        .background(listening ? Color.white : Color(hex: "#3A7BFF"), in: .circle)
                        .transition(.scale(scale: 0.6).combined(with: .opacity))
                } else {
                    KiteShape()
                        .fill(listening ? Color(hex: "#8FB0FF") : Color.white.opacity(0.6))
                        .frame(width: 22, height: 19)
                        .shadow(color: listening ? Color(hex: "#3A6BFF").opacity(0.8) : .clear, radius: 4)
                        .transition(.opacity)
                }
            }
            .frame(width: 26, height: 24)
            .contentShape(Rectangle())
            .animation(.easeOut(duration: 0.15), value: hover)
        }
        .buttonStyle(.plain)
        .help(listening ? say("הפסק להקשיב (המיקרופון נסגר)", "Stop listening (the microphone closes)") : say("התחל להקשיב", "Start Listening"))
        .accessibilityLabel(listening ? say("הפסק להקשיב", "Stop Listening") : say("התחל להקשיב", "Start Listening"))
    }
}

extension Color {
    /// The microphone is off.
    static let muted = Color(hex: "#FF453A")
}

/// Listening: four bars that move with the microphone, like a sound meter
/// (brighter while the user talks to Kitte).
private struct ListeningLight: View {
    let active: Bool
    var engaged = false
    @State private var smooth = SmoothLevel()

    var body: some View {
        TimelineView(.animation(minimumInterval: 1.0 / 30, paused: !active)) { tl in
            let t = tl.date.timeIntervalSinceReferenceDate
            let lvl = smooth.next(active ? MicLevel.shared.current : 0)
            HStack(spacing: 2.2) {
                ForEach(0..<4, id: \.self) { k in
                    let wob = 0.45 + 0.55 * abs(sin(t * (6 + Double(k) * 1.7) + Double(k) * 1.3))
                    Capsule()
                        .fill(Color(hex: engaged ? "#6E93FF" : "#4A6FE0"))
                        .frame(width: 2.6, height: 14)
                        .scaleEffect(y: 0.18 + min(1, lvl * 1.3) * wob * 0.82, anchor: .center)
                }
            }
        }
    }
}

/// A level eased so bars follow the voice without flicker.
final class SmoothLevel {
    private var v = 0.0
    func next(_ target: Double) -> Double {
        v += (max(0, min(1, target)) - v) * (target > v ? 0.5 : 0.15)
        return v
    }
}

/// Three dots that breathe while Kitte works.
private struct WorkingDots: View {
    var body: some View {
        TimelineView(.animation(minimumInterval: 1.0 / 20)) { tl in
            let t = tl.date.timeIntervalSinceReferenceDate
            HStack(spacing: 2.5) {
                ForEach(0..<3, id: \.self) { k in
                    Circle()
                        .fill(Color(hex: "#5B83FF"))
                        .frame(width: 4, height: 4)
                        .opacity(0.35 + 0.65 * abs(sin(t * 3 + Double(k) * 0.7)))
                }
            }
        }
        .frame(width: 18)
    }
}

/// The island's outline: flush with the top of the screen, flaring into it at
/// the top corners like the notch itself, rounded at the bottom.
nonisolated struct NotchShape: Shape {
    var bottom: CGFloat
    var flare: CGFloat

    var animatableData: CGFloat {
        get { bottom }
        set { bottom = newValue }
    }

    func path(in rect: CGRect) -> Path {
        Self.outline(rect.insetBy(dx: flare, dy: 0), bottom: bottom, flare: flare, closed: true)
    }

    static func outline(_ r: CGRect, bottom: CGFloat, flare: CGFloat, closed: Bool) -> Path {
        let b = max(0, min(bottom, r.height - flare, r.width / 2))
        var p = Path()
        p.move(to: CGPoint(x: r.minX - flare, y: r.minY))
        p.addQuadCurve(to: CGPoint(x: r.minX, y: r.minY + flare), control: CGPoint(x: r.minX, y: r.minY))
        p.addLine(to: CGPoint(x: r.minX, y: r.maxY - b))
        p.addQuadCurve(to: CGPoint(x: r.minX + b, y: r.maxY), control: CGPoint(x: r.minX, y: r.maxY))
        p.addLine(to: CGPoint(x: r.maxX - b, y: r.maxY))
        p.addQuadCurve(to: CGPoint(x: r.maxX, y: r.maxY - b), control: CGPoint(x: r.maxX, y: r.maxY))
        p.addLine(to: CGPoint(x: r.maxX, y: r.minY + flare))
        p.addQuadCurve(to: CGPoint(x: r.maxX + flare, y: r.minY), control: CGPoint(x: r.maxX, y: r.minY))
        if closed { p.closeSubpath() }
        return p
    }

    /// The line the light runs along, the middle of the bottom in the middle of it: from
    /// corner to corner under the top of the screen, or all around a capsule.
    static func edge(_ r: CGRect, radius: CGFloat, floats: Bool) -> Path {
        guard floats else { return outline(r, bottom: radius, flare: 0, closed: false) }
        let b = min(r.height, r.width) / 2
        var p = Path()
        p.move(to: CGPoint(x: r.midX, y: r.minY))
        p.addLine(to: CGPoint(x: r.minX + b, y: r.minY))
        p.addArc(center: CGPoint(x: r.minX + b, y: r.midY), radius: b, startAngle: .degrees(-90), endAngle: .degrees(90), clockwise: true)
        p.addLine(to: CGPoint(x: r.maxX - b, y: r.maxY))
        p.addArc(center: CGPoint(x: r.maxX - b, y: r.midY), radius: b, startAngle: .degrees(90), endAngle: .degrees(-90), clockwise: true)
        p.closeSubpath()
        return p
    }
}

/// A rounded message with a small arrow at the top middle, pointing up at
/// the notch it came out of.
nonisolated struct MessageShape: InsettableShape {
    static let tip: CGFloat = 7
    var radius: CGFloat
    var inset: CGFloat = 0

    func inset(by amount: CGFloat) -> MessageShape { MessageShape(radius: radius, inset: inset + amount) }

    /// One outline: the rounded body with the arrow rising out of its top
    /// edge, so a frame drawn on it wraps the arrow too.
    func path(in rect: CGRect) -> Path {
        let r = rect.insetBy(dx: inset, dy: inset)
        let top = r.minY + Self.tip
        let rad = min(radius, (r.maxY - top) / 2, r.width / 2)
        let half: CGFloat = 9   // half the arrow's base
        var p = Path()
        p.move(to: CGPoint(x: r.minX + rad, y: top))
        // Top edge to the arrow, up to its rounded point, and down again.
        p.addLine(to: CGPoint(x: r.midX - half, y: top))
        p.addCurve(to: CGPoint(x: r.midX - 1.6, y: r.minY + 0.8),
                   control1: CGPoint(x: r.midX - half * 0.45, y: top),
                   control2: CGPoint(x: r.midX - 3.2, y: r.minY + 2))
        p.addQuadCurve(to: CGPoint(x: r.midX + 1.6, y: r.minY + 0.8), control: CGPoint(x: r.midX, y: r.minY - 0.4))
        p.addCurve(to: CGPoint(x: r.midX + half, y: top),
                   control1: CGPoint(x: r.midX + 3.2, y: r.minY + 2),
                   control2: CGPoint(x: r.midX + half * 0.45, y: top))
        p.addLine(to: CGPoint(x: r.maxX - rad, y: top))
        p.addArc(tangent1End: CGPoint(x: r.maxX, y: top), tangent2End: CGPoint(x: r.maxX, y: top + rad), radius: rad)
        p.addLine(to: CGPoint(x: r.maxX, y: r.maxY - rad))
        p.addArc(tangent1End: CGPoint(x: r.maxX, y: r.maxY), tangent2End: CGPoint(x: r.maxX - rad, y: r.maxY), radius: rad)
        p.addLine(to: CGPoint(x: r.minX + rad, y: r.maxY))
        p.addArc(tangent1End: CGPoint(x: r.minX, y: r.maxY), tangent2End: CGPoint(x: r.minX, y: r.maxY - rad), radius: rad)
        p.addLine(to: CGPoint(x: r.minX, y: top + rad))
        p.addArc(tangent1End: CGPoint(x: r.minX, y: top), tangent2End: CGPoint(x: r.minX + rad, y: top), radius: rad)
        p.closeSubpath()
        return p
    }
}

/// The light around the island: while the user talks to Kitte it follows the
/// voice (wider and brighter as they speak); while Kitte works it breathes.
struct NotchGlow: View {
    enum Mode { case off, listening, working }
    var mode: Mode
    var radius: CGFloat
    var floats = false
    static let margin: CGFloat = 40

    @State private var smooth = 0.0

    var body: some View {
        ZStack {
            if mode != .off {
                TimelineView(.animation(minimumInterval: 1.0 / 30)) { tl in
                    let t = tl.date.timeIntervalSinceReferenceDate
                    let level = mode == .listening ? MicLevel.shared.current : 0
                    Canvas { ctx, size in
                        let body = CGRect(x: Self.margin, y: Self.margin - (floats ? 0 : 1), width: size.width - 2 * Self.margin, height: size.height - 2 * Self.margin + (floats ? 0 : 1))
                        let edge = NotchShape.edge(body, radius: radius, floats: floats)
                        let breath = 0.5 + 0.5 * sin(t * (mode == .working ? 1.6 : 2.4))
                        let l = Self.eased(level, t: t)
                        let strength = mode == .working ? 0.35 + 0.2 * breath : 0.55 + 0.1 * breath + 0.35 * l
                        let spread = mode == .working ? 0.2 + 0.1 * breath : 0.3 + 0.7 * l
                        var halo = ctx
                        halo.addFilter(.blur(radius: 8 + 9 * spread))
                        halo.stroke(edge, with: .color(Color(hex: "#3A6BFF").opacity(0.9 * strength)),
                                    style: StrokeStyle(lineWidth: 8 + 12 * spread, lineCap: .round))
                        var near = ctx
                        near.addFilter(.blur(radius: 2.5 + 2 * spread))
                        near.stroke(edge, with: .color(Color(hex: "#8FB8FF").opacity(0.9 * strength)),
                                    style: StrokeStyle(lineWidth: 2.5 + 2 * spread, lineCap: .round))
                        ctx.stroke(edge, with: .color(.white.opacity(0.35 * strength)), style: StrokeStyle(lineWidth: 0.8, lineCap: .round))
                    }
                }
                .drawingGroup()
                .transition(.opacity)
            }
        }
        .padding(-Self.margin)
        .animation(.easeInOut(duration: 0.4), value: mode)
        .allowsHitTesting(false)
    }

    /// The voice's level, eased so the light follows it without flicker.
    private nonisolated(unsafe) static var last = 0.0
    private static func eased(_ target: Double, t: Double) -> Double {
        last += (max(0, min(1, target)) - last) * (target > last ? 0.45 : 0.12)
        return last
    }
}

/// The light of arriving and leaving: it opens from under the notch to both
/// sides, with a brighter point at each end, and goes back the same way.
struct NotchPulseLight: View {
    let pulse: NotchPulse
    let radius: CGFloat
    var floats = false
    let still: Bool
    /// (Set only for drawing one moment in checks.)
    var at: Double?
    private static let margin: CGFloat = 60

    var body: some View {
        TimelineView(.animation) { tl in
            let light = pulse.motion.light(at: at ?? tl.date.timeIntervalSince(pulse.start), still: still)
            Canvas { ctx, size in
                guard light.strength > 0.003 else { return }
                let body = CGRect(x: Self.margin, y: Self.margin - (floats ? 0 : 1), width: size.width - 2 * Self.margin, height: size.height - 2 * Self.margin + (floats ? 0 : 1))
                let half = light.reach / 2
                let edge = NotchShape.edge(body, radius: radius, floats: floats).trimmedPath(from: 0.5 - half, to: 0.5 + half)
                func stroke(_ path: Path, _ color: Color, _ opacity: Double, width: Double, blur: Double) {
                    var layer = ctx
                    if blur > 0 { layer.addFilter(.blur(radius: blur)) }
                    layer.stroke(path, with: .color(color.opacity(opacity * light.strength)), style: StrokeStyle(lineWidth: width, lineCap: .round, lineJoin: .round))
                }
                stroke(edge, Color(hex: "#3A6BFF"), 0.95, width: 10 + 14 * light.spread, blur: 9 + 10 * light.spread)
                stroke(edge, Color(hex: "#8FB8FF"), 0.95, width: 3 + 2 * light.spread, blur: 2.5 + 2 * light.spread)
                stroke(edge, Color(hex: "#FFFFFF"), 0.7, width: 1.2, blur: 0)
                // The two ends lead, until they reach the top of the screen.
                if !still, light.reach < 0.98 {
                    let tip = min(0.05, half)
                    let full = NotchShape.edge(body, radius: radius, floats: floats)
                    for part in [full.trimmedPath(from: 0.5 - half, to: 0.5 - half + tip), full.trimmedPath(from: 0.5 + half - tip, to: 0.5 + half)] {
                        stroke(part, Color(hex: "#CFE0FF"), 0.9, width: 7, blur: 5)
                        stroke(part, Color(hex: "#FFFFFF"), 1, width: 2.4, blur: 0.8)
                    }
                }
            }
        }
        .drawingGroup()
        .padding(-Self.margin)
        .allowsHitTesting(false)
        .accessibilityHidden(true)
    }
}

private struct CompactConfirmation: View {
    let request: ConfirmationRequest
    let model: AppModel

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            Label { Text(request.title) } icon: {
                Image(systemName: "hand.raised.fill").foregroundStyle(request.risk == .dangerous ? .red : .orange)
            }
                .font(.system(size: 12.5, weight: .semibold))
                .lineLimit(9) // a whole command, as it will run
            // Why, and where: whoever approves here sees no other window.
            let why = ([request.detail] + request.reasons).filter { !$0.isEmpty }
            if !why.isEmpty {
                Text(why.joined(separator: "\n").rtlLines).font(.system(size: 11)).foregroundStyle(.secondary).lineLimit(4)
                    .fixedSize(horizontal: false, vertical: true)
            }
            HStack(spacing: 8) {
                Button(say("אשר", "Approve")) { model.resolveConfirmation(.approve) }
                    .buttonStyle(SolidButton(fill: request.risk == .dangerous ? SolidButton.red : SolidButton.blue))
                    .keyboardShortcut(.return, modifiers: [.command, .shift])
                Button(say("דחה", "Deny")) { model.resolveConfirmation(.deny(reason: nil)) }
                    .buttonStyle(SolidButton())
                Spacer(minLength: 0)
                Text(say("או אמור ״כן״ / ״לא״", "or say “yes” / “no”")).font(.system(size: 10.5)).foregroundStyle(.secondary)
            }
            .padding(.top, 2)
        }
    }
}

nonisolated struct KiteShape: Shape {
    /// Never mirrored: SwiftUI flips shapes in right-to-left windows, and the
    /// kite in the notch would then point the other way.
    var layoutDirectionBehavior: LayoutDirectionBehavior { .fixed }

    func path(in rect: CGRect) -> Path { Path(KiteGlyph.cgPath(in: rect)) }
}
