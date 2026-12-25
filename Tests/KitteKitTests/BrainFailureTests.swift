import Foundation
import Testing
@testable import KitteKit

/// A made-up `claude`: a shell script in a folder of its own.
private func fake(_ body: String) throws -> (exe: URL, dir: URL) {
    let dir = FileManager.default.temporaryDirectory.appendingPathComponent("kite-test-brain-\(UUID().uuidString)")
    try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
    let exe = dir.appendingPathComponent("claude")
    try ("#!/bin/bash\n" + body + "\n").write(to: exe, atomically: true, encoding: .utf8)
    try FileManager.default.setAttributes([.posixPermissions: 0o755], ofItemAtPath: exe.path)
    return (exe, dir)
}
/// A brain that says nothing fails the test after seconds, not minutes.
@MainActor private func quick(_ exe: URL, _ dir: URL) -> ClaudeCodeProcess {
    let p = ClaudeCodeProcess(executable: exe, arguments: [], workingDirectory: dir, key: { "sk-test" })
    p.silenceLimit = 15
    return p
}
private let result = #"echo '{"type":"result","subtype":"success","result":"ok"}'"#

@MainActor @Suite(.serialized) struct BrainFailureTests {
    @Test func mainActorStaysFreeWhileTheBrainStarts() async throws {
        let (exe, dir) = try fake("sleep 3\nwhile IFS= read -r l; do \(result); done")
        let p = quick(exe, dir)
        var worst = 0.0
        let beat = Task { @MainActor in
            var last = Date()
            while !Task.isCancelled { try? await Task.sleep(for: .milliseconds(20)); worst = max(worst, Date().timeIntervalSince(last)); last = Date() }
        }
        try await Task.sleep(for: .milliseconds(200))
        let line = try ClaudeCodeSession.textLine(String(repeating: "a", count: 600_000)) // one screenshot
        _ = try await p.exchange(line)
        try await Task.sleep(for: .milliseconds(100))
        beat.cancel(); p.stop()
        #expect(worst < 1, "main actor blocked for \(worst) s")
    }

