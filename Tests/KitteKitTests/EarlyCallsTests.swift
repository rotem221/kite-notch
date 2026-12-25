import Foundation
import Testing
@testable import KitteKit

@Suite struct CallStreamReading {
    private func read(_ text: String, piece: Int = 1) -> (calls: [JSONValue], atEnd: [Int], words: String?) {
        var s = CallStream(), out: [JSONValue] = [], at: [Int] = []
        let chars = Array(text)
        for i in stride(from: 0, to: chars.count, by: piece) {
            for c in s.feed(String(chars[i..<min(chars.count, i + piece)])) { out.append(c); at.append(i) }
        }
        return (out, at, s.words)
    }

    @Test(arguments: [1, 3, 7, 1000]) func eachCallAsSoonAsItIsWhole(piece: Int) {
        let text = "ממלא את הטופס\n```json\n{\"calls\": [{\"tool\":\"type\",\"text\":\"a } ] \\\" { ש\"}, {\"tool\":\"left_click\",\"coordinate\":[1, 2]},\n{\"tool\":\"card\",\"x\":{\"y\":[{}]}}]}\n```"
        let r = read(text, piece: piece)
        #expect(r.words == "ממלא את הטופס")
        #expect(r.calls.count == 3)
        #expect(r.calls[0]["text"]?.stringValue == "a } ] \" { ש")
        #expect(r.calls[1]["coordinate"]?.arrayValue?.count == 2)
        if piece == 1 { #expect(r.atEnd[0] < r.atEnd[1] && r.atEnd[2] < text.count - 5) }
    }

    @Test func otherShapesWaitForTheEnd() {
        #expect(read("```json\n[{\"tool\":\"screenshot\"}]\n```").calls.isEmpty)
        #expect(read("```json\n{\"tool\":\"screenshot\"}\n```").calls.isEmpty)
        #expect(read("סיימתי. {\"calls\": [{\"tool\":\"screenshot\"}]}").calls.isEmpty)
        #expect(read("```json\n{\"calls\": [{\"tool\":\"screenshot\"").calls.isEmpty)
        // Broken JSON: nothing after it either.
        #expect(read("```json\n{\"calls\": [{\"tool\":}, {\"tool\":\"screenshot\"}]}").calls.isEmpty)
        // A second block is not read.
        #expect(read("```json\n{\"calls\": [{\"tool\":\"a\"}]}\n```\n```json\n{\"calls\": [{\"tool\":\"b\"}]}\n```").calls.count == 1)
    }
}

/// Replies as Claude Code streams them.
@MainActor private final class StreamingRunner: ClaudeCodeRunner {
    var replies: [[JSONValue]] = []
    var sent: [String] = []
    func exchange(_ line: String) async throws -> [JSONValue] { sent.append(line); return replies.removeFirst() }

    static func pieces(_ text: String) -> [JSONValue] {
        [["type": "stream_event", "event": ["type": "message_start"]],
         ["type": "stream_event", "event": ["type": "content_block_start", "content_block": ["type": "text"]]]]
        + text.map { ["type": "stream_event", "event": ["type": "content_block_delta", "delta": ["type": "text_delta", "text": .string(String($0))]]] }
    }
    static func reply(_ text: String) -> [JSONValue] { pieces(text) + FakeClaudeRunner.reply(text) }
}

@MainActor @Suite struct EarlySession {
    private func run(_ replies: [[JSONValue]]) async throws -> (ModelTurn, [EarlyPart], [String]) {
        let runner = StreamingRunner(); runner.replies = replies
        let s = ClaudeCodeSession(config: .claudeCodeDefault, customTools: [], runner: runner)
        var parts: [EarlyPart] = []
        let turn = try await s.send(TurnInput(userText: ["x"])) { parts.append($0) }
        return (turn, parts, runner.sent)
    }
    private func block(_ keys: String...) -> String {
        "```json\n{\"calls\": [" + keys.map { "{\"tool\":\"key\",\"text\":\"\($0)\"}" }.joined(separator: ",") + "]}\n```"
    }
    private func keys(_ calls: [ToolCall]) -> [String] { calls.map { $0.input["text"]?.stringValue ?? "?" } }

