import CoreGraphics
import Foundation
import Testing
@testable import KitteKit

@MainActor
@Suite("Reliability: displays, terminal, typing")
struct ReliabilityTests {
    let other = DisplayInfo(id: 2, name: "Built-in", frame: CGRect(x: 0, y: 0, width: 800, height: 400), scaleFactor: 2, isMain: true)
    let terminal = RiskContext(frontmostBundleID: "com.apple.Terminal", frontmostAppName: "Terminal")

    func make(_ turns: [ModelTurn], policy: SafetyPolicy = SafetyPolicy()) -> (AgentLoop, FakeSession, FakeInput, FakeDelegate, FakeScreen) {
        let session = FakeSession(turns), input = FakeInput(), delegate = FakeDelegate(), screen = FakeScreen()
        let loop = AgentLoop(session: session, screen: screen, input: input, delegate: delegate, policy: policy,
                             options: AgentOptions(settleDelay: 0, autoScreenshotAfterBatch: false))
        return (loop, session, input, delegate, screen)
    }

    func texts(_ r: ToolResult) -> String {
        r.content.compactMap { if case .text(let t) = $0 { t } else { nil } }.joined(separator: "\n")
    }

    // MARK: Displays

    @Test func aDisplayUnpluggedMidTaskMovesToTheOneLeft() async {
        let (loop, session, _, delegate, screen) = make([toolTurn(call("screenshot", id: "s")), endTurn("done")])
        // Gone at the very moment of the second screenshot.
        screen.onCapture = { if $0 == 2 { screen.displayList = [other] } }
        #expect(await loop.run("go") == .completed("done"))
        #expect(loop.displays[loop.activeIndex].id == 2)
        #expect(texts(session.inputs[1].toolResults[0]).contains("is gone"))
        #expect(delegate.events.contains { if case .displaySwitched(let d) = $0 { d.id == 2 } else { false } })
    }

    @Test func theNextRequestReadsTheDisplaysAgain() async {
        let (loop, _, _, _, screen) = make([endTurn("one"), endTurn("two")])
        _ = await loop.run("a")
        screen.displayList = [other]
        #expect(await loop.run("b") == .completed("two"))
        #expect(loop.geometry?.display.id == 2)
    }

    @Test func anExtraDisplayDoesNotMoveTheWork() async {
        let (loop, session, _, _, screen) = make([toolTurn(call("screenshot", id: "s")), endTurn("done")])
        screen.onCapture = { if $0 == 1 { screen.displayList = [other, FakeScreen.display] } }
        _ = await loop.run("go")
        #expect(loop.displays[loop.activeIndex].id == 1)
        #expect(!texts(session.inputs[1].toolResults[0]).contains("is gone"))
    }

    // MARK: Terminal

    @Test func aCommandIsApprovedOnceAsAWhole() async {
        let (loop, _, input, delegate, _) = make([
            toolTurn(call("type", ["text": "uptime"], id: "t"), call("key", ["text": "Return"], id: "k")), endTurn("ok"),
        ])
        delegate.context = terminal
        _ = await loop.run("run it")
        #expect(delegate.confirmations.count == 1)
        #expect(delegate.confirmations.first?.title.contains("uptime") == true)
        #expect(input.ops.count == 2)
    }

    @Test func aDeniedCommandNeitherTypesNorRuns() async {
        let (loop, _, input, delegate, _) = make([
            toolTurn(call("type", ["text": "uptime"], id: "t"), call("key", ["text": "Return"], id: "k")), endTurn("ok"),
        ])
        delegate.context = terminal
        delegate.decisions = [.deny(reason: nil)]
        _ = await loop.run("run it")
        #expect(input.ops.isEmpty)
    }

    @Test func returnAfterAnotherStepAsksAgain() async {
        let (loop, _, _, delegate, _) = make([
            toolTurn(call("type", ["text": "uptime"], id: "t"), call("key", ["text": "Up"], id: "u"), call("key", ["text": "Return"], id: "k")),
            endTurn("ok"),
        ])
        delegate.context = terminal
        _ = await loop.run("run it")
        #expect(delegate.confirmations.count == 2) // the command and the app; then the Return, which runs another line
    }

    @Test func aSecondReturnAsks() async {
        let (loop, _, _, delegate, _) = make([
            toolTurn(call("type", ["text": "uptime"], id: "t"), call("key", ["text": "Return"], id: "k"), call("key", ["text": "Return"], id: "k2")),
            endTurn("ok"),
        ])
        delegate.context = terminal
        _ = await loop.run("run it")
        #expect(delegate.confirmations.count == 2)
    }

