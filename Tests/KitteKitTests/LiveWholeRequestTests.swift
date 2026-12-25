import Foundation
import Testing
@testable import KitteKit

/// With the real brain, on made-up mail (KITTE_LIVE=1; touches no screen).
@MainActor @Suite(.enabled(if: ProcessInfo.processInfo.environment["KITTE_LIVE"] == "1"))
struct LiveWholeRequest {
    private func session(_ tier: RequestTier) throws -> EarlyModelSession {
        var c = ProviderConfig(kind: .claudeCode)
        c.model = "claude-opus-5-6"; c.effort = "medium"
        let choice = tier.choice(base: c)
        c.model = choice.model; c.effort = choice.effort
        let display = DisplayInfo(id: 1, name: "Main", frame: CGRect(x: 0, y: 0, width: 1800, height: 1169), scaleFactor: 2, isMain: true)
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("kite-live-whole")
        return try #require(SessionFactory.make(config: c, system: SystemPrompt.build(contextNotes: [], displays: [display], activeIndex: 0), tools: KitteTools.all, workingDirectory: dir) as? EarlyModelSession)
    }

    @Test func theStrongBrainTakesOverInTheMiddle() async throws {
        let s = try session(.quick)
        let a = try await s.send(TurnInput(userText: ["The user's code word is zebra. Reply only: ok"]))
        s.use(model: "claude-opus-5-6", effort: "medium")
        let b = try await s.send(TurnInput(userText: ["What was the code word? One word."]))
        let c = try await s.send(TurnInput(userText: ["And again? One word."]))
        print("LIVE models:", a.model ?? "?", "→", b.model ?? "?", "→", c.model ?? "?", "|", b.text, c.text)
        #expect(a.model?.contains("sonnet") == true && b.model?.contains("opus") == true && c.model?.contains("opus") == true)
        #expect(b.text.joined().lowercased().contains("zebra") && c.text.joined().lowercased().contains("zebra"))
    }

    static let screen = """
        Screen elements (Microsoft Outlook, window "Inbox"):
        [folder "Inbox" (120,200)] [folder "Drafts" (120,230)] [folder "Archive" (120,260)] [search field (720,52)]
        [message "NOC · IT Alert: Disk space low on SRV-02" (560,200)] [message "דנה · סיכום פגישה" (560,260)]
        [message "NOC · IT Alert: Backup finished with warnings" (560,320)] [message "Monitoring · IT Alert: VPN tunnel down" (560,380)] [message "יואב · ארוחת צהריים" (560,440)]
        """

    /// Said in the middle of preparing a (made-up) post.
    @Test(arguments: [("שומע יש לי בעיה עם התמונות לפני שאתה מפרסם רגע הן נראות מרוחות אז תעצור אל תפרסם עדיין", true),
                      ("התמונות האלה נראות שבורות. ותכין את אותו פוסט גם ב-Instagram", false)])
    func aProblemPointedOutComesFirst(_ said: String, _ stops: Bool) async throws {
        let s = try session(.standard)
        let screen = "Screen elements (Google Chrome, window \"Bakery page\"): [post \"Three winter cakes\" with 3 pictures (560,420)] [picture 1 (430,520)] [picture 2 (560,520)] [picture 3 (690,520)] [button \"New post\" (900,120)] [tab \"Instagram\" (300,20)]"
        let first = try await s.send(TurnInput(userText: ["תכין פוסט חדש עם שלוש התמונות של העוגות מהפוסט האחרון" + SpeechIntent.languageHint(said), screen]))
        let results = first.toolCalls.map { ToolResult(toolUseID: $0.id, toolset: $0.toolset, content: [.text("OK")], isError: false) }
        let t = try await s.send(TurnInput(toolResults: results, userText: ["[The user, while you were working]: " + said, screen]))
        print("LIVE said:", said, "→", t.text.joined(separator: " "), "|", t.toolCalls.map { "\($0.name) \($0.input.encodedString().prefix(120))" })
        #expect(t.text.joined().contains("תמונ"))
        if stops { #expect(t.toolCalls.isEmpty) }
    }

    @Test(arguments: [RequestTier.quick, .deep]) func aMisheardNameIsFoundOnTheScreen(_ tier: RequestTier) async throws {
        for said in ["תפתח לי את המיילים האחרונים של IPL הרץ", "תחפש את כל המיילים שכתוב בכותרת הייתי על הרץ"] {
            let t = try await session(tier).send(TurnInput(userText: [said + SpeechIntent.languageHint(said), Self.screen]))
            let did = t.toolCalls.map { "\($0.name) \($0.input.encodedString())" }.joined(separator: "; ")
            print("LIVE \(tier) \(said) → \(t.text.joined(separator: " ")) | \(did)")
            #expect(!did.contains("ask_user") && !did.contains("IPL") && !did.contains("הרץ"))
            #expect(did.lowercased().contains("alert") || did.contains("560"))
        }
    }
}
