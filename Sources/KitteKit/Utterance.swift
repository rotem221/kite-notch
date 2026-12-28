import Foundation

/// Short conversational lines that need no model and no screen work:
/// "do you hear me?", "hi", "thanks". Answered at once, in a few words.
public enum SmallTalk {
    public enum Kind: Equatable, Sendable { case hearingCheck, greeting, thanks }

    static let hearingPhrases: [String] = [
        "שומע אותי", "שומעת אותי", "אתה שומע", "את שומעת", "שומע אותנו", "אתה איתי", "את איתי", "אתה שם", "את שם", "את שמה",
        "יש מישהו", "אתה מקשיב", "את מקשיבה", "מקשיב לי", "מקשיבה לי", "בדיקה בדיקה", "בודק בודק",
        "can you hear me", "do you hear me", "can you hear us", "are you there", "you there", "are you listening", "hear me",
        "testing testing", "mic check",
    ]
    /// Words that come with the question without changing it ("hello hello, can you hear me or not?").
    static let aroundHearing: Set<String> = Set(hearingPhrases.flatMap { $0.split(separator: " ").map(String.init) }).union([
        "היי", "הי", "הלו", "אהלן", "שלום", "קייט", "קיט", "כעת", "קיץ", "תגיד", "תגידי", "נו", "אז", "טוב", "רגע", "בכלל", "עכשיו", "או", "לא", "כן",
        "פה", "כאן", "היום", "האם", "עדיין", "כבר", "טוב", "בסדר", "אחד", "שתיים", "אחת", "ניסיון", "בדיקה",
        "hi", "hey", "hello", "kite", "kitte", "kate", "so", "ok", "okay", "now", "or", "not", "yet", "still", "even", "there", "one", "two", "well", "at", "all",
    ])
    /// About somebody else hearing: talk between people.
    static let othersHearing: Set<String> = ["הוא", "היא", "הם", "הן", "he", "she", "they", "nobody", "who"]

    static func asksIfHeard(_ norm: String, _ w: [String]) -> Bool {
        guard w.count <= 9, !w.contains(where: othersHearing.contains) else { return false }
        for phrase in hearingPhrases where norm.contains(phrase) {
            // The phrase and at most two more words ("אתה שומע אותי עכשיו?").
            if w.count <= 6, w.count <= phrase.split(separator: " ").count + 2 { return true }
            // Longer, when nothing else is asked. One word may be anything
            // (the name, misheard), but not a request.
            let more = w.filter { !aroundHearing.contains($0) }
            if more.count <= 1, !more.contains(where: { Addressee.commandWords.contains($0) || Addressee.isRequestVerb($0) }) { return true }
        }
        return false
    }

    static let greetingWords: Set<String> = [
        "היי", "הי", "שלום", "אהלן", "הלו", "בוקר", "טוב", "ערב", "צהריים", "צהרים", "לילה", "מה", "נשמע", "קורה", "שלומך",
        "hello", "hi", "hey", "good", "morning", "evening", "afternoon", "yo", "there",
    ]
    static let greetingHeads: Set<String> = ["היי", "הי", "שלום", "אהלן", "הלו", "בוקר", "ערב", "צהריים", "צהרים", "נשמע", "קורה", "שלומך", "hello", "hi", "hey", "good", "yo"]
    static let thanksWords: Set<String> = ["תודה", "רבה", "תודה רבה", "אחלה", "מעולה", "יופי", "סבבה", "thanks", "thank", "you", "great", "cool", "nice"]
    static let thanksHeads: Set<String> = ["תודה", "thanks", "thank"]

    public static func kind(_ text: String) -> Kind? {
        let norm = SpeechIntent.normalized(text)
        let w = SpeechIntent.words(text)
        guard !w.isEmpty else { return nil }
        if asksIfHeard(norm, w) { return .hearingCheck }
        if w.count <= 4, w.allSatisfy(greetingWords.contains), w.contains(where: greetingHeads.contains) { return .greeting }
        if w.count <= 3, w.allSatisfy(thanksWords.contains), w.contains(where: thanksHeads.contains) { return .thanks }
        return nil
    }

    /// The short reply, in the language of the question.
    public static func reply(_ text: String) -> String? {
        guard let k = kind(text) else { return nil }
        let hebrew = text.unicodeScalars.contains { (0x0590...0x05FF).contains($0.value) }
        switch k {
        case .hearingCheck: return hebrew ? "כן, שומע אותך 👂" : "Yes, I hear you 👂"
        case .greeting: return hebrew ? "היי! מה לעשות?" : "Hi! What can I do?"
        case .thanks: return hebrew ? "בכיף 🙂" : "Anytime 🙂"
        }
    }
}

