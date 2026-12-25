import Foundation

extension Ability {
    /// Words that ask about this one.
    var words: Set<String> {
        switch self {
        case .talk: ["לשאול", "שאלות", "לדבר", "לענות", "ask", "asking", "questions", "talk"]
        case .text: ["טקסט", "טקסטים", "מסומן", "לסמן", "לתרגם", "לקצר", "text", "selected", "selecting", "select", "translate"]
        case .work: ["לעבוד", "משימות", "עבודות", "tasks", "jobs", "work"]
        case .tell: ["לעקוב", "להודיע", "עדכונים", "כשמשהו", "קורה", "watching", "notify", "alerts"]
        case .teach: ["ללמד", "ללמוד", "להראות", "teach", "learn", "demonstrate"]
        case .follow: ["להסביר", "לצייר", "במקביל", "בזמן", "תוך", "כדי", "שמדברים", "explain", "explaining", "draw", "drawing", "while", "talking"]
        case .approve: ["אישור", "אישורים", "לאשר", "לעצור", "בטיחות", "approve", "approval", "approvals", "stop", "safety"]
        }
    }
}

/// What the user says to open the guide, and while it runs.
public enum GuideTalk {
    public enum Request: Equatable, Sendable { case all, one(Ability) }
    public enum Move: Equatable, Sendable { case next, back, again, close }

    /// ("תן לי דוגמאות" and "open the guide" are not here: they may be about
    /// the answer or the page the user has. The brain can tell, and opens it.)
    static let openers = [
        "מה אתה יודע לעשות", "מה את יודעת לעשות", "מה אתה יכול לעשות", "מה את יכולה לעשות", "מה קייט יודע לעשות", "מה kite יודע לעשות", "מה קייט יכול לעשות",
        "מה אפשר לבקש ממך", "מה אני יכול לבקש ממך", "מה אני יכולה לבקש ממך", "מה אפשר לעשות איתך", "מה אפשר לעשות עם קייט", "מה היכולות שלך",
        "איך משתמשים בך", "איך להשתמש בך", "איך עובדים איתך", "איך לעבוד איתך", "איך משתמשים בקייט", "איך להשתמש בקייט",
        "תן לי הדרכה", "תני לי הדרכה", "תעשה לי הדרכה", "תראה לי הדרכה", "תתחיל הדרכה", "תתחיל את ההדרכה", "תריץ את ההדרכה", "רוצה הדרכה", "אפשר הדרכה", "תדריך אותי",
        "תראה לי מה אתה יודע", "תלמד אותי להשתמש בך",
        "what can you do", "what are you able to do", "what can i ask you", "what can kite do", "what can kitte do", "show me what you can do", "how do i use you", "how to use you", "how do i use kite", "how to use kite", "how do i use kitte", "how to use kitte",
        "give me a tour", "teach me to use you", "teach me how to use you",
    ]
    static let around: Set<String> = [
        "את", "לי", "לנו", "אני", "אתה", "בבקשה", "קצת", "קצרה", "קצר", "עכשיו", "שלך", "שלי", "עליך", "בך", "איתך", "על", "של", "עם", "איך", "להשתמש", "כאן", "פה", "בכלל", "הכל", "הכול", "לעשות", "אפשר", "דוגמאות", "דוגמה",
        "תגיד", "תגידי", "תראה", "תסביר", "ומה", "וגם", "כמה", "קייט", "בקייט", "הדרכה", "ההדרכה", "עוד", "לבקש", "ממך",
        "please", "me", "with", "some", "a", "an", "the", "of", "for", "to", "how", "you", "kite", "kitte", "about", "and", "your", "now", "short", "quick", "tell", "show", "here", "all", "on", "what", "can", "do", "things", "i", "use", "examples", "examples",
    ]

    private static func words(_ text: String) -> [String] {
        let said = Addressee.afterWakeWord(text) ?? text
        return String(SpeechIntent.normalized(said).map { $0.isLetter || $0.isNumber ? $0 : " " }).split(separator: " ").map(String.init)
    }

    /// The words so far may turn out to be this: wait for the end of the
    /// sentence before acting.
    public static func maybe(_ text: String) -> Bool {
        let w = words(text)
        let n = " " + w.joined(separator: " ") + " "
        return w.count <= 10 && openers.contains { n.contains(" " + $0 + " ") }
    }

    /// "מה אתה יודע לעשות?", "תן לי הדרכה על טקסט מסומן". Not "מה אתה יכול
    /// לעשות עם הקובץ הזה?": what is left over is about something else.
    public static func asks(_ text: String) -> Request? {
        guard maybe(text) else { return nil }
        var n = " " + words(text).joined(separator: " ") + " "
        for o in openers.sorted(by: { $0.count > $1.count }) { n = n.replacingOccurrences(of: " " + o + " ", with: "  ") }
        let left = n.split(separator: " ").map(String.init).filter { !around.contains($0) && !Addressee.fillers.contains($0) }
        if left.isEmpty { return .all }
        // A prefix: "בטקסט", "ואישורים".
        let bare = left.map { w in w.count > 3 && "בלהומכש".contains(w.first!) ? String(w.dropFirst()) : w }
        let one = Ability.allCases.first { a in zip(left, bare).allSatisfy { a.words.contains($0) || a.words.contains($1) } }
        return one.map(Request.one)
    }

    static let moves: [(Set<String>, Move)] = [
        (["הבא", "הבאה", "הלאה", "קדימה", "תמשיך", "תמשיכי", "המשך", "דלג", "תדלג", "next", "continue", "skip", "forward"], .next),
        (["אחורה", "הקודם", "הקודמת", "תחזור", "חזור", "חזרה", "back", "previous"], .back),
        (["שוב", "again", "repeat"], .again),
        (["סגור", "תסגור", "תסגרי", "לסגור", "די", "מספיק", "עצור", "תעצור", "תפסיק", "הבנתי", "תודה", "סיימנו", "סיימתי", "זהו", "close", "stop", "enough", "thanks", "done", "quit", "exit"], .close),
    ]

    /// While the guide runs. Anything else said is a request like any other.
    public static func move(_ text: String) -> Move? {
        let w = words(text)
        guard !w.isEmpty, w.count <= 4 else { return nil }
        let beside: Set<String> = ["את", "זה", "ההדרכה", "לשלב", "השלב", "רבה", "עכשיו", "בבקשה", "פעם", "עוד", "go", "it", "the", "guide", "tour", "one", "step", "please", "thank", "you", "got"]
        if ["עוד פעם", "one more time"].contains(w.joined(separator: " ")) { return .again }
        if ["got it", "thank you"].contains(w.joined(separator: " ")) { return .close }
        for (set, move) in moves where w.contains(where: set.contains) && w.allSatisfy({ set.contains($0) || beside.contains($0) || Addressee.fillers.contains($0) }) { return move }
        return nil
    }
}
