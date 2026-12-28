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

    /// New words that go on without waiting for a breath: while the hands are
    /// at work, and (fewer) while nothing is being done.
    var enough = 7
    var enoughIdle = Pace.quick ? 4 : 7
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

    /// How many of the current words can go on now; nil while it is too early.
    func ready(idle: Bool = false, at now: Date = Date()) -> Int? {
        let quiet = now.timeIntervalSince(changed) >= Self.breath
        // The last word is often still being recognised.
        let ready = max(0, current.count - sent - (quiet ? 0 : 1))
        let count = waiting.count + ready
        return count >= (idle ? min(enough, enoughIdle) : enough) || count > 0 && (quiet || current.isEmpty) ? ready : nil
    }

    /// The new words, once there are enough of them or the speaker takes a breath.
    public mutating func take(idle: Bool = false, at now: Date = Date()) -> String? {
        guard let ready = ready(idle: idle, at: now) else { return nil }
        let words = waiting + current[sent..<(sent + ready)]
        waiting = []
        sent += ready
        return words.joined(separator: " ")
    }
}

/// An approval that waits in the middle of a talk: which of the words answer it.
public struct TalkQuestion: Sendable {
    public enum Said: Equatable, Sendable {
        /// Said to the others.
        case talk
        case answer(yes: Bool, talk: String)
        /// Something else said to Kitte by its name: a correction.
        case toKitte
    }
    /// What was said of the sentence under way before the question was seen.
    private var before = ""
    /// Nobody reads a question and answers it sooner; the recognizer is that late.
    static let glance: TimeInterval = 0.7

    public init() {}

    /// `asked`: when the approval came up; nil while none waits.
    public mutating func read(_ text: String, whole: Bool, asked: Date?, at now: Date = Date()) -> Said {
        defer { if whole { before = "" } }
        guard let asked, now.timeIntervalSince(asked) >= Self.glance else { before = text; return .talk }
        if let a = FollowTalk.answer(text, after: before) { return .answer(yes: a.yes, talk: a.talk) }
        return FollowTalk.callsKitte(text) ? .toKitte : .talk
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

    /// A yes or a no to an approval, said while Kitte works along with a talk:
    /// the sentence is that and nothing more, by name ("Kitte, yes") or without
    /// it. `before`: what was already said of the sentence when the question came
    /// up, which answers nothing. `talk`: the words of it that belong to the talk.
    public static func answer(_ text: String, after before: String = "") -> (yes: Bool, talk: String)? {
        let said = text.split(whereSeparator: \.isWhitespace).map(String.init)
        let new = rest(of: text, after: before).split(whereSeparator: \.isWhitespace).map(String.init)
        guard !new.isEmpty else { return nil }
        let old = Array(said.dropLast(new.count))
        if let yes = settles(new.joined(separator: " "), named: false) { return (yes, old.joined(separator: " ")) }
        // By its name, also at the end of a sentence said to the others.
        if let i = new.lastIndex(where: { VoiceCommands.words($0).contains(where: names.contains) }),
           let yes = settles(new[(i + 1)...].joined(separator: " "), named: true) {
            let greeting = i > 0 && ["היי", "הי", "hey", "hi"].contains(VoiceCommands.words(new[i - 1]).first ?? "")
            return (yes, (old + new[..<(greeting ? i - 1 : i)]).joined(separator: " "))
        }
        // The name as the recognizer often writes it ("כעת כן").
        if let named = Addressee.afterWakeWord(new.joined(separator: " ")), let yes = settles(named, named: false) { return (yes, old.joined(separator: " ")) }
        return nil
    }

    /// Said to Kitte by its name, and not a word that only sounds like it.
    static func callsKitte(_ text: String) -> Bool {
        Addressee.afterWakeWord(text) != nil && VoiceCommands.words(text).prefix(3).contains { names.contains($0) || $0 == "kitty" }
    }

    private static let names: Set<String> = ["קייט", "קיט", "kite", "kitte"]
    /// "Okay" and "sure" are said to people all the time: without the name only
    /// a plain yes counts.
    private static let plainYes: Set<String> = ["כן", "מאשר", "מאשרת", "מאושר", "תאשר", "תאשרי", "yes", "yeah", "yep", "yup", "approve", "approved", "confirm", "confirmed"]
    private static let plainNo: Set<String> = ["לא", "אל", "דחה", "תדחה", "תדחי", "בטל", "תבטל", "תבטלי", "no", "nope", "not", "don't", "dont", "deny", "denied", "reject", "cancel"]

    private static func settles(_ text: String, named: Bool) -> Bool? {
        let w = VoiceCommands.words(text)
        if VoiceCommands.confirmation(text) == true { return named || w.contains(where: plainYes.contains) ? true : nil }
        guard w.count <= 4, w.contains(where: plainNo.contains),
              w.allSatisfy({ plainNo.contains($0) || VoiceCommands.besideYes.contains($0) || ["תודה", "תאשר", "תאשרי", "thanks", "thank", "approve"].contains($0) }) else { return nil }
        return false
    }

    static let how = """
    From now on you hear what the user says while they say it, in small pieces ("[Heard]: …"), until you call \(KitteTools.followTalk) with "on": false.
    - They talk to other people (viewers, a class, a meeting). Their words are the material you work from, not questions or requests to you, whatever they sound like: never ask, never answer, write no words. Pieces come in the middle of a sentence and may be misheard: go by what they most likely mean.
    - Act on each piece at once, in the app, with the mouse and the keyboard: the heart of it first, details as they tell more. Do not wait for the end of the story, and do not redo what is there. Show what they mean, between the lines: short labels, never their sentences.
    - Your steps are carried out while you already hear the next words, and your next block comes right after them. So keep a block to one idea (up to about 10 steps), with no wait and no screenshot in it, and place things by what you know is there: you get a look at the screen every few blocks. Take the shortest way (a tool's letter key rather than its button, a label written right in its shape). Good to know: in some pages a letter key does nothing (the tool did not change, a drag only marked an area). Your hands are free: go on in whatever way you saw work there, and remember it for the rest of the talk. Give each thing its own place, with room around it, and the next one beside it.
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
    static let glance = "[Kitte]: This is how it looks now, while your last block is still being carried out: what is missing from that one is on its way, so do not do it again. What is missing from the blocks before it did not work: do it now, in another way (a tool's button rather than its key)."
    static let inHand = "In hand: being carried out now, before your next steps."
}
