import AppKit

/// Before it was called Kitte, the app was Kite.app. Whoever installs the new
/// one beside it would have two that share settings, permissions and the
/// microphone: the old one is closed and goes to the Trash.
enum OldCopy {
    static func putAway(beside app: URL = Bundle.main.bundleURL, id: String? = Bundle.main.bundleIdentifier) {
        guard app.lastPathComponent == "Kitte.app", let old = find(beside: app, id: id) else { return }
        for running in NSRunningApplication.runningApplications(withBundleIdentifier: id ?? "")
        where running.bundleURL?.standardizedFileURL == old.standardizedFileURL { running.terminate() }
        Task {
            try? await Task.sleep(for: .seconds(2))
            let moved = (try? FileManager.default.trashItem(at: old, resultingItemURL: nil)) != nil
            VoiceLog.write("the copy under the old name \(moved ? "went to the Trash" : "could not be moved")")
        }
    }

    /// Only the same app, by its bundle id: another app may be called Kite.
    static func find(beside app: URL, id: String?) -> URL? {
        let old = app.deletingLastPathComponent().appendingPathComponent("Kite.app")
        guard let id, let info = NSDictionary(contentsOf: old.appendingPathComponent("Contents/Info.plist")), info["CFBundleIdentifier"] as? String == id else { return nil }
        return old
    }
}
