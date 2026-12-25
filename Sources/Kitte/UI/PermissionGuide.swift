import AppKit
import KitteKit
import SwiftUI

/// A small window beside System Settings that shows how to give Kitte one
/// permission. Kitte's icon in it can be dragged straight into the list when
/// Kitte is not there. It closes by itself once macOS says yes.
final class PermissionGuide {
    static let shared = PermissionGuide()

    private var panel: NSPanel?
    private var follow: Task<Void, Never>?

    /// `demo` shows it although the permission is there already.
    func show(_ kind: Permissions.Kind, demo: Bool = false) {
        close()
        guard demo || kind.state != .granted else { return }
        let size = NSSize(width: 320, height: PermissionGuideView.height(kind))
        let panel = NSPanel(contentRect: NSRect(origin: .zero, size: size), styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        panel.level = .floating
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = true
        panel.hidesOnDeactivate = false
        panel.isMovableByWindowBackground = false
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
        self.panel = panel
        draw(kind, done: false)
        place(beside: nil)
        panel.orderFrontRegardless()
        follow = Task { [weak self] in
            var seenSettings = false, gone = 0
            let end = Date().addingTimeInterval(600)
            while !Task.isCancelled, Date() < end {
                try? await Task.sleep(for: .milliseconds(500))
                guard !Task.isCancelled, let self else { return }
                if !demo, kind.state == .granted {
                    self.draw(kind, done: true)
                    try? await Task.sleep(for: .seconds(1.6))
                    break
                }
                let settings = Self.settingsWindow()
                if let settings { seenSettings = true; gone = 0; self.place(beside: settings) } else if seenSettings { gone += 1 }
                if gone > 6 { break } // System Settings was closed
            }
            guard !Task.isCancelled else { return }
            self?.close()
        }
    }

    func close() {
        follow?.cancel()
        follow = nil
        panel?.close()
        panel = nil
    }

    private func draw(_ kind: Permissions.Kind, done: Bool) {
        panel?.contentView = GuideHost(rootView: PermissionGuideView(kind: kind, done: done, close: { [weak self] in self?.close() }))
    }

    /// Next to System Settings where there is room, otherwise in the corner.
    private func place(beside window: NSRect?) {
        guard let panel, let screen = (window.flatMap { w in NSScreen.screens.first { $0.frame.intersects(w) } } ?? NSScreen.main)?.visibleFrame else { return }
        let size = panel.frame.size
        var origin = NSPoint(x: screen.maxX - size.width - 24, y: screen.minY + 24)
        if let window {
            let y = min(max(window.midY - size.height / 2, screen.minY + 12), screen.maxY - size.height - 12)
            if window.maxX + 12 + size.width <= screen.maxX { origin = NSPoint(x: window.maxX + 12, y: y) }
            else if window.minX - 12 - size.width >= screen.minX { origin = NSPoint(x: window.minX - 12 - size.width, y: y) }
        }
        if abs(panel.frame.minX - origin.x) > 1 || abs(panel.frame.minY - origin.y) > 1 { panel.setFrameOrigin(origin) }
    }

    /// Where the System Settings window is, in AppKit's coordinates. (Its
    /// frame only: that needs no permission.)
    private static func settingsWindow() -> NSRect? {
        guard let pid = NSRunningApplication.runningApplications(withBundleIdentifier: "com.apple.systempreferences").first?.processIdentifier,
              let list = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID) as? [[String: Any]] else { return nil }
        for w in list where (w[kCGWindowOwnerPID as String] as? pid_t) == pid && (w[kCGWindowLayer as String] as? Int) == 0 {
            guard let b = w[kCGWindowBounds as String] as? NSDictionary, let r = CGRect(dictionaryRepresentation: b), r.height > 200 else { continue }
            let top = NSScreen.screens.first?.frame.maxY ?? 0
            return NSRect(x: r.minX, y: top - r.maxY, width: r.width, height: r.height)
        }
        return nil
    }
}

/// The first click works although the window never takes the keyboard.
private final class GuideHost: NSHostingView<PermissionGuideView> {
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
}

struct PermissionGuideView: View {
    let kind: Permissions.Kind
    let done: Bool
    let close: () -> Void

    /// macOS lets an app be added by hand only to these two lists.
    private static func canDrag(_ kind: Permissions.Kind) -> Bool { kind == .screen || kind == .control }
    static func height(_ kind: Permissions.Kind) -> CGFloat { canDrag(kind) ? 424 : 142 }