    @Test func aCommandWrittenInPiecesIsShownWhole() async {
        let (loop, _, _, delegate, _) = make([
            toolTurn(call("type", ["text": "ls "], id: "a"), call("type", ["text": "-la /tmp"], id: "b"), call("key", ["text": "Return"], id: "k")),
            endTurn("ok"),
        ])
        delegate.context = terminal
        _ = await loop.run("run it")
        #expect(delegate.confirmations.count == 2)
        #expect(delegate.confirmations.last?.title.contains("ls -la /tmp") == true)
    }

    @Test func aCommandTooLongToReadAsksAgainBeforeItRuns() async {
        let (loop, _, _, delegate, _) = make([
            toolTurn(call("type", ["text": .string("echo " + String(repeating: "a", count: 400))], id: "t"), call("key", ["text": "Return"], id: "k")),
            endTurn("ok"),
        ])
        delegate.context = terminal
        _ = await loop.run("run it")
        #expect(delegate.confirmations.count == 2)
    }

    @Test func approvalForEveryActionStaysPerAction() async {
        let (loop, _, _, delegate, _) = make([
            toolTurn(call("type", ["text": "uptime"], id: "t"), call("key", ["text": "Return"], id: "k")), endTurn("ok"),
        ], policy: SafetyPolicy(mode: .everyAction))
        delegate.context = terminal
        _ = await loop.run("run it")
        #expect(delegate.confirmations.count == 2)
    }

    // MARK: A window that jumps in front

    let term = WindowOwner(frame: CGRect(x: 100, y: 0, width: 600, height: 400), bundleID: "com.apple.Terminal", name: "Terminal")
    let chrome = WindowOwner(frame: CGRect(x: 100, y: 0, width: 1000, height: 500), bundleID: "com.google.Chrome", name: "Google Chrome")
    let clickTypeReturn = [
        toolTurn(call("left_click", ["coordinate": [100, 50]], id: "c"), call("type", ["text": "uptime"], id: "t"), call("key", ["text": "Return"], id: "k")),
        endTurn("ok"),
    ]

    @Test func aWindowThatCoversTheTargetGetsNothing() async {
        let (loop, session, input, delegate, _) = make(clickTypeReturn)
        // Chrome counts as in front already at the look, with Terminal still on top.
        delegate.context = RiskContext(frontmostBundleID: "com.google.Chrome", frontmostAppName: "Google Chrome")
        delegate.owners = [term, chrome]
        delegate.ownersAfterLook = [chrome, term]
        _ = await loop.run("run it")
        #expect(input.ops.isEmpty)
        #expect(session.inputs[1].toolResults.allSatisfy { $0.isError })
    }

    @Test func aWindowThatJumpsUpAfterTheClickGetsNoKeys() async {
        let (loop, session, input, delegate, _) = make(clickTypeReturn)
        delegate.context = terminal
        delegate.owners = [term, chrome]
        delegate.onWillPerform = { _ in delegate.context = RiskContext(frontmostBundleID: "com.google.Chrome", frontmostAppName: "Google Chrome") }
        _ = await loop.run("run it")
        #expect(input.ops.count == 1) // the click only
        #expect(texts(session.inputs[1].toolResults[1]).contains("Google Chrome is in front"))
    }

    @Test func aClickInTheSameWindowTypesAsBefore() async {
        let (loop, _, input, delegate, _) = make(clickTypeReturn)
        delegate.owners = [chrome, term]
        delegate.context = RiskContext(frontmostBundleID: "com.google.Chrome", frontmostAppName: "Google Chrome")
        _ = await loop.run("type it")
        #expect(input.ops.count == 3)
    }

    // MARK: Typing

    @Test func theBrainHearsWhenTypingDidNotLand() async {
        let (loop, session, _, delegate, _) = make([
            toolTurn(call("type", ["text": "Yarden"], id: "a"), call("type", ["text": "Yarden Ivry"], id: "b")), endTurn("ok"),
        ])
        delegate.missed = true
        _ = await loop.run("search")
        let r = session.inputs[1].toolResults
        #expect(texts(r[0]) == AgentLoop.typingMissedText)
        #expect(texts(r[1]) == AgentLoop.typingMissedAgainText)
    }

    @Test func fieldTextIsComparedLoosely() {
        #expect(TypingCheck.missed(typed: "Yarden", fieldValue: "") == true)
        #expect(TypingCheck.missed(typed: "from:Yarden", fieldValue: "From: yarden") == false)
        #expect(TypingCheck.missed(typed: "8:00", fieldValue: "08:00") == false)
        #expect(TypingCheck.missed(typed: "24.12", fieldValue: "24/12/2026") == false)
        #expect(TypingCheck.missed(typed: "תוכנית עבודה", fieldValue: "\u{200F}תוכנית עבודה") == false)
        #expect(TypingCheck.missed(typed: "a@b.co", fieldValue: "\u{FFFC}") == nil)
        #expect(TypingCheck.missed(typed: "Yarden\n", fieldValue: "") == nil)
        #expect(TypingCheck.missed(typed: "Yarden", fieldValue: nil) == nil)
    }
}
