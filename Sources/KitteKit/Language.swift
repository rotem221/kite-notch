import Foundation

/// The language Kitte speaks: its windows, its messages and its answers.
public enum AppLanguage: String, Sendable, Codable, CaseIterable, Identifiable {
    case hebrew = "he"
    case english = "en"

    public nonisolated var id: String { rawValue }
    public nonisolated var title: String { self == .hebrew ? "עברית" : "English" }
    /// What this Mac is set to: Hebrew, or English for everything else.
    public nonisolated static var ofThisMac: AppLanguage {
        let first = Locale.preferredLanguages.first?.lowercased() ?? ""
        return first.hasPrefix("he") || first.hasPrefix("iw") ? .hebrew : .english
    }

    private nonisolated static let lock = NSLock()
    private nonisolated(unsafe) static var chosen = AppLanguage.hebrew
    /// The language now in use, for every text written with `say`.
    public nonisolated static var current: AppLanguage {
        get { lock.withLock { chosen } }
        set { lock.withLock { chosen = newValue } }
    }
}

extension AppLanguage {
    /// Put before a Hebrew line, so that one starting with an English word
    /// still reads from the right.
    public nonisolated static var mark: String { current == .hebrew ? "\u{200F}" : "" }
    /// The speech language that goes with it.
    public nonisolated var voiceLocale: String {
        guard self == .english else { return "he-IL" }
        return Locale.preferredLanguages.contains("en-GB") ? "en-GB" : "en-US"
    }
}

/// A text in both languages, side by side; the one in use is shown.
public nonisolated func say(_ hebrew: String, _ english: String) -> String {
    AppLanguage.current == .hebrew ? hebrew : english
}