    @Test func toldOnceAndInTheTurnWithTheSameIds() async throws {
        let (turn, parts, _) = try await run([StreamingRunner.reply("שומר\n" + block("a", "b"))])
        #expect(parts == [.words("שומר"), .call(turn.toolCalls[0]), .call(turn.toolCalls[1])])
        #expect(keys(turn.toolCalls) == ["a", "b"])
        #expect(turn.text == ["שומר"] && turn.stopReason == .toolUse)
    }

    @Test func aReplyWrittenAgainRunsNothingTwice() async throws {
        // Broke off after "a" (a retry inside Claude Code), then came whole.
        let cut = StreamingRunner.pieces(String(block("a", "b").prefix(50)))
        let (turn, parts, _) = try await run([cut + StreamingRunner.reply(block("a", "b"))])
        #expect(parts.count == 1)
        #expect(keys(turn.toolCalls) == ["a", "b"])
        // Came back different: only what was already done counts.
        let (other, _, _) = try await run([cut + StreamingRunner.reply(block("c", "d"))])
        #expect(keys(other.toolCalls) == ["a"])
    }

    @Test func anUnreadableRestIsAskedForWithoutTheDoneOnes() async throws {
        let bad = "```json\n{\"calls\": [{\"tool\":\"key\",\"text\":\"a\"}, {\"tool\":\"key\",,}]}\n```"
        let (turn, parts, sent) = try await run([StreamingRunner.reply(bad), StreamingRunner.reply(block("b"))])
        #expect(sent.count == 2 && sent[1].contains("first 1 action was already carried out"))
        #expect(parts.count == 2)
        #expect(keys(turn.toolCalls) == ["a", "b"])
        #expect(Set(turn.toolCalls.map(\.id)).count == 2)
    }

    @Test func aFinalAnswerTellsNothingEarly() async throws {
        let (turn, parts, _) = try await run([StreamingRunner.reply("סיימתי")])
        #expect(parts.isEmpty && turn.toolCalls.isEmpty && turn.stopReason == .endTurn)
    }

    /// The process dies after it began to answer: no silent second run.
    @Test func noRestartOnceItWasAnswering() async throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("kite-early-\(UUID().uuidString)")
        defer { try? FileManager.default.removeItem(at: dir) }
        let script = "read l; echo '{\"type\":\"result\"}'; read l; echo '{\"type\":\"stream_event\",\"event\":{}}'; exit 1"
        let p = ClaudeCodeProcess(executable: URL(fileURLWithPath: "/bin/sh"), arguments: ["-c", script], workingDirectory: dir, key: { "sk-test" })
        _ = try await p.exchange("{}")
        var events = 0
        await #expect(throws: (any Error).self) { _ = try await p.exchange("{}") { _ in events += 1 } }
        #expect(events == 1)
    }
}

/// A model that writes its reply slowly: `script` runs while it "writes".
@MainActor private final class SlowWriter: EarlyModelSession {
    var imageCount: Int { 0 }
    var inputs: [TurnInput] = []
    typealias Script = @MainActor (@escaping (EarlyPart) -> Void) async throws -> ModelTurn
    var script: Script
    init(_ script: @escaping Script) { self.script = script }
    func send(_ input: TurnInput) async throws -> ModelTurn { try await send(input) { _ in } }
    func send(_ input: TurnInput, early: @escaping (EarlyPart) -> Void) async throws -> ModelTurn {
        inputs.append(input)
        return inputs.count == 1 ? try await script(early) : endTurn("סיימתי")
    }
}

@MainActor @Suite struct ActsWhileThinking {
    let input = FakeInput(), delegate = FakeDelegate()
    private let a = call("key", ["text": "a"], id: "1"), b = call("key", ["text": "b"], id: "2"), c = call("key", ["text": "c"], id: "3")

    private func loop(_ s: SlowWriter, policy: SafetyPolicy = SafetyPolicy()) -> AgentLoop {
        AgentLoop(session: s, screen: FakeScreen(), input: input, delegate: delegate, policy: policy, options: AgentOptions(settleDelay: 0))
    }
    private func until(_ ok: () -> Bool) async { for _ in 0..<200 where !ok() { try? await Task.sleep(nanoseconds: 5_000_000) } }

