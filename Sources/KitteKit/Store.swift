import Foundation

public struct TranscriptEntry: Sendable, Codable, Equatable, Identifiable {
    public enum Kind: String, Sendable, Codable { case user, assistant, thinking, action, notice, error }
    public var id: UUID
    public var kind: Kind
    public var text: String
    public var symbol: String?
    public var success: Bool?
    public var risk: Int?
    public var date: Date
    /// Tool-use id for actions, so the result can update the row.
    public var ref: String?

    public init(id: UUID = UUID(), kind: Kind, text: String, symbol: String? = nil, success: Bool? = nil, risk: Int? = nil, date: Date = Date(), ref: String? = nil) {
        self.id = id
        self.kind = kind
        self.text = text
        self.symbol = symbol
        self.success = success
        self.risk = risk
        self.date = date
        self.ref = ref
    }
}

public struct TaskRecord: Sendable, Codable, Equatable, Identifiable {
    public enum Status: String, Sendable, Codable { case running, completed, stopped, failed }
    public var id: UUID
    public var title: String
    public var created: Date
    public var status: Status
    public var transcript: [TranscriptEntry]
    public var plan: [PlanStep]
    public var inputTokens: Int
    public var outputTokens: Int

    public init(id: UUID = UUID(), title: String, created: Date = Date(), status: Status = .running, transcript: [TranscriptEntry] = [], plan: [PlanStep] = [], inputTokens: Int = 0, outputTokens: Int = 0) {
        self.id = id
        self.title = title
        self.created = created
        self.status = status
        self.transcript = transcript
        self.plan = plan
        self.inputTokens = inputTokens
        self.outputTokens = outputTokens
    }
}

public struct ContextNote: Sendable, Codable, Equatable, Identifiable {
    public var id: UUID
    public var text: String
    public var enabled: Bool

    public init(id: UUID = UUID(), text: String, enabled: Bool = true) {
        self.id = id
        self.text = text
        self.enabled = enabled
    }
}

/// How replies are drawn on the screen.
public enum AnswerStyle: String, Sendable, Codable, CaseIterable, Identifiable {
    /// White text on a black card.
    case dark
    /// Black text on a white card.
    case light
    /// Text only, no card, with a shadow so it reads on any background.
    case bare

    public var id: String { rawValue }
    public var title: String {
        switch self {
        case .dark: return say("שחור", "Black")
        case .light: return say("לבן", "White")
        case .bare: return say("בלי רקע", "No background")
        }
    }
}

/// Everything the user can change in Settings. Stored as JSON.
public struct AppSettings: Sendable, Codable, Equatable {
    public var provider: ProviderConfig
    public var policy: SafetyPolicy
    public var maxSteps: Int
    public var maxLongEdge: Int
    public var jpegQuality: Double
    /// Seconds an action is shown on screen before it runs.
    public var previewDelay: Double
    public var pauseOnUserInput: Bool
    /// Physical Escape key stops the agent.
    public var escapeStops: Bool
    /// Show actions without performing them.
    public var dryRun: Bool
    /// The language of Kitte's windows and messages.
    public var language: AppLanguage
    public var voiceLocale: String
    public var contextNotes: [ContextNote]
    public var panelOpacity: Double
    /// Short sounds when Kitte opens, closes, finishes or fails.
    public var soundsEnabled: Bool
    /// Kitte's own windows show up in screenshots, recordings and screen sharing. The model's screenshots exclude them either way.
    public var showInScreenCapture: Bool
    /// After a click, scroll or drag, put the mouse back where the user left it.
    public var returnCursor: Bool
    /// Draw Kitte's own cursor, which glides to each target before acting.
    public var showAgentCursor: Bool
    /// Hands-free conversation: keep listening after each utterance and reply.
    public var handsFree: Bool
    /// Open the full panel at launch (the top bubble is always there).
    public var showPanelOnLaunch: Bool
    /// Show replies on the screen next to the result.
    public var resultCallouts: Bool
    /// Look of replies drawn on the screen.
    public var answerStyle: AnswerStyle
    /// Start working on a spoken request before the sentence is over, and
    /// pass on what is said next as it comes.
    public var actWhileSpeaking: Bool
    /// The microphone stays open; speech counts only when it is meant for Kitte.
    public var alwaysListen: Bool
    /// Bubble colours the user asked for (#RRGGBB, or "none" for no background).
    public var cardBackground: String?
    public var cardText: String?
    /// Keep a live view of the screen and attach the newest frame to every
    /// message, so the model never waits for a screenshot.
    public var liveScreen: Bool
    /// Pick the model and thinking by the request: a fast model for short
    /// single steps, the strongest with more thinking for big tasks.
    public var smartModel: Bool
    /// The message under the notch: "glass" (Liquid Glass) or "black".
    public var notchLook: String
    /// The first-time setup was seen. Settings saved before it existed count as done.
    public var setupDone = false
    /// Turns listening on and off, from any app.
    public var listenShortcut = ShortcutAction.listen.original

