import AppKit
import AVFoundation
import KitteKit
import SwiftUI

/// "Welcome", once, when the first run is over: a card that drops out of the
/// notch, in which the kite writes Kitte's name (`KitteIntro`). Then the island opens
/// in the notch, the kite flies from the card to its place there, and the card says
/// where Kitte lives and what to say first. It leaves by itself.
/// It never takes the keyboard. A click closes it.
final class Greeting {
    static let shared = Greeting()
    private static let seen = "Greeted"
    private var panel: NSPanel?
    private var sound: AVAudioPlayer?
    private var closed: () -> Void = {}
    private var opensNotch: (() -> Void)?
    private weak var bubble: BubbleController?

    /// It was not shown yet.
    var isDue: Bool { !UserDefaults.standard.bool(forKey: Self.seen) }

    /// - Parameter opensNotch: the name is written: the island opens now. Always called, once.
    func showOnce(after seconds: Double, sounds: SoundFX, bubble: BubbleController, opensNotch: @escaping () -> Void) {
        guard isDue else { return }
        UserDefaults.standard.set(true, forKey: Self.seen)
        DispatchQueue.main.asyncAfter(deadline: .now() + seconds) { [weak self] in self?.show(sounds: sounds, bubble: bubble, opensNotch: opensNotch) }
    }

    func show(sounds: SoundFX, bubble: BubbleController, opensNotch: @escaping () -> Void, closed: @escaping () -> Void = {}) {
        guard panel == nil, let screen = NSScreen.screens.first(where: { $0.safeAreaInsets.top > 0 }) ?? NSScreen.screens.first else { return opensNotch() }
        let intro = NSWorkspace.shared.accessibilityDisplayShouldReduceMotion ? nil : KitteIntro()
        self.closed = closed
        self.bubble = bubble
        // (The intro has its own sound; without it the island opens with the usual one.)
        self.opensNotch = {
            if intro == nil { sounds.play(.open) } else { bubble.state.kiteAway = true }
            opensNotch()
        }
        if intro != nil, sounds.enabled, let url = KitteIntro.sound {
            sound = try? AVAudioPlayer(contentsOf: url)
            sound?.volume = sounds.volume
            sound?.prepareToPlay()
        }
        // From the top of the screen, over the island: the kite flies there. Clicks
        // are taken only by the card; the rest of the window is clear.
        let bar = max(screen.safeAreaInsets.top, screen.frame.maxY - screen.visibleFrame.maxY, NotchSize.none.gap + NotchSize.none.height)
        let size = CGSize(width: GreetingView.size.width, height: GreetingView.size.height + bar)
        let panel = NSPanel(contentRect: NSRect(x: screen.frame.midX - size.width / 2, y: screen.frame.maxY - size.height, width: size.width, height: size.height),
                            styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        panel.level = NSWindow.Level(NSWindow.Level.statusBar.rawValue + 1)
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = false
        panel.hidesOnDeactivate = false
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
        let home = bubble.kiteHome
        let host = GreetingHost(rootView: GreetingView(intro: intro, bar: bar, home: CGPoint(x: size.width / 2 + home.x, y: home.y)) { [weak self] step in
            switch step {
            case .begins: self?.sound?.play()
            case .skipped: self?.sound?.setVolume(0, fadeDuration: 0.2)
            case .written: self?.openNotch()
            case .landed: self?.kiteIsHome()
            case .closed: self?.close()
            }
        })
        host.safeAreaRegions = []
        host.sizingOptions = []
        panel.contentView = host
        self.panel = panel
        panel.orderFrontRegardless()
        NSAccessibility.post(element: NSApp as Any, notification: .announcementRequested, userInfo: [
            .announcement: GreetingView.title + ". " + GreetingView.place, .priority: NSAccessibilityPriorityLevel.high.rawValue])
    }

    private func openNotch() {
        opensNotch?()
        opensNotch = nil
    }

    private func kiteIsHome() {
        guard bubble?.state.kiteAway == true else { return }
        withAnimation(.easeOut(duration: 0.3)) { bubble?.state.kiteAway = false }
    }

    private func close() {
        openNotch()
        kiteIsHome()
        panel?.close()
        panel = nil
        sound?.setVolume(0, fadeDuration: 0.2)
        sound = nil
        closed()
    }
}

private final class GreetingHost: NSHostingView<GreetingView> {
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
}

struct GreetingView: View {
    enum Step { case begins, skipped, written, landed, closed }

