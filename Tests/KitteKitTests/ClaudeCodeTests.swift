import Foundation
import Testing
@testable import KitteKit

@MainActor
final class FakeClaudeRunner: ClaudeCodeRunner {
    var replies: [[JSONValue]] = []
    var sent: [JSONValue] = []

    func exchange(_ line: String) async throws -> [JSONValue] {
        sent.append(try JSONValue.parse(line))
        return replies.isEmpty ? [] : replies.removeFirst()
    }

    static func reply(_ text: String, usage: JSONValue = ["input_tokens": 10, "output_tokens": 5]) -> [JSONValue] {
        [
            ["type": "system", "subtype": "init"],
            ["type": "assistant", "message": ["model": "claude-opus-5-5", "content": [["type": "thinking", "thinking": ""], ["type": "text", "text": .string(text)]]]],
            ["type": "result", "subtype": "success", "is_error": false, "result": .string(text), "usage": usage],
        ]
    }
}

@MainActor
@Suite struct ClaudeCodeTests {
    @Test func parsesCallsFromJSONBlock() {
        let text = "פותח את התפריט.\n```json\n{\"calls\": [{\"tool\": \"left_click\", \"coordinate\": [10, 20]}, {\"tool\": \"screenshot\"}]}\n```"
        guard case .calls(let visible, let calls) = ClaudeCodeSession.extractCalls(text) else {
            Issue.record("expected calls"); return
        }
        #expect(visible == "פותח את התפריט.")
        #expect(calls.count == 2)
    }

    @Test func bareCallsWithoutFence() {
        let text = "מחפש בגוגל.\n{\"calls\": [{\"tool\": \"open_url\", \"url\": \"https://www.google.com/search?q=1\"}]}"
        guard case .calls(let visible, let calls) = ClaudeCodeSession.extractCalls(text) else {
            Issue.record("expected calls"); return
        }
        #expect(visible == "מחפש בגוגל.")
        #expect(calls.count == 1)
    }

    @Test func bareCallsWithStrayClosingFence() {
        let text = "{\"calls\": [{\"tool\": \"open_url\", \"url\": \"https://x.com\"}]}\n```"
        guard case .calls(_, let calls) = ClaudeCodeSession.extractCalls(text) else {
            Issue.record("expected calls"); return
        }
        #expect(calls.count == 1)
    }

    @Test func noBlockEndsTurn() {
        #expect(ClaudeCodeSession.extractCalls("Done.") == .none(visible: "Done."))
    }

    @Test func badJSONIsInvalid() {
        guard case .invalid = ClaudeCodeSession.extractCalls("```json\n{calls: oops\n```") else {
            Issue.record("expected invalid"); return
        }
    }

    @Test func sessionTranslatesCallsAndResults() async throws {
        let runner = FakeClaudeRunner()
        runner.replies = [
            FakeClaudeRunner.reply("```json\n{\"calls\":[{\"tool\":\"left_click\",\"coordinate\":[5,6]},{\"tool\":\"update_plan\",\"steps\":[]}]}\n```"),
            FakeClaudeRunner.reply("סיימתי."),
        ]
        let session = ClaudeCodeSession(config: .claudeCodeDefault, customTools: KitteTools.all, runner: runner)
        let img = ImagePayload(base64: "AAAA", mediaType: "image/jpeg", width: 100, height: 50)
        let turn = try await session.send(TurnInput(userText: ["task"], images: [img]))
        #expect(turn.stopReason == .toolUse)
        #expect(turn.toolCalls.count == 2)
        #expect(turn.toolCalls[0].name == "left_click")
        #expect(turn.toolCalls[0].toolset == "computer")
        #expect(turn.toolCalls[0].input["coordinate"]?.arrayValue?.count == 2)
        #expect(turn.toolCalls[0].input["tool"] == nil)
        #expect(turn.toolCalls[1].name == "update_plan")
        #expect(turn.toolCalls[1].toolset == nil)
        #expect(turn.usage?.inputTokens == 10)
        #expect(session.imageCount == 1)

        let first = runner.sent[0]["message"]?["content"]?.arrayValue ?? []
        #expect(first.contains { $0["type"] == "image" })

        let results = [
            ToolResult(toolUseID: turn.toolCalls[0].id, toolset: "computer", content: [.text("ok"), .image(img)]),
            ToolResult(toolUseID: turn.toolCalls[1].id, toolset: nil, content: [.text("bad")], isError: true),
        ]
        let done = try await session.send(TurnInput(toolResults: results))
        #expect(done.stopReason == .endTurn)
        #expect(done.text == ["סיימתי."])
        let second = runner.sent[1]["message"]?["content"]?.arrayValue ?? []
        let resultText = second.first?["text"]?.stringValue ?? ""
        #expect(resultText.contains("left_click: ok"))
        #expect(resultText.contains("update_plan ERROR: bad"))
        #expect(second.contains { $0["type"] == "image" })
    }

