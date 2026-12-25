import Foundation
import Testing
@testable import KitteKit

/// What the last review before the trial found.
@Suite struct ReadyReviewTests {
    @Test(arguments: ["תן לי דוגמאות", "תראה לי דוגמאות", "give me examples", "open the guide", "start the tour"])
    func wordsAboutTheAnswerOrThePageGoToTheBrain(_ t: String) { #expect(GuideTalk.asks(t) == nil) }

    @Test(arguments: ["תלמד איך אני כותב ותענה לו בסגנון שלי", "learn how I write from my sent mails and draft an answer", "תלמד איך אני כותב מתוך המיילים שלי", "watch how I name files, then rename these"])
    func moreThanADemonstration(_ t: String) { #expect(TeachingTalk.begins(t) == nil) }

    @Test func numbersThatMayBePersonal() {
        for t in ["123456782", "12-345678-2", "4580 1234 5678 9012", "0521234567", "052-123-4567"] { #expect(Memory.hasPersonalNumber(t), "\(t)") }
        for t in ["2026-12-24", "24-12-2026", "השקיה 14-20 בדצמבר", "1500000", "10:30", "דוח 2026"] { #expect(!Memory.hasPersonalNumber(t), "\(t)") }
        #expect(Memory.withoutNumbers("המספר הוא 123456782 תודה") == "המספר הוא <number> תודה")
    }

    @Test func aNumberInPartsIsNotShown() {
        var d = Demonstration(topic: "")
        for p in ["4580", "1234", "5678", "9012"] { d.add(.typed(p), app: "Form"); d.add(.keys("tab", times: 1), app: "Form") }
        d.add(.typed("שלום"), app: "Form")
        d.add(.said("הטלפון הוא 0521234567"))
        #expect(!d.described.contains("4580") && !d.described.contains("9012") && !d.described.contains("052") && d.described.contains("שלום"))
        var small = Demonstration(topic: "")
        for p in ["3", "1500"] { small.add(.typed(p), app: "Form"); small.add(.keys("tab", times: 1), app: "Form") }
        #expect(small.described.contains("1500"))
    }

    @MainActor final class Selected: ElementProvider {
        var now: TextSelection?
        func snapshot() async -> UISnapshot? { UISnapshot(app: "Pages", window: "Letter", elements: []) }
        func selection() async -> TextSelection? { now }
    }

    /// Kitte worked in Safari; now the user selects something in Pages.
    @MainActor @Test func selectedTextIsReplacedWhereTheUserIs() async {
        let d = ApprovalDelegate(), input = FakeInput(), marked = Selected()
        let safari = RiskContext(frontmostBundleID: "com.apple.Safari", frontmostAppName: "Safari"), pages = RiskContext(frontmostBundleID: "com.apple.iWork.Pages", frontmostAppName: "Pages")
        d.opens = safari
        let s = FakeSession([toolTurn(call(KitteTools.openApp, ["name": "Safari"], toolset: nil)), endTurn("ok"),
                             toolTurn(call(KitteTools.replaceSelection, ["text": "short", "last": true], toolset: nil))])
        let loop = AgentLoop(session: s, screen: FakeScreen(), input: input, delegate: d, policy: SafetyPolicy(), options: AgentOptions(settleDelay: 0))
        loop.elements = marked
        _ = await loop.run("open Safari")
        d.context = pages
        marked.now = TextSelection("a long text", editable: true)
        input.onPerform = { if case .paste = $0 { marked.now = nil } }
        #expect(await loop.run("shorten it") == .completed(say("סיימתי", "Done")))
        #expect(input.ops == [.paste("short")] && loop.endedWithStep)
        withExtendedLifetime((d, marked)) {}
    }

    /// Selected while Kitte works, with words about it.
    @MainActor @Test func aSelectionMadeMeanwhileComesWithTheWords() async {
        let d = ApprovalDelegate(), input = FakeInput(), marked = Selected()
        let s = FakeSession([toolTurn(call("left_click", ["coordinate": [100, 50]])), endTurn("ok"), endTurn("ok"), endTurn("ok")])
        let loop = AgentLoop(session: s, screen: FakeScreen(), input: input, delegate: d, policy: SafetyPolicy(), options: AgentOptions(settleDelay: 0))
        loop.elements = marked
        input.onPerform = { _ in marked.now = TextSelection("the new paragraph", editable: true); loop.interject("shorten this") }
        _ = await loop.run("tidy the page")
        let all = s.inputs.dropFirst().flatMap { $0.userText + $0.toolResults.flatMap(\.content).compactMap { if case .text(let t) = $0 { t } else { nil } } }.joined(separator: "\n")
        #expect(all.contains("the new paragraph"))
        withExtendedLifetime((d, marked)) {}
    }

    @Test func theFirstPictureIsAskedAbout() {
        let w = ScreenWatch(id: 1, event: "The download is complete", title: "", region: nil, minutes: nil)
        #expect(w.firstPrompt(language: .hebrew).contains("The download is complete") && w.firstPrompt(language: .hebrew).contains("Hebrew"))
    }
}
