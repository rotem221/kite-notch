import Foundation
import Testing
@testable import KitteKit

/// Plays Codex: answers what it is asked, and tells the events of each turn.
@MainActor final class FakeCodex: CodexWire {
    var isRunning = true
    let lines: AsyncStream<String>
    private let feed: AsyncStream<String>.Continuation
    var got: [JSONValue] = []
    /// What each turn does, in order.
    var turns: [[JSONValue]] = []
    var account: JSONValue = ["type": "apiKey"]
    private var threads = 0

    init() { (lines, feed) = AsyncStream.makeStream() }

    func say(_ message: JSONValue) { feed.yield(message.encodedString()) }
    func stop() { isRunning = false; feed.finish() }
    func asked(_ method: String) -> [JSONValue] { got.filter { $0["method"]?.stringValue == method }.compactMap { $0["params"] } }

    func write(_ line: String) throws {
        let m = try JSONValue.parse(line)
        got.append(m)
        guard let id = m["id"], let method = m["method"]?.stringValue else { return }
        var answer: JSONValue = [:]
        switch method {
        case "config/read": answer = ["config": ["mcp_servers": ["shop": ["command": "x"]]]]
        case "account/read": answer = ["account": account, "requiresOpenaiAuth": true]
        case "model/list": answer = ["data": [["id": "big", "displayName": "Big", "isDefault": true], ["id": "gpt-terra", "displayName": "Terra"], ["id": "old", "hidden": true], ["id": "words", "inputModalities": ["text"]]]]
        case "thread/start": threads += 1; answer = ["thread": ["id": .string("t\(threads)")], "model": m["params"]?["model"] ?? "big"]
        case "turn/start": answer = ["turn": ["id": "turn1"]]
        default: break
        }
        say(["id": id, "result": answer])
        if method == "turn/start", !turns.isEmpty { turns.removeFirst().forEach(say) }
    }

    static func event(_ method: String, _ params: [String: JSONValue] = [:], thread: String = "t1") -> JSONValue {
        ["method": .string(method), "params": .object(params.merging(["threadId": .string(thread)]) { a, _ in a })]
    }
    static let end = event("turn/completed", ["turn": ["id": "turn1", "status": "completed"]])
    static func reply(_ pieces: [String]) -> [JSONValue] {
        [event("item/started", ["item": ["type": "agentMessage", "id": "m"]])]
            + pieces.map { event("item/agentMessage/delta", ["delta": .string($0)]) }
            + [event("item/completed", ["item": ["type": "agentMessage", "id": "m", "text": .string(pieces.joined())]]),
               event("thread/tokenUsage/updated", ["tokenUsage": ["last": ["inputTokens": 100, "cachedInputTokens": 80, "outputTokens": 7]]])]
    }
}

@MainActor @Suite struct CodexTests {
    let codex = FakeCodex()
    var server: CodexServer { CodexServer(spawn: { codex }, key: { "sk-test" }) }

    func session(_ server: CodexServer, model: String = "") -> (ClaudeCodeSession, CodexRunner) {
        var config = ProviderConfig.codexDefault
        config.model = model
        let runner = CodexRunner(config: config, system: "SYSTEM", server: server)
        return (ClaudeCodeSession(config: config, customTools: [], runner: runner, brand: "Codex"), runner)
    }

    let click = "לוחץ.\n```json\n{\"calls\": [{\"tool\": \"left_click\", \"coordinate\": [10, 20]}]}\n```"

