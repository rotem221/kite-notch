import Foundation

/// What may be written to the local voice log. By default no words the user
/// (or the room) said, and no text from the screen or the model: only lengths,
/// kinds and timings. With debugging turned on by hand the full text is kept.
public enum LogPrivacy {
    /// "[4 words]" instead of the text.
    public static func spoken(_ text: String, debug: Bool) -> String {
        debug ? text : "[\(SpeechIntent.words(text).count) words]"
    }

    /// A value's description with every quoted string replaced by its length:
    /// `complete("תפתח את המחשבון")` → `complete([3 words])`.
    public static func described(_ value: Any, debug: Bool) -> String {
        let text = String(describing: value)
        guard !debug else { return text }
        var out = ""
        var inQuote = false
        var quoted = ""
        for ch in text {
            if ch == "\"" {
                if inQuote { out += "[\(SpeechIntent.words(quoted).count) words]"; quoted = "" }
                inQuote.toggle()
            } else if inQuote {
                quoted.append(ch)
            } else {
                out.append(ch)
            }
        }
        return inQuote ? out + "[…]" : out
    }

    /// An action summary keeps its kind ("לחיצה (284, 1200)", "הקלדה") but
    /// not text typed or read: everything after a colon or a quote mark goes.
    public static func action(_ summary: String, debug: Bool) -> String {
        guard !debug else { return summary }
        if let cut = summary.firstIndex(where: { ":״\"“".contains($0) }) {
            return summary[..<cut].trimmingCharacters(in: .whitespaces) + " [text hidden]"
        }
        return summary
    }
}
