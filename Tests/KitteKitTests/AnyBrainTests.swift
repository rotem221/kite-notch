import Foundation
import Testing
@testable import KitteKit

@MainActor @Suite struct AnyBrain {
    @Test func oldSettingsStillLoad() throws {
        let old = #"{"kind":"claudeCode","baseURL":"","model":"claude-opus-5-5","apiVersion":"","effort":"medium","maxTokens":16000,"useFallbacks":false,"showThinking":true,"maxImagesInHistory":40,"keepRecentImages":3}"#
        let c = try JSONDecoder().decode(ProviderConfig.self, from: Data(old.utf8))
        #expect(c.kind == .claudeCode && c.model == "claude-opus-5-5")
        #expect(c.quickModel == "claude-sonnet-5-5")
        // A brain Kitte no longer has: back to the usual one, the rest is kept.
        let gone = #"{"maxSteps":7,"authMode":"none","provider":{"kind":"openAICompatible","baseURL":"http://localhost:11434/v1","model":"m"}}"#
        let s = try JSONDecoder().decode(AppSettings.self, from: Data(gone.utf8))
        #expect(s.provider == .claudeCodeDefault && s.maxSteps == 7)
    }

    @Test func searchResultsAreParsed() {
        let html = """
        <a rel="nofollow" class="result__a" href="//duckduckgo.com/l/?uddg=https%3A%2F%2Fwww.example.co.il%2Fguide&amp;rut=x">מדריך &amp; טיפים</a>
        <a class="result__a" href="https://www.youtube.com/watch?v=1">video</a>
        <a class="result__a" href="https://kolzchut.org.il/he/page">כל זכות</a>
        """
        let r = WebResearch.parseResults(html)
        #expect(r.map(\.url.absoluteString) == ["https://www.example.co.il/guide", "https://kolzchut.org.il/he/page"])
        #expect(r.first?.title == "מדריך & טיפים")
    }

    @Test func pageTextSkipsMenusAndScripts() {
        let html = """
        <html><head><script>var x = "לא להופיע בטקסט בשום מקרה כאן";</script></head><body>
        <nav><a>תפריט ראשי של האתר עם הרבה קישורים</a></nav>
        <p>עגבניות שרי צריכות שש עד שמונה שעות שמש ביום כדי לגדול היטב.</p>
        <p>שותלים באביב, בעציץ בקוטר של שלושים סנטימטר לפחות.</p><footer>כל הזכויות שמורות לאתר הזה ולבעליו</footer></body></html>
        """
        let t = WebResearch.readableText(html)
        #expect(t.contains("שש עד שמונה שעות"))
        #expect(t.contains("שותלים באביב"))
        #expect(!t.contains("var x") && !t.contains("תפריט ראשי") && !t.contains("כל הזכויות"))
    }

}

/// The third identical click in a row is not sent.
@MainActor @Suite struct RepeatGuard {
    @Test func thirdSameClickIsRefused() async throws {
        let click: JSONValue = ["coordinate": [100, 50]]
        let session = FakeSession([
            toolTurn(call("left_click", click)), toolTurn(call("left_click", click)), toolTurn(call("left_click", click)),
            endTurn("לא הצלחתי"),
        ])
        let input = FakeInput()
        let loop = AgentLoop(session: session, screen: FakeScreen(), input: input, delegate: FakeDelegate(), policy: SafetyPolicy(),
                             options: AgentOptions(settleDelay: 0, autoScreenshotAfterBatch: false))
        _ = await loop.run("תלחץ")
        let clicks = input.ops.filter { if case .click = $0 { return true } else { return false } }
        #expect(clicks.count == 2)
        #expect(session.inputs.last?.toolResults.first?.isError == true)
    }
}

@MainActor @Suite struct NewTools {
    @Test func riskyMenuItemsGoThroughAClick() {
        #expect(AgentLoop.riskyMenuItem("Move to Trash"))
        #expect(AgentLoop.riskyMenuItem("מחק"))
        #expect(AgentLoop.riskyMenuItem("Quit Safari"))
        #expect(!AgentLoop.riskyMenuItem("New Window"))
        #expect(!AgentLoop.riskyMenuItem("חלון חדש"))
    }
    @Test func toolsAreListed() {
        let names = KitteTools.all.map(\.name)
        #expect(names.contains("choose_menu") && names.contains("look_camera") && names.contains("copy_screen_area"))
        #expect(names[1] == "update_plan" || names.contains("update_plan"))
    }
}


@Suite struct MixedStatusLines {
    @Test func englishSentencesLeaveTheScreen() {
        let r = AgentLoop.splitStatus("Mail 1 → תמיכה. Adding the task, then opening mail 2.  מוסיף משימה לתמיכה.", request: "תעבור על המיילים")
        #expect(r.shown == "מוסיף משימה לתמיכה.")
        #expect(r.aside.contains("Adding the task"))
        #expect(AgentLoop.splitStatus("פותח את Google Chrome.", request: "תפתח כרום").shown == "פותח את Google Chrome.")
        #expect(AgentLoop.splitStatus("Opening Chrome.", request: "open chrome").shown == "Opening Chrome.")
        #expect(AgentLoop.splitStatus("פותח את Google Chrome. ממתין לטעינה.", request: "תפתח כרום").shown == "פותח את Google Chrome. ממתין לטעינה.")
    }
}
