import Foundation

/// Kitte's long-term memory, kept on this Mac only (memory.json):
/// - facts and preferences about the user (who they are, people, apps, how they like things done),
/// - lessons from its own mistakes and corrections,
/// - routines: requests it has done before, with the steps that worked and how long they took,
///   so a repeated request goes straight down the known path, faster each time.
public struct MemoryItem: Codable, Sendable, Identifiable, Equatable {
    public enum Kind: String, Codable, Sendable, CaseIterable { case fact, preference, lesson }
    public var id = UUID()
    public var kind: Kind
    public var text: String
    public var created = Date()
    public var lastUsed = Date()
    public var uses = 0

    public init(kind: Kind, text: String) {
        self.kind = kind
        self.text = text
    }
}

public struct Routine: Codable, Sendable, Identifiable, Equatable {
    public var id = UUID()
    /// The request as the user put it last time.
    public var request: String
    /// What Kitte did, as its own short step notes ("פותח את המחשבון", "Opening the calculator").
    public var steps: [String]
    /// The fastest successful run, in seconds.
    public var seconds: Double
    public var runs = 1
    public var failures = 0
    public var lastRun = Date()
    /// The user showed Kitte this way themselves: its steps are kept as they are.
    public var taught: Bool?
    /// Other words the user may ask for it with.
    public var also: [String]?

    public var isTaught: Bool { taught == true }

    public init(request: String, steps: [String], seconds: Double) {
        self.request = request
        self.steps = steps
        self.seconds = seconds
    }
}

public struct MemoryState: Codable, Sendable, Equatable {
    public var items: [MemoryItem] = []
    public var routines: [Routine] = []
    public init() {}
}

public enum Memory {
    public static let fileName = "memory.json"
    static let maxItems = 300
    static let maxRoutines = 200

    // MARK: Words

    private static let stopWords: Set<String> = [
        "את", "של", "על", "עם", "זה", "זאת", "לי", "לו", "לה", "אני", "אתה", "הוא", "היא", "גם", "רק", "כל", "אם", "או", "אבל", "כי", "יש", "אין",
        "בבקשה", "עכשיו", "פה", "שם", "עוד", "מה", "אז", "כמו", "קצת", "הזה", "הזאת",
        "the", "a", "an", "to", "of", "in", "on", "and", "or", "for", "me", "my", "it", "this", "that", "please", "now", "is", "with",
    ]

    /// Content words, lower-cased, Hebrew one-letter prefixes (ו ה ב ל מ ש כ) taken off longer words.
    public static func keywords(_ text: String) -> Set<String> {
        let cleaned = SpeechIntent.normalized(text).lowercased()
            .map { $0.isLetter || $0.isNumber ? $0 : " " }
        var out = Set<String>()
        for raw in String(cleaned).split(separator: " ") {
            var w = String(raw)
            if w.count > 3, let f = w.first, "והבלמשכ".contains(f), w.unicodeScalars.allSatisfy({ (0x05D0...0x05EA).contains($0.value) }) {
                w.removeFirst()
            }
            // Imperatives and future forms: "תפתח" / "פתח" / "פותח" share a root closely enough after the ת.
            if w.count > 3, w.hasPrefix("ת"), w.unicodeScalars.allSatisfy({ (0x05D0...0x05EA).contains($0.value) }) { w.removeFirst() }
            guard w.count > 1, !stopWords.contains(w) else { continue }
            out.insert(w)
        }
        return out
    }

    /// 0...1: how much two texts are about the same thing (Jaccard on keywords).
    public static func similarity(_ a: String, _ b: String) -> Double {
        let x = keywords(a), y = keywords(b)
        guard !x.isEmpty, !y.isEmpty else { return 0 }
        return Double(x.intersection(y).count) / Double(x.union(y).count)
    }