    @Test func asksAgainAfterUnreadableBlock() async throws {
        let runner = FakeClaudeRunner()
        runner.replies = [
            FakeClaudeRunner.reply("```json\n{oops\n```"),
            FakeClaudeRunner.reply("```json\n{\"calls\":[{\"tool\":\"screenshot\"}]}\n```"),
        ]
        let session = ClaudeCodeSession(config: .claudeCodeDefault, customTools: [], runner: runner)
        let turn = try await session.send(TurnInput(userText: ["x"]))
        #expect(turn.toolCalls.map(\.name) == ["screenshot"])
        #expect(runner.sent.count == 2)
        #expect(turn.usage?.inputTokens == 20)
    }

    @Test func errorResultThrows() async {
        let runner = FakeClaudeRunner()
        runner.replies = [[["type": "result", "subtype": "success", "is_error": true, "result": "Claude AI usage limit reached"]]]
        let session = ClaudeCodeSession(config: .claudeCodeDefault, customTools: [], runner: runner)
        await #expect(throws: ProviderError.self) { try await session.send(TurnInput(userText: ["x"])) }
    }

    @Test func argumentsDisableClaudeCodeTools() {
        let args = ClaudeCodeProcess.arguments(config: .claudeCodeDefault, system: "S")
        let i = try? #require(args.firstIndex(of: "--tools"))
        #expect(i.map { args[$0 + 1] } == "")
        #expect(args.contains("--strict-mcp-config"))
        #expect(args.contains("--disable-slash-commands"))
        #expect(args.contains(ProviderConfig.claudeCodeDefault.model))
    }
}


@Suite struct WaitAndResume {
    @Test func waitPauses() {
        #expect(VoiceCommands.isWait("רגע, חכה"))
        #expect(VoiceCommands.isWait("לא רגע"))
        #expect(VoiceCommands.isWait("wait"))
        #expect(!VoiceCommands.isWait("רגע, תפתח לי במקום זה את הספארי"))
    }

    @Test func resumeGoesOn() {
        #expect(VoiceCommands.isResume("תמשיך"))
        #expect(VoiceCommands.isResume("אוקיי המשך"))
        #expect(!VoiceCommands.isResume("תפתח את המחשבון"))
    }
}


@Suite struct GoOnAfterAnswer {
    @Test func continueAfterTaskIsForKitte() {
        let c = AddressContext(afterTask: true)
        #expect(Addressee.decide("תמשיך", context: c) == .addressed("תמשיך"))
        #expect(Addressee.decide("אוקיי תמשיך הלאה", context: c) == .addressed("אוקיי תמשיך הלאה"))
        #expect(Addressee.decide("continue", context: c) == .addressed("continue"))
    }

    @Test func roomTalkStillIgnored() {
        let c = AddressContext(afterTask: true)
        if case .addressed = Addressee.decide("סידור של הארון שלה בצורה נכונה", context: c) { Issue.record("room talk taken as a request") }
        if case .addressed = Addressee.decide("תמשיך", context: AddressContext()) { Issue.record("continue with no task taken") }
    }
}


