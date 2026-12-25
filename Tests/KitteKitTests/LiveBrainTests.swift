import Foundation
import Testing
@testable import KitteKit

/// Talks to the real Claude Code (uses your API key, so it costs money), so only on request:
/// KITTE_LIVE=1 KITTE_LIVE_MODEL=claude-opus-5-5 swift test --filter LiveBrain
@MainActor @Suite(.enabled(if: ProcessInfo.processInfo.environment["KITTE_LIVE"] == "1"), .serialized)
struct LiveBrain {
    private func process(_ dir: URL) throws -> ClaudeCodeProcess {
        let exe = try #require(ClaudeCodeProcess.findExecutable())
        let model = ProcessInfo.processInfo.environment["KITTE_LIVE_MODEL"] ?? "claude-opus-5-5"
        return ClaudeCodeProcess(executable: exe, arguments: [
            "--bare", "-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose",
            "--tools", "", "--strict-mcp-config", "--setting-sources", "", "--disable-slash-commands",
            "--no-session-persistence",
            "--system-prompt", "Answer with the number only.", "--model", model, "--effort", "low",
        ], workingDirectory: dir)
    }

    private func ask(_ p: ClaudeCodeProcess, _ text: String) async throws -> String {
        let start = Date()
        let events = try await p.exchange(ClaudeCodeSession.textLine(text))
        let reply = events.last?["result"]?.stringValue ?? ""
        print("LIVE \(String(format: "%.1f", Date().timeIntervalSince(start)))s \(text) -> \(reply)")
        return reply
    }

    @Test func eightTurnsKeepTheConversation() async throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("kite-live-\(UUID().uuidString)")
        defer { try? FileManager.default.removeItem(at: dir) }
        let p = try process(dir)
        defer { p.stop() }
        #expect(try await ask(p, "Remember 40. What is it?").contains("40"))
        for i in 1...7 {
            #expect(try await ask(p, "Add 5 to the last number.").contains("\(40 + i * 5)"))
        }
    }
}

/// How much sooner the first action arrives than the end of the reply, with
/// the real brain (KITTE_LIVE=1; uses your API key, touches no screen).
@MainActor @Suite struct LiveEarlyCalls {
    @Test(.enabled(if: ProcessInfo.processInfo.environment["KITTE_LIVE"] == "1"))
    func actionsArriveBeforeTheReplyEnds() async throws {
        var config = ProviderConfig.claudeCodeDefault
        config.effort = "low"
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("kite-live-early")
        let session = try #require(SessionFactory.make(config: config, system: "You control a Mac through a computer tool. Reply in Hebrew.", tools: KitteTools.all, workingDirectory: dir) as? EarlyModelSession)
        var input = TurnInput(userText: ["The screen (1920x1080) shows a form: name field at 600,300, email field at 600,380, city field at 600,460, Send button at 600,560. Fill in name Dana, email dana@example.com, city Haifa. Do not press Send. Send all the actions in one block."])
        for turn in 1...4 {
            let start = Date()
            var first: TimeInterval?, count = 0
            let reply = try await session.send(input) { part in
                if case .call = part { count += 1; first = first ?? Date().timeIntervalSince(start) }
            }
            let end = Date().timeIntervalSince(start)
            print(String(format: "LIVE turn %d: first action %.2f s, end %.2f s, early %d of %d", turn, first ?? -1, end, count, reply.toolCalls.count), count == 0 ? reply.text.joined(separator: " ") : "")
            #expect(count == reply.toolCalls.count && count > 0)
            #expect((first ?? end) < end)
            input = TurnInput(toolResults: reply.toolCalls.map { .text($0, "OK") }, userText: ["Now do the same again with the name \(["Yossi", "Noa", "Avi", "Dana"][turn - 1]) and the city \(["Eilat", "Yavne", "Acre", "Haifa"][turn - 1]) (select the old text in each field first)."])
        }
    }
}
