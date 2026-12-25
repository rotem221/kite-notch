import AppKit
import KitteKit
import SwiftUI

/// "  ⌃⌥L" after the words of a tooltip or a line, kept left to right inside
/// a Hebrew one.
@MainActor func keys(_ action: ShortcutAction) -> String {
    "  \u{2066}\((AppDelegate.shared?.model.settings ?? AppSettings()).shortcut(action).title)\u{2069}"
}

/// The shortcut of listening, in Settings: a click on it, then the new keys.
struct ListenShortcutRow: View {
    let model: AppModel
    @State private var refusal: String?
    @State private var monitor: Any?

    private var choosing: Bool { monitor != nil }

    var body: some View {
        LabeledContent {
            Button { choosing ? finish() : choose() } label: {
                Text(choosing ? say("לוחצים על המקשים…", "Press the keys…") : model.settings.listenShortcut.title)
                    .environment(\.layoutDirection, .leftToRight)
            }
            .accessibilityLabel(Text(say("קיצור להאזנה", "Listening shortcut")))
            .accessibilityValue(Text(model.settings.listenShortcut.title))
        } label: {
            Text(say("קיצור להאזנה", "Listening shortcut"))
            if let refusal { Text(refusal) }
        }
        .help(say("מפעיל ומכבה את ההאזנה מכל אפליקציה", "Turns listening on and off from any app"))
        .onDisappear { finish() }
        .onReceive(NotificationCenter.default.publisher(for: NSWindow.didResignKeyNotification)) { _ in finish() }
    }

    private func choose() {
        model.choosingShortcut = true
        monitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { event in
            pressed(KeyShortcut(Int(event.keyCode), .init(event.modifierFlags)))
            return nil
        }
    }

    private func pressed(_ shortcut: KeyShortcut) {
        guard shortcut.key != KeyShortcut.escape else { finish(); return }
        switch shortcut.problem(takenByMac: HotKeyCenter.takenByMac()) {
        case .unsafe: refusal = say("צריך שניים מתוך ⌃ ⌥ ⌘ ועוד מקש", "Use two of ⌃ ⌥ ⌘ and another key")
        case .taken: refusal = say("הקיצור הזה תפוס", "This shortcut is taken")
        case nil:
            finish()
            model.settings.listenShortcut = shortcut
        }
    }

    private func finish() {
        guard let monitor else { return }
        NSEvent.removeMonitor(monitor)
        self.monitor = nil
        refusal = nil
        model.choosingShortcut = false
    }
}
