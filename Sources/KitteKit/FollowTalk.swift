import Foundation

/// The words the user says while Kitte works along with their talk: what is new
/// since the brain last heard goes on in small pieces, before the sentence ends.
public struct TalkFeed: Sendable, Equatable {
    /// Finished sentences the brain did not hear yet.
    private var waiting: [String] = []
    private var current: [String] = []
    /// How many of the current words went on already.
    private var sent = 0
    private var changed = Date.distantPast

    /// New words that go on without waiting for a breath.
    var enough = 7
    static let breath: TimeInterval = 0.45

    public init() {}

    private static func split(_ text: String) -> [String] {
        String(String.UnicodeScalarView(text.unicodeScalars.filter { $0.properties.generalCategory != .format }))
            .split(whereSeparator: \.isWhitespace).map(String.init)
    }

    /// The sentence so far (it grows, and its last word may still change).
    public mutating func hear(_ text: String, at now: Date = Date()) {
        let words = Self.split(text)
        guard words != current else { return }
        // Heard again from an earlier place: only what is new goes on.
        if words.count < sent { sent = zip(words, current).prefix { $0 == $1 }.count }
        current = words
        changed = now
    }

    /// The sentence being said now, of which the brain has the first words.
    public mutating func goOn(_ text: String, known: String, at now: Date = Date()) {
        current = Self.split(text)
        sent = min(current.count, Self.split(known).count)
        changed = now
    }

    /// The sentence is over.
    public mutating func end(_ text: String, at now: Date = Date()) {
        hear(text, at: now)
        waiting += current.dropFirst(sent)
        current = []
        sent = 0
    }

    /// What the brain heard of the sentence being said, and the finished
    /// sentences it did not hear.
    var heardNow: String { current.prefix(sent).joined(separator: " ") }
    var unheard: String { waiting.joined(separator: " ") }

    /// The new words, once there are enough of them or the speaker takes a breath.
    public mutating func take(at now: Date = Date()) -> String? {
        let quiet = now.timeIntervalSince(changed) >= Self.breath
        // The last word is often still being recognised.
        let ready = max(0, current.count - sent - (quiet ? 0 : 1))
        let count = waiting.count + ready
        guard count >= enough || count > 0 && (quiet || current.isEmpty) else { return nil }
        let words = waiting + current[sent..<(sent + ready)]
        waiting = []
        sent += ready
        return words.joined(separator: " ")
    }
}

/// Working along with what the user says to others (viewers of a stream, a
/// class, a meeting): in any app, with the mouse and the keyboard, while they talk.
public enum FollowTalk {
    /// "…while I talk": plain enough to begin without the brain saying so.
    public static func asks(_ text: String) -> Bool {
        let t = SpeechIntent.normalized(text)
        return t.contains(/(תוך כדי|בזמן|במקביל לזה|במקביל למה|יחד עם מה|לפי מה|כל מה|את מה) ש(אני|אנחנו) (רק )?(מדבר|מסביר|מספר|מציג|מרצה|אומר|אדבר|אסביר|אספר)/)
            || t.contains(/תוך כדי (ה)?(דיבור|הסבר|הרצאה|שיחה|שידור)/) || t.contains(/ש?אני (מדבר|מסביר|מספר|מציג)(ת)? (תצייר|תשרטט|תכתוב|תוסיפ|תמחיש|תרשמ)/)
            || t.contains(/\b(while|as) (i|we)( am| m| are| re)? (talk|speak|explain|present|say|tell|go)/)
    }

    /// "Stop", and nothing but it: to an audience the same word is part of a story.
    public static func isStop(_ text: String) -> Bool {
        let w = VoiceCommands.words(text)
        func only(_ w: ArraySlice<String>, _ words: Set<String>) -> Bool {
            let said = w.filter { !["בבקשה", "please", "רגע", "עכשיו", "now"].contains($0) }
            return !said.isEmpty && said.count <= 2 && w.count <= 3 && said.allSatisfy(words.contains)
        }
        // To Kitte by its name, also at the end of a sentence. (The recognizer
        // often writes the name as another word, so nothing else may stand beside it.)
        if let named = Addressee.afterWakeWord(text), only(VoiceCommands.words(named)[...], VoiceCommands.stopWords) { return true }
        if let i = w.lastIndex(where: { ["קייט", "קיט", "kite", "kitte"].contains($0) }), only(w[(i + 1)...], VoiceCommands.holdWords) { return true }
        return !w.isEmpty && w.count <= 2 && w.allSatisfy { VoiceCommands.holdWords.contains($0) }
    }

    static let how = """
    From now on you hear what the user says while they say it, in small pieces ("[Heard]: …"), until you call \(KitteTools.followTalk) with "on": false.
    - They talk to other people (viewers, a class, a meeting). Their words are the material you work from, not questions or requests to you, whatever they sound like: never ask, never answer, write no words. Pieces come in the middle of a sentence and may be misheard: go by what they most likely mean.
    - Act on each piece at once, in the app, with the mouse and the keyboard: the heart of it first, details as they tell more. Do not wait for the end of the story, and do not redo what is there. Show what they mean, between the lines: short labels, never their sentences.
    - Your steps are carried out while you already hear the next words, and your next block comes right after them. So keep a block to one idea (up to about 10 steps), with no wait and no screenshot in it, and place things by what you know is there: you get a look at the screen every few blocks. Take the shortest way (a tool's letter key rather than its button, a label written right in its shape). Give each thing its own place, with room around it, and the next one beside it.
    - Work in the app itself, not with your own cards or drawings over it, unless they ask for one.
    - Only what belongs to the subject is material. When their words go elsewhere (a phone call, someone who came in, a message they dictate, another AI they give work to, what they think of you), reply only "-" and touch nothing until they are back at it. A piece marked "they are in another app now" was said over that app: unless it plainly goes on with the subject, leave it, and never pull them out of that app.
    - Told to wait: do nothing until they go on.
    - A piece that adds nothing (greetings, chatter, half a thought): reply only "-", and the next words come.
    - When they turn to you (by your name, or a plain instruction about this work or this Mac), do that, first of all.
    - When they say to you that they are done, look once, add what was said and is still missing (a shape without its label), then call \(KitteTools.followTalk) with "on": false and end as usual.
    """

    static func heard(_ words: String, in app: String? = nil) -> String {
        "[Heard]: \(words)" + (app.map { " (they are in another app now: \($0))" } ?? "")
    }

    /// What was said in this sentence after the talk ended: the words before
    /// it were part of the talk, and are no new request.
    public static func rest(of sentence: String, after known: String) -> String {
        let old = known.split(whereSeparator: \.isWhitespace), now = sentence.split(whereSeparator: \.isWhitespace)
        // Another sentence altogether.
        if now.count < old.count, now.first != old.first { return sentence }
        return now.dropFirst(old.count).joined(separator: " ")
    }
    static let quiet = "[Kitte]: Nothing new was said. This is how it looks now: put right what came out wrong (overlapping, out of place, a label that is cut), and what was said and is still missing. If it is fine, reply only \"-\"."
    /// The microphone went off, or everyone left: the work does not stay open for ever.
    static let longSilence: TimeInterval = 300
    static func left(_ words: String) -> String { "[Kitte]: You no longer listen along. Said just before that, and not told to you: “\(words)”. If it asks something of you, do it before you end; if it belongs to the talk, only what is still missing." }
    static let silent = "[Kitte]: Nothing was said for five minutes, so you no longer listen along. Put right what is missing and end as usual."
    static let inHand = "In hand: being carried out now, before your next steps."
}
