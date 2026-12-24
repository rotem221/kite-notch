import Foundation

/// Lines to and from one running `codex app-server`. Injected so tests run
/// without Codex.
@MainActor
public protocol CodexWire: AnyObject {
    var isRunning: Bool { get }
    /// What Codex writes, one JSON message a line; ends when it exits.
    var lines: AsyncStream<String> { get }
    func write(_ line: String) throws
    func stop()
}

/// Codex, installed on this Mac, working on the person's own API key from
/// OpenAI (`BrainKey`), in a folder of its own: their own Codex and its
/// sign-in stay as they are. One process serves every conversation (Codex
/// calls them threads).
///
/// Codex gets none of its own tools here: no commands, files, web, plugins or
/// connected servers, a read-only sandbox, and every request to be allowed
/// something is refused. It only talks; Kite acts, behind its own approvals.
/// Threads are not saved to disk, so no screenshot stays behind.
@MainActor
public final class CodexServer {
    public static let shared = CodexServer(spawn: { try CodexProcess() }, key: { BrainKey.read(.codex) })

    /// Stands for the quicker of the account's models, wherever a model name goes.
    public nonisolated static let quickModel = "quick"

    public struct Model: Sendable, Equatable, Identifiable {
        public var id: String
        public var name: String
        public var isDefault: Bool
    }

    /// The abilities of its own that Codex starts without. (A name that a
    /// version does not know is ignored.)
    static let turnedOff = [
        "shell_tool", "unified_exec", "code_mode_host", "view_image", "image_generation", "apps", "plugins", "remote_plugin",
        "hooks", "goals", "memories", "sleep_tool", "multi_agent", "multi_agent_v2", "tool_suggest", "skill_search",
        "browser_use", "browser_use_external", "in_app_browser", "computer_use", "workspace_dependencies", "shell_snapshot",
    ]
    /// (Its web search runs in the "code mode" host, so research gets that one.)
    static func arguments(web: Bool = false) -> [String] {
        // The key stays in memory: Codex writes it to no file.
        ["app-server", "-c", "cli_auth_credentials_store=\"ephemeral\""] + turnedOff.filter { !(web && $0 == "code_mode_host") }.flatMap { ["-c", "features.\($0)=false"] }
    }

    /// A process of its own for one piece of web research: it reads pages
    /// and answers, and never gets near the conversation that acts.
    static func forWeb() -> CodexServer { CodexServer(spawn: { try CodexProcess(web: true) }, key: { BrainKey.read(.codex) }) }

    private let spawn: () throws -> CodexWire
    private let key: () -> String?
    private var wire: CodexWire?
    private var ready: Task<Void, Error>?
    private var nextID = 0
    private var waiting: [Int: CheckedContinuation<JSONValue, Error>] = [:]
    private var listeners: [String: (JSONValue) -> Void] = [:]
    /// Servers connected to Codex on this Mac: turned off in Kite's threads.
    private var connected: [String] = []
    /// Counts starts: a thread lives only as long as the process it began in.
    private(set) var generation = 0

    public init(spawn: @escaping () throws -> CodexWire, key: @escaping () -> String?) {
        self.spawn = spawn
        self.key = key
    }

    // MARK: The process

    private func start() async throws {
        if let ready, wire?.isRunning == true { return try await ready.value }
        closed()
        guard let key = key() else { throw BrainKey.missing(.codex) }
        let wire = try spawn()
        self.wire = wire
        generation += 1
        let mine = generation
        Task { [weak self] in
            for await line in wire.lines {
                guard let self, self.generation == mine else { return }
                self.heard(line)
            }
            if let self, self.generation == mine { self.closed() }
        }
        let version = Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "1"
        let hello = Task {
            _ = try await self.ask("initialize", ["clientInfo": ["name": "kite", "title": "Kite", "version": .string(version)],
                                                  "capabilities": ["experimentalApi": true]])
            try self.tell(["method": "initialized", "params": [:]])
            _ = try await self.ask("account/login/start", ["type": "apiKey", "apiKey": .string(key)])
            let config = try await self.ask("config/read", ["includeLayers": false])
            self.connected = (config["config"]?["mcp_servers"]?.objectValue ?? [:]).keys.sorted()
        }
        ready = hello
        do { try await hello.value } catch {
            // One failed start is not forever: the next request starts again.
            if generation == mine { closed() }
            throw error
        }
    }

