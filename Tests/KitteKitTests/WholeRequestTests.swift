import Testing
import Foundation
@testable import KitteKit

/// A long spoken request starts on its first words; Kitte still does, and
/// remembers, all of it.
@MainActor @Suite struct WholeRequestTests {
    final class SwitchingSession: ModelSession {
        var turns: [ModelTurn]
        var log: [String] = []
        var inputs: [TurnInput] = []
        var imageCount: Int { 0 }
        init(_ turns: [ModelTurn]) { self.turns = turns }
        func send(_ input: TurnInput) async throws -> ModelTurn {
            inputs.append(input)
            log.append("send")
            return turns.isEmpty ? ModelTurn(text: ["(no more turns)"], stopReason: .endTurn) : turns.removeFirst()
        }
        func use(model: String, effort: String) { log.append("\(model) \(effort)") }
    }

    static let first = "תיכנס ל-Outlook שלי תפתח אותו"
    static let whole = "תיכנס ל-Outlook שלי תפתח אותו תעבור על המיילים מהיום תשים דגל על מה שצריך טיפול ותוסיף משימות"
    private func click(_ id: String) -> ModelTurn {
        ModelTurn(toolCalls: [ToolCall(id: id, name: "left_click", toolset: "computer", input: ["coordinate": [10, 10]])], stopReason: .toolUse)
    }
    private func loop(_ session: ModelSession, _ input: FakeInput = FakeInput()) -> AgentLoop {
        AgentLoop(session: session, screen: FakeScreen(), input: input, delegate: FakeDelegate(), policy: SafetyPolicy(),
                  options: AgentOptions(settleDelay: 0, autoScreenshotAfterBatch: false))
    }

    @Test func theLookBackIsOverTheWholeSentence() async {
        let session = SwitchingSession([click("a"), click("b"), click("c"), click("d"), ModelTurn(text: ["סיימתי"], stopReason: .endTurn), ModelTurn(text: ["="], stopReason: .endTurn)])
        let input = FakeInput()
        let l = loop(session, input)
        var said = false
        input.onPerform = { _ in if !said { said = true; l.note(SpeechIntent.finished(Self.whole), said: Self.whole) } }
        #expect(await l.run(SpeechIntent.earlyTask(Self.first)) == .completed("סיימתי"))
        let back = session.inputs.last?.userText.joined() ?? ""
        #expect(back.contains("look back") && back.contains(Self.whole))
    }

    @Test func aSilentReplyInTheMiddleDoesNotEndTheWork() async {
        let session = SwitchingSession([click("a"), ModelTurn(text: ["-"], stopReason: .endTurn), click("b"), ModelTurn(text: ["סיימתי"], stopReason: .endTurn), ModelTurn(text: ["="], stopReason: .endTurn)])
        #expect(await loop(session).run(Self.whole) == .completed("סיימתי"))
        #expect(session.inputs[2].userText.joined().contains("in the middle of a task"))
    }

    @Test func wordsForSomeoneElseStillEndQuietly() async {
        let atOnce = SwitchingSession([ModelTurn(text: ["-"], stopReason: .endTurn)])
        #expect(await loop(atOnce).run("דני בוא הנה רגע") == .completed(""))
        #expect(atOnce.inputs.count == 1)
        // Called by its name, nobody is met with silence.
        let forKitte = SwitchingSession([ModelTurn(text: ["-"], stopReason: .endTurn), click("a"), ModelTurn(text: ["פתחתי"], stopReason: .endTurn)])
        let named = loop(forKitte)
        named.called = true
        #expect(await named.run("תפתח את זה") == .completed("פתחתי"))
        // Nor somebody who says it again; and a second "-" is taken for what it is.
        let again = SwitchingSession((1...3).map { _ in ModelTurn(text: ["-"], stopReason: .endTurn) } + [ModelTurn(text: ["סיימתי"], stopReason: .endTurn)])
        let same = loop(again)
        _ = await same.run("תפתח את זה")
        #expect(again.inputs.count == 1)
        _ = await same.run("תפתח את זה")
        #expect(again.inputs.count == 3)
        // Other words, to other people, are no second try.
        let room = SwitchingSession((1...3).map { _ in ModelTurn(text: ["-"], stopReason: .endTurn) })
        let talk = loop(room)
        _ = await talk.run("דנה תביאי לי מים מהמטבח")
        _ = await talk.run("יוסי מתי הפגישה של מחר")
        #expect(room.inputs.count == 2)
        let afterAStep = SwitchingSession([click("a"), ModelTurn(text: ["-"], stopReason: .endTurn), ModelTurn(text: ["-"], stopReason: .endTurn)])
        #expect(await loop(afterAStep).run("דני תפתח רגע") == .completed(""))
        #expect(afterAStep.inputs.count == 3)
    }

