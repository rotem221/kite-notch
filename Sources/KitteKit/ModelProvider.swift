import Foundation

/// A conversation with a model.
@MainActor
public protocol ModelSession: AnyObject {
    func send(_ input: TurnInput) async throws -> ModelTurn
    /// Number of image blocks currently in the history.
    var imageCount: Int { get }
    /// Goes on with the same conversation on another model and effort (the
    /// request turned out to be bigger than its first words).
    func use(model: String, effort: String)
    /// How many times it began a new conversation, which knows only what was
    /// said and its notes.
    var renewals: Int { get }
}

extension ModelSession {
    public var renewals: Int { 0 }
}

extension ModelSession {
    public func use(model: String, effort: String) {}
}

/// The brains Kitte works with: both on the person's own API key, through the
/// maker's own program on this Mac, and both with everything Kitte can do.
public enum ProviderKind: String, Sendable, Codable, CaseIterable, Identifiable {
    /// The locally installed Claude Code CLI (`claude -p`), with a key from Anthropic.
    case claudeCode
    /// The locally installed Codex, with a key from OpenAI.
    case codex

    public var id: String { rawValue }
}

public struct ProviderConfig: Sendable, Equatable, Codable {
    public var kind: ProviderKind
    /// "" for Codex: its own default.
    public var model: String
    /// low / medium / high / xhigh / max.
    public var effort: String
    /// Show summarized thinking in the panel.
    public var showThinking: Bool

    /// Answers one short question ("was that for me?") while the user speaks:
    /// a fifth of a second sooner than the quick brain, and as right.
    public var askingModel: String { kind == .codex || !Pace.quick ? quickModel : "claude-sonnet-5-6" }
    /// The model for short requests and side answers.
    public var quickModel: String { kind == .codex ? CodexServer.quickModel : "claude-sonnet-5-5" }

    public init(kind: ProviderKind = .claudeCode, model: String = "claude-opus-5-6", effort: String = "medium", showThinking: Bool = true) {
        self.kind = kind
        self.model = model
        self.effort = effort
        self.showThinking = showThinking
    }

    /// Settings saved by an older Kitte (with other fields) still load.
    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        let kind = try c.decode(ProviderKind.self, forKey: .kind)
        let d = ProviderConfig.defaults(for: kind)
        self.init(
            kind: kind,
            model: (try? c.decode(String.self, forKey: .model)) ?? d.model,
            effort: (try? c.decode(String.self, forKey: .effort)) ?? d.effort,
            showThinking: (try? c.decode(Bool.self, forKey: .showThinking)) ?? d.showThinking
        )
    }

    public static let claudeCodeDefault = ProviderConfig()
    public static let codexDefault = ProviderConfig(kind: .codex, model: "")
    public static func defaults(for kind: ProviderKind) -> ProviderConfig { kind == .codex ? codexDefault : claudeCodeDefault }
}

public enum ProviderError: Error, Equatable, LocalizedError {
    /// Words for the person, as they are.
    case plain(String)
    case badResponse(String)
    case refused(String?)
    /// No word from the model for this many minutes.
    case silent(minutes: Int)

    public var errorDescription: String? {
        switch self {
        case .plain(let m): return m
        case .badResponse(let m):
            return say("תשובה לא תקינה מהמודל: \(m)", "The brain's answer could not be used: \(m)")
        case .refused(let c):
            let why = c.map { " (\($0))" } ?? ""
            return say("המודל סירב לבקשה\(why).", "The brain declined this request\(why).")
        case .silent(let m):
            return say("המוח לא ענה כבר \(m) דקות, אולי החיבור נפל. אפשר לנסות שוב.",
                       "The brain has not answered for \(m) minutes; the connection may have dropped. You can try again.")
        }
    }
}

/// Sends HTTP requests. Injected so tests run without a network.
public protocol HTTPTransport: Sendable {
    func send(_ request: URLRequest) async throws -> (Data, HTTPURLResponse)
}

public struct URLSessionTransport: HTTPTransport {
    public init() {}

    public func send(_ request: URLRequest) async throws -> (Data, HTTPURLResponse) {
        let (data, response) = try await URLSession.shared.data(for: request)
        guard let http = response as? HTTPURLResponse else { throw ProviderError.badResponse("not HTTP") }
        return (data, http)
    }
}

/// A custom (client) tool the app implements in addition to the computer toolset.
public struct CustomToolSpec: Sendable, Equatable {
    public var name: String
    public var description: String
    public var schema: JSONValue

    public init(name: String, description: String, schema: JSONValue) {
        self.name = name
        self.description = description
        self.schema = schema
    }
}

public enum SessionFactory {
    /// Starts what a session with this config and system prompt would use,
    /// ahead of time.
    @MainActor
    public static func prewarm(config: ProviderConfig, system: String, tools: [CustomToolSpec], workingDirectory: URL? = nil) {
        let fullSystem = system + "\n" + ClaudeCodeSession.protocolPrompt(customTools: tools)
        if config.kind == .codex { CodexServer.shared.prewarm(.init(system: fullSystem, model: config.model)) }
        guard config.kind == .claudeCode, let exe = ClaudeCodeProcess.findExecutable() else { return }
        let dir = workingDirectory ?? JSONFileStore.applicationSupport().directory.appendingPathComponent("claude-code", isDirectory: true)
        ClaudeCodeProcess.prewarm(executable: exe, arguments: ClaudeCodeProcess.arguments(config: config, system: fullSystem), workingDirectory: dir)
    }

    /// Drops what waits, for another brain or key, or at quitting.
    @MainActor
    public static func dropWarm(quitting: Bool = false, newKey: Bool = false) {
        ClaudeCodeProcess.dropWarm()
        if quitting || newKey { CodexServer.shared.stop() } else { CodexServer.shared.dropWarm() }
    }

    @MainActor
    public static func make(config: ProviderConfig, system: String, tools: [CustomToolSpec], workingDirectory: URL? = nil) -> ModelSession {
        switch config.kind {
        case .claudeCode:
            let fullSystem = system + "\n" + ClaudeCodeSession.protocolPrompt(customTools: tools)
            let runner: ClaudeCodeRunner
            if let exe = ClaudeCodeProcess.findExecutable() {
                let dir = workingDirectory ?? JSONFileStore.applicationSupport().directory.appendingPathComponent("claude-code", isDirectory: true)
                runner = ClaudeCodeProcess(executable: exe, arguments: ClaudeCodeProcess.arguments(config: config, system: fullSystem), workingDirectory: dir)
            } else {
                runner = MissingClaudeRunner()
            }
            return ClaudeCodeSession(config: config, customTools: tools, runner: runner)
        case .codex:
            let runner = CodexRunner(config: config, system: system + "\n" + ClaudeCodeSession.protocolPrompt(customTools: tools))
            return ClaudeCodeSession(config: config, customTools: tools, runner: runner, brand: "Codex")
        }
    }
}

@MainActor
final class MissingClaudeRunner: ClaudeCodeRunner {
    func exchange(_ line: String) async throws -> [JSONValue] {
        throw ProviderError.plain(say("Claude Code לא נמצא במחשב. מתקינים אותו, או בוחרים מוח אחר, בהגדרות › מוח.", "Claude Code is not on this Mac. Install it, or choose another brain, in Settings › Brain."))
    }
}
