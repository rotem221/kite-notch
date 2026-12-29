import Foundation

/// How much model a request needs. Short, single-step requests ("תלחץ על
/// שמור", "תחשב 12 כפול 7", "כמה סוללה יש לי") go to a faster model with
/// little thinking; long or consequential work (booking, comparing, forms,
/// mail, several steps) gets the strongest model with more thinking. Chosen
/// from the words that open the conversation (often while the user is still
/// talking), and raised when the full request, or a later one, needs more.
public enum RequestTier: String, Sendable, Codable, Equatable {
    case quick
    case standard
    case deep

    public struct Choice: Sendable, Equatable {
        public var model: String
        public var effort: String
        /// Long edge of the screenshots the model gets.
        public var imageEdge: Int
    }

    /// The model, thinking and image size for this tier. `base` is the
    /// user's own choice in Settings, used for standard work.
    public func choice(base: ProviderConfig) -> Choice {
        // Codex, with no model chosen: its default thinks for 3 seconds before
        // each step. The one it calls best at seeing and using a computer takes
        // half of that, and does the same work as right (measured).
        let model = base.kind == .codex && base.model.isEmpty ? base.quickModel : base.model
        switch self {
        case .quick: return Choice(model: base.quickModel, effort: "low", imageEdge: 1440)
        // Each step is one model turn: less thinking per step is what makes
        // Kitte fast. Everyday work thinks little; weighty work (money, forms,
        // messages) thinks at the user's own level.
        case .standard: return Choice(model: model, effort: "low", imageEdge: 1920)
        case .deep: return Choice(model: model, effort: base.effort.isEmpty ? "medium" : base.effort, imageEdge: 1920)
        }
    }

    /// How strong: a conversation only goes up, as more is asked in it.
    public var rank: Int { switch self { case .quick: 0; case .standard: 1; case .deep: 2 } }

    /// Words that mark work worth the strongest model: money, bookings,
    /// comparing, forms, messages to people, documents, research.
    static let deepCues = [
        "טיסה", "טיסות", "מלון", "מלונות", "צימר", "דירה", "הזמנה", "תזמין", "להזמין", "השוואה", "תשווה", "להשוות",
        "הכי זול", "הכי טוב", "זול ביותר", "המלצה", "תמליץ", "מייל", "אימייל", "הודעה ל", "תשלח", "לשלוח", "תענה",
        "טופס", "תמלא", "למלא", "הרשמה", "תירשם", "מצגת", "גיליון", "אקסל", "טבלה", "דוח", "תסכם", "סיכום", "מחקר",
        "תחקור", "קורות חיים", "חוזה", "ביטוח", "בנק", "קנייה", "תקנה", "לקנות", "תשלום", "חשבונית", "החזר",
        "flight", "hotel", "book", "compare", "cheapest", "email", "send", "reply", "form", "sign up", "spreadsheet",
        "presentation", "report", "summarize", "research", "buy", "order", "invoice", "refund",
    ]

    /// Drawing well takes the strong model, however short the request.
    static let drawingCues = ["צייר", "ציור", "איור", "לאייר", "תאייר", "שרטט", "סרטט", "תרשים", "סקיצה", "draw", "sketch", "diagram", "illustrat"]

    /// Joining words that chain steps ("ואז", "אחר כך").
    static let chainCues = ["ואז", "אחרי זה", "אחר כך", "ובסוף", "then", "after that"]

    public static func classify(_ request: String) -> RequestTier {
        let text = request.lowercased()
            .replacingOccurrences(of: #"[\u200E\u200F\u202A-\u202E]"#, with: "", options: .regularExpression)
        let words = text.split(whereSeparator: { $0.isWhitespace }).count
        let deep = deepCues.contains { cue in
            cue.unicodeScalars.first.map { $0.isASCII } == true
                ? text.range(of: "\\b\(NSRegularExpression.escapedPattern(for: cue))\\b", options: .regularExpression) != nil
                : text.contains(cue)
        }
        if deep { return .deep }
        let chains = chainCues.reduce(0) { $0 + text.components(separatedBy: $1).count - 1 }
        if words > 28 || chains >= 2 { return .deep }
        if words <= 9 && chains == 0 && !drawingCues.contains(where: text.contains) { return .quick }
        return .standard
    }
}