    /// What a new person starts with: Claude Code on their own account, in
    /// the language of their Mac.
    public static var firstRun: AppSettings {
        AppSettings(language: .ofThisMac, voiceLocale: AppLanguage.ofThisMac.voiceLocale, notchLook: "black")
    }

    public init(
        provider: ProviderConfig = .claudeCodeDefault,
        policy: SafetyPolicy = SafetyPolicy(),
        maxSteps: Int = 300,
        maxLongEdge: Int = 1920,
        jpegQuality: Double = 0.8,
        previewDelay: Double = 0.35,
        pauseOnUserInput: Bool = true,
        escapeStops: Bool = true,
        dryRun: Bool = false,
        language: AppLanguage = .hebrew,
        voiceLocale: String = "he-IL",
        contextNotes: [ContextNote] = [],
        panelOpacity: Double = 1.0,
        soundsEnabled: Bool = true,
        showInScreenCapture: Bool = true,
        returnCursor: Bool = true,
        showAgentCursor: Bool = true,
        handsFree: Bool = false,
        showPanelOnLaunch: Bool = false,
        resultCallouts: Bool = true,
        answerStyle: AnswerStyle = .dark,
        actWhileSpeaking: Bool = true,
        alwaysListen: Bool = true,
        liveScreen: Bool = true,
        smartModel: Bool = true,
        notchLook: String = "glass"
    ) {
        self.provider = provider
        self.policy = policy
        self.maxSteps = maxSteps
        self.maxLongEdge = maxLongEdge
        self.jpegQuality = jpegQuality
        self.previewDelay = previewDelay
        self.pauseOnUserInput = pauseOnUserInput
        self.escapeStops = escapeStops
        self.dryRun = dryRun
        self.language = language
        self.voiceLocale = voiceLocale
        self.contextNotes = contextNotes
        self.panelOpacity = panelOpacity
        self.soundsEnabled = soundsEnabled
        self.showInScreenCapture = showInScreenCapture
        self.returnCursor = returnCursor
        self.showAgentCursor = showAgentCursor
        self.handsFree = handsFree
        self.showPanelOnLaunch = showPanelOnLaunch
        self.resultCallouts = resultCallouts
        self.answerStyle = answerStyle
        self.actWhileSpeaking = actWhileSpeaking
        self.alwaysListen = alwaysListen
        self.liveScreen = liveScreen
        self.smartModel = smartModel
        self.notchLook = notchLook
    }