    /// Codex exited or was stopped: whoever waits hears about it.
    private func closed() {
        // The threads it had are gone with it.
        if wire != nil { generation += 1 }
        wire?.stop()
        wire = nil
        ready = nil
        warm = [:]
        let asked = waiting, heard = listeners
        waiting = [:]
        listeners = [:]
        for c in asked.values { c.resume(throwing: CodexServer.stopped) }
        for l in heard.values { l(["method": "closed"]) }
    }

    static var stopped: ProviderError { .plain(say("Codex נעצר באמצע. אפשר לבקש שוב.", "Codex stopped in the middle. You can ask again.")) }

    public func stop() { closed() }

    private func tell(_ message: JSONValue) throws {
        guard let wire, wire.isRunning else { throw Self.stopped }
        do { try wire.write(message.encodedString()) } catch { throw Self.stopped }
    }

    private func ask(_ method: String, _ params: JSONValue, patience: TimeInterval = 40) async throws -> JSONValue {
        nextID += 1
        let id = nextID
        let clock = Task { [weak self] in
            try await Task.sleep(for: .seconds(patience))
            self?.waiting.removeValue(forKey: id)?.resume(throwing: ProviderError.plain(say("Codex לא ענה. אפשר לנסות שוב.", "Codex did not answer. You can try again.")))
        }
        defer { clock.cancel() }
        try Task.checkCancellation()
        // Stop does not wait for Codex's answer.
        return try await withTaskCancellationHandler {
            try await withCheckedThrowingContinuation { c in
                waiting[id] = c
                do { try tell(["id": .number(Double(id)), "method": .string(method), "params": params]) } catch {
                    waiting.removeValue(forKey: id)?.resume(throwing: error)
                }
            }
        } onCancel: {
            Task { @MainActor [weak self] in self?.waiting.removeValue(forKey: id)?.resume(throwing: CancellationError()) }
        }
    }

    func request(_ method: String, _ params: JSONValue) async throws -> JSONValue {
        try await start()
        return try await ask(method, params)
    }

    private func heard(_ line: String) {
        guard let message = try? JSONValue.parse(line) else { return }
        if let id = message["id"] {
            if message["method"] != nil {
                // Codex asks to be allowed something, or for a tool: never.
                try? tell(["id": id, "error": ["code": -32601, "message": "Not available in Kite. Use only the text protocol."]])
            } else if let n = id.intValue, let c = waiting.removeValue(forKey: n) {
                if let error = message["error"] {
                    c.resume(throwing: ProviderError.badResponse("Codex: \(error["message"]?.stringValue ?? say("שגיאה", "error"))"))
                } else { c.resume(returning: message["result"] ?? .null) }
            }
            return
        }
        if let thread = message["params"]?["threadId"]?.stringValue { listeners[thread]?(message) }
    }

    func listen(to thread: String, _ listener: ((JSONValue) -> Void)?) { listeners[thread] = listener }

    // MARK: The account

    public nonisolated static func findExecutable() -> URL? {
        let home = FileManager.default.homeDirectoryForCurrentUser.path
        let inApp = "Contents/Resources/codex-cli/bin/codex"
        return ["\(home)/.local/bin/codex", "/opt/homebrew/bin/codex", "/usr/local/bin/codex", "\(home)/.npm-global/bin/codex", "\(home)/.bun/bin/codex",
                "/Applications/Codex.app/\(inApp)", "/Applications/ChatGPT.app/\(inApp)"]
            .first { FileManager.default.isExecutableFile(atPath: $0) }.map { URL(fileURLWithPath: $0) }
    }

    /// Is Codex here, with a key? (Whether the key works, the first question tells.)
    public func status() async -> BrainStatus {
        guard key() != nil else { return .noKey }
        do {
            _ = try await request("account/read", [:])
            return .ready
        } catch { return .unknown }
    }

    private var known: (generation: Int, models: [Model])?

    /// The models this account can use, as Codex lists them.
    public func models() async -> [Model] {
        if let known, known.generation == generation, !known.models.isEmpty { return known.models }
        guard let list = try? await request("model/list", [:]) else { return [] }
        let models: [Model] = (list["data"]?.arrayValue ?? []).compactMap { m in
            guard let id = m["id"]?.stringValue, m["hidden"]?.boolValue != true,
                  m["inputModalities"]?.arrayValue?.contains("image") ?? true else { return nil }
            return Model(id: id, name: m["displayName"]?.stringValue ?? id, isDefault: m["isDefault"]?.boolValue == true)
        }
        known = (generation, models)
        return models
    }

