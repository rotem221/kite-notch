import KitteKit
import SwiftUI

/// One switch: open Kitte when the Mac starts. Off until the person turns it on.
struct LoginItemToggle: View {
    /// Across the whole row, the words on one side and the switch on the other.
    var wide = false
    private let item = LoginItem.shared

    var body: some View {
        Toggle(isOn: Binding { item.isOn } set: { item.set($0) }) {
            Text(say("פתיחה עם הדלקת המחשב", "Open when the Mac starts")).frame(maxWidth: wide ? .infinity : nil, alignment: .leading)
            if item.needsApproval {
                Button(say("צריך לאשר בהגדרות המערכת", "Allow it in System Settings")) { LoginItem.openSettings() }.buttonStyle(.link)
            } else if item.failed {
                Text(say("macOS לא שמר את הבחירה. אפשר לנסות שוב.", "macOS did not save it. Try again."))
            }
        }
        .onAppear { item.refresh() }
        // It may have been changed in System Settings meanwhile.
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in item.refresh() }
    }
}