    /// Decodes leniently: fields added in later versions fall back to defaults.
    public init(from decoder: Decoder) throws {
        let d = AppSettings()
        let c = try decoder.container(keyedBy: CodingKeys.self)
        provider = (try? c.decode(ProviderConfig.self, forKey: .provider)) ?? d.provider
        policy = (try? c.decode(SafetyPolicy.self, forKey: .policy)) ?? d.policy
        maxSteps = (try? c.decode(Int.self, forKey: .maxSteps)) ?? d.maxSteps
        maxLongEdge = (try? c.decode(Int.self, forKey: .maxLongEdge)) ?? d.maxLongEdge
        jpegQuality = (try? c.decode(Double.self, forKey: .jpegQuality)) ?? d.jpegQuality
        previewDelay = (try? c.decode(Double.self, forKey: .previewDelay)) ?? d.previewDelay
        pauseOnUserInput = (try? c.decode(Bool.self, forKey: .pauseOnUserInput)) ?? d.pauseOnUserInput
        escapeStops = (try? c.decode(Bool.self, forKey: .escapeStops)) ?? d.escapeStops
        dryRun = (try? c.decode(Bool.self, forKey: .dryRun)) ?? d.dryRun
        language = (try? c.decode(AppLanguage.self, forKey: .language)) ?? d.language
        voiceLocale = (try? c.decode(String.self, forKey: .voiceLocale)) ?? d.voiceLocale
        contextNotes = (try? c.decode([ContextNote].self, forKey: .contextNotes)) ?? d.contextNotes
        panelOpacity = (try? c.decode(Double.self, forKey: .panelOpacity)) ?? d.panelOpacity
        soundsEnabled = (try? c.decode(Bool.self, forKey: .soundsEnabled)) ?? d.soundsEnabled
        showInScreenCapture = (try? c.decode(Bool.self, forKey: .showInScreenCapture)) ?? d.showInScreenCapture
        returnCursor = (try? c.decode(Bool.self, forKey: .returnCursor)) ?? d.returnCursor
        showAgentCursor = (try? c.decode(Bool.self, forKey: .showAgentCursor)) ?? d.showAgentCursor
        handsFree = (try? c.decode(Bool.self, forKey: .handsFree)) ?? d.handsFree
        showPanelOnLaunch = (try? c.decode(Bool.self, forKey: .showPanelOnLaunch)) ?? d.showPanelOnLaunch
        resultCallouts = (try? c.decode(Bool.self, forKey: .resultCallouts)) ?? d.resultCallouts
        answerStyle = (try? c.decode(AnswerStyle.self, forKey: .answerStyle)) ?? d.answerStyle
        actWhileSpeaking = (try? c.decode(Bool.self, forKey: .actWhileSpeaking)) ?? d.actWhileSpeaking
        alwaysListen = (try? c.decode(Bool.self, forKey: .alwaysListen)) ?? d.alwaysListen
        cardBackground = try? c.decode(String.self, forKey: .cardBackground)
        cardText = try? c.decode(String.self, forKey: .cardText)
        liveScreen = (try? c.decode(Bool.self, forKey: .liveScreen)) ?? d.liveScreen
        smartModel = (try? c.decode(Bool.self, forKey: .smartModel)) ?? d.smartModel
        notchLook = (try? c.decode(String.self, forKey: .notchLook)) ?? d.notchLook
        setupDone = (try? c.decode(Bool.self, forKey: .setupDone)) ?? true
        if let saved = try? c.decode(KeyShortcut.self, forKey: .listenShortcut), saved.problem() == nil { listenShortcut = saved }
    }

    public var imageLimits: ImageLimits {
        var l = ImageLimits.standard
        l.maxLongEdge = max(640, min(maxLongEdge, 2576))
        return l
    }
}

/// JSON files in Application Support.
public struct JSONFileStore: Sendable {
    public let directory: URL

    public init(directory: URL) {
        self.directory = directory
    }

    /// Kitte itself, not a test or `swift run`.
    static let isApp = Bundle.main.bundleIdentifier?.hasPrefix("app.kitenotch.kite") == true

    public static func applicationSupport(appName: String = "Kite") -> JSONFileStore {
        // Checks use a folder of their own.
        #if KITTE_TEST_HOOKS
        let movable = true
        #else
        let movable = !isApp
        #endif
        if movable, let path = ProcessInfo.processInfo.environment["KITTE_DATA"], !path.isEmpty {
            return JSONFileStore(directory: URL(fileURLWithPath: path, isDirectory: true))
        }
        let base = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask).first
            ?? URL(fileURLWithPath: NSHomeDirectory()).appendingPathComponent("Library/Application Support")
        return JSONFileStore(directory: base.appendingPathComponent(appName, isDirectory: true))
    }

    public func load<T: Decodable>(_ type: T.Type, from name: String) -> T? {
        let url = directory.appendingPathComponent(name)
        guard let data = try? Data(contentsOf: url) else { return nil }
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .iso8601
        do { return try decoder.decode(type, from: data) } catch {
            // The app starts empty now and will save over this file: keep
            // what was in it (what Kitte learned) next to it first.
            keepDamaged(url)
            return nil
        }
    }

    private func keepDamaged(_ url: URL) {
        let stamp = Int(Date().timeIntervalSince1970)
        let copy = url.appendingPathExtension("damaged-\(stamp)")
        try? FileManager.default.copyItem(at: url, to: copy)
    }

    /// Copies kept of files that could not be read.
    public func damagedFiles() -> [String] {
        ((try? FileManager.default.contentsOfDirectory(atPath: directory.path)) ?? []).filter { $0.contains(".damaged-") }.sorted()
    }

    public func save<T: Encodable>(_ value: T, to name: String) throws {
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        let encoder = JSONEncoder()
        encoder.dateEncodingStrategy = .iso8601
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        try encoder.encode(value).write(to: directory.appendingPathComponent(name), options: .atomic)
    }
}