    /// Like `similarity`, for matching requests to routines: numbers are the
    /// request's details ("48 כפול 19" and "56 כפול 17" are the same routine).
    public static func requestSimilarity(_ a: String, _ b: String) -> Double {
        func kw(_ t: String) -> Set<String> { keywords(t).filter { !$0.allSatisfy(\.isNumber) } }
        let x = kw(a), y = kw(b)
        guard !x.isEmpty, !y.isEmpty else { return 0 }
        return Double(x.intersection(y).count) / Double(x.union(y).count)
    }

    // MARK: Facts, preferences, lessons

    /// Never kept: passwords, codes, card or account numbers.
    public static func isSensitive(_ text: String) -> Bool {
        let t = text.lowercased()
        let words = ["סיסמ", "password", "passcode", "קוד אימות", "pin", "cvv", "כרטיס אשראי", "credit card", "iban", "חשבון בנק"]
        return words.contains(where: { t.contains($0) }) || hasLongNumber(t)
    }

    /// A long run of digits (card, account, ID numbers).
    public static func hasLongNumber(_ t: String) -> Bool {
        t.range(of: #"\d[\d\s-]{8,}\d"#, options: .regularExpression) != nil
    }

    /// Digits that may be an ID, a phone or an account: eight and more in a
    /// row, also with spaces or dashes between them. A date is not one.
    private static let personalNumber = #"(?<!\d)(?!\d{4}-\d\d-\d\d(?!\d)|\d\d?[ -]\d\d?[ -]\d{4}(?!\d))\d(?:[ -]?\d){7,}"#

    public static func hasPersonalNumber(_ t: String) -> Bool {
        let bare = t.replacingOccurrences(of: #"(?<!\d)(\d{4}-\d\d?-\d\d?|\d\d?-\d\d?-\d{4})(?!\d)"#, with: "", options: .regularExpression)
        return hasLongNumber(bare) || bare.range(of: personalNumber, options: .regularExpression) != nil
    }

    public static func withoutNumbers(_ t: String) -> String {
        t.replacingOccurrences(of: personalNumber, with: "<number>", options: .regularExpression)
    }

    /// Adds or refreshes a memory. A near-duplicate of the same kind is
    /// replaced by the newer wording. Returns false when it was refused.
    @discardableResult
    public static func remember(_ state: inout MemoryState, kind: MemoryItem.Kind, text: String) -> Bool {
        let t = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard t.count >= 3, t.count <= 300, !isSensitive(t) else { return false }
        if let i = state.items.firstIndex(where: { $0.kind == kind && similarity($0.text, t) >= 0.6 }) {
            state.items[i].text = t
            state.items[i].lastUsed = Date()
            state.items[i].uses += 1
        } else {
            state.items.append(MemoryItem(kind: kind, text: t))
        }
        if state.items.count > maxItems {
            // Drop the least used, oldest ones first.
            state.items.sort { ($0.uses, $0.lastUsed) > ($1.uses, $1.lastUsed) }
            state.items.removeLast(state.items.count - maxItems)
        }
        return true
    }

    /// Removes memories that match `text`. Returns how many.
    @discardableResult
    public static func forget(_ state: inout MemoryState, matching text: String) -> Int {
        let before = state.items.count + state.routines.count
        state.items.removeAll { similarity($0.text, text) >= 0.4 || $0.text.localizedCaseInsensitiveContains(text) }
        state.routines.removeAll { similarity($0.request, text) >= 0.5 }
        return before - state.items.count - state.routines.count
    }

    // MARK: Routines

    /// The routine for a request like this one, if Kitte has done it before.
    public static func routine(for request: String, in state: MemoryState) -> Routine? {
        state.routines
            .map { ($0, likeness($0, request)) }
            .filter { $0.1 >= 0.5 && ($0.0.isTaught || $0.0.runs > $0.0.failures) }
            // What the user showed goes before what Kitte found by itself.
            .max { ($0.0.isTaught ? 1 : 0, $0.1) < ($1.0.isTaught ? 1 : 0, $1.1) }?.0
    }

    static func likeness(_ r: Routine, _ request: String) -> Double {
        ([r.request] + (r.also ?? [])).map { max(requestSimilarity($0, request), r.isTaught && holds($0, in: request) ? 0.75 : 0) }.max() ?? 0
    }

    /// Every word of the name of a taught way is in the request, in any form:
    /// "להוציא דוח השקיה" in "תוציא לי את הדוח השבועי של ההשקיה".
    static func holds(_ name: String, in request: String) -> Bool {
        let words = keywords(name), said = keywords(request)
        return words.count >= 2 && words.allSatisfy { w in said.contains { sameWord(w, $0) } }
    }

    /// The same Hebrew word with other letters before it (ה, ל, ב, ת…).
    static func sameWord(_ a: String, _ b: String) -> Bool {
        if a == b { return true }
        let end = zip(a.reversed(), b.reversed()).prefix { $0 == $1 }.count
        guard end >= 3 else { return false }
        return [a.dropLast(end), b.dropLast(end)].allSatisfy { $0.count <= 3 && $0.allSatisfy("הלבשומכתנ".contains) }
    }

    // MARK: Ways the user showed

    static let maxTaughtSteps = 40

    /// Keeps a way the user showed. The same one shown again takes its place.
    /// Returns nil when it is kept, else why not.
    public static func teach(_ state: inout MemoryState, name: String, also: [String], steps: [String]) -> String? {
        let name = name.trimmingCharacters(in: .whitespacesAndNewlines)
        let steps = steps.map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }.filter { !$0.isEmpty }
        guard name.count >= 2, name.count <= 100 else { return "Give it a short name." }
        guard !steps.isEmpty else { return "Give the steps." }
        guard steps.count <= maxTaughtSteps, steps.allSatisfy({ $0.count <= 400 }) else { return "Too long: at most \(maxTaughtSteps) steps of 400 characters." }
        guard !([name] + also + steps).contains(where: hasPersonalNumber) else { return "Not kept: it holds a long number (a card, an account, an ID). Write <what it is> instead." }
        var r = Routine(request: name, steps: steps, seconds: 0)
        r.taught = true
        r.runs = 0
        r.also = Array(also.map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }.filter { !$0.isEmpty && $0.count <= 100 }.prefix(6))
        state.routines.removeAll { $0.isTaught && ($0.request == name || requestSimilarity($0.request, name) >= 0.8) }
        state.routines.append(r)
        return nil
    }