    /// The name to send: nil means the default of Codex.
    func resolve(_ model: String) async -> String? {
        guard model == Self.quickModel else { return model.isEmpty ? nil : model }
        // Measured: half the wait of the default model, and it still acts when asked to.
        return await models().first { $0.id.contains("terra") }?.id
    }

    // MARK: Threads

    struct Role: Hashable {
        var system: String
        var model: String
        var web = false
        /// The same work with an older prompt (memory or the date changed).
        var slot: String { "\(model)|\(web)|\(system.prefix(80))" }
    }

    struct Thread {
        var id: String
        var model: String?
        var generation: Int
        var born = Date()
    }

    private var warm: [Role: Thread] = [:]
    static let warmLifetime: TimeInterval = 15 * 60

    /// A thread that waits for its first message costs nothing.
    func prewarm(_ role: Role) {
        if let w = warm[role], w.generation == generation, Date().timeIntervalSince(w.born) < Self.warmLifetime { return }
        Task {
            guard let thread = try? await begin(role) else { return }
            for (key, old) in warm where key.slot == role.slot || Date().timeIntervalSince(old.born) >= Self.warmLifetime { drop(old); warm[key] = nil }
            while warm.count >= 6, let oldest = warm.min(by: { $0.value.born < $1.value.born }) { drop(oldest.value); warm[oldest.key] = nil }
            warm[role] = thread
        }
    }

    func dropWarm() {
        warm.values.forEach(drop)
        warm = [:]
    }

    func thread(_ role: Role) async throws -> Thread {
        if let w = warm.removeValue(forKey: role), w.generation == generation, wire?.isRunning == true { return w }
        return try await begin(role)
    }

    private func begin(_ role: Role) async throws -> Thread {
        try await start()
        var config: [String: JSONValue] = ["web_search": role.web ? "live" : "disabled"]
        if !connected.isEmpty { config["mcp_servers"] = .object(Dictionary(uniqueKeysWithValues: connected.map { ($0, ["enabled": false]) })) }
        let folder = JSONFileStore.applicationSupport().directory.appendingPathComponent("codex", isDirectory: true)
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        var params: [String: JSONValue] = [
            "cwd": .string(folder.path), "baseInstructions": .string(role.system), "approvalPolicy": "never", "sandbox": "read-only",
            "ephemeral": true, "environments": [], "dynamicTools": [], "config": .object(config),
        ]
        if let model = await resolve(role.model) { params["model"] = .string(model) }
        let answer = try await ask("thread/start", .object(params))
        guard let id = answer["thread"]?["id"]?.stringValue else { throw ProviderError.plain(say("Codex לא פתח שיחה.", "Codex did not start a conversation.")) }
        return Thread(id: id, model: answer["model"]?.stringValue, generation: generation)
    }

    /// Codex lets go of the thread and its pictures.
    func drop(_ thread: Thread) {
        guard thread.generation == generation, wire?.isRunning == true else { return }
        listeners[thread.id] = nil
        Task { _ = try? await ask("thread/unsubscribe", ["threadId": .string(thread.id)]) }
    }
}

/// One conversation with Codex, told in the events `ClaudeCodeSession` reads,
/// so both brains share the text protocol, the early actions and their tests.
@MainActor
public final class CodexRunner: ClaudeCodeRunner {
    private let server: CodexServer
    private let role: CodexServer.Role
    private var effort: String
    /// Another model than the thread began with.
    private var switched: String?
    private var thread: CodexServer.Thread?
    /// A stopped turn that Codex is still ending.
    private var ending: Task<Void, Never>?
    public var silenceLimit: TimeInterval = 300
    private var soFar: () -> String? = { nil }
    public func carryOn(from soFar: @escaping () -> String?) { self.soFar = soFar }

    public init(config: ProviderConfig, system: String, web: Bool = false, server: CodexServer = .shared) {
        self.server = server
        role = CodexServer.Role(system: system, model: config.model, web: web)
        effort = config.effort
    }

    public func use(model: String, effort: String) {
        self.effort = effort
        switched = model
    }

    deinit { MainActor.assumeIsolated { close() } }

    func close() {
        if let thread { server.drop(thread) }
        thread = nil
    }

    public func exchange(_ line: String) async throws -> [JSONValue] { try await exchange(line) { _ in } }