    @Test func brainThatExitsBeforeReadingDoesNotKillKitte() async {
        await #expect(processExitsWith: .success) {
            try await MainActor.run { () }
            try await BrainFailureTests.writeToADyingBrain()
        }
    }
    static func writeToADyingBrain() async throws {
        let (exe, dir) = try fake("sleep 1\nexit 1")
        let p = quick(exe, dir)
        do { _ = try await p.exchange(try ClaudeCodeSession.textLine(String(repeating: "a", count: 600_000))) } catch { print("threw \(error)") }
    }

    @Test func exitInTheMiddleOfATaskKeepsTheConversation() async throws {
        // Start 1 answers turn 1, then exits at turn 2. Every start logs its flags.
        let (exe, dir) = try fake("""
        echo "$@" >> "$(dirname "$0")/starts"
        n=$(wc -l < "$(dirname "$0")/starts")
        IFS= read -r l; \(result)
        IFS= read -r l; [ $n -eq 1 ] && exit 1; \(result)
        """)
        let p = quick(exe, dir)
        _ = try await p.exchange(try ClaudeCodeSession.textLine("open the made-up report and mail it"))
        let id = p.sessionID
        let second = try? await p.exchange(try ClaudeCodeSession.textLine("Results:\n- left_click: done"))
        p.stop()
        let starts = try String(contentsOf: dir.appendingPathComponent("starts"), encoding: .utf8)
        #expect(second == nil || starts.contains("--resume \(id)"), "answered without the conversation: \(starts)")
    }

    /// Without a network Claude Code tries again for minutes: the person is told.
    @Test func aBrainOutOfReachIsSaid() async throws {
        func retry(_ n: Int, _ status: String) -> String { #"echo '{"type":"system","subtype":"api_retry","attempt":\#(n),"max_retries":10,"error_status":\#(status)}'"# }
        let (exe, dir) = try fake("""
        IFS= read -r l
        \(retry(1, "null")); \(retry(2, "null")); \(retry(3, "529"))
        echo '{"type":"stream_event","event":{"type":"message_start"}}'
        \(result)
        """)
        let p = quick(exe, dir)
        defer { p.stop() }
        let session = ClaudeCodeSession(config: .codexDefault, customTools: [], runner: p, brand: "Claude")
        var told: [EarlyPart] = []
        _ = try await session.send(TurnInput(userText: ["x"])) { told.append($0) }
        #expect(told == [.trouble(.offline), .trouble(.busy), .trouble(nil)])
        #expect(WorkState.now(running: true, trouble: .offline) == .trouble(.offline))
        #expect(WorkState.now(running: true, paused: true, trouble: .offline) == .paused)
    }

    @Test func aModelTheAccountLacksIsSaidPlainly() {
        guard case .plain(let words) = ClaudeCodeSession.problem("There's an issue with the selected model (x). It may not exist or you may not have access to it.") else { Issue.record("not plain"); return }
        #expect(!words.contains("selected model"))
    }

    private func codexSession(_ s: CodexServer) -> ClaudeCodeSession {
        ClaudeCodeSession(config: .codexDefault, customTools: [], runner: CodexRunner(config: .codexDefault, system: "S", server: s), brand: "Codex")
    }

    @Test func askingAgainAfterCodexExitedWorks() async throws {
        var made: [FakeCodex] = []
        let server = CodexServer(spawn: {
            let c = FakeCodex(); c.turns = Array(repeating: FakeCodex.reply(["one"]) + [FakeCodex.end], count: 2); made.append(c); return c
        }, key: { "sk-test" })
        let session = codexSession(server)
        _ = try await session.send(TurnInput(userText: ["first"]))
        made[0].stop() // Codex exits while nothing runs (an update, a crash)
        try await Task.sleep(for: .milliseconds(100))
        do { #expect(try await session.send(TurnInput(userText: ["second"])).text == ["one"]) } catch { Issue.record("1st follow-up failed: \(error)") }
        do { #expect(try await session.send(TurnInput(userText: ["third"])).text == ["one"]) } catch { Issue.record("2nd follow-up failed: \(error)") }
    }

    /// Answers "config/read" with an error the first time only.
    final class Hiccup: CodexWire {
        let inner = FakeCodex()
        var failures = 1
        var isRunning: Bool { inner.isRunning }
        var lines: AsyncStream<String> { inner.lines }
        func stop() { inner.stop() }
        func write(_ line: String) throws {
            let m = try JSONValue.parse(line)
            if m["method"] == "config/read", failures > 0, let id = m["id"] {
                failures -= 1
                inner.say(["id": id, "error": ["code": -32603, "message": "failed to load configuration"]]); return
            }
            try inner.write(line)
        }
    }
    @Test func oneFailedStartIsNotForever() async throws {
        var starts = 0
        let server = CodexServer(spawn: { starts += 1; let h = Hiccup(); h.failures = starts == 1 ? 1 : 0; return h }, key: { "sk-test" })
        var seen: [BrainStatus] = []
        for _ in 0..<4 { seen.append(await server.status()) }
        #expect(seen.last == .ready, "\(seen), starts: \(starts)")
    }

    @Test func claudeUsageLimitIsSaidPlainly() throws {
        do {
            _ = try ClaudeCodeSession.parseEvents([["type": "result", "subtype": "success", "is_error": true, "result": "You've hit your limit · resets 3pm"]])
        } catch { #expect(!error.localizedDescription.contains("You've hit"), "\(error.localizedDescription)") }
    }

    @Test func oneShotTimeLimitHolds() async throws {
        let (exe, dir) = try fake("sleep 8 &\nsleep 8")
        let t = Date()
        _ = await OneShotProcess.run(executable: exe, arguments: [], directory: dir, environment: [:], timeout: 1)
        #expect(Date().timeIntervalSince(t) < 3, "took \(Date().timeIntervalSince(t)) s")
    }

    final class Mute: CodexWire {
        let inner = FakeCodex()
        var isRunning: Bool { inner.isRunning }
        var lines: AsyncStream<String> { inner.lines }
        func stop() { inner.stop() }
        func write(_ line: String) throws { if try JSONValue.parse(line)["method"] != "thread/start" { try inner.write(line) } }
    }
    @Test func stopWhileCodexStartsIsImmediate() async throws {
        let session = codexSession(CodexServer(spawn: { Mute() }, key: { "sk-test" }))
        let t = Task { try await session.send(TurnInput(userText: ["x"])) }
        try await Task.sleep(for: .milliseconds(300))
        let at = Date(); t.cancel()
        _ = try? await t.value
        #expect(Date().timeIntervalSince(at) < 3, "stop took \(Date().timeIntervalSince(at)) s")
    }

    /// A new Codex conversation is told what the lost one was about.
    @Test func aNewThreadKnowsTheConversation() async throws {
        var made: [FakeCodex] = []
        let server = CodexServer(spawn: {
            let c = FakeCodex(); c.turns = Array(repeating: FakeCodex.reply(["one"]) + [FakeCodex.end], count: 2); made.append(c); return c
        }, key: { "sk-test" })
        let session = codexSession(server)
        _ = try await session.send(TurnInput(userText: ["open the made-up report"]))
        made[0].stop()
        try await Task.sleep(for: .milliseconds(100))
        _ = try await session.send(TurnInput(userText: ["go on"]))
        let sent = made[1].asked("turn/start").map { $0.encodedString() }.joined()
        #expect(sent.contains("open the made-up report") && sent.contains("go on"))
    }

    /// Neither can be resumed: the fresh session is told as well.
    @Test func aSessionThatCannotBeResumedIsToldTheTask() async throws {
        let (exe, dir) = try fake("""
        echo x >> "$(dirname "$0")/starts"
        n=$(wc -l < "$(dirname "$0")/starts")
        case "$*" in *--resume*) exit 1;; esac
        IFS= read -r l; echo "$l" >> "$(dirname "$0")/heard"; \(result)
        [ $n -eq 1 ] && { IFS= read -r l; exit 1; }
        """)
        let p = quick(exe, dir)
        let session = ClaudeCodeSession(config: .codexDefault, customTools: [], runner: p)
        _ = try await session.send(TurnInput(userText: ["open the made-up report"]))
        _ = try await session.send(TurnInput(userText: ["go on"]))
        p.stop()
        let heard = try String(contentsOf: dir.appendingPathComponent("heard"), encoding: .utf8).split(separator: "\n")
        #expect(heard.count == 2 && heard[1].contains("open the made-up report") && heard[1].contains("go on"))
    }

    @MainActor final class Told: ClaudeCodeRunner {
        var replies: [String?]; var soFar: () -> String? = { nil }
        init(_ r: [String?]) { replies = r }
        func carryOn(from soFar: @escaping () -> String?) { self.soFar = soFar }
        func exchange(_ line: String) async throws -> [JSONValue] {
            guard let t = replies.removeFirst() else { throw ProviderError.badResponse("died") }
            return [["type": "assistant", "message": ["content": [["type": "text", "text": .string(t)]]]], ["type": "result", "subtype": "success"]]
        }
    }
    @Test func whatIsToldAgainIsWhole() async throws {
        let runner = Told(["Clicking.\n```json\n{\"calls\":[{\"tool\":\"left_click\",\"coordinate\":[1,2]}]}\n```", "Done", nil])
        let session = ClaudeCodeSession(config: .codexDefault, customTools: [], runner: runner)
        let turn = try await session.send(TurnInput(userText: ["the made-up task"]))
        _ = try await session.send(TurnInput(toolResults: [.text(turn.toolCalls[0], "OK")]))
        _ = try? await session.send(TurnInput(userText: ["one more thing"])) // no answer came
        let told = runner.soFar() ?? ""
        for part in ["the made-up task", "did: left_click", "left_click: OK", "Done", "one more thing"] { #expect(told.contains(part), "\(part)") }
    }

    @Test func aFullConversationIsNotAUsedUpPlan() {
        #expect(!(ClaudeCodeSession.problem("Context limit reached").errorDescription ?? "").contains(say("נגמר השימוש", "run out")))
    }
}