    @Test func theFirstActionDoesNotWaitForTheRest() async {
        let s = SlowWriter { [input, a, b] tell in
            tell(.words("שומר")); tell(.call(a))
            for _ in 0..<200 where input.ops.isEmpty { try? await Task.sleep(nanoseconds: 5_000_000) }
            #expect(input.ops.count == 1) // while it is still writing
            return ModelTurn(text: ["שומר"], toolCalls: [a, b], stopReason: .toolUse)
        }
        let outcome = await loop(s).run("תשמור")
        #expect(outcome == .completed("סיימתי"))
        #expect(input.ops.count == 2)
        #expect(delegate.events.filter { $0 == .assistantText("שומר") }.count == 1)
        #expect(s.inputs[1].toolResults.map(\.toolUseID) == ["1", "2"])
        // One fresh look, on the last result.
        #expect(s.inputs[1].toolResults.last?.content.contains { if case .image = $0 { return true } else { return false } } == true)
    }

    @Test func aDeniedActionStopsTheOnesAfterIt() async {
        delegate.decisions = [.deny(reason: nil)]
        var policy = SafetyPolicy(); policy.everydayWithoutAsking = false
        let risky = call("key", ["text": "cmd+q"], id: "1")
        let s = SlowWriter { [b] tell in
            tell(.call(risky)); tell(.call(b))
            return ModelTurn(toolCalls: [risky, b], stopReason: .toolUse)
        }
        _ = await loop(s, policy: policy).run("close it")
        #expect(delegate.confirmations.count == 1)
        #expect(input.ops.isEmpty)
        #expect(s.inputs[1].toolResults.map(\.isError) == [true, true])
    }

    @Test func stopWhileItWrites() async {
        var l: AgentLoop?
        let s = SlowWriter { [input, a, b, c] tell in
            tell(.call(a))
            for _ in 0..<200 where input.ops.isEmpty { try? await Task.sleep(nanoseconds: 5_000_000) }
            l?.stop()
            tell(.call(b))
            return ModelTurn(toolCalls: [a, b, c], stopReason: .toolUse)
        }
        l = loop(s)
        #expect(await l!.run("go") == .stopped)
        #expect(input.ops.count == 1)
    }

    @Test func aCancelledRunLeavesNothingRunning() async {
        let s = SlowWriter { [input, a, b] tell in
            tell(.call(a))
            for _ in 0..<200 where input.ops.isEmpty { try? await Task.sleep(nanoseconds: 5_000_000) }
            try await Task.sleep(nanoseconds: 5_000_000_000)
            tell(.call(b))
            return ModelTurn(toolCalls: [a, b], stopReason: .toolUse)
        }
        let l = loop(s)
        let run = Task { await l.run("go") }
        await until { !input.ops.isEmpty }
        l.stop(); run.cancel()
        #expect(await run.value == .stopped)
        try? await Task.sleep(nanoseconds: 50_000_000)
        #expect(input.ops.count == 1)
    }

    @Test func whatTheUserSaysHoldsTheRest() async {
        var l: AgentLoop?
        let s = SlowWriter { [input, a, b] tell in
            tell(.call(a))
            for _ in 0..<200 where input.ops.isEmpty { try? await Task.sleep(nanoseconds: 5_000_000) }
            l?.interject("לא, תבטל")
            tell(.call(b))
            return ModelTurn(toolCalls: [a, b], stopReason: .toolUse)
        }
        l = loop(s)
        _ = await l!.run("go")
        #expect(input.ops.count == 1)
        #expect(s.inputs[1].toolResults.last?.isError == true)
        #expect(s.inputs[1].userText.contains { $0.contains("לא, תבטל") })
    }