    public func exchange(_ line: String, onEvent: @escaping (JSONValue) -> Void) async throws -> [JSONValue] {
        await ending?.value
        try Task.checkCancellation()
        if thread?.generation != server.generation { thread = nil }
        let thread: CodexServer.Thread
        var line = line
        if let mine = self.thread { thread = mine } else {
            thread = try await server.thread(role)
            // Codex keeps nothing of these conversations: a new thread is told.
            line = ClaudeCodeSession.line(line, after: soFar())
        }
        self.thread = thread

        let (events, feed) = AsyncStream<JSONValue>.makeStream()
        server.listen(to: thread.id) { feed.yield($0) }
        defer { server.listen(to: thread.id, nil) }
        var params: [String: JSONValue] = ["threadId": .string(thread.id), "input": .array(try Self.input(line))]
        if !effort.isEmpty { params["effort"] = .string(effort) }
        if let switched {
            // "" is the default of Codex, by its name here.
            var name = await server.resolve(switched)
            if name == nil { name = await server.models().first(where: \.isDefault)?.id }
            if let name { params["model"] = .string(name) }
        }
        let server = server, request = params
        let begun = Task { try await server.request("turn/start", .object(request)) }
        // (An answer that says no is the end; one that says yes is told by events.)
        Task { do { _ = try await begun.value } catch { feed.yield(["method": "refused", "message": .string((error as? ProviderError)?.errorDescription ?? "\(error)")]) } }

        let heard = Heard()
        let limit = silenceLimit
        let watchdog = Task {
            while !Task.isCancelled {
                try? await Task.sleep(for: .seconds(1))
                if Date().timeIntervalSince(heard.last) > limit { heard.stuck = true; feed.finish(); return }
            }
        }
        defer { watchdog.cancel() }

        var told: [JSONValue] = []
        var usage: JSONValue = [:]
        var failure: ProviderError?
        var done = false, retries = 0
        func piece(_ event: JSONValue) { onEvent(["type": "stream_event", "event": event]) }
        piece(["type": "message_start"])
        await withTaskCancellationHandler {
            for await event in events {
                heard.last = Date()
                let p = event["params"], item = p?["item"]
                switch event["method"]?.stringValue {
                case "item/started":
                    if retries > 1 { piece(["type": "message_start"]) }
                    retries = 0
                    switch item?["type"]?.stringValue {
                    case "agentMessage": piece(["type": "content_block_start", "content_block": ["type": "text"]])
                    case "commandExecution", "fileChange", "mcpToolCall", "collabAgentToolCall", "imageGeneration":
                        failure = .plain(say("Codex ניסה לפעול בכלי משלו, ו-Kite עצר אותו. אפשר לבקש שוב.", "Codex tried to use a tool of its own, and Kite stopped it. You can ask again."))
                    default: break
                    }
                case "item/agentMessage/delta":
                    piece(["type": "content_block_delta", "delta": ["text": p?["delta"] ?? ""]])
                case "item/completed" where item?["type"]?.stringValue == "agentMessage":
                    told.append(["type": "text", "text": item?["text"] ?? ""])
                case "thread/tokenUsage/updated":
                    let u = p?["tokenUsage"]?["last"], cached = u?["cachedInputTokens"]?.intValue ?? 0
                    usage = ["input_tokens": .number(Double(max(0, (u?["inputTokens"]?.intValue ?? 0) - cached))),
                             "output_tokens": u?["outputTokens"] ?? 0, "cache_read_input_tokens": .number(Double(cached))]
                case "error" where Self.badKey(p?["error"]):
                    // Codex would try the same key for most of a minute.
                    failure = BrainKey.refused(.codex)
                case "error" where p?["willRetry"]?.boolValue == true:
                    // The answer is written again from its start: what was
                    // already carried out must not run a second time.
                    piece(["type": "message_start"])
                    retries += 1
                    onEvent(["type": "system", "subtype": "api_retry", "attempt": .number(Double(retries))])
                case "turn/completed":
                    done = true
                    if p?["turn"]?["status"]?.stringValue == "failed" { failure = Self.explained(p?["turn"]?["error"]) }
                case "refused": failure = .badResponse(event["message"]?.stringValue ?? "Codex")
                case "closed":
                    failure = .plain(say("Codex נעצר באמצע. אפשר לבקש שוב.", "Codex stopped in the middle. You can ask again."))
                    done = true
                default: break
                }
                if done || failure != nil { break }
            }
        } onCancel: { feed.finish() }

        if !done {
            ending = Task {
                guard let turn = try? await begun.value, let id = turn["turn"]?["id"]?.stringValue else { return }
                _ = try? await server.request("turn/interrupt", ["threadId": .string(thread.id), "turnId": .string(id)])
            }
        }
        if Task.isCancelled { throw CancellationError() }
        if heard.stuck { throw ProviderError.silent(minutes: max(1, Int((limit / 60).rounded(.up)))) }
        if let failure { throw failure }
        var message: [String: JSONValue] = ["content": .array(told)]
        if let model = thread.model { message["model"] = .string(model) }
        return [["type": "assistant", "message": .object(message)], ["type": "result", "subtype": "success", "usage": usage]]
    }

