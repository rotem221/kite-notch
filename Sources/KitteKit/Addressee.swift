import Foundation

/// Always-on listening: is this speech meant for Kitte?
///
/// The microphone stays open, but speech only becomes a request when:
/// - it starts with the wake word ("קייט" / "Kitte"), or
/// - the user is already talking with it (engaged: a task is running, it
///   asked something, or it answered a few seconds ago), or
/// - it clearly reads as an instruction to the computer (an imperative like
///   "תפתח" / "open" together with something on the screen or an app).
/// During a call (another app holds the microphone) only the wake word counts.
/// Fillers, very short words and phrases aimed at other people are ignored;
/// "תודה" / "זהו" ends the conversation.
public struct AddressContext: Sendable, Equatable {
    /// In a conversation with the assistant right now.
    public var engaged: Bool
    /// Another app is using the microphone (FaceTime, Zoom, Meet…).
    public var inCall: Bool
    /// The assistant asked a question or wants a yes/no.
    public var awaitingAnswer: Bool
    /// Names of running apps (lower-cased), to recognise "open Notes".
    public var appNames: [String]
    /// The pending answer is an approval: only a clear yes or no settles it.
    public var awaitingYesNo: Bool
    /// Kitte finished (or answered) a task a moment ago: "תמשיך" goes on with it.
    public var afterTask: Bool
    /// Kitte is in the middle of a task: "wait" is for it, like "stop".
    public var working: Bool
    /// The user just turned listening on by hand: what they say next is for Kitte.
    public var justCalled: Bool

    public init(engaged: Bool = false, inCall: Bool = false, awaitingAnswer: Bool = false, appNames: [String] = [], awaitingYesNo: Bool = false, afterTask: Bool = false, working: Bool = false, justCalled: Bool = false) {
        self.justCalled = justCalled
        self.working = working
        self.awaitingYesNo = awaitingYesNo
        self.afterTask = afterTask
        self.engaged = engaged
        self.inCall = inCall
        self.awaitingAnswer = awaitingAnswer
        self.appNames = appNames
    }
}

public enum AddressVerdict: Equatable, Sendable {
    /// Meant for the assistant; the text without the wake word ("" = only the wake word).
    case addressed(String)
    /// Might be: ask before acting.
    case maybe(String)
    case ignore(reason: String)
    /// "תודה", "זהו": stop listening for follow-ups.
    case endConversation
}

public enum Addressee {
    /// Ways speech recognition writes the name (Hebrew and English).
    static let wakeWords: [String] = [
        "היי קייט", "הי קייט", "היי קיט", "קייט", "קיט", "קייט,",
        // How the Hebrew recognizer writes the name: "קייט" comes out as "כעת".
        "היי כעת", "הי כעת", "כעת", "היי קיץ", "קיץ",
        "hey kite", "hi kite", "hey kate", "kite", "kate",
        // As it is written.
        "hey kitte", "hi kitte", "kitte", "hey kitty", "hi kitty",
    ]

    /// Apps where speech is often dictated to a person or to another AI.
    public static func isChatApp(_ bundleID: String?) -> Bool {
        guard let id = bundleID?.lowercased() else { return false }
        return ["com.anthropic.claude", "com.openai.chat", "com.openai.codex", "net.whatsapp", "desktop.whatsapp", "com.apple.mobilesms", "ru.keepcoder.telegram", "org.telegram",
                "com.tinyspeck.slackmacgap", "com.microsoft.teams", "com.hnc.discord", "org.whispersystems.signal"].contains { id.hasPrefix($0) }
    }

