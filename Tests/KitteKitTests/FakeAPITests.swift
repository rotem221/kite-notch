import Foundation
import Testing
@testable import KitteKit

/// The real Claude Code and Codex on this Mac, with a made-up key, against
/// `Tests/fake_api.py` (it says how to run this). No account, no cost.
@MainActor @Suite("FakeAPI", .enabled(if: ProcessInfo.processInfo.environment["KITTE_FAKE_API"] != nil), .serialized)
struct FakeAPITests {
    private let folder = FileManager.default.temporaryDirectory.appendingPathComponent("kite-fake-api")
    private let picture = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="

    private func with(_ kind: ProviderKind, key: String, _ body: (ProviderConfig) async throws -> Void) async throws {
        BrainKey.use(MemoryKeys())
        BrainKey.save(key, for: kind)
        BrainKey.standIn = ProcessInfo.processInfo.environment["KITTE_FAKE_API"]
        defer { BrainKey.use(MemoryKeys()); BrainKey.standIn = nil; SessionFactory.dropWarm(newKey: true) }
        try await body(kind == .codex ? .codexDefault : .claudeCodeDefault)
    }

    /// The person's own sign-in to Claude Code or Codex never comes along.
    private func onlyTheKeyWasUsed() async throws {
        let log = URL(string: ProcessInfo.processInfo.environment["KITTE_FAKE_API"]! + "/log")!
        let (data, _) = try await URLSession.shared.data(from: log)
        let text = String(decoding: data, as: UTF8.self)
        #expect(text.contains("POST") && !text.contains("ANOTHER"))
    }

    private func said(_ turn: ModelTurn) -> String { turn.text.joined() }