    /// The same message, in Codex's words. Pictures go in full size: the
    /// coordinates that come back are pixels in them.
    static func input(_ line: String) throws -> [JSONValue] {
        try (JSONValue.parse(line)["message"]?["content"]?.arrayValue ?? []).compactMap { part in
            if let text = part["text"]?.stringValue { return ["type": "text", "text": .string(text), "text_elements": []] }
            guard let source = part["source"], let data = source["data"]?.stringValue else { return nil }
            return ["type": "image", "detail": "original", "url": .string("data:\(source["media_type"]?.stringValue ?? "image/png");base64,\(data)")]
        }
    }

    /// The key was refused (401), wherever Codex says so.
    static func badKey(_ error: JSONValue?) -> Bool {
        let info = error?["codexErrorInfo"]
        if info?.stringValue == "unauthorized" { return true }
        return (info?.objectValue ?? [:]).values.contains { $0["httpStatusCode"]?.intValue == 401 }
    }

    /// What went wrong, for the person.
    static func explained(_ error: JSONValue?) -> ProviderError {
        let message = error?["message"]?.stringValue ?? say("שגיאה", "error")
        if badKey(error) { return BrainKey.refused(.codex) }
        if ["exceeded your current quota", "insufficient_quota"].contains(where: message.contains) { return BrainKey.empty(.codex) }
        switch error?["codexErrorInfo"]?.stringValue {
        case "usageLimitExceeded", "sessionBudgetExceeded": return BrainKey.empty(.codex)
        case "modelNotFound": return .plain(say("המודל הזה לא זמין בחשבון. בוחרים אחר בהגדרות › מתקדם › מוח.", "This model is not available in your account. Choose another in Settings › Advanced › Brain."))
        case "rateLimitExceeded", "serverOverloaded": return .plain(say("Codex עמוס כרגע. אפשר לנסות שוב עוד רגע.", "Codex is busy right now. Try again in a moment."))
        default: return .badResponse("Codex: \(message)")
        }
    }
}

/// The real process.
@MainActor
final class CodexProcess: CodexWire {
    private let box: ClaudeProcessBox
    let lines: AsyncStream<String>

    init(web: Bool = false) throws {
        guard let executable = CodexServer.findExecutable() else {
            throw ProviderError.plain(say("Codex לא נמצא במחשב. מתקינים אותו, או בוחרים מוח אחר, בהגדרות › מתקדם › מוח.", "Codex is not on this Mac. Install it, or choose another brain, in Settings › Advanced › Brain."))
        }
        let folder = JSONFileStore.applicationSupport().directory.appendingPathComponent("codex", isDirectory: true)
        // Nothing of the person's own Codex, or of a Claude Code session Kite was started from.
        var own = ProcessInfo.processInfo.environment.filter { v in !["CODEX_", "OPENAI_", "CLAUDE", "ANTHROPIC_"].contains(where: v.key.hasPrefix) }
        let home = JSONFileStore.applicationSupport().directory.appendingPathComponent("codex-home", isDirectory: true)
        try FileManager.default.createDirectory(at: home, withIntermediateDirectories: true)
        own["CODEX_HOME"] = home.path
        (box, lines) = try ClaudeCodeProcess.spawn(executable: executable, arguments: CodexServer.arguments(web: web) + (BrainKey.standIn.map { ["-c", "openai_base_url=\"\($0)/v1\""] } ?? []), workingDirectory: folder, environment: ClaudeCodeProcess.withPath(own), log: "codex-stderr.log")
    }

    var isRunning: Bool { box.process.isRunning }
    func write(_ line: String) throws { box.send(line) }
    func stop() { box.terminate() }
}