    /// Imperatives and request verbs that go to a computer helper.
    static let commandWords: Set<String> = [
        // Hebrew imperatives (masc./fem., with and without ת)
        "תפתח", "תפתחי", "פתח", "פתחי", "תסגור", "תסגרי", "סגור", "סגרי", "תלחץ", "תלחצי", "לחץ", "לחצי",
        "תחפש", "תחפשי", "חפש", "חפשי", "תכתוב", "תכתבי", "כתוב", "כתבי", "תקליד", "תקלידי", "הקלד",
        "תגלול", "תגללי", "גלול", "תעבור", "תעברי", "עבור", "תראה", "תראי", "הראה", "תציג", "תציגי", "הצג",
        "תמצא", "תמצאי", "מצא", "תבדוק", "תבדקי", "בדוק", "תשמור", "תשמרי", "שמור", "תעתיק", "תעתיקי", "העתק",
        "תדביק", "תדביקי", "הדבק", "תמחק", "תמחקי", "מחק", "תשלח", "תשלחי", "שלח", "תוריד", "תורידי", "הורד",
        "תעלה", "תעלי", "תגדיל", "תגדילי", "הגדל", "תקטין", "תקטיני", "הקטן", "תסמן", "תסמני", "סמן",
        "תחשב", "תחשבי", "חשב", "תנגן", "תנגני", "נגן", "תעצור", "תעצרי", "תפעיל", "תפעילי", "הפעל",
        "תכבה", "תכבי", "כבה", "תדליק", "תדליקי", "תרשום", "תרשמי", "תקרא", "תקראי", "תסביר", "תסבירי", "הסבר",
        "תתרגם", "תתרגמי", "תרגם", "תסדר", "תסדרי", "תמלא", "תמלאי", "תצייר", "תציירי", "צייר", "תקבע", "תקבעי",
        "תזיז", "תזיזי", "תגרור", "תגררי", "תחזור", "תחזרי", "תוסיף", "תוסיפי", "הוסף", "תשנה", "תשני", "שנה",
        "תכנס", "תכנסי", "תיכנס", "תיכנסי", "היכנס", "תצא", "תצאי", "תתחיל", "תתחילי", "תמשיך", "תמשיכי", "תעשה", "תעשי",
        "תקצר", "תקצרי", "תנסח", "תנסחי", "תענה", "תעני",
        // English
        "shorten", "rewrite", "open", "close", "click", "search", "type", "scroll", "show", "find", "check", "save", "copy", "paste",
        "delete", "send", "download", "upload", "zoom", "play", "pause", "go", "switch", "select", "fill", "read",
        "explain", "translate", "draw", "move", "drag", "calculate", "launch", "start", "continue", "undo",
        "write", "create", "add", "remove", "press", "turn", "quit", "compare", "summarize", "book", "schedule", "mark", "highlight", "rename", "print",
    ]

    /// Words that open with ת but are not a request ("תודה", "תמיד", nouns).
    static let notVerbs: Set<String> = [
        "תודה", "תמיד", "תמונה", "תמונות", "תשובה", "תשובות", "תוצאה", "תוצאות", "תאריך", "תוכנית", "תכנית", "תוכנה",
        "תפריט", "תיקייה", "תוכן", "תקציר", "תרגום", "תהליך", "תינוק", "תינוקת", "תחנה", "תקופה", "תקשורת", "תכלס",
        "תאמין", "תאמיני", "תשמע", "תשמעי", "תקשיב", "תקשיבי", "תגיד", "תגידי", "תבין", "תביני", "תחשוב", "תחשבי",
        "תיכף", "תכף", "תור", "תורה", "תפוז", "תפוח", "תפקיד", "תשלום", "תנאי", "תחום", "תמורה", "תלמיד", "תלמידה",
        "תאכל", "תאכלי", "תשתה", "תשתי", "תלך", "תלכי", "תבוא", "תבואי", "תביא", "תביאי", "תישן", "תישני", "תרגע", "תירגע",
    ]

    /// A Hebrew second-person verb opening the sentence ("תארגני", "תזמין",
    /// "ותכין"): a request by its form, without listing every verb. Verbs a
    /// person says to another person in the room ("תביא", "תלך") are left out.
    static func isRequestVerb(_ w: String) -> Bool {
        guard w.count >= 4, w.count <= 8, w.first == "ת", !notVerbs.contains(w) else { return false }
        return w.allSatisfy { ("\u{05D0}"..."\u{05EA}").contains($0) }
    }

