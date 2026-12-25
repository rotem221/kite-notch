import Foundation
import Testing
@testable import KitteKit

/// Made-up keys only, kept in memory: the Keychain is not touched.
final class MemoryKeys: KeyStore, @unchecked Sendable {
    private let lock = NSLock()
    private var keys: [String: String] = [:]
    private(set) var reads = 0
    func read(_ name: String) -> String? { lock.withLock { reads += 1; return keys[name] } }
    func write(_ key: String?, _ name: String) -> Bool { lock.withLock { keys[name] = key; return true } }
}

@Suite("API keys", .serialized)
struct BrainKeyTests {
    let claude = "sk-ant-api03-" + String(repeating: "a", count: 40), openAI = "sk-proj-" + String(repeating: "b", count: 40)

    @Test func whatIsPastedIsTidied() {
        #expect(BrainKey.tidy("  \"\(claude)\"\n") == claude)
        #expect(BrainKey.looks(claude, for: .claudeCode) == nil && BrainKey.looks(openAI, for: .codex) == nil)
    }

    @Test func wrongThingsAreToldApart() {
        #expect(BrainKey.looks(openAI, for: .claudeCode) == .otherBrain && BrainKey.looks(claude, for: .codex) == .otherBrain)
        for wrong in ["", "hello", "sk-short", claude + " x", "https://platform.claude.com/settings/keys"] { #expect(BrainKey.looks(wrong, for: .claudeCode) == .notAKey) }
        // The sign-in of a claude.ai plan is not taken.
        #expect(BrainKey.looks("sk-ant-oat01-" + String(repeating: "c", count: 40), for: .claudeCode) == .notAKey)
    }

    @Test func theAnswerOfTheMaker() {
        #expect(BrainKey.meaning(200) == .good && BrainKey.meaning(403) == .good && BrainKey.meaning(401) == .refused && BrainKey.meaning(503) == .noConnection)
        #expect(BrainKey.words(.good, for: .codex) == nil && BrainKey.words(.refused, for: .codex)?.contains("OpenAI") == true)
    }

    /// The key goes to its maker and to nobody else, and never in the address.
    @Test func eachKeyGoesOnlyToItsMaker() {
        let a = BrainKey.request(claude, for: .claudeCode), o = BrainKey.request(openAI, for: .codex)
        #expect(a.url?.host() == "api.anthropic.com" && a.value(forHTTPHeaderField: "x-api-key") == claude && a.value(forHTTPHeaderField: "Authorization") == nil)
        #expect(o.url?.host() == "api.openai.com" && o.value(forHTTPHeaderField: "Authorization") == "Bearer \(openAI)")
        for r in [a, o] { #expect(r.url?.scheme == "https" && r.url?.query() == nil) }
    }

    @MainActor @Test func keptReadOnceAndRemoved() {
        let store = MemoryKeys()
        BrainKey.use(store)
        defer { BrainKey.use(MemoryKeys()) }
        #expect(BrainKey.read(.claudeCode) == nil)
        #expect(throws: ProviderError.self) { _ = try ClaudeCodeProcess.environment() }
        BrainKey.save(claude, for: .claudeCode)
        let reads = store.reads
        #expect(BrainKey.read(.claudeCode) == claude && BrainKey.read(.claudeCode) == claude && store.reads == reads)
        #expect(BrainKey.read(.codex) == nil)
        BrainKey.save(nil, for: .claudeCode)
        #expect(BrainKey.read(.claudeCode) == nil)
        #expect(BrainKey.hint(claude) == "••••aaaa")
    }

    @Test func theSettingsFileHoldsNoKey() throws {
        BrainKey.use(MemoryKeys())
        BrainKey.save(claude, for: .claudeCode)
        defer { BrainKey.use(MemoryKeys()) }
        #expect(!String(decoding: try JSONEncoder().encode(AppSettings.firstRun), as: UTF8.self).contains("sk-ant"))
    }
}
