import Foundation

/// Which apps that use the microphone mean a talk with another person. Others
/// (dictation, a recorder, a work app that keeps the microphone open) do not:
/// what the user says meanwhile may well be for Kitte.
public enum CallApps {
    static let names = ["zoom", "teams", "facetime", "slack", "discord", "whatsapp", "telegram", "signal", "skype", "webex", "phone", "messenger", "viber", "gather", "around",
                        // Meetings in a browser.
                        "chrome", "safari", "firefox", "edge", "arc", "brave", "opera", "vivaldi", "dia", "chromium", "orion"]

    public static func isCall(_ app: String) -> Bool {
        let words = app.lowercased().split { !$0.isLetter }.map(String.init)
        return words.contains { names.contains($0) }
    }
}
