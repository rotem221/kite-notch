import Foundation
import Testing
@testable import KiteKit

@Suite struct LiveSpeechTests {
    @Test func actsOnlyOnAClearStart() {
        #expect(SpeechIntent.isActionable("פתח את המחשבון"))
        #expect(SpeechIntent.isActionable("open the calculator app"))
        #expect(!SpeechIntent.isActionable("פתח את"))            // too short
        #expect(!SpeechIntent.isActionable("open Safari and"))   // hangs on "and"
        #expect(!SpeechIntent.isActionable("תפתח את ספארי ואז"))  // hangs on "ואז"
        #expect(!SpeechIntent.isActionable("stop"))
        #expect(!SpeechIntent.isActionable("כן"))
    }

    @Test func newsMeansMoreOrDifferentWords() {
        #expect(!SpeechIntent.hasNews(sent: "Open Safari.", now: "open safari"))
        #expect(SpeechIntent.hasNews(sent: "open safari", now: "open safari and go to ynet"))
        #expect(SpeechIntent.hasNews(sent: "פתח את ספארי", now: "פתח את כרום"))
        #expect(!SpeechIntent.hasNews(sent: "x", now: ""))
    }

    /// The step in progress finishes; what the brain wrote before it heard the
    /// new words is not carried out, and it decides again.
    @MainActor
    @Test func spokenNotesReachTheBrainBeforeTheNextStep() async {
        let session = FakeSession([
            ModelTurn(toolCalls: [
                ToolCall(id: "a", name: "left_click", toolset: "computer", input: ["coordinate": [10, 10]]),
                ToolCall(id: "b", name: "left_click", toolset: "computer", input: ["coordinate": [20, 20]]),
            ], stopReason: .toolUse),
            ModelTurn(text: ["done"]),
        ])
        let input = FakeInput()
        let loop = AgentLoop(session: session, screen: FakeScreen(), input: input, delegate: FakeDelegate(), policy: SafetyPolicy(),
                             options: AgentOptions(settleDelay: 0, autoScreenshotAfterBatch: false))
        var sent = false
        input.onPerform = { _ in
            if !sent { sent = true; loop.note(SpeechIntent.stillSpeaking("open safari")); loop.note(SpeechIntent.stillSpeaking("open safari and go home")) }
        }
        _ = await loop.run("x")
        let clicks = input.ops.filter { if case .click = $0 { return true } else { return false } }
        #expect(clicks.count == 1)
        let second = session.inputs[1]
        #expect(second.toolResults.map(\.isError) == [false, true])
        // Only the newest note is passed on: it repeats everything said so far.
        #expect(second.userText == [SpeechIntent.stillSpeaking("open safari and go home")])
    }

    @MainActor
    @Test func aClickThatChangedNothingIsReported() async {
        let session = FakeSession([
            ModelTurn(toolCalls: [ToolCall(id: "a", name: "left_click", toolset: "computer", input: ["coordinate": [10, 10]])], stopReason: .toolUse),
            ModelTurn(text: ["ok"]),
        ])
        let screen = FakeScreen()
        screen.screenChanges = false
        let loop = AgentLoop(session: session, screen: screen, input: FakeInput(), delegate: FakeDelegate(), policy: SafetyPolicy(),
                             options: AgentOptions(settleDelay: 0, autoScreenshotAfterBatch: false))
        _ = await loop.run("x")
        let result = session.inputs[1].toolResults.first
        #expect(result?.content.contains { if case .text(let t) = $0 { return t == AgentLoop.noChangeText } else { return false } } == true)
    }

    @Test func newSettingsDefaults() throws {
        let s = try JSONDecoder().decode(AppSettings.self, from: Data("{}".utf8))
        #expect(s.answerStyle == .dark && s.actWhileSpeaking && s.liveScreen)
    }
}
