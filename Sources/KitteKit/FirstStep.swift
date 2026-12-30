import Foundation

/// The quicker start and the shorter pauses, together, so that the two ways can
/// be compared on the same sentences.
public enum Pace {
    nonisolated(unsafe) public static var quick = true
    /// The shown cursor sets out for the next place while the screen settles
    /// after this step.
    nonisolated(unsafe) public static var headsOn = true
    /// How long the parts of a step took: numbers only, for the log.
    nonisolated(unsafe) public static var note: ((String) -> Void)?
}

/// Is there something to do in the words said so far? Starting on "אני רוצה
/// שתעשה לי" only makes the brain answer "wait", and those seconds are lost;
/// "תפתח את הפתקים" can be done while the rest is still being said.
public enum FirstStep {
    public enum Clarity: Equatable, Sendable {
        /// An action and what it is about.
        case clear
        /// Only the way in: calling, wanting, an action with nothing after it yet.
        case opening
        /// Neither (a question, a description).
        case unknown
    }

    /// Verbs that say nothing yet about what to do.
    static let general: Set<String> = ["תעשה", "תעשי", "תתחיל", "תתחילי", "תראה", "תראי", "תסתכל", "תסתכלי", "תעזור", "תעזרי", "תנסה", "תנסי", "תוכל", "תוכלי", "תמשיך", "תמשיכי",
                                       "תרצה", "תצטרך", "תצטרכי", "לעשות", "go", "start", "continue"]
    /// Words after an action that do not say what it is about.
    static let light: Set<String> = SpeechIntent.dangling.union([
        "לי", "לנו", "רגע", "שנייה", "שניה", "בבקשה", "עכשיו", "פשוט", "קצת", "משהו", "כל", "איזה", "איזו", "אותו", "אותה", "אותם", "אם", "אפשר", "אני", "אתה", "רוצה", "צריך", "צריכה", "יש", "אה", "אמ", "שם", "פה", "כאן", "אז", "ואז", "אחרי",
        "me", "us", "please", "now", "just", "something", "some", "it's", "i", "you", "want", "need", "um", "uh", "all", "there", "here", "then",
    ])
    /// Said on the way to a request.
    static let ways: Set<String> = ["תקשיב", "תקשיבי", "תשמע", "תשמעי", "שומע", "שומעת", "תגיד", "תגידי", "אני", "אתה", "את", "רוצה", "צריך", "צריכה", "יש", "לי", "טוב", "אוקיי", "אוקי", "בסדר",
                                    "עכשיו", "קייט", "היי", "okay", "ok", "so", "hey", "listen", "i", "want", "need", "you", "well", "now"]

    static func stems(_ text: String) -> [String] {
        SpeechIntent.words(text).map { w in
            guard let f = w.first else { return w }
            // "ותפתח", "שתפתח": the action inside.
            if w.count > 4, "וש".contains(f), w.dropFirst().first == "ת" { return String(w.dropFirst()) }
            return w
        }
    }

    /// Actions whose first word of content is mostly all there is to know
    /// ("open the notes"); "change the amount" still needs to say of what.
    static let opening: Set<String> = ["תפתח", "תפתחי", "פתח", "פתחי", "לפתוח", "תסגור", "תסגרי", "סגור", "לסגור", "תגלול", "תגללי", "גלול", "לגלול", "תיכנס", "תיכנסי", "תכנס", "תכנסי", "היכנס", "להיכנס", "להכנס",
                                       "תחזור", "תחזרי", "תסכם", "תסכמי", "לסכם", "תתרגם", "תתרגמי", "לתרגם", "open", "close", "scroll", "launch", "play", "summarize", "translate", "quit"]

    public static func clarity(_ text: String) -> Clarity { read(text).clarity }

    /// In the middle of a flow of words: is what was said enough to begin with?
    /// `next` is the word just heard: "של", "with" say that the thing itself
    /// is still being told.
    /// `given`: how many of the words were already passed on; then what counts
    /// is an action that says something after them.
    public static func ready(_ settled: String, next: String?, given: Int = 0) -> Bool {
        let r = read(settled, given: given)
        guard r.clarity == .clear else { return false }
        if let next = next.map(SpeechIntent.normalized), ["של", "עם", "על", "אל", "בתוך", "לתוך", "of", "with", "from", "in", "on", "for", "to", "named", "called", "לא", "no", "רגע", "wait",
                                                                 "חוץ", "אבל", "אלא", "רק", "בתנאי", "אם", "except", "but", "unless", "only", "if"].contains(next) { return false }
        if r.content >= 2 { return true }
        // One word is enough only when the sentence turned to something else
        // ("open the notes and…"); "open the edit… form" is still being told.
        if r.opens, r.goesOn { return true }
        guard r.opens, let next = next.map(SpeechIntent.normalized) else { return false }
        return next.hasPrefix("ו") || ["and", "then", "אז", "אחרי"].contains(next) || Addressee.commandWords.contains(next) || Addressee.isRequestVerb(next)
    }

    /// The last action said, and how many words tell what it is about.
    private static func read(_ text: String, given: Int = 0) -> (clarity: Clarity, content: Int, opens: Bool, goesOn: Bool) {
        let w = stems(text)
        guard let last = w.last else { return (.opening, 0, false, false) }
        func acts(_ i: Int) -> Bool {
            let x = w[i]
            // ("מה כתוב כאן": what is written, not "write".)
            guard !general.contains(x), i == 0 || x != "כתוב" else { return false }
            if Addressee.commandWords.contains(x) || Addressee.isRequestVerb(x) { return true }
            // "רוצה לשנות", "אפשר לפתוח": by its form too, not only the listed ones.
            let doing = Addressee.infinitives.contains(x) || x.count >= 4 && x.hasPrefix("ל") && !["להיות", "לפני", "לכאן", "לשם", "למה", "למעלה", "למטה", "לגבי", "לאחר"].contains(x)
            return doing && w[max(0, i - 2)..<i].contains { Addressee.wantWords.contains($0) || general.contains($0) || $0 == "יכול" || $0 == "יכולה" }
        }
        var best = (content: 0, opens: false, goesOn: false), any = false
        for i in w.indices where acts(i) {
            any = true
            let after = w[(i + 1)...].indices.prefix { !acts($0) }.filter { !light.contains(w[$0]) && !general.contains(w[$0]) }
            guard let end = after.last, end >= given else { continue }
            if after.count > best.content { best = (after.count, opening.contains(w[i]), w[(end + 1)...].indices.contains(where: acts)) }
        }
        if best.content > 0, !SpeechIntent.dangling.contains(last) { return (.clear, best.content, best.opens, best.goesOn) }
        if any || w.contains(where: general.contains) { return (.opening, best.content, best.opens, false) }
        // No action at all: a question is a request of its own, but not "what I need from you is".
        if w.contains(where: ["צריך", "צריכה", "רוצה", "need", "want"].contains) { return (.opening, 0, false, false) }
        if SpeechIntent.wantsAnswer(text) { return (.unknown, 0, false, false) }
        return (w.prefix(3).contains(where: ways.contains) ? .opening : .unknown, 0, false, false)
    }
}
