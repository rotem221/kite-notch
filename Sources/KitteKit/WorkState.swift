/// What Kitte is doing right now, in a word: the only thing its bubble says
/// while it works. Never what it thinks: the work itself shows that.
public enum WorkState: Equatable, Sendable {
    /// The user shows Kitte how they do something.
    case learning
    /// Works along with what the user says to others.
    case following
    case paused, yielding, stopping, listening, correcting
    /// The brain is out of reach, and Kitte keeps trying.
    case trouble(BrainTrouble)
    case working(step: Int, of: Int)

    /// The state that matters most to the user comes first.
    public static func now(running: Bool, paused: Bool = false, yielding: Bool = false, handsHeld: Bool = false,
                           hearing: Bool = false, correcting: Bool = false, learning: Bool = false, following: Bool = false, trouble: BrainTrouble? = nil, step: Int = 0, of: Int = 0) -> WorkState? {
        if learning { return .learning }
        guard running else { return hearing ? .listening : nil }
        if paused { return .paused }
        if handsHeld { return .stopping }
        if yielding { return .yielding }
        if hearing, !following { return .listening }
        if let trouble { return .trouble(trouble) }
        if following { return .following }
        if correcting { return .correcting }
        return .working(step: step, of: of)
    }

    /// Whether "listening" shows while words come in. From the first word when
    /// it feels said to Kitte: just turned to, called by name, working for the
    /// user, or quiet around. Not (or no longer) once it feels said to someone
    /// else. `score` is how much the words read like a request.
    public static func showsListening(toKitte: Bool, running: Bool, withOthers: Bool, inCall: Bool, score: Int, words: Int) -> Bool {
        if toKitte { return true }
        if inCall { return false }
        if score >= 1 { return true }
        if withOthers || (words >= 3 && score < 0) { return false }
        // Working: a longer sentence is judged by the brain, about a second later.
        return running || words < 5
    }

    public var text: String {
        switch self {
        case .learning: return say("מסתכל ולומד · בסוף: ״סיימתי״", "Watching and learning · at the end: “done”")
        case .following: return say("מקשיב ומבצע · בסוף: ״קייט, סיימתי״", "Listening and working · at the end: “Kitte, I'm done”")
        case .paused: return say("מושהה · ▶︎ להמשך", "Paused · ▶︎ to continue")
        case .yielding: return say("נותן לך רגע…", "Giving you a moment…")
        case .stopping: return say("עוצר", "Stopping")
        case .listening: return say("מקשיב", "Listening")
        case .correcting: return say("מתקן", "Correcting")
        case .trouble(.offline): return say("אין חיבור למוח · מנסה שוב", "No connection to the brain · trying again")
        case .trouble(.busy): return say("המוח עמוס · מנסה שוב", "The brain is busy · trying again")
        case .working(let step, let of):
            return say("עובד", "Working") + (of > 1 && step > 0 ? " · \(step)/\(of)" : "")
        }
    }
}