    /// "תגיד לי כש…": telling later, when something happens on the screen.
    /// (People ask each other too: "תגיד לי כשאתה מגיע".)
    static func asksToBeTold(_ n: String) -> Bool {
        let openers = ["תגיד לי כש", "תגידי לי כש", "תגיד לי ברגע ש", "תודיע לי כש", "תודיעי לי כש", "תודיע לי ברגע ש", "תעדכן אותי כש", "תעדכני אותי כש", "תעדכן אותי ברגע ש",
                       "tell me when", "tell me once", "let me know when", "notify me when"]
        // "תגיד לי כשתגיע": to a person. ("כשתגיע הודעה" is not.)
        let w = n.split(separator: " ")
        if let i = w.firstIndex(where: { $0.hasPrefix("כשת") }), i == w.count - 1 || ["הביתה", "לשם", "לפה", "לכאן", "אליי", "אלי"].contains(String(w[i + 1])) { return false }
        return contains(n, any: openers) && !contains(n, any: ["תגיד לי כשאתה", "תגידי לי כשאת", "תודיע לי כשאתה", "תודיעי לי כשאת", "תעדכן אותי כשאתה", "תעדכני אותי כשאת", "tell me when you", "let me know when you"])
    }

    /// How a short correction to Kitte starts ("לא, ההוא", "דווקא השני").
    static let correctionOpeners: [String] = [
        "לא", "רגע", "דווקא", "בעצם", "עכשיו", "ועכשיו", "ואז", "אחר כך", "ההוא", "ההיא", "השני", "השנייה", "הבא", "הקודם", "עוד", "פחות", "יותר", "שוב", "גם",
        "no", "wait", "actually", "the other", "next", "again", "more", "less",
    ]

    /// Infinitives of things Kitte does ("לבדוק", "לחפש").
    static let infinitives: Set<String> = [
        "לבדוק", "לחפש", "לפתוח", "לסגור", "לכתוב", "לשלוח", "לעשות", "למצוא", "לקרוא", "להראות", "להציג", "לסכם",
        "לחקור", "לסדר", "למחוק", "לשמור", "לתרגם", "להוריד", "להעלות", "לחשב", "לנגן", "לגלול", "ללחוץ", "להיכנס", "להכנס",
    ]
    /// Words before an infinitive that make it a request ("רוצה לבדוק").
    static let wantWords: Set<String> = ["רוצה", "צריך", "צריכה", "אשמח", "תוכל", "תוכלי", "אפשר", "לך", "לכי", "רגע", "בבקשה", "תנסה", "תנסי"]

    /// "אני רוצה ש…", "תעזור לי": wanting something done.
    static let desireOpeners: [String] = [
        "אני רוצה ש", "אני רוצה ל", "אני צריך ש", "אני צריכה ש", "אני צריך ל", "אני צריכה ל", "בא לי ל",
        "תעזור לי", "תעזרי לי", "תן לי", "תני לי", "i want you to", "i need you to", "help me",
    ]

    /// Things on the screen and in apps.
    static let screenWords: Set<String> = [
        "מסך", "במסך", "המסך", "פה", "כאן", "חלון", "החלון", "בחלון", "אתר", "האתר", "באתר", "דף", "הדף", "בדף",
        "כפתור", "הכפתור", "קובץ", "הקובץ", "קבצים", "תיקייה", "התיקייה", "טאב", "הטאב", "לשונית", "כרום", "בכרום",
        "ספארי", "בספארי", "גוגל", "בגוגל", "יוטיוב", "ביוטיוב", "מייל", "המייל", "במייל", "הודעה", "ההודעה",
        "מחשבון", "המחשבון", "במחשבון", "פתקים", "בפתקים", "הגדרות", "בהגדרות", "תמונה", "התמונה", "סרטון", "הסרטון",
        "מצגת", "אפליקציה", "אפליקציות", "תוכנה", "פתק", "תזכורת", "יומן", "ביומן", "וואטסאפ", "ספוטיפיי", "מוזיקה", "שיר",
        "מפה", "מפות", "וורד", "אקסל", "גרף", "אינטרנט", "באינטרנט", "ברשת", "מחקר", "סקירה", "פייסבוק", "בפייסבוק",
        "שדה", "השדה", "תפריט", "התפריט", "קישור", "הקישור", "טקסט", "הטקסט", "מסמך", "המסמך", "טבלה", "הטבלה",
        "screen", "window", "tab", "page", "site", "website", "button", "file", "folder", "link", "menu", "field",
        "chrome", "safari", "google", "youtube", "email", "mail", "document", "calculator", "notes", "settings",
        "app", "tabs", "files", "photo", "picture", "image", "video", "music", "song", "calendar", "reminder", "message", "messages", "text", "table",
        "spreadsheet", "presentation", "slide", "browser", "outlook", "excel", "whatsapp", "spotify", "maps", "desktop", "downloads", "volume",
    ]

