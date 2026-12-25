import Foundation

/// What was said near the Mac in the last minutes and to whom, so a sentence
/// is read as part of the talk it belongs to: on the phone or with someone in
/// the room, "תבדוק את זה" is most likely not for Kitte, and "קייט, …" or a
/// request about the screen still is. Kept in memory only, for a few minutes.
public struct RoomTalk: Sendable, Equatable {
    public enum Side: String, Sendable { case kite, others, unclear }

    public struct Line: Sendable, Equatable {
        public var text: String
        public var at: Date
        public var side: Side
    }

    public private(set) var lines: [Line] = []
    static let keep: TimeInterval = 180
    /// This long after the last words to someone else, the talk with them is over.
    static let talkLasts: TimeInterval = 90

    public init() {}

    public mutating func add(_ text: String, side: Side, at now: Date = Date()) {
        let t = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !t.isEmpty else { return }
        lines.removeAll { now.timeIntervalSince($0.at) > Self.keep }
        // The same words, now known better (judged after they were heard).
        if let i = lines.lastIndex(where: { $0.text == t }) { lines[i].side = side } else { lines.append(Line(text: t, at: now, side: side)) }
        if lines.count > 10 { lines.removeFirst(lines.count - 10) }
    }

    /// The user is in a conversation with someone else: they said a real
    /// sentence to them, and nothing to Kitte since.
    public func withOthers(now: Date = Date()) -> Bool {
        for line in lines.reversed() {
            guard now.timeIntervalSince(line.at) <= Self.talkLasts else { return false }
            switch line.side {
            case .kite: return false
            case .others where line.text.split(whereSeparator: \.isWhitespace).count >= 3: return true
            default: continue
            }
        }
        return false
    }

    /// The last lines, for the brain that decides who a sentence is for.
    public func described(now: Date = Date(), except text: String = "") -> String {
        lines.filter { now.timeIntervalSince($0.at) <= Self.keep && $0.text != text }.suffix(6).map {
            let who = switch $0.side { case .kite: "to Kitte"; case .others: "to someone else"; case .unclear: "unclear to whom" }
            return "- \(Int(max(0, now.timeIntervalSince($0.at)))) s ago, \(who): \($0.text.suffix(200))"
        }.joined(separator: "\n")
    }
}

/// The question "is this sentence for Kitte?" as the fast brain gets it.
public struct AddresseeQuestion: Sendable, Equatable {
    public enum Answer: Sendable, Equatable { case kite, other, unsure }

    public var sentence: String
    /// The last exchange with Kitte, oldest first ("User: …" / "Kitte: …").
    public var withKitte: [String]
    public var secondsSinceKitte: Double?
    public var room: String
    /// What Kitte is doing: nil when idle.
    public var workingOn: String?
    /// The question Kitte is waiting on.
    public var kitteAsked: String?
    public var front: String
    /// Another app uses the microphone (a call).
    public var inCall: Bool

    public init(sentence: String, withKitte: [String] = [], secondsSinceKitte: Double? = nil, room: String = "", workingOn: String? = nil,
                kitteAsked: String? = nil, front: String = "?", inCall: Bool = false) {
        self.sentence = sentence
        self.withKitte = withKitte
        self.secondsSinceKitte = secondsSinceKitte
        self.room = room
        self.workingOn = workingOn
        self.kitteAsked = kitteAsked
        self.front = front
        self.inCall = inCall
    }

    public static let system = """
        You decide whether a sentence the user said out loud is meant for Kitte (said aloud "קייט" or "Kite"), their voice assistant that works on this Mac, or for someone else: a person in the room, a phone or video call, themselves, or another app they dictate into (a message, a chat with another AI).

        The microphone is always open, so much of what is heard is the user's talk with other people, often on the phone, where only the user's side is heard. Speech recognition mishears words: judge the intent.

        For Kitte: something Kitte can do or answer on this Mac or the web (open, find, write, send, move, mark, draw, explain what is on the screen, look something up, shorten, translate or answer a text they selected, tell them when something on the screen happens, watch how they do something to learn it), an answer to what Kitte just asked, or a correction, "go on", "wait", "stop" or a follow-up about what it just did. Also for Kitte, when they are not on a call and nothing was just said to someone else: asking in any words whether it hears, is there or is listening, or why it does not answer; an assistant that seems silent is asked just that. The user often turns to Kitte in the middle of a talk with others, without its name ("רגע… תפתח לי את המייל"): a clear request for something on the computer is for Kitte then too, also when it comes after a few words to someone else.
        The user also dictates long messages to other AIs that write code or manage projects, often about Kitte itself, right after using Kitte. For someone else, whatever app is in front: words that judge how Kitte just worked ("it works well now", "it was slow"), and requests about logs, code, tests, versions, builds, fixes, changes to an app or a project, or a report on them, unless they ask to open or find such a thing on the screen.
        For someone else: a story, an opinion, feelings, plans or arrangements between people, questions about people or their day, support given to a customer or colleague about their computer, talk about what "he", "she" or "they" did, answers to something nobody asked in Kitte's conversation, chatter that goes on from the lines said to someone else. A verb in the second person is not enough: people ask each other to do things too. Ask: could Kitte do this now, here, and does it fit what was said just before?

        Reply with one word only: KITE, OTHER or UNSURE.
        """

    public var prompt: String {
        var p: [String] = []
        if !withKitte.isEmpty {
            let ago = secondsSinceKitte.map { " (the last of it \($0 < 90 ? "\(Int($0)) s" : "\(Int($0 / 60)) min") ago)" } ?? ""
            p.append("Recent conversation with Kitte\(ago):\n" + withKitte.joined(separator: "\n"))
        } else {
            p.append("No recent conversation with Kitte.")
        }
        if !room.isEmpty { p.append("Heard just before:\n" + room) }
        if inCall { p.append("Another app is using the microphone: the user is probably on a call.") }
        if let kitteAsked { p.append("Kitte is waiting for an answer to: \(kitteAsked.prefix(300))") }
        p.append("Kitte is \(workingOn.map { "working on: \($0.prefix(200))" } ?? "idle"). App in front: \(front).")
        p.append("The sentence: \(sentence)")
        return p.joined(separator: "\n\n")
    }

    public static func parse(_ reply: String?) -> Answer {
        let r = (reply ?? "").uppercased()
        if r.contains("KITE") { return .kite }
        if r.contains("OTHER") { return .other }
        return .unsure
    }
}
