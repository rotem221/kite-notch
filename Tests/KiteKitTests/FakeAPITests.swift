import Foundation
import Testing
@testable import KiteKit

/// The real Claude Code and Codex on this Mac, with a made-up key, against
/// `Tests/fake_api.py` (it says how to run this). No account, no cost.
@MainActor @Suite("FakeAPI", .enabled(if: ProcessInfo.processInfo.environment["KITE_FAKE_API"] != nil), .serialized)
struct FakeAPITests {
    private let folder = FileManager.default.temporaryDirectory.appendingPathComponent("kite-fake-api")
    private let picture = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="

    private func with(_ kind: ProviderKind, key: String, _ body: (ProviderConfig) async throws -> Void) async throws {
        BrainKey.use(MemoryKeys())
        BrainKey.save(key, for: kind)
        BrainKey.standIn = ProcessInfo.processInfo.environment["KITE_FAKE_API"]
        defer { BrainKey.use(MemoryKeys()); BrainKey.standIn = nil; SessionFactory.dropWarm(newKey: true) }
        try await body(kind == .codex ? .codexDefault : .claudeCodeDefault)
    }

    /// The person's own sign-in to Claude Code or Codex never comes along.
    private func onlyTheKeyWasUsed() async throws {
        let log = URL(string: ProcessInfo.processInfo.environment["KITE_FAKE_API"]! + "/log")!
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
            let session = SessionFactory.make(config: config, system: "KITE-SYSTEM", tools: [], workingDirectory: folder)
            let start = Date()
            let first = said(try await session.send(TurnInput(userText: ["Hello"], images: [ImagePayload(base64: picture, mediaType: "image/png", width: 1, height: 1)])))
            print("FAKE \(kind) \(String(format: "%.1f", Date().timeIntervalSince(start)))s \(first)")
            #expect(first.contains("pictures=1") && first.contains("system=True") && !first.lowercased().contains("search"))
            session.use(model: kind == .codex ? CodexServer.quickModel : "claude-sonnet-5-5", effort: "low")
            let second = said(try await session.send(TurnInput(userText: ["More"])))
            print("FAKE \(kind) \(second)")
            #expect(second.contains(kind == .codex ? "terra" : "sonnet") && second.contains("pictures=1"))
            // A quick question, and one that may read the web.
            #expect(await TextModel.complete(config: config, system: "KITE-SYSTEM", prompt: "Q", timeout: 20)?.contains("system=True") == true)
            let web = await TextModel.complete(config: config, system: "KITE-SYSTEM", prompt: "Q", webTools: true, timeout: 20) ?? "nothing"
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
}