    /// "תעביר את זה… תשאיר את זה כאן": the reply to the first words must not act.
    @Test func wordsAddedWhileItWroteCancelWhatItWrote() async {
        var l: AgentLoop?
        let look = call("wait", ["duration": 0], id: "0")
        let s = SlowWriter { [a, b] tell in
            l?.note(SpeechIntent.stillSpeaking("תעביר את זה, לא, תשאיר כאן"))
            tell(.call(look)); tell(.call(a)); tell(.call(b))
            return ModelTurn(toolCalls: [look, a, b], stopReason: .toolUse)
        }
        l = loop(s)
        _ = await l!.run("תעביר את זה")
        #expect(input.ops.isEmpty)
        #expect(s.inputs[1].toolResults.map(\.isError) == [false, true, true])
        #expect(s.inputs[1].userText.contains { $0.contains("תשאיר כאן") })
    }

    @Test func itLetsTheUserFinishTheSentence() async {
        var l: AgentLoop?
        delegate.addingWords = true
        let s = SlowWriter { [a] tell in
            tell(.call(a))
            return ModelTurn(toolCalls: [a], stopReason: .toolUse)
        }
        l = loop(s)
        let run = Task { await l!.run("תעביר את זה") }
        try? await Task.sleep(nanoseconds: 200_000_000)
        #expect(input.ops.isEmpty)
        // Nothing new came of it: the step is carried out.
        delegate.addingWords = false
        _ = await run.value
        #expect(input.ops.count == 1)
    }

    @Test func aBrokenReplyTellsWhatWasDone() async {
        let s = SlowWriter { [input, a] tell in
            tell(.call(a))
            for _ in 0..<200 where input.ops.isEmpty { try? await Task.sleep(nanoseconds: 5_000_000) }
            throw ProviderError.silent(minutes: 5)
        }
        let l = loop(s)
        #expect(await l.run("go") == .failed(ProviderError.silent(minutes: 5).localizedDescription))
        #expect(input.ops.count == 1)
        // Going on later, the model hears that it was done.
        _ = await l.run("תמשיך")
        #expect(s.inputs[1].toolResults.map(\.toolUseID) == ["1"])
        #expect(s.inputs[1].toolResults[0].isError == false)
    }
}

@Suite struct LookingAhead {
    @Test func onlyWhatIsStillOnTheScreen() {
        let t = Date(timeIntervalSince1970: 1000)
        func ok(_ age: Double, same: Bool = true, change: Double?) -> Bool {
            EarlyLook.isCurrent(startedAt: t, sameApp: same, lastChange: change.map { t.addingTimeInterval($0) }, now: t.addingTimeInterval(age))
        }
        #expect(ok(0.6, change: -3))
        #expect(!ok(0.6, change: 0.2))       // something changed since
        #expect(!ok(0.6, same: false, change: -3)) // another app
        #expect(!ok(2, change: -3))          // too old
        #expect(ok(0.6, change: nil) && !ok(1, change: nil))
    }

    @Test func aSpinnerIsNotAChangeOfTheScreen() {
        var log = ChangeLog()
        let menu = Date(timeIntervalSince1970: 10), spinner = Date(timeIntervalSince1970: 20)
        log.add(CGRect(x: 0.1, y: 0.1, width: 0.2, height: 0.3), at: menu)
        log.add(CGRect(x: 0.5, y: 0.5, width: 0.02, height: 0.03), at: spinner)
        #expect(log.lastChange(in: nil, area: EarlyLook.smallChange) == menu)
        #expect(log.lastChange(in: nil) == spinner)
    }
}

@Suite struct WaitingForAnOpenedApp {
    @Test func doesNotWaitForAWindowThatWillNotCome() {
        func ready(_ t: TimeInterval?, window: Bool = false, launched: Bool = true, count: Int? = 0, fresh: Bool = false) -> Bool {
            FrontWait.ready(inFrontFor: t, hasWindow: window, launched: launched, windows: count, justLaunched: fresh)
        }
        #expect(ready(0, window: true, count: nil))
        #expect(!ready(nil, window: true))              // not in front
        #expect(ready(0.7) && !ready(0.3))
        #expect(!ready(0.7, fresh: true) && ready(1.3, fresh: true))
        #expect(!ready(2, launched: false))             // still starting
        #expect(!ready(2, count: 1) && !ready(2, count: nil)) // minimised, or no answer
    }
}