    public static func taught(_ name: String, in state: MemoryState) -> Routine? {
        let all = state.routines.filter(\.isTaught)
        return all.first { $0.request == name } ?? all.map { ($0, likeness($0, name)) }.filter { $0.1 > 0 }.max { $0.1 < $1.1 }?.0
    }

    /// Only the names, for the system prompt; the steps come when needed.
    public static func taughtNames(_ state: MemoryState) -> String? {
        let names = state.routines.filter(\.isTaught).sorted { $0.lastRun > $1.lastRun }.prefix(40).map { "\"\($0.request)\"" }
        guard !names.isEmpty else { return nil }
        return "The user showed you how they do these; when a request is one of them, follow their way (its steps come with the request, or read them with \(KitteTools.recallWay)): " + names.joined(separator: ", ")
    }

    static func numbered(_ steps: [String]) -> String {
        steps.enumerated().map { "\($0.offset + 1). \($0.element)" }.joined(separator: "\n")
    }

    public static func way(_ r: Routine) -> String {
        "The user showed you how they do this (\"\(r.request)\"). Their way:\n\(numbered(r.steps))\nDo it their way, in this order, in as few blocks as you can, with this request's own details in place of <...>; look at the screen as always, and adapt if it differs. What needs approval still needs it."
    }

    /// Learns from a finished request: success keeps the fastest working path;
    /// a failure counts against it.
    /// A request that only makes sense after the one before it ("תמשיך",
    /// "תחלק את זה ב-4") is not a path to learn on its own.
    public static func isContextual(_ request: String) -> Bool {
        let t = " " + request.lowercased().replacingOccurrences(of: "\u{200F}", with: "")
            .components(separatedBy: CharacterSet.alphanumerics.inverted.subtracting(.whitespaces)).joined(separator: " ") + " "
        let cues = [" תמשיך", " המשך ", " תמשיכי", " שוב ", " את זה ", " בזה ", " לזה ", " מזה ", " עם זה ", " אותו ", " אותה ", " אותם ",
                    " הזאת ", " הזה ", " ההוא ", " ההיא ", " continue ", " again ", " that ", " it ", " this one ", " them "]
        return cues.contains { t.contains($0) }
    }