    @Test func aTurnBecomesActionsAsTheyAreWritten() async throws {
        codex.turns = [FakeCodex.reply([String(click.prefix(70)), String(click.dropFirst(70))]) + [FakeCodex.end]]
        let server = server, (session, _) = session(server)
        var early: [ToolCall] = []
        let picture = ImagePayload(base64: "QUJD", mediaType: "image/png", width: 5, height: 5)
        let turn = try await session.send(TurnInput(userText: ["תלחץ"], images: [picture])) { if case .call(let c) = $0 { early.append(c) } }
        #expect(turn.text == ["לוחץ."])
        #expect(turn.toolCalls.map(\.name) == ["left_click"] && early.count == 1)
        #expect(turn.usage?.inputTokens == 20 && turn.usage?.cacheReadTokens == 80 && turn.usage?.outputTokens == 7)
        #expect(turn.model == "big")
        let input = codex.asked("turn/start").first?["input"]?.arrayValue ?? []
        #expect(input.map { $0["type"]?.stringValue } == ["text", "image"])
        #expect(input.last?["url"]?.stringValue == "data:image/png;base64,QUJD" && input.last?["detail"]?.stringValue == "original")
    }

    @Test func codexStartsWithoutToolsOfItsOwn() async throws {
        codex.turns = [FakeCodex.reply(["שלום"]) + [FakeCodex.end]]
        let server = server, (session, _) = session(server)
        _ = try await session.send(TurnInput(userText: ["היי"]))
        let start = try #require(codex.asked("thread/start").first)
        #expect(start["baseInstructions"] == "SYSTEM" && start["ephemeral"] == true && start["sandbox"] == "read-only")
        #expect(start["approvalPolicy"] == "never" && start["environments"] == [] && start["dynamicTools"] == [])
        #expect(start["config"]?["mcp_servers"]?["shop"]?["enabled"] == false && start["config"]?["web_search"] == "disabled")
        #expect(start["model"] == nil)
        for web in [false, true] { #expect(CodexServer.arguments(web: web).contains("features.shell_tool=false")) }
    }

    @Test func requestsToBeAllowedSomethingAreRefused() async throws {
        codex.turns = [[["id": 77, "method": "item/commandExecution/requestApproval", "params": ["threadId": "t1"]]] + FakeCodex.reply(["שלום"]) + [FakeCodex.end]]
        let server = server, (session, _) = session(server)
        _ = try await session.send(TurnInput(userText: ["היי"]))
        #expect(codex.got.contains { $0["id"] == 77 && $0["error"] != nil && $0["result"] == nil })
    }

    @Test func aToolOfItsOwnStopsTheTurn() async throws {
        codex.turns = [[FakeCodex.event("item/started", ["item": ["type": "commandExecution", "command": "ls"]])]]
        let server = server, (session, _) = session(server)
        await #expect(throws: ProviderError.self) { _ = try await session.send(TurnInput(userText: ["היי"])) }
        for _ in 0..<50 where codex.asked("turn/interrupt").isEmpty { try await Task.sleep(for: .milliseconds(10)) }
        #expect(codex.asked("turn/interrupt").first?["turnId"] == "turn1")
    }

    @Test func stoppingInterruptsAndTheConversationGoesOn() async throws {
        codex.turns = [[], FakeCodex.reply(["ממשיך"]) + [FakeCodex.end]]
        let server = server, (session, _) = session(server)
        let first = Task { try await session.send(TurnInput(userText: ["משימה"])) }
        for _ in 0..<100 where codex.asked("turn/start").isEmpty { try await Task.sleep(for: .milliseconds(10)) }
        first.cancel()
        await #expect(throws: CancellationError.self) { _ = try await first.value }
        #expect(try await session.send(TurnInput(userText: ["תמשיך"])).text == ["ממשיך"])
        #expect(codex.asked("turn/interrupt").count == 1)
        #expect(codex.asked("thread/start").count == 1)
    }

    @Test func anAnswerWrittenAgainDoesNotActTwice() async throws {
        codex.turns = [[FakeCodex.event("item/started", ["item": ["type": "agentMessage"]]), FakeCodex.event("item/agentMessage/delta", ["delta": .string(click)]),
                        FakeCodex.event("error", ["willRetry": true, "error": ["message": "dropped"]])] + FakeCodex.reply([click]) + [FakeCodex.end]]
        let server = server, (session, _) = session(server)
        var early = 0
        let turn = try await session.send(TurnInput(userText: ["תלחץ"])) { if case .call = $0 { early += 1 } }
        #expect(early == 1 && turn.toolCalls.count == 1)
    }

    @Test func troubleIsSaidPlainly() async throws {
        codex.turns = [[FakeCodex.event("turn/completed", ["turn": ["id": "turn1", "status": "failed", "error": ["message": "limit", "codexErrorInfo": "usageLimitExceeded"]]])]]
        let server = server, (session, _) = session(server)
        do { _ = try await session.send(TurnInput(userText: ["היי"])); Issue.record("expected an error") } catch {
            #expect((error as? ProviderError)?.errorDescription == BrainKey.empty(.codex).errorDescription)
        }
    }

    @Test func codexExitingEndsTheWait() async throws {
        codex.turns = [[]]
        let server = server, (session, _) = session(server)
        let task = Task { try await session.send(TurnInput(userText: ["משימה"])) }
        for _ in 0..<100 where codex.asked("turn/start").isEmpty { try await Task.sleep(for: .milliseconds(10)) }
        codex.stop()
        await #expect(throws: ProviderError.self) { _ = try await task.value }
    }

    @Test func aWaitingThreadIsUsedOnce() async throws {
        codex.turns = [FakeCodex.reply(["א"]) + [FakeCodex.end]]
        let server = server
        server.prewarm(.init(system: "SYSTEM", model: ""))
        for _ in 0..<100 where codex.asked("thread/start").isEmpty { try await Task.sleep(for: .milliseconds(10)) }
        try await Task.sleep(for: .milliseconds(50))
        _ = try await session(server).0.send(TurnInput(userText: ["היי"]))
        #expect(codex.asked("thread/start").count == 1)
    }

    @Test func theAccountAndItsModels() async throws {
        let server = server
        #expect(await server.status() == .ready)
        #expect(await server.models().map(\.id) == ["big", "gpt-terra"])
        #expect(await server.resolve(CodexServer.quickModel) == "gpt-terra")
        #expect(await server.resolve("") == nil)
        // The key goes in before anything else is asked, once.
        #expect(codex.asked("account/login/start") == [["type": "apiKey", "apiKey": "sk-test"]])
        #expect(CodexServer.arguments().contains("cli_auth_credentials_store=\"ephemeral\""))
    }

    @Test func withNoKeyNothingStarts() async {
        let server = CodexServer(spawn: { Issue.record("Codex was started"); return codex }, key: { nil })
        #expect(await server.status() == .noKey)
        await #expect(throws: ProviderError.self) { _ = try await session(server).0.send(TurnInput(userText: ["היי"])) }
    }

    /// Codex would go on trying a refused key for most of a minute.
    @Test func aRefusedKeyEndsAtOnce() async {
        let error: JSONValue = ["message": "Reconnecting... 2/5", "codexErrorInfo": ["responseStreamDisconnected": ["httpStatusCode": 401]]]
        codex.turns = [[FakeCodex.event("error", ["willRetry": true, "error": error])]]
        let server = server
        do {
            _ = try await session(server).0.send(TurnInput(userText: ["היי"]))
            Issue.record("it went on")
        } catch { #expect((error as? ProviderError)?.errorDescription == BrainKey.refused(.codex).errorDescription) }
        #expect(CodexRunner.explained(["message": "You exceeded your current quota, please check your plan"]).errorDescription == BrainKey.empty(.codex).errorDescription)
        #expect(!CodexRunner.badKey(["codexErrorInfo": ["httpConnectionFailed": ["httpStatusCode": 503]]]))
    }

    @Test func settingsKeepTheChoice() throws {
        let data = try JSONEncoder().encode(ProviderConfig.codexDefault)
        #expect(try JSONDecoder().decode(ProviderConfig.self, from: data) == .codexDefault)
        #expect(RequestTier.quick.choice(base: .codexDefault).model == CodexServer.quickModel)
        #expect(RequestTier.deep.choice(base: .codexDefault).model == "")
    }
}