@Suite struct FasterAnswers {
    @Test func anchorLineIsSplitOff() {
        let (r, text) = AgentLoop.splitAnchor("@100,200,300,260\n# 492")
        #expect(r == CGRect(x: 100, y: 200, width: 200, height: 60))
        #expect(text == "# 492")
        let (none, same) = AgentLoop.splitAnchor("# 492")
        #expect(none == nil && same == "# 492")
    }
}

@Suite struct RequestInsideRoomTalk {
    let ctx = AddressContext(engaged: true, inCall: false, awaitingAnswer: false, appNames: ["calculator", "מחשבון"], awaitingYesNo: false, afterTask: false)

    @Test func requestAtTheEndOfLongTalkIsFound() {
        let talk = "ואז הוא אמר שהם יגיעו מחר בבוקר אבל לא ידע בדיוק באיזו שעה כי הרכבת מתעכבת. בכל מקרה נראה מה יהיה. תפתח את המחשבון ותחשב שבע כפול שש."
        guard case .addressed(let t) = Addressee.decideWithTail(talk, context: ctx) else { Issue.record("not found"); return }
        #expect(t.contains("המחשבון"))
        #expect(!t.contains("הרכבת"))
    }

    @Test func plainLongTalkStaysIgnored() {
        let talk = "ואז הוא אמר שהם יגיעו מחר בבוקר אבל לא ידע בדיוק באיזו שעה כי הרכבת מתעכבת. בכל מקרה נראה מה יהיה אחר כך כשנדבר שוב."
        if case .addressed = Addressee.decideWithTail(talk, context: ctx) { Issue.record("room talk taken as a request") }
    }
}

@MainActor @Suite struct NoMarkupOnScreen {
    @Test func toolMarkupIsNotShown() {
        let reply = "<invoke name=\"computer\">\n</invoke>\n</invoke>\n```json\n{\"calls\": [{\"tool\": \"screenshot\"}]}\n```"
        guard case .calls(let visible, let calls) = ClaudeCodeSession.extractCalls(reply) else { Issue.record("no calls"); return }
        #expect(visible.isEmpty)
        #expect(calls.count == 1)
    }

    @Test func plainWordsStay() {
        #expect(ClaudeCodeSession.stripMarkup("מגדיל את המילה") == "מגדיל את המילה")
        #expect(ClaudeCodeSession.stripMarkup("<invoke name=\"x\">\nסיימתי") == "סיימתי")
    }

    /// "Write hello, big, on the screen": the quick brain wrote the call as
    /// markup, nothing was shown but a small empty block (the fence left over).
    @Test func callsWrittenAsMarkupAreCalls() {
        func read(_ t: String) -> ClaudeCodeSession.Extracted { ClaudeCodeSession.extractCalls(t, tools: KitteTools.all) }
        #expect(read("\n<invoke name=\"show_card\">\n<parameter name=\"text\">שלום</parameter>\n<parameter name=\"font_size\">120</parameter>\n</invoke>\n```")
                == .calls(visible: "", [["tool": "show_card", "text": "שלום", "font_size": 120]]))
        // Numbers and points are numbers; what is typed stays words.
        #expect(read("רגע.\n```xml\n<invoke name=\"left_click\">\n<parameter name=\"coordinate\">[640, 412]</parameter>\n</invoke>\n<invoke name=\"type\">\n<parameter name=\"text\">12</parameter>\n</invoke>\n```")
                == .calls(visible: "רגע.", [["tool": "left_click", "coordinate": [640, 412]], ["tool": "type", "text": "12"]]))
        // Cut in the middle, or a tool there is not: asked for again.
        #expect(read("<invoke name=\"wait\">\n<parameter name=\"duration\">2") == .invalid("the calls were not written as json"))
        if case .invalid = read("<invoke name=\"bash\">\n<parameter name=\"command\">ls</parameter>\n</invoke>") {} else { Issue.record("an unknown tool") }
        // One told about earlier in the answer is not done with the last.
        #expect(read("Written so:\n<invoke name=\"key\">\n<parameter name=\"text\">cmd+q</parameter>\n</invoke>\nThat one closes. Now I look.\n<invoke name=\"screenshot\">\n</invoke>")
                == .calls(visible: "Written so:\nThat one closes. Now I look.", [["tool": "screenshot"]]))
        // Told about in an answer: words.
        if case .none = read("כותבים <invoke name=\"wait\"></invoke> ואז ממשיכים לשורה הבאה.") {} else { Issue.record("only words") }
        #expect(ClaudeCodeSession.stripMarkup("<invoke name=\"x\">\n</invoke>\n```") == "")
    }
}

