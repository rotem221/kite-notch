import AppKit
import KitteKit
import SwiftUI

extension Ability {
    var scene: KitteScene.Kind {
        switch self {
        case .talk: .talk
        case .text: .text
        case .work: .work
        case .tell: .tell
        case .teach: .teach
        case .follow: .follow
        case .approve: .approve
        }
    }
}

/// "What can you do?": a window that plays one example after another. It
/// never takes the keyboard; a request that is said meanwhile closes it.
final class Tour {
    static let shared = Tour()
    private var panel: NSPanel?
    private var monitors: [Any] = []
    private var state = TourState()

    var isOpen: Bool { panel != nil }

    func show(_ about: GuideTalk.Request, visibleInCapture: Bool) {
        close()
        state = TourState()
        state.begin(about)
        let size = TourView.size
        let screen = NSScreen.screens.first { NSMouseInRect(NSEvent.mouseLocation, $0.frame, false) } ?? NSScreen.main
        guard let area = screen?.visibleFrame else { return }
        let panel = NSPanel(contentRect: NSRect(x: area.midX - size.width / 2, y: area.midY - size.height / 2, width: size.width, height: size.height),
                            styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        panel.level = .floating
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = false
        panel.hidesOnDeactivate = false
        panel.isReleasedWhenClosed = false
        panel.isMovableByWindowBackground = true
        panel.sharingType = visibleInCapture ? .readOnly : .none
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
        let host = TourHost(rootView: TourView(state: state, close: { [weak self] in self?.close() }))
        host.sizingOptions = []
        panel.contentView = host
        self.panel = panel
        #if KITTE_TEST_HOOKS
        if behind { panel.alphaValue = 0.001; panel.ignoresMouseEvents = true }
        #endif
        panel.orderFrontRegardless()
        // One Esc is enough here, whichever app has the keyboard.
        if let m = NSEvent.addGlobalMonitorForEvents(matching: .keyDown, handler: { [weak self] e in
            guard e.keyCode == 53 else { return }
            MainActor.assumeIsolated { self?.close() }
        }) { monitors.append(m) }
        if let m = NSEvent.addLocalMonitorForEvents(matching: .keyDown, handler: { [weak self] e in
            guard e.keyCode == 53 else { return e }
            MainActor.assumeIsolated { self?.close() }
            return nil
        }) { monitors.append(m) }
        state.announce()
    }

    #if KITTE_TEST_HOOKS
    /// Checks keep the window clear as air. (Under the wallpaper macOS would stop its motion.)
    var behind = false
    var pointer = false
    var testWindow: NSWindow? { panel }
    var testPage: Ability { state.page }
    #endif

    func move(_ m: GuideTalk.Move) {
        switch m {
        case .next: if state.isLast { close() } else { state.go(1) }
        case .back: state.go(-1)
        case .again: state.again()
        case .close: close()
        }
    }

    func close() {
        monitors.forEach(NSEvent.removeMonitor)
        monitors = []
        guard let panel else { return }
        self.panel = nil
        state.shown = false
        // The window goes once the card has faded.
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.25) { panel.close() }
    }
}

private final class TourHost: NSHostingView<TourView> {
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
}

@Observable final class TourState {
    var pages = Ability.allCases
    var at = 0
    /// Grows each time a page begins, also the same one again.
    var turn = 0
    /// Which way the pages move.
    var forward = true
    var shown = true

    var page: Ability { pages[min(at, pages.count - 1)] }
    var isLast: Bool { at == pages.count - 1 }

    func begin(_ about: GuideTalk.Request) {
        if case .one(let a) = about { pages = [a] } else { pages = Ability.allCases }
        at = 0
        turn += 1
    }

    func go(_ by: Int) {
        let to = min(max(at + by, 0), pages.count - 1)
        guard to != at else { return }
        forward = to > at
        at = to
        turn += 1
        announce()
    }

    func again() { turn += 1 }

    func announce() {
        NSAccessibility.post(element: NSApp as Any, notification: .announcementRequested, userInfo: [
            .announcement: page.title + ". " + page.line + " " + say("למשל", "For example") + ": " + page.example, .priority: NSAccessibilityPriorityLevel.high.rawValue])
    }
}

struct TourView: View {
    /// The window; the card has room around it for its shadow.
    static let size = CGSize(width: 640, height: 640)
    let state: TourState
    var close: () -> Void = {}
    @Environment(\.accessibilityReduceMotion) private var still
    @State private var hovering = false

    private var ink: Color { Color(hex: "#101C35") }

    /// (Checks draw the card as it stands once it has opened.)
    @State var open = false

    /// The next page comes from the side the text goes to, the old one leaves the other way.
    private var turning: AnyTransition {
        if still { return .opacity }
        let ahead: CGFloat = (AppLanguage.current.direction == .rightToLeft ? -1 : 1) * (state.forward ? 1 : -1)
        return .asymmetric(insertion: .offset(x: 46 * ahead).combined(with: .opacity), removal: .offset(x: -46 * ahead).combined(with: .opacity))
    }