    public static func recordRun(_ state: inout MemoryState, request: String, steps: [String], seconds: Double, success: Bool) {
        guard !isContextual(request) else { return }
        var cleaned: [String] = []
        for s in steps.map({ $0.trimmingCharacters(in: .whitespacesAndNewlines) }) where !s.isEmpty && s.count <= 80 && !isSensitive(s) {
            if cleaned.last != s { cleaned.append(s) }
        }
        cleaned = Array(cleaned.prefix(14))
        // The way the user showed stays theirs: only the count changes.
        if let i = state.routines.firstIndex(where: { $0.isTaught && likeness($0, request) >= 0.5 }) {
            state.routines[i].lastRun = Date()
            if success { state.routines[i].runs += 1; state.routines[i].seconds = seconds } else { state.routines[i].failures += 1 }
            return
        }
        if let i = state.routines.firstIndex(where: { requestSimilarity($0.request, request) >= 0.5 }) {
            state.routines[i].lastRun = Date()
            if success {
                state.routines[i].runs += 1
                state.routines[i].request = request
                if seconds < state.routines[i].seconds || state.routines[i].steps.isEmpty, !cleaned.isEmpty {
                    state.routines[i].seconds = seconds
                    state.routines[i].steps = cleaned
                }
            } else {
                state.routines[i].failures += 1
            }
        } else if success, !cleaned.isEmpty {
            state.routines.append(Routine(request: request, steps: cleaned, seconds: seconds))
            if state.routines.count > maxRoutines {
                state.routines.sort { ($0.isTaught ? 1 : 0, $0.lastRun) > ($1.isTaught ? 1 : 0, $1.lastRun) }
                state.routines.removeLast(state.routines.count - maxRoutines)
            }
        }
    }

    // MARK: What the model gets

    /// Everything durable about the user, for the system prompt of a new conversation.
    public static func profile(_ state: MemoryState, limit: Int = 40) -> String? {
        let known = state.items.filter { $0.kind != .lesson }
            .sorted { ($0.uses, $0.lastUsed) > ($1.uses, $1.lastUsed) }
            .prefix(limit)
        guard !known.isEmpty else { return nil }
        return "What you know about the user from earlier sessions (your memory):\n" + known.map { "- \($0.text)" }.joined(separator: "\n")
    }

    /// Lessons and a known routine that fit this request, added to it.
    public static func briefing(for request: String, in state: MemoryState) -> String? {
        var parts: [String] = []
        let all: [MemoryItem] = state.items.filter { $0.kind == .lesson }
        let scored: [(item: MemoryItem, score: Double)] = all.map { (item: $0, score: similarity($0.text, request)) }
        let ranked = scored.sorted { a, b in
            if a.score != b.score { return a.score > b.score }
            return a.item.lastUsed > b.item.lastUsed
        }
        // The lessons about this kind of request; with only a few, all of them.
        let lessons: [MemoryItem] = ranked.prefix(6).filter { $0.score > 0 || all.count <= 6 }.map(\.item)
        if !lessons.isEmpty {
            let lines: [String] = lessons.map { "- " + $0.text }
            parts.append("Lessons from your earlier mistakes (apply them):\n" + lines.joined(separator: "\n"))
        }
        if let r = routine(for: request, in: state), r.isTaught {
            parts.append(way(r))
        } else if let r = routine(for: request, in: state) {
            let steps = numbered(r.steps)
            parts.append("You have done a request like this \(r.runs) time(s) (\"\(r.request)\"), fastest in \(Int(r.seconds.rounded())) s. The path that worked:\n\(steps)\nGo straight down this path (batch the steps, skip exploring), still checking the screen; use this request's own details (names, numbers, text), and adapt if the screen differs.")
        }
        return parts.isEmpty ? nil : "[Kitte memory]\n" + parts.joined(separator: "\n\n")
    }
}

