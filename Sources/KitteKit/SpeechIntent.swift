import Foundation

/// Acting while the user is still talking, with a turn-based model.
///
/// Speech recognition gives a growing partial transcript. Once it has enough
/// words and the speaker pauses briefly, the task starts on what was said so
/// far; later words reach the model as notes while it works ("still
/// speaking", then "finished speaking, full request"), without cancelling
/// the step it is on.
public enum SpeechIntent {
    /// Words that leave a sentence hanging: wait for the rest.
    static let dangling: Set<String> = [
        "ו", "אז", "ואז", "של", "את", "עם", "על", "אל", "גם", "או", "כי", "אם", "לתוך", "בתוך", "ל", "ב", "ה", "ש",
        "and", "then", "to", "the", "a", "an", "with", "of", "on", "in", "into", "or", "for", "at", "from", "my", "your",
        // What comes next limits what was said ("all of them except…").
        "חוץ", "אבל", "אלא", "רק", "בתנאי", "except", "but", "unless", "only", "if",
        // Arithmetic left open ("שלוש כפול…"): wait for the other number.
        "כפול", "חלקי", "ועוד", "פלוס", "פחות", "מינוס", "בחזקת", "x", "×", "times", "plus", "minus", "divided", "by", "over",
    ]

    public static func normalized(_ text: String) -> String {
        // Speech recognition puts direction marks (RLM) before Hebrew text:
        // drop them with the other invisible format characters.
        let scalars = text.lowercased().unicodeScalars
            .filter { $0.properties.generalCategory != .format }
            .map { CharacterSet.punctuationCharacters.contains($0) ? " " : Character($0) }
        return String(scalars).split(whereSeparator: \.isWhitespace).joined(separator: " ")
    }

    public static func words(_ text: String) -> [String] {
        normalized(text).split(separator: " ").map(String.init)
    }

    /// A partial transcript that can be acted on before the user finishes:
    /// at least `minWords` words, not a yes/no/stop/goodbye, and not ending
    /// on a word that leaves the sentence hanging.
    public static func isActionable(_ partial: String, minWords: Int = 3) -> Bool {
        let w = words(partial)
        guard w.count >= minWords, let last = w.last else { return false }
        if dangling.contains(last) { return false }
        if SmallTalk.kind(partial) != nil || VoiceCommands.isStop(partial) || VoiceCommands.confirmation(partial) != nil || VoiceCommands.isEndConversation(partial) {
            return false
        }
        return true
    }

    /// The same request said again, word for word or nearly so.
    public static func isAgain(_ a: String, _ b: String) -> Bool {
        // (By the words that say something: "את זה" is in many sentences.)
        func telling(_ t: String) -> Set<String> { let w = words(t), k = w.filter { !FirstStep.light.contains($0) }; return Set(k.isEmpty ? w : k) }
        let x = telling(a), y = telling(b)
        guard !x.isEmpty, !y.isEmpty else { return false }
        return Double(x.intersection(y).count) / Double(max(x.count, y.count)) > 0.5
    }

    /// True when `now` says more than `sent` (more or different words).
    public static func hasNews(sent: String, now: String) -> Bool {
        let a = words(sent), b = words(now)
        return !b.isEmpty && a != b
    }

    /// A question, or a request to see or know something: its answer belongs
    /// on the screen. Work orders ("open…", "send…") end silently.
    public static func wantsAnswer(_ text: String) -> Bool {
        let t = normalized(text).trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        if t.contains("?") { return true }
        let first = t.split(separator: " ").first.map(String.init) ?? ""
        let openers: Set<String> = ["מה", "מי", "איך", "למה", "מתי", "כמה", "איפה", "האם", "איזה", "איזו", "אילו", "מאיפה", "לאן", "כיצד", "מדוע", "מהו", "מהי",
                                    "what", "who", "how", "why", "when", "where", "which", "is", "are", "can", "does", "do"]
        if openers.contains(first) { return true }
        let askers = ["תסביר", "תסבירי", "תגיד לי", "תגידי לי", "תראה לי", "תראי לי", "תסכם", "תסכמי", "תחשב", "תחשבי", "תבדוק", "תבדקי", "תמצא", "תמצאי",
                      "תספר", "תספרי", "תתרגם", "תתרגמי", "explain", "tell me", "show me", "summarize", "calculate", "find", "check", "translate"]
        return askers.contains { t.hasPrefix($0) || t.contains(" " + $0 + " ") || t.contains(" " + $0) }
    }

    public static func languageHint(_ text: String) -> String {
        text.unicodeScalars.contains { (0x0590...0x05FF).contains($0.value) } ? " Write every reply and note in Hebrew." : ""
    }

    /// The first message of a task that started mid-sentence.
    public static func earlyTask(_ text: String) -> String {
        """
        [Spoken request. The user is still talking; this is what they said so far]: \(text)
        Start on the clear first step right away. The rest of the request may arrive while you work; adjust to it when it does. If what they said so far is not yet a clear request ("אתה יכול להמשיך", "תקשיב"), do not ask and do not answer: use the wait action (2 seconds), with no words, and the rest will arrive. Speech recognition can mishear words: go by the most likely meaning.\(languageHint(text))
        """
    }

    static func isEarlyTask(_ message: String) -> Bool { message.hasPrefix("[Spoken request. The user is still talking") }

    public static func stillSpeaking(_ text: String) -> String {
        "[The user is still speaking: act, but write nothing to them before they finish. Everything they said so far]: \(text)" + languageHint(text)
    }

    public static func finished(_ text: String) -> String {
        "[The user finished speaking. Their full request — carry it out now; anything you replied before was said before they had finished, so do not just acknowledge it or say you are done]: \(text)" + languageHint(text)
    }
}
