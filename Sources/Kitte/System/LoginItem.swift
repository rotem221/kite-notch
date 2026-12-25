import KitteKit
import Observation
import ServiceManagement

/// Opening Kitte when the Mac starts. macOS keeps the choice (System Settings ›
/// General › Login Items), so it is always read from there, never saved here.
@Observable
final class LoginItem {
    static let shared = LoginItem()
    private(set) var status = SMAppService.mainApp.status
    private(set) var failed = false

    var isOn: Bool { status == .enabled || status == .requiresApproval }
    /// Turned off for Kitte in System Settings: only there can it be allowed.
    var needsApproval: Bool { status == .requiresApproval }

    func refresh() { status = SMAppService.mainApp.status }

    func set(_ on: Bool) {
        failed = false
        do {
            if on { try SMAppService.mainApp.register() } else { try SMAppService.mainApp.unregister() }
        } catch { failed = true }
        refresh()
        if needsApproval { failed = false }
    }

    static func openSettings() { SMAppService.openSystemSettingsLoginItems() }
}