    @Test func aStrongerBrainTakesOverBeforeTheNextCall() async {
        let session = SwitchingSession([click("a"), click("b"), ModelTurn(text: ["-"], stopReason: .endTurn)])
        let input = FakeInput()
        let l = loop(session, input)
        var said = false
        input.onPerform = { _ in if !said { said = true; l.use(model: "strong", effort: "medium") } }
        _ = await l.run(Self.first)
        #expect(session.log.prefix(3) == ["send", "strong medium", "send"])
        #expect(session.log.filter { $0.hasPrefix("strong") }.count == 1)
    }

    @Test func theFullRequestAsksForTheStrongBrain() {
        #expect(RequestTier.classify(Self.first) == .quick)
        #expect(RequestTier.classify(Self.whole).rank > RequestTier.quick.rank)
        #expect(RequestTier.classify(Self.whole) == .deep)
    }

    @Test func theFlagsFollowTheModel() {
        #expect(ClaudeCodeProcess.switched(["-p", "--model", "a", "--effort", "low"], model: "b", effort: "medium") == ["-p", "--model", "b", "--effort", "medium"])
        #expect(ClaudeCodeProcess.switched(["-p"], model: "b", effort: "") == ["-p", "--model", "b"])
    }

    @Test func shortTermMemoryKeepsAllOfIt() {
        var m = ShortTermMemory()
        m.begin(Self.first)
        m.said(Self.whole)
        m.end(.done, lastStep: nil, reply: "סיימתי")
        #expect(m.recap()?.contains(Self.whole) == true)
        m.said("אחר")  // nothing runs: nothing changes
        #expect(m.entries.last?.request == Self.whole)
    }

    @Test func namesOnTheScreenAreToldToTheRecognizer() {
        func e(_ s: String, _ role: String = "text") -> UIElement { UIElement(role: role, label: s, frame: .zero) }
        let names = ScreenNames.pick(UISnapshot(app: "Outlook", window: "", url: nil, elements: [
            e("IT Alert: דיסק מלא בשרת"), e("תיקייה Backup Reports"), e("IT ALERT"), e("a long line of plain english words that is not a name"), e("Safari", "dock item"), e("2026-12-23"),
        ]))
        #expect(names == ["IT Alert", "Backup Reports"])
    }

    @Test func aLoneFenceIsNotShown() {
        #expect(ClaudeCodeSession.stripMarkup("```\n") == "")
        #expect(ClaudeCodeSession.stripMarkup("```json") == "")
        #expect(ClaudeCodeSession.stripMarkup("```\nls\n```") == "```\nls\n```")
    }

    @Test func chatsWhereSpeechIsDictated() {
        #expect(Addressee.isChatApp("com.anthropic.claudefordesktop"))
        #expect(Addressee.isChatApp("net.whatsapp.WhatsApp"))
        #expect(!Addressee.isChatApp("com.microsoft.Outlook"))
        #expect(!Addressee.isChatApp(nil))
    }
}