    /// Questions about what is on the screen.
    static let screenQuestions: [String] = [
        "מה כתוב", "מה רואים", "מה יש פה", "מה יש כאן", "מה זה פה", "מה זה כאן", "איפה זה", "איפה יש", "איפה אני",
        "איך עושים", "איך אני", "מה המחיר", "מה השעה", "what's on", "what is on", "where is", "how do i", "what does", "what time",
    ]

    /// Polite request openings.
    static let requestOpeners: [String] = ["אפשר ל", "תוכל ל", "תוכלי ל", "בוא נ", "בואי נ", "can you", "could you", "please", "בבקשה"]

    /// Phrases aimed at someone else (a call, people in the room).
    static let otherPersonCues: [String] = [
        "אני בשיחה", "אחזור אליך", "אחזור אלייך", "שנייה אני", "רגע אני מדבר", "תגיד לו", "תגידי לה", "תגיד לה", "תגידי לו",
        "אמרתי לך", "שמעת אותי", "תראה איזה", "תראי איזה", "תסתכל איזה", "תסתכלי איזה", "מה שלומך", "מה איתך", "אוהב אותך", "אוהבת אותך", "נדבר אחר כך", "ביי ביי",
        "i'll call you", "talk later", "love you", "how are you", "are you there", "i'm on a call",
    ]

    static let fillers: Set<String> = [
        "אה", "אהה", "אמ", "אממ", "אממם", "הממ", "הא", "נו", "טוב", "אוקיי", "אוקי", "יאללה", "וואו", "חחח", "כן", "לא", "אז", "רגע", "שנייה",
        "uh", "um", "hmm", "ok", "okay", "yeah", "yes", "no", "so", "wow", "right",
    ]

    static let endPhrases: [String] = [
        "תודה רבה", "תודה", "זהו זה", "זהו", "זה הכל", "זה הכול", "סיימנו", "אפשר להפסיק", "ביי", "להתראות",
        "thanks", "thank you", "that's all", "that is all", "bye", "goodbye", "we're done",
    ]

    // MARK: Wake word

    /// The text after the wake word, when it opens the utterance (within the
    /// first three words). nil when there is no wake word.
    public static func afterWakeWord(_ text: String) -> String? {
        let n = SpeechIntent.normalized(text)
        let words = n.split(separator: " ").map(String.init)
        for size in [3, 2, 1] where words.count >= size {
            for start in 0...min(2, words.count - size) {
                let phrase = words[start..<start + size].joined(separator: " ")
                if wakeWords.contains(phrase) {
                    return words[(start + size)...].joined(separator: " ")
                }
            }
        }
        return nil
    }

    // MARK: Scoring

    static func contains(_ n: String, any phrases: [String]) -> Bool {
        let padded = " " + n + " "
        return phrases.contains { padded.contains(" " + $0) }
    }

