import Foundation

public enum ConfirmationMode: String, Sendable, Codable, CaseIterable, Identifiable {
    /// Every input action waits for the user's approval.
    case everyAction
    /// Risky actions, sensitive apps and model-requested checks wait for approval.
    case riskyOnly
    /// Only dangerous actions and model-requested checks wait for approval.
    case autonomous
    /// Nothing waits for approval. Blocked apps stay blocked. Only the user
    /// turns this on, in Settings, after a warning.
    case open

    public var id: String { rawValue }
}

public enum RiskLevel: Int, Sendable, Codable, Comparable {
    case none = 0
    case sensitive = 1
    case dangerous = 2

    public static func < (a: RiskLevel, b: RiskLevel) -> Bool { a.rawValue < b.rawValue }
}

public struct RiskAssessment: Sendable, Equatable {
    public var level: RiskLevel
    public var reasons: [String]
    public var blocked: Bool

    public init(level: RiskLevel = .none, reasons: [String] = [], blocked: Bool = false) {
        self.level = level
        self.reasons = reasons
        self.blocked = blocked
    }

    mutating func raise(_ l: RiskLevel, _ reason: String) {
        if l > level { level = l }
        reasons.append(reason)
    }
}

/// What the app knows about where input will land.
public struct RiskContext: Sendable, Equatable {
    public var frontmostBundleID: String?
    public var frontmostAppName: String?
    /// The name of the button or link under a click (from Accessibility), if known.
    public var targetLabel: String?
    /// The text goes in with one ⌘V: its line breaks are not Return.
    public var pasting = false

    public init(frontmostBundleID: String? = nil, frontmostAppName: String? = nil, targetLabel: String? = nil) {
        self.frontmostBundleID = frontmostBundleID
        self.frontmostAppName = frontmostAppName
        self.targetLabel = targetLabel
    }
}

public struct SafetyPolicy: Sendable, Codable, Equatable {
    public var mode: ConfirmationMode
    /// Apps where every input action needs approval in `.riskyOnly` mode.
    public var sensitiveApps: [String]
    /// Apps the agent must never act in.
    public var blockedApps: [String]
    /// Everyday edits (save, close a window, undo, cut) go ahead without
    /// asking. The user can turn this off in Settings.
    public var everydayWithoutAsking: Bool

    public init(mode: ConfirmationMode = .riskyOnly, sensitiveApps: [String] = SafetyPolicy.defaultSensitiveApps, blockedApps: [String] = SafetyPolicy.defaultBlockedApps, everydayWithoutAsking: Bool = true) {
        self.mode = mode
        self.sensitiveApps = sensitiveApps
        self.blockedApps = blockedApps
        self.everydayWithoutAsking = everydayWithoutAsking
    }

