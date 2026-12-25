import Foundation

/// Who asked Kitte to quit. After the screen permission, macOS closes Kitte and
/// is meant to open it again, but does not always. Kitte then comes back by
/// itself; when a person quits it, or the Mac shuts down, it stays closed.
public enum QuitRequest {
    /// `sender`: the path of the program that asked, nil when Kitte quits itself.
    public static func comesBack(sender: String?, askedForScreen: Bool) -> Bool {
        guard let sender, sender.hasPrefix("/System/") else { return false }
        // The Dock's menu, log out and shut down, and Activity Monitor.
        let people = ["/Dock.app/", "/loginwindow.app/", "/Activity Monitor.app/"]
        if people.contains(where: sender.contains) { return false }
        if sender.contains("/System Settings.app/") || sender.contains("SecurityPrivacy") { return true }
        return askedForScreen
    }
}
