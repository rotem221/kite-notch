import AppKit
import KitteKit
import SwiftUI

/// "Welcome", once, when the first run is over: a card that drops out of the
/// notch, shows where Kitte lives and what to say first, and leaves by itself.
/// It never takes the keyboard. A click closes it.
final class Greeting {
    static let shared = Greeting()
    private static let seen = "Greeted"
    private var panel: NSPanel?

    func showOnce(after seconds: Double) {
        guard !UserDefaults.standard.bool(forKey: Self.seen) else { return }
        UserDefaults.standard.set(true, forKey: Self.seen)
        DispatchQueue.main.asyncAfter(deadline: .now() + seconds) { [weak self] in self?.show() }
    }

    private func show() {
        guard panel == nil, let screen = NSScreen.screens.first(where: { $0.safeAreaInsets.top > 0 }) ?? NSScreen.main else { return }
        let size = GreetingView.size
        let top = max(screen.safeAreaInsets.top, screen.frame.maxY - screen.visibleFrame.maxY)
        let panel = NSPanel(contentRect: NSRect(x: screen.frame.midX - size.width / 2, y: screen.frame.maxY - top - size.height, width: size.width, height: size.height),
                            styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        panel.level = .floating
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = false
        panel.hidesOnDeactivate = false
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
        let host = GreetingHost(rootView: GreetingView { [weak self] in self?.close() })
        host.sizingOptions = []
        panel.contentView = host
        self.panel = panel
        panel.orderFrontRegardless()
        NSAccessibility.post(element: NSApp as Any, notification: .announcementRequested, userInfo: [
            .announcement: GreetingView.title + ". " + GreetingView.place, .priority: NSAccessibilityPriorityLevel.high.rawValue])
    }

    private func close() {
        panel?.close()
        panel = nil
    }
}

private final class GreetingHost: NSHostingView<GreetingView> {
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
}

struct GreetingView: View {
    /// The window; the card has room around it for its shadow and its bounce.
    static let size = CGSize(width: 420, height: 270)
    static var title: String { say("ברוכים הבאים ל-Kitte", "Welcome to Kitte") }
    static var place: String { say("אני כאן למעלה. לוחצים על העפיפון ומדברים.", "I live up here. Click the kite and talk.") }
    static var example: String { say("למשל: ״תפתח לי את היומן״", "Try: “Open my calendar”") }

    /// (Set only for drawing the card in checks.)
    var finished = false
    let close: () -> Void
    @Environment(\.accessibilityReduceMotion) private var still
    @State private var open = false
    @State private var words = false
    @State private var hovering = false
    @State private var sway = false

    init(finished: Bool = false, close: @escaping () -> Void) {
        self.finished = finished
        self.close = close
        _open = State(initialValue: finished)
        _words = State(initialValue: finished)
    }

    var body: some View {
        card
            .scaleEffect(open || still ? 1 : 0.3, anchor: .top)
            .offset(y: open || still ? 0 : -30)
            .opacity(open ? 1 : 0)
            .padding(.top, 14)
            .frame(width: Self.size.width, height: Self.size.height, alignment: .top)
            .environment(\.layoutDirection, AppLanguage.current.direction)
            .task {
                guard !finished else { return }
                withAnimation(still ? .easeOut(duration: 0.25) : .spring(duration: 0.55, bounce: 0.28)) { open = true }
                withAnimation(.easeOut(duration: 0.4).delay(still ? 0 : 0.28)) { words = true }
                if !still { withAnimation(.easeInOut(duration: 1.6).repeatForever(autoreverses: true)) { sway = true } }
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

    private var card: some View {
        VStack(spacing: 0) {
            KiteShape().fill(ink).frame(width: 62, height: 52)
                .rotationEffect(.degrees(sway ? 5 : -5)).offset(y: sway ? -3 : 2)
                .environment(\.layoutDirection, .leftToRight)
                .accessibilityHidden(true)
            Text(AppLanguage.mark + Self.title).font(.system(size: 24, weight: .bold)).padding(.top, 12)
            Text(AppLanguage.mark + Self.place).font(.system(size: 15)).foregroundStyle(ink.opacity(0.78)).padding(.top, 4)
                .opacity(words ? 1 : 0).offset(y: words || still ? 0 : 6)
            Text(AppLanguage.mark + Self.example).font(.system(size: 14, weight: .medium))
                .padding(.horizontal, 14).padding(.vertical, 7)
                .background(.white.opacity(0.62), in: .capsule)
                .padding(.top, 14)
                .opacity(words ? 1 : 0).offset(y: words || still ? 0 : 6)
        }
        .foregroundStyle(ink)
        .multilineTextAlignment(.center)
        .padding(.top, 22).padding(.bottom, 20)
        .frame(width: 360)
        .background(LinearGradient(colors: [Color(hex: "#F3FAFF"), Color(hex: "#DCEBFF"), Color(hex: "#B9CFFF")], startPoint: .topLeading, endPoint: .bottomTrailing), in: .rect(cornerRadius: 26, style: .continuous))
        .overlay { RoundedRectangle(cornerRadius: 26, style: .continuous).strokeBorder(.white.opacity(0.7)) }
        .floatingShadow()
        .contentShape(.rect(cornerRadius: 26, style: .continuous))
        .onHover { hovering = $0 }
        .onTapGesture { Task { await leave() } }
        .accessibilityElement(children: .combine)
        .accessibilityAddTraits(.isButton)
        .accessibilityHint(say("סגירה", "Close"))
    }

    private var ink: Color { Color(hex: "#101C35") }

    /// Back into the notch it came from.
    private func leave() async {
        withAnimation(still ? .easeIn(duration: 0.2) : .easeIn(duration: 0.24)) { open = false }
        try? await Task.sleep(for: .seconds(0.28))
        close()
    }
}