/// Follows one spoken utterance as its words come in, and says what to do
/// at each pause and at the end: answer small talk at once, start the task
/// mid-sentence, pass on more words, or hand over the final text.
///
/// Small talk at the start of an utterance ("do you hear me? open the
/// calculator") is answered and set aside; the rest is treated as a request.
public struct UtteranceTracker: Equatable, Sendable {
    public enum Step: Equatable, Sendable {
        case none
        /// Answer on screen right away; nothing goes to the model.
        case smallTalk(String)
        /// Start working on these words now (the user is still talking).
        case startTask(String)
        /// More of the same request: pass on everything said so far.
        case stillSpeaking(String)
        /// The utterance ended after the task started: the full request.
        case finished(String)
        /// The utterance ended and nothing was started yet: handle it like typed text.
        case complete(String)
    }

    /// Words (whitespace tokens) already answered as small talk.
    private var consumed = 0
    /// What the model already has of the request part.
    public private(set) var sent: String?
    private let quick: Bool

    public init(quick: Bool = Pace.quick) { self.quick = quick }

    /// Are these words enough to begin with? By what they say (`FirstStep`),
    /// not only by how many they are.
    private func enough(_ r: String, minWords: Int, pause: Bool, next: String? = nil) -> Bool {
        guard quick, minWords < 100 else { return SpeechIntent.isActionable(r, minWords: minWords) }
        return switch FirstStep.clarity(r) {
        case .clear: SpeechIntent.isActionable(r, minWords: pause ? 2 : 3) && (pause || FirstStep.ready(r, next: next))
        // (Never held back for good: a long way in may hold a request that was not recognized.)
        case .opening: SpeechIntent.isActionable(r, minWords: pause ? 6 : 9)
        case .unknown: SpeechIntent.isActionable(r, minWords: pause ? 3 : 5)
        }
    }

    func rest(_ text: String) -> String {
        text.split(whereSeparator: \.isWhitespace).dropFirst(consumed).joined(separator: " ")
    }

    private func tokenCount(_ text: String) -> Int { text.split(whereSeparator: \.isWhitespace).count }

    /// At a pause in the middle of the utterance.
    public mutating func pause(_ text: String, minWords: Int = 3) -> Step {
        let r = rest(text)
        guard !SpeechIntent.words(r).isEmpty else { return .none }
        if let sent {
            // (Older words, from a judgment that came back late, are no news.)
            guard SpeechIntent.hasNews(sent: sent, now: r), !SpeechIntent.words(sent).starts(with: SpeechIntent.words(r)) else { return .none }
            self.sent = r
            return .stillSpeaking(r)
        }
        if let reply = SmallTalk.reply(r) {
            consumed = tokenCount(text)
            return .smallTalk(reply)
        }
        if enough(r, minWords: minWords, pause: true) {
            sent = r
            return .startTask(r)
        }
        return .none
    }

    /// In the middle of a flow of words, with no pause: a clear request starts
    /// now, and what is added goes to the model every few words. The newest
    /// word is left out, since the recognizer may still change it.
    /// `waited`: the brain has nothing to do until more is said, so what it can
    /// begin with goes to it at once.
    public mutating func flow(_ text: String, minWords: Int = 4, newWords: Int = 6, waited: Bool = false) -> Step {
        let settled = text.split(whereSeparator: \.isWhitespace).dropLast().joined(separator: " ")
        let next = text.split(whereSeparator: \.isWhitespace).last.map(String.init)
        let r = rest(settled)
        if let sent {
            let had = SpeechIntent.words(sent).count, more = SpeechIntent.words(r).count - had
            guard more >= newWords || waited && more > 0 && FirstStep.ready(r, next: next, given: had) else { return .none }
            self.sent = r
            return .stillSpeaking(r)
        }
        // Small talk is answered at a pause or at the end, not here.
        guard SmallTalk.reply(r) == nil, enough(r, minWords: minWords, pause: false, next: next) else { return .none }
        sent = r
        return .startTask(r)
    }

    /// The model has part of the request, and more has been said since.
    public func hasUnsent(_ text: String) -> Bool {
        guard let sent else { return false }
        return SpeechIntent.hasNews(sent: sent, now: rest(text))
    }

    /// When the utterance ends. Resets the tracker.
    public mutating func end(_ text: String) -> Step {
        defer { self = UtteranceTracker(quick: quick) }
        let r = rest(text)
        if let sent {
            return SpeechIntent.hasNews(sent: sent, now: r) ? .finished(r) : .none
        }
        guard !SpeechIntent.words(r).isEmpty else { return .none }
        if let reply = SmallTalk.reply(r) { return .smallTalk(reply) }
        return .complete(r)
    }
}