    /// From 27.3 the control list has no switches: macOS asks which apps.
    private static var choosesApps: Bool { if #available(macOS 27.3, *) { true } else { false } }

    private var steps: [String] {
        switch kind {
        case .screen: [say("בחלון של macOS פותחים את הגדרות המערכת", "In the macOS window, open System Settings"), say("מדליקים את Kitte ברשימה", "Turn Kitte on in the list"), say("מאשרים לסגור ולפתוח אותו מחדש", "Agree to quit and reopen it")]
        case .control:
            Self.choosesApps
                ? [say("בחלון של macOS בוחרים אילו אפליקציות Kitte יפעיל", "In the macOS window, choose which apps Kitte may use"), say("על אפליקציה אחרת הוא יבקש כשיצטרך", "It asks about another app when it needs it")]
                : [say("בחלון של macOS פותחים את הגדרות המערכת", "In the macOS window, open System Settings"), say("מדליקים את Kitte ברשימה", "Turn Kitte on in the list")]
        case .microphone, .speech: [say("מדליקים את Kitte ברשימה בהגדרות המערכת", "Turn Kitte on in the list in System Settings"), say("חוזרים לכאן, וזה ימשיך לבד", "Come back here, and it goes on by itself")]
        }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Text(done ? AppLanguage.mark + say("אושר", "Allowed") : kind.title).font(.headline)
                Spacer()
                Button(action: close) { Image(systemName: "xmark.circle.fill").font(.title3).foregroundStyle(.secondary).roomToHit() }
                    .buttonStyle(.plain).help(say("סגירה", "Close")).accessibilityLabel(say("סגירה", "Close"))
            }
            if done {
                Image(systemName: "checkmark.circle.fill").font(.system(size: 64)).foregroundStyle(.green)
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                if Self.canDrag(kind) { KitteScenePlayer(kind: kind == .control && Self.choosesApps ? .permitApps : .permit, width: 288) }
                VStack(alignment: .leading, spacing: 7) {
                    ForEach(Array(steps.enumerated()), id: \.offset) { i, step in
                        HStack(alignment: .firstTextBaseline, spacing: 8) {
                            Text("\(i + 1)").font(.callout.weight(.bold)).foregroundStyle(Color.accentColor)
                            Text(AppLanguage.mark + step).fixedSize(horizontal: false, vertical: true)
                        }
                    }
                }
                Spacer(minLength: 0)
                if Self.canDrag(kind) {
                    HStack(spacing: 12) {
                        DraggableApp().frame(width: 52, height: 52)
                        VStack(alignment: .leading, spacing: 2) {
                            Text(AppLanguage.mark + say("Kitte לא ברשימה?", "Kitte not in the list?")).fontWeight(.semibold)
                            Text(AppLanguage.mark + say("גוררים את האייקון לתוך הרשימה, או לוחצים + מתחתיה.", "Drag the icon into the list, or click + below it.")).font(.callout).foregroundStyle(.secondary)
                                .fixedSize(horizontal: false, vertical: true)
                        }
                    }
                    .padding(10)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .background(Color.accentColor.opacity(0.1), in: .rect(cornerRadius: 14, style: .continuous))
                }
            }
        }
        .padding(16)
        .frame(width: 320, height: Self.height(kind))
        .background(Color(nsColor: .windowBackgroundColor), in: .rect(cornerRadius: 20, style: .continuous))
        .overlay { RoundedRectangle(cornerRadius: 20, style: .continuous).strokeBorder(Color.primary.opacity(0.12)) }
        .environment(\.layoutDirection, AppLanguage.current.direction)
    }
}

/// Kitte's icon: dragging it carries the app itself, as from the Finder.
private struct DraggableApp: NSViewRepresentable {
    func makeNSView(context: Context) -> IconView { IconView() }
    func updateNSView(_ view: IconView, context: Context) {}

    final class IconView: NSView, NSDraggingSource {
        private let icon = NSWorkspace.shared.icon(forFile: Bundle.main.bundlePath)

        override func draw(_ dirtyRect: NSRect) { icon.draw(in: bounds) }
        override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
        override func mouseDown(with event: NSEvent) {}
        override func resetCursorRects() { addCursorRect(bounds, cursor: .openHand) }

        override func mouseDragged(with event: NSEvent) {
            let item = NSDraggingItem(pasteboardWriter: Bundle.main.bundleURL as NSURL)
            item.setDraggingFrame(bounds, contents: icon)
            beginDraggingSession(with: [item], event: event, source: self)
        }

        func draggingSession(_ session: NSDraggingSession, sourceOperationMaskFor context: NSDraggingContext) -> NSDragOperation {
            // Never a move: the app stays where it is.
            context == .outsideApplication ? [.copy, .link, .generic] : []
        }
    }
}