/// Short-term memory: what was asked and how it went in the last half hour,
/// kept across a pause in listening, a stopped task, or a restart of Kitte
/// (short-term.json), so "תמשיך" ("continue") or "now send it to him" still makes sense.
public struct ShortTermMemory: Codable, Sendable, Equatable {
    public static let fileName = "short-term.json"
    public static let window: TimeInterval = 30 * 60

    public struct Entry: Codable, Sendable, Equatable {
        public enum Outcome: String, Codable, Sendable { case running, done, stopped, failed }
        public var request: String
        public var outcome: Outcome
        /// The last step Kitte was on (its own note).
        public var lastStep: String?
        /// The first line of its answer, if it gave one.
        public var reply: String?
        public var at: Date
    }

    public private(set) var entries: [Entry] = []
    public init() {}

    public mutating func begin(_ request: String, at now: Date = Date()) {
        entries.append(Entry(request: String(request.prefix(Self.longest)), outcome: .running, at: now))
        prune(now)
    }
    static let longest = 800

    /// The user went on talking: the whole request, not only its first words.
    public mutating func said(_ request: String) {
        guard let i = entries.lastIndex(where: { $0.outcome == .running }) else { return }
        entries[i].request = String(request.prefix(Self.longest))
    }

    public mutating func end(_ outcome: Entry.Outcome, lastStep: String?, reply: String?, at now: Date = Date()) {
        guard let i = entries.lastIndex(where: { $0.outcome == .running }) else { return }
        entries[i].outcome = outcome
        entries[i].lastStep = lastStep.map { String($0.prefix(80)) }
        entries[i].reply = reply.map { String($0.prefix(120)) }
        entries[i].at = now
        prune(now)
    }

    /// The step the running task is on, kept as it goes.
    public mutating func step(_ note: String) {
        guard let i = entries.lastIndex(where: { $0.outcome == .running }) else { return }
        entries[i].lastStep = String(note.prefix(80))
    }

    /// Kitte closed in the middle of a task: keep it as interrupted, so the
    /// next conversation knows where it was.
    public mutating func markInterrupted() {
        for i in entries.indices where entries[i].outcome == .running {
            entries[i].outcome = .stopped
            entries[i].lastStep = (entries[i].lastStep.map { $0 + " (Kitte was closed mid-task)" }) ?? "Kitte was closed mid-task"
        }
    }

    mutating func prune(_ now: Date) {
        entries.removeAll { now.timeIntervalSince($0.at) > Self.window }
        if entries.count > 12 { entries.removeFirst(entries.count - 12) }
    }

    /// The recent conversation for a fresh model conversation, oldest first.
    public func recap(now: Date = Date()) -> String? {
        let recent = entries.filter { now.timeIntervalSince($0.at) <= Self.window && $0.outcome != .running }
        guard !recent.isEmpty else { return nil }
        let lines = recent.suffix(6).map { e -> String in
            let mins = max(0, Int(now.timeIntervalSince(e.at) / 60))
            var line = "- \(mins == 0 ? "just now" : "\(mins) min ago"): \"\(e.request)\" → "
            switch e.outcome {
            case .done: line += "done" + (e.reply.map { ": \($0)" } ?? "")
            case .stopped: line += "stopped by the user" + (e.lastStep.map { " while: \($0)" } ?? "")
            case .failed: line += "failed" + (e.lastStep.map { " at: \($0)" } ?? "")
            case .running: line += "in progress"
            }
            return line
        }
        return "[Short-term memory: the conversation so far, oldest first. Use it for context (\"continue\", \"him\", \"it\", \"the same\"); a stopped task can be continued from where it stopped if the user asks.]\n" + lines.joined(separator: "\n")
    }
}