    /// How much the words read like an instruction to the computer.
    public static func score(_ text: String, appNames: [String] = []) -> Int {
        let n = SpeechIntent.normalized(text)
        let words = n.split(separator: " ").map { String($0) }
        // "ו־"/"ש־" prefixes: "ותפתח" counts as "תפתח".
        let stems = words.map { w -> String in
            if w.count > 3, let f = w.first, "וש".contains(f) { return String(w.dropFirst()) }
            return w
        }
        var s = 0
        if stems.prefix(3).contains(where: commandWords.contains) { s += 2 } else if stems.contains(where: commandWords.contains) { s += 1 }
        else if let i = stems.prefix(2).firstIndex(where: isRequestVerb) {
            // An unlisted verb by its form; "לי", "לנו" or "את" after it make it a request.
            s += 1
            if i + 1 < stems.count, ["לי", "לנו", "את"].contains(stems[i + 1]) { s += 1 }
        }
        if contains(n, any: desireOpeners) { s += 1 }
        if asksToBeTold(n) || (TeachingTalk.begins(text) != nil || GuideTalk.asks(text) != nil) && s < 2 { s += 2 }
        // "שתבדוק", "שתחפש לי", "שאתה תצא": you doing something, anywhere in
        // the sentence (a long request often opens with other words).
        if stems.contains(where: { $0 == "שאתה" || ($0.count >= 5 && $0.hasPrefix("שת") && isRequestVerb(String($0.dropFirst()))) }) { s += 1 }
        else if words.contains(where: { $0.count >= 5 && $0.hasPrefix("שת") && isRequestVerb(String($0.dropFirst())) }) { s += 1 }
        // "רוצה לבדוק", "תוכל לחפש", "לך רגע לעשות מחקר": an action wanted.
        for (i, w) in stems.enumerated() where infinitives.contains(w) {
            let before = stems[max(0, i - 3)..<i]
            let wanted = before.contains(where: wantWords.contains), forMe = i + 1 < stems.count && ["לי", "לנו"].contains(stems[i + 1])
            if wanted || forMe { s += (wanted && forMe) ? 2 : 1; break }
        }
        // "הכרום", "בספארי", "לאתר": a one-letter prefix before a screen word.
        let isScreenWord = { (w: String) -> Bool in
            if screenWords.contains(w) { return true }
            if w.count > 3, let f = w.first, "הבלמכ".contains(f) { return screenWords.contains(String(w.dropFirst())) }
            return false
        }
        if stems.contains(where: isScreenWord) { s += 1 }
        if appNames.contains(where: { !$0.isEmpty && $0.count > 2 && n.contains($0) }) { s += 1 }
        if contains(n, any: screenQuestions) { s += 2 }
        if contains(n, any: requestOpeners) { s += 1 }
        if SmallTalk.kind(text) == .hearingCheck { s += 3 }
        // "שומע, …", "תקשיב, …" at the start: calling the helper.
        if let first = stems.first, ["שומע", "תשמע", "תקשיב", "קייט", "kite", "kitte"].contains(first), words.count >= 3 { s += 1 }
        // "למטה", "למעלה": a direction on the screen ("תגלול למטה" is often
        // heard as "תגיד לו למטה").
        if stems.contains(where: ["למטה", "למעלה", "ימינה", "שמאלה"].contains) { s += 1 }
        if contains(n, any: otherPersonCues) { s -= 3 }
        // "דני דני תראה": a name called twice is someone in the room.
        if words.count >= 3, words[0] == words[1], words[0].count >= 3, !commandWords.contains(words[0]) { s -= 3 }
        if words.count <= 2 { s -= 1 }
        return s
    }

    static func isEnd(_ n: String) -> Bool {
        let words = n.split(separator: " ")
        guard words.count <= 4 else { return false }
        return endPhrases.contains { n == $0 || n.hasPrefix($0 + " ") || n.hasSuffix(" " + $0) }
    }

    static func onlyFillers(_ n: String) -> Bool {
        let words = n.split(separator: " ").map(String.init)
        return !words.isEmpty && words.count <= 3 && words.allSatisfy(fillers.contains)
    }

    // MARK: Decision

    static let goOnWords: Set<String> = ["עוד", "הלאה", "הבא", "הבאה", "more", "next"]

    /// A short "go on": continue, resume, more, next (up to 4 words).
    public static func isGoOn(_ text: String) -> Bool {
        let w = VoiceCommands.words(text)
        guard !w.isEmpty, w.count <= 4 else { return false }
        return VoiceCommands.isResume(text) || w.contains(where: goOnWords.contains)
    }

