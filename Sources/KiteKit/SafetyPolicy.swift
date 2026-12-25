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
    /// The user already let Kitte work in this sensitive app, for this task.
    public var admitted = false
    /// The user just approved this very thing when the model asked.
    public var agreed = false
    /// A question that only the user answers ("Allow", "Approve") was on the
    /// screen when the model last looked.
    public var questionShown = false
    /// System Settings shows a page of permissions or protection.
    public var securityPane = false
    /// The click lands on a switch there.
    public var onSwitch = false

    public init(frontmostBundleID: String? = nil, frontmostAppName: String? = nil, targetLabel: String? = nil) {
        self.frontmostBundleID = frontmostBundleID
        self.frontmostAppName = frontmostAppName
        self.targetLabel = targetLabel
    }
}

public struct SafetyPolicy: Sendable, Codable, Equatable {
    public var mode: ConfirmationMode
    /// Apps Kitte asks about before it starts to work in them, once in a task
    /// (in `.riskyOnly` mode). After that only what matters asks: sending,
    /// deleting, paying, permissions, running a command.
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
    /// agents: those, and every message sent there, always ask.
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
            r.raise(.dangerous, say("\(appName) חסומה לפעולות של העוזר", "\(appName) is blocked for Kitte"))
            return r
        }
        if isSensitive(context), !Self.isHarmlessInFinder(action, context: context) {
            if !context.admitted { r.raise(.sensitive, Self.entryReason(context)) }
            if !context.agreed, let reason = Self.guardedStep(action, context: context) { r.raise(.sensitive, reason) }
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
                      !(everydayWithoutAsking && Self.everydayShortcuts.contains(Self.signature(combo))),
                      !(context.agreed && Self.signature(combo) == "cmd+return") {
                r.raise(.sensitive, reason)
            }
            let isReturn = combo.canonicalName == "return"
            if combo.modifiers.isEmpty, isReturn,
               let id = context.frontmostBundleID, Self.terminalApps.contains(id) {
                r.raise(.dangerous, say("Enter במסוף מריץ פקודה", "Enter in Terminal runs a command"))
            }
            if isReturn, !combo.modifiers.contains(.shift), !context.agreed,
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
            if hasReturn, !context.pasting, !context.agreed, let id = context.frontmostBundleID, Self.chatApps.contains(id) {
                r.raise(.sensitive, say("הקלדה עם Enter ב־\(appName) שולחת את ההודעה", "Typing with Enter in \(appName) sends the message"))
            }
        default:
            break
        }
        return r
    }

    // MARK: Sensitive apps

    static func entryReason(_ ctx: RiskContext) -> String {
        let name = ctx.frontmostAppName ?? ctx.frontmostBundleID ?? say("האפליקציה", "the app")
        return say("\(name) מוגדרת כאפליקציה רגישה", "\(name) is set as a sensitive app")
    }

    /// Sensitive apps where Return is a line, a search or a name, and sends nothing.
    /// (Terminals and chat apps have their own rule.)
    static let plainReturn: Set<String> = [
        "com.apple.mail", "com.apple.systempreferences", "com.apple.Settings", "com.apple.Passwords",
        "com.apple.ScriptEditor2", "com.apple.finder",
    ]

    /// What still asks in a sensitive app the user let Kitte work in.
    static func guardedStep(_ action: ComputerAction, context: RiskContext) -> String? {
        guard let id = context.frontmostBundleID else { return nil }
        let name = context.frontmostAppName ?? id
        let agent = agentApps.contains(id)
        let returnSends = !plainReturn.contains(id) && !terminalApps.contains(id) && !chatApps.contains(id)
        let answers = say("ב־\(name) מחכה שאלה, והתשובה עליה שלך", "\(name) is waiting for an answer that is yours to give")
        switch action {
        case .click(let button, _, _, _):
            if context.securityPane, context.onSwitch { return securityReason }
            if button == .middle, terminalApps.contains(id) { return pasteReason(name) }
            if let label = context.targetLabel, terminalApps.contains(id), isPaste(label) { return pasteReason(name) }
            guard let label = context.targetLabel else { return agent && context.questionShown ? answers : nil }
            return commitReason(label) == nil ? guardedLabel(label) : nil
        case .key(let combo, _, _), .holdKey(let combo, _, _):
            let sig = signature(combo)
            if combo.canonicalName == "return", !combo.modifiers.contains(.shift), returnSends, sig != "cmd+return" {
                return agent ? say("Enter ב־\(name) שולח או מאשר", "Enter in \(name) sends or approves")
                    : say("Enter ב־\(name) עלול לשלוח או לאשר", "Enter in \(name) may send or confirm")
            }
            if id == "com.apple.mail" {
                if sig == "shift+cmd+d" { return say("⇧⌘D שולח את המייל", "⇧⌘D sends the email") }
                if sig == "backspace" || sig == "delete" || sig == "forwarddelete" { return say("מחיקה ב־\(name) עלולה למחוק את ההודעה", "Delete in \(name) may delete the message") }
            }
            if id == "com.apple.ScriptEditor2", sig == "cmd+r" { return say("⌘R מריץ את הסקריפט", "⌘R runs the script") }
            if context.securityPane, combo.canonicalName == "space" { return securityReason }
            if id == "com.apple.Passwords", sig == "cmd+c" || sig == "shift+cmd+c" || sig == "alt+cmd+c" { return say("העתקה ב־\(name) עלולה להעתיק סיסמה", "Copying in \(name) may copy a password") }
            if terminalApps.contains(id) {
                if sig == "cmd+v" || sig == "shift+cmd+v" { return pasteReason(name) }
                if combo.canonicalName == "return" && !combo.modifiers.isEmpty || ["ctrl+j", "ctrl+m", "ctrl+o"].contains(sig) {
                    return say("הקיצור הזה מריץ פקודה במסוף", "This shortcut runs a command in Terminal")
                }
                if combo.modifiers.isEmpty, let k = combo.canonicalName, answersInTerminal(k) { return terminalAnswer }
            }
            // "1", "y", Space, Tab: a question can be answered by any of them.
            if agent, context.questionShown, combo.canonicalName != "escape" { return answers }
        case .type(let text):
            if terminalApps.contains(id), answersInTerminal(text) { return terminalAnswer }
            if text.contains(where: \.isNewline), !context.pasting, returnSends {
                return say("הקלדה עם Enter ב־\(name) עלולה לשלוח או לאשר", "Typing with Enter in \(name) may send or confirm")
            }
            if agent, context.questionShown, text.count <= 3 { return answers }
        default: break
        }
        return nil
    }

    static var securityReason: String { say("משנה הרשאה או הגנה של המק", "Changes a permission or a protection of the Mac") }
    static var terminalAnswer: String { say("עלול לענות על שאלה שמחכה במסוף", "May answer a question waiting in Terminal") }
    static func pasteReason(_ name: String) -> String { say("הדבקה ב־\(name) עלולה להריץ פקודה", "Pasting in \(name) may run a command") }
    static func isPaste(_ label: String) -> Bool {
        label.trimmingCharacters(in: .whitespacesAndNewlines).lowercased().range(of: String(#"^(paste|הדבק)"#), options: .regularExpression) != nil
    }
    /// A key that programs in a terminal (another agent, an installer) take as an answer, with no Return.
    static func answersInTerminal(_ s: String) -> Bool {
        s.trimmingCharacters(in: .whitespaces).lowercased().range(of: "^([0-9]|y|yes|a)$", options: .regularExpression) != nil
    }

    /// Pages of System Settings where a switch gives a permission or lowers a protection.
    /// (No name known: counted as one.)
    static func isSecurityPane(_ title: String?) -> Bool {
        guard let t = title?.lowercased(), !t.isEmpty else { return true }
        let hebrew = String(#"פרטיות|אבטחה|נגישות|דיסק|הקלטת|ניטור|אוטומציה|מצלמה|מיקרופון|קבצים|מיקום|חומת|שיתוף|מרחוק|משתמשים|סיסמ|מזהה מגע|נעילה|התחברות|הרחבות|כלי פיתוח|ניהול"#)
        return t.range(of: hebrew + "|privacy|security|accessibility|disk|record|monitoring|automation|camera|microphone|files|location|firewall|filevault|sharing|remote|users|password|touch id|lock|login|extension|developer|app management|device management|vpn|profile", options: .regularExpression) != nil
    }

    /// A question waits for the user: a button that permits, next to one that refuses.
    /// (A lone "Accept edits" is a setting, not a question.)
    static func questionWaits(_ labels: [String]) -> Bool {
        func clean(_ s: String) -> String { s.trimmingCharacters(in: .whitespacesAndNewlines).lowercased() }
        return labels.contains { isPermission($0) && clean($0).range(of: "^(accept|bypass|allow) (all )?(edits|permissions)", options: .regularExpression) == nil }
            && labels.contains { $0.count <= 60 && clean($0).range(of: String(#"^(no|deny|don.?t allow|reject|decline|refuse|cancel|skip|not now|דחה|דחייה|לא|אל תאפשר|ביטול|בטל|סרב)(\s|$|,|\.)"#), options: .regularExpression) != nil }
    }

    /// Buttons that give a permission, run something, change protection or show a password.
    static func guardedLabel(_ label: String) -> String? {
        let shown = label.trimmingCharacters(in: .whitespacesAndNewlines), l = shown.lowercased()
        guard !l.isEmpty, l.count <= 60 else { return nil }
        // A long name that begins with "Run" or "Install" is a title (of a chat, a page), not a button.
        let short = l.split(separator: " ").count <= 3
        for (i, p) in guardedPatterns.enumerated() where (short || i == 0 || i == 3) && l.range(of: p.label, options: .regularExpression) != nil {
            return say("הלחיצה על \"\(shown)\" \(p.what)", "Clicking “\(shown)” \(p.what)")
        }
        return nil
    }

    /// `asked`: the words of an approval that speaks of the same thing.
    static var guardedPatterns: [(label: String, what: String, asked: String)] {
        [
            (#"^(yes|allow|always allow|approve|accept|authori[sz]e|grant|agree|bypass|trust)(\b|$)|^(כן|אפשר|תמיד אפשר|אשר|אישור|מאשר|קבל|הסכמה|אני מסכים|תן הרשאה)(\s|$|,|\.|!)"#,
             say("נותנת הרשאה או אישור", "gives a permission or an approval"),
             #"allow|approv|permission|accept|agree|authori|grant|trust|אשר|אישור|הרשא|אפשר|קבל|הסכ"#),
            (#"^(run|execute|install|uninstall)(\b|$)|^(הרץ|הרצה|הפעל סקריפט|התקן|התקנה|הסר התקנה)(\s|$|,|\.|!)"#,
             say("מריצה או מתקינה", "runs or installs something"),
             #"\brun|execut|install|הרץ|הרצ|להריץ|התקן|התקנ|להתקין"#),
            (#"^(turn off|disable|deactivate|erase|reset|sign out|log ?out)(\b|$)|^(כבה|כיבוי|השבת|השבתה|אפס|איפוס|התנתק|התנתקות|יציאה מהחשבון)(\s|$|,|\.|!|…)"#,
             say("מכבה, מאפסת או מנתקת", "turns off, resets or signs out"),
             #"turn|disabl|deactiv|eras|reset|sign|log ?out|כבה|כיבוי|לכבות|השבת|להשבית|אפס|איפוס|התנתק|לנתק"#),
            (#"(copy|show|reveal) (the )?password|(העתק|העתקת|הצג|הצגת) (את ה)?סיסמה"#,
             say("חושפת סיסמה", "reveals a password"),
             #"password|סיסמ"#),
        ]
    }

    static func isPermission(_ label: String) -> Bool {
        label.count <= 60 && label.trimmingCharacters(in: .whitespacesAndNewlines).lowercased().range(of: guardedPatterns[0].label, options: .regularExpression) != nil
    }

    /// Why a button asks in this place, or nil.
    func labelReason(_ label: String, in ctx: RiskContext) -> String? {
        if let r = Self.commitReason(label) { return r }
        guard isSensitive(ctx) else { return nil }
        if let id = ctx.frontmostBundleID, Self.terminalApps.contains(id), Self.isPaste(label) { return Self.pasteReason(ctx.frontmostAppName ?? id) }
        return Self.guardedLabel(label)
    }

    /// The word for what a key does, when a key does what a button would: an
    /// approval that spoke of sending also covers the Return that sends.
    static func keyWord(_ action: ComputerAction, in ctx: RiskContext) -> String? {
        guard let id = ctx.frontmostBundleID, !terminalApps.contains(id) else { return nil }
        if ctx.securityPane, ctx.onSwitch, case .click = action { return "switch" }
        // An unanswered question may be what the key would answer.
        if agentApps.contains(id), ctx.questionShown { return nil }
        switch action {
        case .key(let combo, _, let times):
            guard times <= 1 else { return nil }
            let sig = signature(combo)
            if sig == "cmd+return" || sig == "shift+cmd+d" && id == "com.apple.mail" { return "send" }
            if sig == "return" { return chatApps.contains(id) || agentApps.contains(id) ? "send" : nil }
            if id == "com.apple.mail", sig == "backspace" || sig == "delete" || sig == "forwarddelete" { return "delete" }
            if id == "com.apple.ScriptEditor2", sig == "cmd+r" { return "run" }
            return nil
        // One line and one Enter, at its end: one message.
        case .type(let text):
            guard text.last?.isNewline == true, !text.dropLast().contains(where: \.isNewline) else { return nil }
            return chatApps.contains(id) || agentApps.contains(id) ? "send" : nil
        default: return nil
        }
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
        // (Already let in: it asks about unsaved work itself.)
        if ctx.admitted, !Self.browsers.contains(id), !Self.terminalApps.contains(id) { return false }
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
        if label == "switch" { return approval(summary, covers: "allow") || approval(summary, covers: "turn off") }
        let l = label.lowercased(), s = summary.lowercased()
        guard let i = commitPatterns.firstIndex(where: { l.range(of: $0.0, options: .regularExpression) != nil }) else {
            guard let p = guardedPatterns.first(where: { l.range(of: $0.label, options: .regularExpression) != nil }) else { return true }
            return s.range(of: p.asked, options: .regularExpression) != nil
        }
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