    /// Under the menu bar; the card has room around it for its shadow and its bounce.
    static let size = CGSize(width: 420, height: 270)
    static let gap: CGFloat = 14
    static var title: String { say("ברוכים הבאים ל-Kitte", "Welcome to Kitte") }
    static var place: String { say("אני כאן למעלה. לוחצים על העפיפון ומדברים.", "I live up here. Click the kite and talk.") }
    static var example: String { say("למשל: ״תפתח לי את היומן״", "Try: “Open my calendar”") }

    /// (Set only for drawing the card in checks.)
    var finished = false
    /// The name comes first, in the same card. Nil: only the words.
    var intro: KitteIntro?
    /// The height of the menu bar over it, and the kite's place there.
    var bar: CGFloat = 0
    var home = CGPoint.zero
    let step: (Step) -> Void
    @Environment(\.accessibilityReduceMotion) private var still
    @State private var open: Bool
    /// When the intro began; nil before it and after it.
    @State private var start: Date?
    /// The kite may be drawn over the menu bar.
    @State private var flying = false
    @State private var words: Bool
    /// A click while the name was being written.
    @State private var hurry = false
    @State private var hovering = false

    init(finished: Bool = false, intro: KitteIntro? = nil, bar: CGFloat = 0, home: CGPoint = .zero, step: @escaping (Step) -> Void = { _ in }) {
        self.finished = finished
        self.intro = intro
        self.bar = bar
        self.home = home
        self.step = step
        _open = State(initialValue: finished)
        _words = State(initialValue: finished)
    }

    var body: some View {
        GreetingCard(intro: words && start == nil ? nil : intro, start: start, words: words, above: bar + Self.gap, home: home)
            .onHover { hovering = $0 }
            .onTapGesture { if words { Task { await leave() } } else if !hurry { step(.skipped); hurry = true } }
            .accessibilityElement(children: .combine)
            .accessibilityAddTraits(.isButton)
            .accessibilityHint(say("סגירה", "Close"))
            .scaleEffect(open || still ? 1 : 0.3, anchor: .top)
            .offset(y: open || still ? 0 : -30)
            .opacity(open ? 1 : 0)
            .padding(.top, bar + Self.gap)
            .frame(width: Self.size.width, height: Self.size.height + bar, alignment: .top)
            .clipShape(BelowBar(top: flying ? 0 : bar))
            .environment(\.layoutDirection, AppLanguage.current.direction)
            .task {
                guard !finished else { return }
                withAnimation(still ? .easeOut(duration: 0.25) : .spring(duration: 0.55, bounce: 0.28)) { open = true }
                if intro != nil {
                    try? await Task.sleep(for: .seconds(0.3))
                    if !hurry { step(.begins) }
                    start = Date()
                    await reach(KitteIntro.written)
                    if Task.isCancelled { return }
                    flying = true
                    step(.written)
                    await reach(KitteIntro.lands - 0.1)
                    withAnimation(.easeOut(duration: 0.5)) { words = true }
                    await reach(KitteIntro.lands)
                    step(.landed)
                    await reach(KitteIntro.over)
                    start = nil
                    flying = false
                } else {
                    try? await Task.sleep(for: .seconds(0.2))
                    step(.written)
                    withAnimation(still ? nil : .easeOut(duration: 0.4)) { words = true }
                }
                // Long enough to read, and longer while the pointer is on it.
                var left = 8.0
                while left > 0 {
                    try? await Task.sleep(for: .seconds(0.25))
                    if Task.isCancelled { return }
                    if !hovering { left -= 0.25 }
                }
                await leave()
            }
    }