@Suite struct HandsStopAnywhereInTheSentence {
    /// The word at which the hands stop, as the sentence comes in.
    private func heldAt(_ sentence: String) -> (String, VoiceCommands.Hold)? {
        let w = sentence.split(separator: " ")
        for n in 1...w.count { if let h = VoiceCommands.holdsHands(w.prefix(n).joined(separator: " ")) { return (String(w[n - 1]), h) } }
        return nil
    }

    @Test func inTheMiddleOfALongSentence() {
        #expect(heldAt("יש לי בעיה עם הצבעים של המצגת הזאת לפני שאתה שולח אותה רגע אני רוצה לבדוק")?.0 == "רגע")
        #expect(heldAt("אני חושב שהמסמך הזה עוד לא מוכן אז תעצור ונבדוק אותו")! == ("תעצור", .strong))
        #expect(heldAt("המצגת לא נראית טוב אז אל תשלח אותה עדיין")! == ("תשלח", .soft))
        #expect(heldAt("המצגת לא נראית טוב אז אל לשלוח אותה עדיין")! == ("לשלוח", .soft))
        #expect(heldAt("the slides look wrong so please don't send them yet")?.1 == .soft)
        #expect(heldAt("שומע תעצור")! == ("תעצור", .strong))
    }

    @Test func otherWordsDoNot() {
        #expect(heldAt("תפתח את הפתקים ותכתוב רשימת קניות של חלב לחם וביצים") == nil)
        #expect(heldAt("אל תשכח להוסיף גם ביצים") == nil)
        #expect(heldAt("אמרתי לו לעצור ליד הבית") == nil)
        #expect(heldAt("תפסיק להקשיב")?.0 != "להקשיב")
    }
}

@Suite struct WorkStartsInTheFlowOfWords {
    @Test func olderWordsThatComeLateAreNoNews() {
        var u = UtteranceTracker()
        #expect(u.flow("תפתח את הפתקים ותכתוב פתק חדש היום") == .startTask("תפתח את הפתקים ותכתוב פתק חדש"))
        #expect(u.pause("תפתח את הפתקים ותכתוב") == .none)
        #expect(u.pause("תפתח את הפתקים ותכתוב פתק חדש היום") != .none)
    }

    /// What a sentence said without a pause gives, word by word.
    private func steps(_ sentence: String) -> [UtteranceTracker.Step] {
        var u = UtteranceTracker(); let w = sentence.split(separator: " ")
        return (1...w.count).map { u.flow(w.prefix($0).joined(separator: " ")) }.filter { $0 != .none }
    }

    @Test func aLongRequestStartsAtItsFirstClearWords() {
        let s = steps("תפתח את הפתקים ותכתוב פתק חדש עם רשימת קניות של חלב לחם וביצים")
        #expect(s.first == .startTask("תפתח את הפתקים ותכתוב"))
        #expect(s.dropFirst().allSatisfy { if case .stillSpeaking = $0 { true } else { false } })
        #expect(s.count == 2)
    }

    @Test func theRestStillArrivesAtTheEnd() {
        var u = UtteranceTracker()
        #expect(u.flow("תפתח את המחשבון ותחשב לי") == .startTask("תפתח את המחשבון ותחשב"))
        #expect(u.end("תפתח את המחשבון ותחשב לי כמה זה") == .finished("תפתח את המחשבון ותחשב לי כמה זה"))
    }

    @Test func shortOrUnclearWordsWait() {
        #expect(steps("תפתח את ספארי").isEmpty)
        #expect(steps("אתה שומע אותי").isEmpty)
        #expect(steps("כן").isEmpty)
    }
}

@Suite struct WordsNotSentYet {
    @Test func onlyWhatCameAfterTheStart() {
        var u = UtteranceTracker()
        #expect(!u.hasUnsent("טוב תעביר את זה"))
        #expect(u.pause("טוב תעביר את זה") == .startTask("טוב תעביר את זה"))
        #expect(!u.hasUnsent("טוב תעביר את זה"))
        #expect(u.hasUnsent("טוב תעביר את זה תשאיר את זה כאן"))
        _ = u.end("טוב תעביר את זה תשאיר את זה כאן")
        #expect(!u.hasUnsent("טוב תעביר את זה תשאיר את זה כאן"))
    }
}