    private var visible: Bool { open && state.shown }

    var body: some View {
        VStack(spacing: 0) {
            ZStack {
                KitteScenePlayer(kind: state.page.scene, width: 544).id(state.turn).transition(.opacity)
            }
            ZStack { words.id(state.at).transition(turning) }
            footer.padding(.top, 16)
        }
        .animation(.spring(response: 0.4, dampingFraction: 1), value: state.turn)
        .foregroundStyle(ink)
        .multilineTextAlignment(.center)
        .padding(.horizontal, 28).padding(.top, 28).padding(.bottom, 20)
        .frame(width: 600)
        .background(LinearGradient(colors: [Color(hex: "#F3FAFF"), Color(hex: "#DCEBFF"), Color(hex: "#B9CFFF")], startPoint: .topLeading, endPoint: .bottomTrailing), in: .rect(cornerRadius: 30, style: .continuous))
        .overlay { RoundedRectangle(cornerRadius: 30, style: .continuous).strokeBorder(.white.opacity(0.7)) }
        .overlay(alignment: .topLeading) { closeButton.padding(10) }
        .floatingShadow()
        .onHover {
            #if KITTE_TEST_HOOKS
            if Tour.shared.behind { Tour.shared.pointer = $0; return }
            #endif
            hovering = $0
        }
        // It comes down from the notch, where Kitte lives, and goes back there.
        .scaleEffect(visible || still ? 1 : 0.86, anchor: .top)
        .offset(y: visible || still ? 0 : -40)
        .opacity(visible ? 1 : 0)
        .animation(state.shown ? .spring(response: 0.45, dampingFraction: 0.86) : .easeIn(duration: 0.2), value: visible)
        .frame(width: Self.size.width, height: Self.size.height)
        .environment(\.layoutDirection, AppLanguage.current.direction)
        .environment(\.colorScheme, .light)
        .onAppear { open = true }
        .task(id: state.turn) { await play() }
    }

    private var words: some View {
        VStack(spacing: 0) {
            Text(AppLanguage.mark + state.page.title).font(.system(size: 26, weight: .bold)).padding(.top, 20)
            Text(AppLanguage.mark + state.page.line).font(.system(size: 16)).foregroundStyle(ink.opacity(0.75)).padding(.top, 5)
            HStack(spacing: 8) {
                Image(systemName: "person.wave.2.fill").foregroundStyle(Color(hex: "#3A7BFF"))
                Text(AppLanguage.mark + say("״\(state.page.example)״", "“\(state.page.example)”")).fontWeight(.semibold)
            }
            .font(.system(size: 17))
            .padding(.horizontal, 18).padding(.vertical, 10)
            .background(.white.opacity(0.7), in: .capsule)
            .padding(.top, 14)
        }
        .frame(maxWidth: .infinity)
    }

    /// The next example comes by itself, unless the pointer rests on the window.
    private func play() async {
        guard !still, state.pages.count > 1, !state.isLast else { return }
        try? await Task.sleep(for: .seconds(state.page.scene.seconds - 0.1))
        if Task.isCancelled { return }
        while hovering { try? await Task.sleep(for: .seconds(0.3)); if Task.isCancelled { return } }
        state.go(1)
    }

    private var footer: some View {
        HStack(spacing: 14) {
            if state.pages.count > 1 {
                arrow("chevron.backward", say("הקודם", "Back"), on: state.at > 0) { state.go(-1) }
                HStack(spacing: 7) {
                    ForEach(state.pages.indices, id: \.self) { i in
                        Capsule().fill(ink.opacity(i == state.at ? 0.85 : 0.18)).frame(width: i == state.at ? 20 : 7, height: 7)
                    }
                }
                .accessibilityElement()
                .accessibilityLabel(Text(say("\(state.at + 1) מתוך \(state.pages.count)", "\(state.at + 1) of \(state.pages.count)")))
                arrow("chevron.forward", say("הבא", "Next"), on: !state.isLast) { state.go(1) }
            } else {
                Text(AppLanguage.mark + say("אפשר לנסות עכשיו, במילים שלך", "Try it now, in your own words")).font(.system(size: 14)).foregroundStyle(ink.opacity(0.6))
            }
        }
        .frame(height: 30)
    }

    private func arrow(_ symbol: String, _ name: String, on: Bool, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Image(systemName: symbol).font(.system(size: 14, weight: .bold)).frame(width: 30, height: 30).background(.white.opacity(0.7), in: .circle).contentShape(.circle)
        }
        .buttonStyle(.plain).opacity(on ? 1 : 0.35).disabled(!on)
        .accessibilityLabel(Text(name)).help(name)
    }

    private var closeButton: some View {
        Button(action: close) {
            Image(systemName: "xmark").font(.system(size: 11, weight: .bold)).foregroundStyle(ink).frame(width: 26, height: 26).background(.white.opacity(0.9), in: .circle).contentShape(.circle)
        }
        .buttonStyle(.plain)
        .accessibilityLabel(Text(say("סגירה", "Close"))).help(say("סגירה", "Close"))
    }
}