    enum CodingKeys: String, CodingKey { case mode, sensitiveApps, blockedApps, everydayWithoutAsking }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        // An unknown level must not take the user's own lists down with it.
        mode = (try? c.decodeIfPresent(ConfirmationMode.self, forKey: .mode)) ?? .riskyOnly
        sensitiveApps = try c.decodeIfPresent([String].self, forKey: .sensitiveApps) ?? Self.defaultSensitiveApps
        blockedApps = try c.decodeIfPresent([String].self, forKey: .blockedApps) ?? Self.defaultBlockedApps
        everydayWithoutAsking = try c.decodeIfPresent(Bool.self, forKey: .everydayWithoutAsking) ?? true
    }

    /// Shortcuts of everyday editing: asked about only when the user wants that.
    static let everydayShortcuts: Set<String> = ["cmd+s", "shift+cmd+s", "cmd+w", "shift+cmd+w", "cmd+z", "cmd+x"]

    public static let defaultSensitiveApps = [
        "com.apple.systempreferences", "com.apple.Settings", "com.apple.Terminal", "com.googlecode.iterm2",
        "dev.warp.Warp-Stable", "com.mitchellh.ghostty", "com.apple.ScriptEditor2", "com.apple.mail",
        "com.apple.MobileSMS", "com.apple.Passwords",
    ]

    public static let defaultBlockedApps = [
        "com.apple.keychainaccess", "com.1password.1password", "com.agilebits.onepassword7",
        "com.bitwarden.desktop", "com.lastpass.LastPass",
    ]

    /// Chat apps where Return sends the message.
    static let chatApps: Set<String> = [
        "net.whatsapp.WhatsApp", "desktop.WhatsApp", "ru.keepcoder.Telegram", "org.telegram.desktop",
        "com.tinyspeck.slackmacgap", "com.hnc.Discord", "org.whispersystems.signal-desktop",
        "com.microsoft.teams2", "com.microsoft.teams", "com.facebook.archon.developerID", "com.apple.MobileSMS",
    ]

    static let terminalApps: Set<String> = [
        "com.apple.Terminal", "com.googlecode.iterm2", "dev.warp.Warp-Stable", "com.mitchellh.ghostty",
        "net.kovidgoyal.kitty", "io.alacritty",
    ]

    /// The system's own password, Touch ID, privacy-permission and
    /// "open this app?" windows. Only the user answers them, whatever the
    /// settings say.
    public static let systemGuardApps: Set<String> = [
        "com.apple.SecurityAgent", "com.apple.UserNotificationCenter", "com.apple.coreautha",
        "com.apple.LocalAuthentication.UIAgent", "com.apple.CoreServicesUIAgent", "com.apple.tccd",
    ]

    /// AI agent apps: their windows can hold permission prompts for other
    /// agents, so input there always asks first.
    public static let agentApps: Set<String> = [
        "com.anthropic.claudefordesktop", "com.openai.chat", "com.openai.codex",
    ]

    public func isSensitive(_ ctx: RiskContext) -> Bool {
        guard let id = ctx.frontmostBundleID else { return false }
        return sensitiveApps.contains(id) || Self.agentApps.contains(id)
    }

    public func isBlocked(_ ctx: RiskContext) -> Bool {
        guard let id = ctx.frontmostBundleID else { return false }
        return blockedApps.contains(id) || Self.systemGuardApps.contains(id)
    }

    /// Classifies one action. Pure and deterministic, so it is unit-tested.
    public func assess(_ action: ComputerAction, context: RiskContext) -> RiskAssessment {
        var r = RiskAssessment()
        guard action.isInput else { return r }
        let appName = context.frontmostAppName ?? context.frontmostBundleID ?? say("האפליקציה", "the app")

        if let id = context.frontmostBundleID, Self.systemGuardApps.contains(id) {
            r.blocked = true
            r.raise(.dangerous, say("חלון סיסמה או הרשאה של המערכת – רק אתה עונה עליו", "A system password or permission window: only you answer it"))
            return r
        }
        if isBlocked(context) {
            r.blocked = true
            r.raise(.dangerous, say("\(appName) חסומה לפעולות של העוזר", "\(appName) is blocked for Kite"))
            return r
        }
        if isSensitive(context), !Self.isHarmlessInFinder(action, context: context) {
            r.raise(.sensitive, say("\(appName) מוגדרת כאפליקציה רגישה", "\(appName) is set as a sensitive app"))
        }

        switch action {
        case .click(_, _, _, _):
            if let label = context.targetLabel, let reason = Self.commitReason(label) {
                r.raise(.sensitive, reason)
            }
        case .key(let combo, _, _), .holdKey(let combo, _, _):
            if let reason = Self.dangerousShortcuts[Self.signature(combo)] {
                r.raise(.dangerous, reason)
            } else if let reason = Self.sensitiveShortcuts[Self.signature(combo)],
                      !(everydayWithoutAsking && Self.everydayShortcuts.contains(Self.signature(combo))) {
                r.raise(.sensitive, reason)
            }
            let isReturn = combo.canonicalName == "return"
            if combo.modifiers.isEmpty, isReturn,
               let id = context.frontmostBundleID, Self.terminalApps.contains(id) {
                r.raise(.dangerous, say("Enter במסוף מריץ פקודה", "Enter in Terminal runs a command"))
            }
            if isReturn, !combo.modifiers.contains(.shift),
               let id = context.frontmostBundleID, Self.chatApps.contains(id) {
                r.raise(.sensitive, say("Enter ב־\(appName) שולח את ההודעה", "Enter in \(appName) sends the message"))
            }
        case .type(let text):
            for (pattern, reason) in Self.dangerousTextPatterns where text.range(of: pattern, options: [.regularExpression, .caseInsensitive]) != nil {
                r.raise(.dangerous, reason)
            }
            if text.range(of: #"\b(?:\d[ -]?){13,19}\b"#, options: .regularExpression) != nil {
                r.raise(.dangerous, say("הטקסט נראה כמו מספר כרטיס אשראי", "The text looks like a credit card number"))
            }
            // Every line break is typed as Return ("\r\n" is one character in Swift).
            let hasReturn = text.contains(where: \.isNewline)
            if hasReturn, let id = context.frontmostBundleID, Self.terminalApps.contains(id) {
                r.raise(.dangerous, say("הקלדה עם Enter במסוף מריצה פקודה", "Typing with Enter in Terminal runs a command"))
            }
            if hasReturn, !context.pasting, let id = context.frontmostBundleID, Self.chatApps.contains(id) {
                r.raise(.sensitive, say("הקלדה עם Enter ב־\(appName) שולחת את ההודעה", "Typing with Enter in \(appName) sends the message"))
            }
        default:
            break
        }
        return r
    }

    static let browsers: Set<String> = [
        "com.apple.Safari", "com.google.Chrome", "org.mozilla.firefox", "com.microsoft.edgemac",
        "company.thebrowser.Browser", "com.brave.Browser", "com.operasoftware.Opera", "com.vivaldi.Vivaldi",
    ]

    /// Quitting through quit_app: apps ask to save unsaved work themselves,
    /// so only browsers (open tabs and half-filled forms), terminals (running
    /// commands) and the user's sensitive apps ask first. Finder only closes windows.
    public func quitNeedsConfirmation(_ ctx: RiskContext) -> Bool {
        if mode == .open { return false }
        guard let id = ctx.frontmostBundleID else { return true }
        if mode == .everyAction { return true }
        if id == "com.apple.finder" { return false }
        if mode == .autonomous { return Self.terminalApps.contains(id) }
        return Self.browsers.contains(id) || Self.terminalApps.contains(id) || sensitiveApps.contains(id)
    }

    public func quitReason(_ ctx: RiskContext) -> String {
        let id = ctx.frontmostBundleID ?? ""
        if Self.browsers.contains(id) { return say("סגירת הדפדפן סוגרת את כל הלשוניות", "Quitting the browser closes all its tabs") }
        if Self.terminalApps.contains(id) { return say("סגירת המסוף עוצרת פקודות שרצות", "Quitting Terminal stops running commands") }
        return say("\(ctx.frontmostAppName ?? "האפליקציה") מוגדרת כאפליקציה רגישה", "\(ctx.frontmostAppName ?? "The app") is set as a sensitive app")
    }

    /// A button or link whose name commits something the user cannot take
    /// back: paying, ordering, sending, deleting, discarding. Short names only,
    /// so a paragraph or a page title that mentions "pay" does not count.
    public static func commitReason(_ label: String) -> String? {
        let l = label.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        guard !l.isEmpty, l.count <= 40 else { return nil }
        let shown = label.trimmingCharacters(in: .whitespacesAndNewlines)
        // Menu items that end the session: their own question answers itself after a minute.
        if l.range(of: #"^((shut down|restart|power off)( now)?(…|\.\.\.)?|log out .*(…|\.\.\.)|(כיבוי|כבה את המחשב|הפעל(ה)? מחדש)(…|\.\.\.)?|(התנתק|יציאה מ|נתק את).*(…|\.\.\.))$"#, options: .regularExpression) != nil {
            return say("הלחיצה על \"\(shown)\" סוגרת את כל מה שפתוח", "Clicking “\(shown)” closes everything that is open")
        }
        for (pattern, what) in commitPatterns where l.range(of: pattern, options: .regularExpression) != nil {
            return say("הלחיצה על \"\(shown)\" \(what)", "Clicking “\(shown)” \(what)")
        }
        return nil
    }

    static var commitPatterns: [(String, String)] {
        [
            (#"(^|\s)(pay|buy|purchase|checkout|check out|place (your )?order|complete (the )?(order|purchase|booking)|book now|reserve|confirm (and pay|booking|order|purchase|payment)|subscribe|donate)(\s|$|!|\.)"#, say("משלמת או מזמינה", "pays or orders")),
            (#"(^|\s|ל|ו)(שלם|לתשלום|מעבר לתשלום|בצע תשלום|קנה|קנה עכשיו|רכישה|רכוש|הזמן|הזמן עכשיו|להזמנה|אישור הזמנה|אישור תשלום|הירשם למנוי|תרום)(\s|$|!|\.)"#, say("משלמת או מזמינה", "pays or orders")),
            (#"(^|\s)(send|reply all|post|publish|tweet|share now|submit)(\s|$|!|\.)"#, say("שולחת או מפרסמת", "sends or publishes")),
            (#"(^|\s|ו)(שלח|שליחה|לשלוח|פרסם|לפרסם|שתף עכשיו|הגש|הגשה)(\s|$|!|\.)"#, say("שולחת או מפרסמת", "sends or publishes")),
            (#"(^|\s)(delete|remove|erase|discard|don.?t save|empty (the )?(trash|bin)|move to (the )?(trash|bin)|unsubscribe|cancel (my )?(subscription|order|booking)|transfer)(\s|$|!|\.)"#, say("מוחקת או משנה משהו שלא חוזר", "deletes or changes something for good")),
            (#"(^|\s|ו)(מחק|מחיקה|למחוק|הסר|הסרה|אל תשמור|רוקן|העבר(ה)? (לפח|לסל)|בטל מנוי|ביטול מנוי|ביטול הזמנה|העבר כסף)(\s|$|!|\.)"#, say("מוחקת או משנה משהו שלא חוזר", "deletes or changes something for good")),
        ]
    }

    /// Does an approval ("Send the email to Dana") cover this button? A button
    /// that pays, sends or deletes needs an approval that speaks of that.
    static func approval(_ summary: String, covers label: String) -> Bool {
        let l = label.lowercased(), s = summary.lowercased()
        guard let i = commitPatterns.firstIndex(where: { l.range(of: $0.0, options: .regularExpression) != nil }) else { return true }
        let words = [
            #"pay|buy|purchas|order|check ?out|book|reserv|subscri|donat|תשל|לשל|שלם|לקנ|קני|קנ[הו]|תקנ|רכיש|לרכוש|הזמ|להזמ|תזמ|מנוי|תרומה|לתרום|₪|\$|€"#,
            #"send|sent|post|publish|tweet|shar|submit|repl|forward|e-?mail|messag|שלח|שליח|לשלוח|פרס|הגש|להגיש|שתף|לשתף|תגוב|להגיב|מייל|הודע"#,
            #"delet|remov|eras|discard|trash|\bbin\b|empty|unsubscri|cancel|transfer|without saving|don.?t save|מחק|מחיק|למחוק|הסר|להסיר|פח|לסל|רוקן|לרוקן|בטל|ביטול|לבטל|העבר|להעביר|בלי לשמור|אל תשמור"#,
        ][i / 2]
        return s.range(of: words, options: .regularExpression) != nil
    }

    /// Finder is in front whenever no other app is (the desktop, the Dock),
    /// so a plain click, scroll or typed name there is everyday navigation.
    /// Moving files (drags) and shortcuts still ask; deleting is caught as
    /// dangerous by its shortcut anywhere.
    static func isHarmlessInFinder(_ action: ComputerAction, context: RiskContext) -> Bool {
        guard context.frontmostBundleID == "com.apple.finder" else { return false }
        switch action {
        case .click(_, _, _, let mods): return mods.isEmpty
        case .scroll, .mouseMove: return true
        // A name or a path, with at most one Enter at the end (Go to Folder,
        // a new folder's name): everyday navigation.
        case .type(let text):
            var body = text
            if body.last?.isNewline == true { body.removeLast() }
            return !body.contains(where: \.isNewline)
        // Navigation and new folders (⇧⌘D, ⇧⌘N, ⌘↓); moving files (⌥⌘V) still
        // asks, and deleting is dangerous by its own shortcut.
        case .key(let combo, _, _): return signature(combo) != "alt+cmd+v"
        default: return false
        }
    }

    /// Whether the app must ask the user before running the action.
    public func needsConfirmation(_ action: ComputerAction, assessment: RiskAssessment) -> Bool {
        guard action.isInput else { return false }
        switch mode {
        case .everyAction: return true
        case .riskyOnly: return assessment.level >= .sensitive
        case .autonomous: return assessment.level >= .dangerous
        case .open: return false
        }
    }

    static func signature(_ c: KeyCombo) -> String {
        var parts: [String] = []
        if c.modifiers.contains(.control) { parts.append("ctrl") }
        if c.modifiers.contains(.option) { parts.append("alt") }
        if c.modifiers.contains(.shift) { parts.append("shift") }
        if c.modifiers.contains(.command) { parts.append("cmd") }
        parts.append(c.canonicalName ?? "")
        return parts.joined(separator: "+")
    }

    static var dangerousShortcuts: [String: String] {
        [
            "cmd+q": say("⌘Q סוגר את האפליקציה (עבודה לא שמורה עלולה ללכת לאיבוד)", "⌘Q quits the app (unsaved work may be lost)"),
            "alt+cmd+q": say("יציאה מהאפליקציה", "Quits the app"),
            "cmd+backspace": say("⌘⌫ מעביר פריטים לפח", "⌘⌫ moves items to the Trash"),
            "alt+cmd+backspace": say("מחיקה מיידית של פריטים", "Deletes items at once"),
            "shift+cmd+backspace": say("ריקון הפח", "Empties the Trash"),
            "alt+shift+cmd+backspace": say("ריקון הפח ללא אישור", "Empties the Trash without asking"),
            "shift+cmd+q": say("התנתקות מהמשתמש", "Logs out"),
            "alt+shift+cmd+q": say("התנתקות מיידית מהמשתמש", "Logs out at once"),
            "ctrl+cmd+q": say("נעילת המסך", "Locks the screen"),
            "alt+cmd+escape": say("חלון כפיית יציאה", "Force Quit window"),
            "ctrl+alt+cmd+eject": say("כיבוי המחשב", "Shuts down the Mac"),
        ]
    }

    /// Saving or closing that the user asked for in so many words ("תשמור",
    /// "תסגור את הלשונית") needs no second yes. Only when that shortcut is the
    /// one reason to ask: a sensitive app, a dangerous step or anything else
    /// still asks.
    public static func explicitlyRequested(_ action: ComputerAction, assessment: RiskAssessment, words: String) -> Bool {
        guard assessment.level == .sensitive, !assessment.blocked, assessment.reasons.count == 1,
              case .key(let combo, _, _) = action else { return false }
        let sig = signature(combo)
        guard let reason = sensitiveShortcuts[sig], assessment.reasons[0] == reason else { return false }
        let w = words.lowercased()
        // "Do not save" is not a request to save.
        let refused = ["אל תשמ", "לא לשמור", "בלי לשמור", "אל תסג", "לא לסגור", "בלי לסגור", "n't save", "n’t save", "not save", "without saving", "n't close", "n’t close", "not close", "without closing"]
        if refused.contains(where: w.contains) { return false }
        func says(_ stems: [String]) -> Bool { stems.contains { w.contains($0) } }
        switch sig {
        case "cmd+s", "shift+cmd+s": return says(["תשמור", "תשמרי", "שמור", "לשמור", "שמירה", "save"])
        case "cmd+w": return says(["תסגור", "תסגרי", "סגור", "לסגור", "סגירה", "close"])
        default: return false
        }
    }

    static var sensitiveShortcuts: [String: String] {
        [
            "cmd+w": say("⌘W סוגר חלון או לשונית", "⌘W closes a window or tab"),
            "shift+cmd+w": say("סגירת חלון", "Closes a window"),
            "alt+cmd+w": say("סגירת כל החלונות", "Closes all windows"),
            "cmd+s": say("שמירת קובץ", "Saves a file"),
            "shift+cmd+s": say("שמירה בשם", "Save as"),
            "cmd+p": say("הדפסה", "Prints"),
            "cmd+return": say("שליחה (בהרבה אפליקציות)", "Sends (in many apps)"),
            "cmd+x": say("גזירה (מוחקת את הבחירה)", "Cuts (removes the selection)"),
            "cmd+z": say("ביטול פעולה", "Undoes an action"),
        ]
    }

    static var dangerousTextPatterns: [(String, String)] {
        [
            (#"\bsudo\b"#, say("פקודה עם הרשאות מנהל (sudo)", "A command with administrator rights (sudo)")),
            (#"\brm\s+-[a-z]*[rf]"#, say("מחיקת קבצים במסוף (rm)", "Deletes files in Terminal (rm)")),
            (#"\bmkfs\b|\bdiskutil\s+(erase|zero|partition)"#, say("מחיקת דיסק", "Erases a disk")),
            (#"(curl|wget)[^|\n]*\|\s*(sudo\s+)?(ba|z)?sh"#, say("הרצת סקריפט מהרשת", "Runs a script from the web")),
            (#"\bchmod\s+-R\b|\bchown\s+-R\b"#, say("שינוי הרשאות רקורסיבי", "Changes permissions of a whole folder")),
            (#"\bgit\s+push\s+.*--force|\bgit\s+push\s+-f\b"#, say("דחיפה בכוח ל-git", "Force-pushes to git")),
            (#"\bdrop\s+(table|database)\b"#, say("מחיקת טבלה או מסד נתונים", "Deletes a table or a database")),
            (#"\b(brew|npm|pip3?|gem)\s+(install|uninstall)\b"#, say("התקנה או הסרה של תוכנה", "Installs or removes software")),
            (#"\bkillall\b|\bshutdown\b|\breboot\b"#, say("עצירת תהליכים או כיבוי", "Stops processes or shuts down")),
        ]
    }
}