@MainActor @Suite struct HebrewStatusLines {
    @Test func latinInitialBecomesHebrew() {
        #expect(ClaudeCodeSession.fixLatinInitials("Kותב בסוף השורה") == "כותב בסוף השורה")
        #expect(ClaudeCodeSession.fixLatinInitials("Lחוץ שוב") == "לחוץ שוב")
    }

    @Test func realWordsStay() {
        #expect(ClaudeCodeSession.fixLatinInitials("פותח את Chrome ואת Outlook") == "פותח את Chrome ואת Outlook")
        #expect(ClaudeCodeSession.fixLatinInitials("A+ ו-A−") == "A+ ו-A−")
    }
}

@Suite struct ListenAndLookCommands {
    @Test func stopListeningIsNotAStop() {
        #expect(VoiceCommands.isStopListening("תפסיק להקשיב"))
        #expect(VoiceCommands.isStopListening("לא, תפסיק להקשיב לי"))
        #expect(!VoiceCommands.isStop("תפסיק להקשיב"))
        #expect(VoiceCommands.isStop("תפסיק"))
    }

    @Test func stopLooking() {
        #expect(VoiceCommands.isStopLooking("תפסיק להסתכל"))
        #expect(VoiceCommands.isStopLooking("אל תסתכל רגע"))
        #expect(!VoiceCommands.isStop("תפסיק להסתכל"))
        #expect(VoiceCommands.isLookAgain("אפשר להסתכל"))
        #expect(!VoiceCommands.isStopLooking("אפשר להסתכל"))
    }
}

@Suite struct LineSplitting {
    @Test func splitsAcrossChunks() {
        let b = LineBuffer()
        #expect(b.append(Data("{\"a\":1}\n{\"b\"".utf8)) == ["{\"a\":1}"])
        #expect(b.append(Data(":2}\nשלום\n".utf8)) == ["{\"b\":2}", "שלום"])
        #expect(b.append(Data("tail".utf8)).isEmpty)
        #expect(b.flush() == "tail")
        #expect(b.flush() == nil)
    }
}

@Suite struct ProgressNotes {
    @Test func stalledLines() {
        #expect(AgentLoop.isProgressNote("אני מסתכל על סרגל הלשוניות."))
        #expect(AgentLoop.isProgressNote("בודק את הדף…"))
        #expect(AgentLoop.isProgressNote("Let me check the tabs"))
    }

    @Test func answersAreNotStalls() {
        #expect(!AgentLoop.isProgressNote("סיימתי"))
        #expect(!AgentLoop.isProgressNote("הסופר פותח ב-8:00"))
        #expect(!AgentLoop.isProgressNote("עכשיו בירושלים מעונן, 13 מעלות"))
        #expect(!AgentLoop.isProgressNote("הלשונית נסגרה"))
    }
}

@MainActor @Suite struct OldSessions {
    @Test func folderNameMatchesClaudeCode() {
        let dir = URL(fileURLWithPath: "/Users/me/Library/Application Support/Kite/claude-code")
        #expect(ClaudeCodeProcess.projectFolderName(for: dir) == "-Users-me-Library-Application-Support-Kite-claude-code")
    }
}