    @Test func theKeychainIsLeftAlone() { #expect(!JSONFileStore.isApp) }

    @Test(arguments: [(ProviderKind.claudeCode, "sk-ant-api03-made-up-for-tests-000000"), (.codex, "sk-proj-made-up-for-tests-000000")])
    func aConversationWithTheKey(_ kind: ProviderKind, _ key: String) async throws {
        try await with(kind, key: key) { config in
            #expect(await BrainStatus.check(kind) == .ready)
            let session = SessionFactory.make(config: config, system: "KITTE-SYSTEM", tools: [], workingDirectory: folder)
            let start = Date()
            let first = said(try await session.send(TurnInput(userText: ["Hello"], images: [ImagePayload(base64: picture, mediaType: "image/png", width: 1, height: 1)])))
            print("FAKE \(kind) \(String(format: "%.1f", Date().timeIntervalSince(start)))s \(first)")
            #expect(first.contains("pictures=1") && first.contains("system=True") && !first.lowercased().contains("search"))
            session.use(model: kind == .codex ? CodexServer.quickModel : "claude-sonnet-5-5", effort: "low")
            let second = said(try await session.send(TurnInput(userText: ["More"])))
            print("FAKE \(kind) \(second)")
            #expect(second.contains(kind == .codex ? "terra" : "sonnet") && second.contains("pictures=1"))
            // A quick question, and one that may read the web.
            #expect(await TextModel.complete(config: config, system: "KITTE-SYSTEM", prompt: "Q", timeout: 20)?.contains("system=True") == true)
            let web = await TextModel.complete(config: config, system: "KITTE-SYSTEM", prompt: "Q", webTools: true, timeout: 20) ?? "nothing"
            print("FAKE \(kind) web \(web)")
            #expect(web.lowercased().contains("search"))
            try await onlyTheKeyWasUsed()
        }
    }

    @Test(arguments: [(ProviderKind.claudeCode, "sk-ant-api03-wrong-0000000000000"), (.codex, "sk-proj-wrong-0000000000000")])
    func aWrongKeyIsToldAtOnce(_ kind: ProviderKind, _ key: String) async throws {
        try await with(kind, key: key) { config in
            let session = SessionFactory.make(config: config, system: "S", tools: [], workingDirectory: folder)
            let start = Date()
            do {
                _ = try await session.send(TurnInput(userText: ["Hello"]))
                Issue.record("a wrong key was answered")
            } catch { #expect((error as? ProviderError)?.errorDescription == BrainKey.refused(kind).errorDescription, "\(error)") }
            #expect(Date().timeIntervalSince(start) < 12)
            #expect(await TextModel.complete(config: config, system: "S", prompt: "Q", webTools: true, timeout: 12) == nil)
            try await onlyTheKeyWasUsed()
        }
    }

    // MARK: On a ChatGPT plan

    /// A plan that is signed in, with this token, without any sign-in.
    private func plan(_ token: String) -> ChatGPTPlan {
        var r = ChatGPTPlan.Record()
        (r.client, r.access, r.refresh, r.ends, r.wanted) = ("oaiapp_made_up", token, "refresh", Date().addingTimeInterval(3600), true)
        let kept = String(decoding: try! JSONEncoder().encode(r), as: UTF8.self)
        // Models are asked of the pretend server; the sign-in itself is not there.
        struct NoSignIn: HTTPTransport {
            func send(_ r: URLRequest) async throws -> (Data, HTTPURLResponse) {
                if r.url?.host() == "127.0.0.1" { return try await URLSessionTransport().send(r) }
                throw URLError(.notConnectedToInternet)
            }
        }
        return ChatGPTPlan(web: NoSignIn(), load: { kept }, save: { _ in true })
    }

    private func server(_ token: String, web: Bool = false) -> CodexServer {
        BrainKey.standIn = ProcessInfo.processInfo.environment["KITTE_FAKE_API"]
        // (A key is there too: it must not be used.)
        return CodexServer(start: { try CodexProcess(web: web, token: $0) }, key: { "sk-ant-another" }, plan: plan(token))
    }

    /// The real Codex keeps to what OpenAI allows on a plan.
    @Test func aConversationOnThePlan() async throws {
        let s = server("chatgpt-plan-made-up")
        defer { s.stop(); BrainKey.standIn = nil }
        #expect(await s.status() == .ready)
        #expect(await s.models().map(\.id) == ["gpt-6.2-sol", "gpt-6.1-terra"])
        let session = ClaudeCodeSession(config: .codexDefault, customTools: [], runner: CodexRunner(config: .codexDefault, system: "KITTE-SYSTEM", server: s), brand: "Codex")
        let first = said(try await session.send(TurnInput(userText: ["Hello"], images: [ImagePayload(base64: picture, mediaType: "image/png", width: 1, height: 1)])))
        print("FAKE plan \(first)")
        #expect(first.contains("pictures=1") && first.contains("system=True") && first.contains("model=gpt-6.2-sol"))
        session.use(model: CodexServer.quickModel, effort: "low")
        let second = said(try await session.send(TurnInput(userText: ["More"])))
        #expect(second.contains("terra") && second.contains("turns=3"), "\(second)")
        let w = server("chatgpt-plan-made-up", web: true)
        defer { w.stop() }
        let reader = CodexRunner(config: .codexDefault, system: "S", web: true, server: w)
        let read = try await reader.exchange(ClaudeCodeSession.line("Q", images: []))
        #expect(JSONValue.array(read).encodedString().contains("web search") && !first.contains("web search") && !second.contains("web search"))
        let (log, _) = try await URLSession.shared.data(from: URL(string: BrainKey.standIn! + "/log")!)
        let text = String(decoding: log, as: UTF8.self)
        #expect(text.contains("PLAN as Kitte") && !text.contains("NOT FOR A PLAN") && !text.contains("ANOTHER"), "\(text)")
    }

    @Test(arguments: ["-limit", "-late", "-not-eligible", "-unavailable"])
    func whatAPlanRefusesIsTold(_ which: String) async throws {
        let words = which == "-not-eligible" ? ChatGPTPlan.notEligible : which == "-unavailable" ? ChatGPTPlan.busy : ChatGPTPlan.limitReached
        let s = server("chatgpt-plan-made-up" + which)
        defer { s.stop(); BrainKey.standIn = nil }
        let session = ClaudeCodeSession(config: .codexDefault, customTools: [], runner: CodexRunner(config: .codexDefault, system: "S", server: s), brand: "Codex")
        let start = Date()
        do {
            _ = try await session.send(TurnInput(userText: ["Hello"]))
            Issue.record("answered")
        } catch { #expect(error as? ProviderError == words, "\(which): \(error)") }
        print("FAKE plan\(which) \(String(format: "%.1f", Date().timeIntervalSince(start)))s")
        #expect(Date().timeIntervalSince(start) < 15)
    }
}