    /// Waits for a moment of the intro. (A click goes straight to the end of the writing.)
    private func reach(_ moment: Double) async {
        while let start, !Task.isCancelled {
            let now = Date().timeIntervalSince(start)
            if hurry, now < KitteIntro.written { self.start = Date().addingTimeInterval(-KitteIntro.written); continue }
            if now >= moment { return }
            try? await Task.sleep(for: .seconds(min(0.05, moment - now)))
        }
    }

    /// Back into the notch it came from.
    private func leave() async {
        withAnimation(still ? .easeIn(duration: 0.2) : .easeIn(duration: 0.24)) { open = false }
        try? await Task.sleep(for: .seconds(0.28))
        step(.closed)
    }
}

/// Everything under the menu bar; from the top of the screen while the kite flies.
nonisolated private struct BelowBar: Shape {
    var top: CGFloat
    func path(in rect: CGRect) -> Path { Path(CGRect(x: rect.minX, y: rect.minY + top, width: rect.width, height: rect.height - top)) }
}

/// The card: one size from the first moment of the intro to the end.
struct GreetingCard: View {
    static let size = CGSize(width: 360, height: 202)
    var intro: KitteIntro?
    var start: Date?
    var words: Bool
    /// The room over the card, up to the top of the screen, and the kite's place there.
    var above: CGFloat = 0
    var home = CGPoint.zero
    /// (Set only for pictures in checks: this moment of the intro.)
    var moment: Double?

    var body: some View {
        VStack(spacing: 0) {
            Text(AppLanguage.mark + GreetingView.title).font(.system(size: 26, weight: .bold))
            Text(AppLanguage.mark + GreetingView.place).font(.system(size: 15)).foregroundStyle(ink.opacity(0.78)).padding(.top, 6)
            Text(AppLanguage.mark + GreetingView.example).font(.system(size: 14, weight: .medium))
                .padding(.horizontal, 14).padding(.vertical, 7)
                .background(.white.opacity(0.62), in: .capsule)
                .padding(.top, 18)
        }
        .opacity(words ? 1 : 0).offset(y: words ? 0 : 8)
        .foregroundStyle(ink)
        .multilineTextAlignment(.center)
        .frame(width: Self.size.width, height: Self.size.height)
        .overlay(alignment: .top) {
            if let intro {
                TimelineView(.animation(paused: start == nil)) { _ in
                    let time = moment ?? start.map { Date().timeIntervalSince($0) } ?? 0
                    Canvas { context, size in
                        intro.draw(in: context, middle: CGPoint(x: size.width / 2, y: above + Self.size.height / 2), scale: 0.538, at: time, home: home, size: CGSize(width: 22, height: 19))
                    }
                }
                .frame(width: GreetingView.size.width, height: above + Self.size.height)
                .offset(y: -above)
                .environment(\.layoutDirection, .leftToRight) // the logo is never mirrored
                .allowsHitTesting(false)
                .accessibilityHidden(true)
            }
        }
        .background {
            // (The shadow is the card's alone: it is not drawn again with every moment of the intro.)
            RoundedRectangle(cornerRadius: 26, style: .continuous)
                .fill(LinearGradient(colors: [Color(hex: "#F3FAFF"), Color(hex: "#DCEBFF"), Color(hex: "#B9CFFF")], startPoint: .topLeading, endPoint: .bottomTrailing))
                .strokeBorder(.white.opacity(0.7))
                .floatingShadow()
        }
        .contentShape(.rect(cornerRadius: 26, style: .continuous))
    }

    private var ink: Color { Color(hex: "#101C35") }
}
