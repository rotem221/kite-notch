import Foundation
import Testing
@testable import KitteKit

@Suite struct ExperienceTests {
    @Test func endOfConversationPhrases() {
        #expect(VoiceCommands.isEndConversation("זהו"))
        #expect(VoiceCommands.isEndConversation("תודה, זהו"))
        #expect(VoiceCommands.isEndConversation("ביי"))
        #expect(VoiceCommands.isEndConversation("That's all"))
        #expect(!VoiceCommands.isEndConversation("תודה"))
        #expect(!VoiceCommands.isEndConversation("זהו המסמך שאני צריך שתפתח עכשיו"))
        #expect(!VoiceCommands.isEndConversation("פתח את המחשבון"))
    }

    @Test func oldSettingsFilesGetTheNewDefaults() throws {
        let old = #"{"authMode":"none","dryRun":true}"#.data(using: .utf8)!
        let s = try JSONDecoder().decode(AppSettings.self, from: old)
        #expect(s.dryRun)
        #expect(s.soundsEnabled && s.showAgentCursor && s.returnCursor && s.resultCallouts && s.showInScreenCapture)
        #expect(!s.handsFree && !s.showPanelOnLaunch)
        let round = try JSONDecoder().decode(AppSettings.self, from: JSONEncoder().encode(s))
        #expect(round == s)
    }

    @MainActor
    @Test func zoomReportsItsRegion() async {
        // The zoom region (global points) is announced, so the app can place the reply there.
        let delegate = FakeDelegate()
        let session = FakeSession([
            ModelTurn(toolCalls: [ToolCall(id: "z", name: "zoom", toolset: "computer", input: ["region": [0, 0, 100, 50]])], stopReason: .toolUse),
            ModelTurn(text: ["84"]),
        ])
        let loop = AgentLoop(session: session, screen: FakeScreen(), input: FakeInput(), delegate: delegate, policy: SafetyPolicy(),
                             options: AgentOptions(settleDelay: 0, autoScreenshotAfterBatch: false))
        _ = await loop.run("x")
        let regions = delegate.events.compactMap { e -> CGRect? in if case .focusRegion(let r) = e { return r } else { return nil } }
        #expect(regions.count == 1)
        #expect(regions.first?.minX == 100) // the fake display starts at x = 100
        #expect(regions.first?.width == 200) // 100 screenshot px = 200 pt (image is half size)
    }
}