    /// Like `decide`, but a long stretch of talk is also checked sentence
    /// by sentence from its end (the request is kept without the talk before it), so a request said
    /// in the middle of other talk (a video, people nearby) is not lost.
    public static func decideWithTail(_ text: String, context c: AddressContext) -> AddressVerdict {
        let whole = decide(text, context: c)
        guard text.split(whereSeparator: \.isWhitespace).count > 12 else { return whole }
        var sentences: [String] = []
        var current = ""
        for ch in text {
            current.append(ch)
            if ".?!\n".contains(ch) {
                let t = current.trimmingCharacters(in: .whitespacesAndNewlines)
                if !t.isEmpty { sentences.append(t) }
                current = ""
            }
        }
        let rest = current.trimmingCharacters(in: .whitespacesAndNewlines)
        if !rest.isEmpty { sentences.append(rest) }
        guard sentences.count > 1 else { return whole }
        for i in max(1, sentences.count - 4)..<sentences.count {
            let tail = sentences[i...].joined(separator: " ")
            guard tail.split(whereSeparator: \.isWhitespace).count <= 30 else { continue }
            if case .addressed(let t) = decide(tail, context: c) { return .addressed(t) }
        }
        return whole
    }

    public static func decide(_ text: String, context c: AddressContext) -> AddressVerdict {
        if let rest = afterWakeWord(text) { return .addressed(rest) }
        let n = SpeechIntent.normalized(text)
        guard !n.isEmpty else { return .ignore(reason: "empty") }
        // No name is ever required. During a call the talk is
        // for the other person, so only a clearly worded request gets a
        // "for me?" bubble; it never starts on its own.
        if c.inCall && !c.awaitingAnswer {
            if contains(n, any: otherPersonCues) { return .ignore(reason: "talking to someone else") }
            let s = score(text, appNames: c.appNames)
            return s >= 3 ? .maybe(text) : .ignore(reason: "in a call (score \(s))")
        }
        if c.awaitingAnswer, VoiceCommands.confirmation(text) != nil { return .addressed(text) }
        // Waiting for approval: a stray word from the room must not approve or
        // cancel it. Only yes/no (above), stop, or a clear new request count.
        if c.awaitingYesNo, !VoiceCommands.isStop(text), score(text, appNames: c.appNames) < 2 {
            return .ignore(reason: "waiting for yes or no")
        }
        // "שומע אותי?" outside a call: answering costs nothing, asking back is odd.
        if !c.inCall, SmallTalk.kind(text) == .hearingCheck { return .addressed(text) }
        // They pressed the microphone and spoke: no need to guess for whom.
        // (A sound or a filler waits for the words after it.)
        if c.justCalled, !c.inCall, !onlyFillers(n), !contains(n, any: otherPersonCues) {
            return isEnd(n) ? .endConversation : .addressed(text)
        }
        // "תמשיך", "עוד", "הלאה" right after Kitte answered: for Kitte.
        if (c.engaged || c.afterTask), isGoOn(text) { return .addressed(text) }
        if c.engaged {
            if isEnd(n) { return .endConversation }
            if VoiceCommands.isStop(text) || VoiceCommands.isStopWatching(text) || (c.working && VoiceCommands.isWait(text)) { return .addressed(text) }
            if onlyFillers(n), !c.awaitingAnswer { return .ignore(reason: "filler") }
            if contains(n, any: otherPersonCues) { return .ignore(reason: "talking to someone else") }
            // In a conversation the bar is lower, but room talk still is not an
            // instruction: it must read like a request, or be a short follow-up
            // ("ועכשיו את השני", "תגדיל").
            let s = score(text, appNames: c.appNames)
            let words = n.split(separator: " ").count
            // A short follow-up needs little; a longer sentence must read like a
            // request (it would change the running task).
            let correction = correctionOpeners.contains { n == $0 || n.hasPrefix($0 + " ") }
            // An answer is short or about the work; a long sentence with nothing of
            // a request, while Kitte waits, may be for someone else (the brain reads it).
            if (c.awaitingAnswer && (words <= 5 || s >= 1)) || (words <= 3 && (s >= 1 || correction)) || s >= 2 { return .addressed(text) }
            return .ignore(reason: "in a conversation, but not a request (score \(s))")
        }
        let s = score(text, appNames: c.appNames)
        if s >= 3 { return .addressed(text) }
        if s == 2 { return .maybe(text) }
        return .ignore(reason: "not for me (score \(s))")
    }
}
