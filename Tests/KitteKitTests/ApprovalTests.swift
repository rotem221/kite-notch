import CoreGraphics
import Foundation
import Testing
@testable import KitteKit

@MainActor final class ApprovalDelegate: AgentDelegate {
    var context = RiskContext(frontmostBundleID: "com.apple.TextEdit", frontmostAppName: "TextEdit")
    var labels: [CGPoint: String] = [:]
    var owners: [WindowOwner] = []
    var decisions: [ConfirmationDecision] = []
    var confirmations: [ConfirmationRequest] = []
    var onConfirm: (() -> Void)?
    var onWill: (() -> Void)?
    var opens: RiskContext?
    func openApp(named name: String) async -> String? { if let opens { context = opens }; return nil }
    var events: [AgentEvent] = []
    var menus: [[String]] = []
    func agentEvent(_ e: AgentEvent) { events.append(e) }
    func confirm(_ r: ConfirmationRequest) async -> ConfirmationDecision {
        confirmations.append(r); onConfirm?()
        return decisions.isEmpty ? .approve : decisions.removeFirst()
    }
    func ask(_ q: String) async -> String? { "x" }
    func showAnnotations(_ a: [Annotation], clearPrevious: Bool, seconds: Double) {}
    func willPerform(_ a: ComputerAction, at g: CGPoint?, display: DisplayInfo) async { onWill?() }
    func riskContext() -> RiskContext { context }
    func riskContext(at p: CGPoint?) -> RiskContext {
        var c = context
        if let p { c.targetLabel = labels[p] }
        return c
    }
    func userMarks() -> [Annotation] { [] }
    func windowOwners() -> [WindowOwner] { owners }
    func chooseMenu(path: [String]) async -> String? { menus.append(path); return nil }
}

@MainActor @Suite struct ApprovalTests {
    func make(_ turns: [ModelTurn], _ policy: SafetyPolicy = SafetyPolicy(), screen: FakeScreen = FakeScreen()) -> (AgentLoop, FakeSession, FakeInput, ApprovalDelegate) {
        let s = FakeSession(turns), i = FakeInput(), d = ApprovalDelegate()
        return (AgentLoop(session: s, screen: screen, input: i, delegate: d, policy: policy, options: AgentOptions(settleDelay: 0, autoScreenshotAfterBatch: false)), s, i, d)
    }
    let button = CGPoint(x: 300, y: 100) // screenshot (100, 50)

    @Test func cmdDeleteNeedsApprovalLikeCmdBackspace() throws {
        let p = SafetyPolicy(), finder = RiskContext(frontmostBundleID: "com.apple.finder", frontmostAppName: "Finder")
        for raw in ["cmd+backspace", "cmd+delete", "cmd+BackSpace", "alt+cmd+delete", "shift+cmd+delete", "cmd+back_space"] {
            let a = try ComputerAction.parse(name: "key", input: ["text": .string(raw)])
            #expect(p.needsConfirmation(a, assessment: p.assess(a, context: finder)), "\(raw)")
        }
    }

    @Test func enterAliasesInChatAndTerminal() throws {
        let p = SafetyPolicy(), auto = SafetyPolicy(mode: .autonomous)
        let chat = RiskContext(frontmostBundleID: "net.whatsapp.WhatsApp", frontmostAppName: "WhatsApp")
        let term = RiskContext(frontmostBundleID: "com.apple.Terminal", frontmostAppName: "Terminal")
        let enter = try ComputerAction.parse(name: "key", input: ["text": "KP_Enter"])
        #expect(p.needsConfirmation(enter, assessment: p.assess(enter, context: chat)), "KP_Enter chat")
        #expect(auto.needsConfirmation(enter, assessment: auto.assess(enter, context: term)), "KP_Enter terminal")
        #expect(p.needsConfirmation(.type("hi\r\n"), assessment: p.assess(.type("hi\r\n"), context: chat)), "CRLF chat")
        #expect(p.needsConfirmation(.type("hi\nthere"), assessment: p.assess(.type("hi\nthere"), context: chat)), "newline in the middle, chat")
        #expect(auto.needsConfirmation(.type("ls\r\n"), assessment: auto.assess(.type("ls\r\n"), context: term)), "CRLF terminal")
    }

    @Test func denialStopsTheRestOfTheBatch() async {
        let (loop, _, input, d) = make([toolTurn(
            call("request_confirmation", ["action_summary": "Pay 50", "risk": "high"], toolset: nil),
            call("left_click", ["coordinate": [100, 50]])), endTurn("ok")])
        d.decisions = [.deny(reason: nil)]
        _ = await loop.run("pay")
        #expect(d.confirmations.count == 1)
        #expect(input.ops.isEmpty, "clicked after the user said no")
    }

    @Test func approvalOfOneStepDoesNotCoverAnother() async {
        let (loop, _, input, d) = make([
            toolTurn(call("request_confirmation", ["action_summary": "Send the email to Dana"], toolset: nil)),
            toolTurn(call("left_click", ["coordinate": [100, 50]])),
            toolTurn(call("left_click", ["coordinate": [200, 50]])),
            endTurn("ok")])
        d.labels = [button: "Send", CGPoint(x: 500, y: 100): "Delete account"]
        _ = await loop.run("send the email")
        #expect(input.ops.count == 2)
        #expect(d.confirmations.count == 2, "Delete account clicked with no question")
    }

    @Test func laterDenialCancelsEarlierApproval() async {
        let (loop, _, input, d) = make([
            toolTurn(call("request_confirmation", ["action_summary": "Send the email"], toolset: nil)),
            toolTurn(call("request_confirmation", ["action_summary": "Pay 50"], toolset: nil), call("left_click", ["coordinate": [100, 50]])),
            endTurn("ok")])
        d.labels = [button: "Pay now"]
        d.decisions = [.approve, .deny(reason: nil)]
        _ = await loop.run("x")
        #expect(input.ops.isEmpty, "Pay clicked after the user denied paying")
    }

    @Test func appSwitchedWhileTheApprovalWaits() async {
        let (loop, _, input, d) = make([toolTurn(call("key", ["text": "Return"])), endTurn("ok")])
        d.context = RiskContext(frontmostBundleID: "net.whatsapp.WhatsApp", frontmostAppName: "WhatsApp")
        d.onConfirm = { d.context = RiskContext(frontmostBundleID: "com.apple.Notes", frontmostAppName: "Notes") }
        _ = await loop.run("send it")
        #expect(d.confirmations.count == 1)
        #expect(input.ops.isEmpty, "the approved Return went to Notes")
    }

    @Test func pauseWhileYielding() async {
        let s = FakeSession([toolTurn(call("wait", ["duration": 0.3])), endTurn("ok")]), d = ApprovalDelegate()
        let loop = AgentLoop(session: s, screen: FakeScreen(), input: FakeInput(), delegate: d, policy: SafetyPolicy(), options: AgentOptions(settleDelay: 0, autoScreenshotAfterBatch: false))
        let t = Task { await loop.run("x") }
        try? await Task.sleep(nanoseconds: 100_000_000)
        loop.yieldToUser()   // the user scrolls
        loop.pause()         // and presses Pause
        loop.endYield()      // hands still for 1.5 s
        #expect(loop.isPaused, "the user's pause was lost")
        loop.stop(); _ = await t.value
    }

    @Test func clickHereOnPay() async {
        let (loop, _, input, d) = make([toolTurn(call("mouse_move", ["coordinate": [100, 50]]), call("left_click")), endTurn("ok")])
        d.labels = [button: "Pay now"]
        _ = await loop.run("x")
        #expect(input.ops.count == 2)
        #expect(d.confirmations.count == 1, "clicked Pay with no question")
    }

    @Test func menuItemSentToAClickIsAskedAbout() {
        let p = SafetyPolicy()
        for item in ["Move to Trash", "Shut Down…", "Log Out Dana…", "העבר לפח", "Delete"] {
            #expect(AgentLoop.riskyMenuItem(item))
            let ctx = RiskContext(frontmostBundleID: "com.apple.finder", frontmostAppName: "Finder", targetLabel: item)
            let a = ComputerAction.click(button: .left, count: 1, at: .zero, modifiers: [])
            #expect(p.needsConfirmation(a, assessment: p.assess(a, context: ctx)), "\(item)")
        }
    }

    @Test func menuInBlockedAndEveryAction() async {
        let (loop, _, _, d) = make([toolTurn(call("choose_menu", ["path": ["Item", "Copy Password"]], toolset: nil)), endTurn("ok")])
        d.context = RiskContext(frontmostBundleID: "com.1password.1password", frontmostAppName: "1Password")
        _ = await loop.run("x")
        #expect(d.menus.isEmpty, "menu chosen in a blocked app")
        let (loop2, _, _, d2) = make([toolTurn(call("choose_menu", ["path": ["Edit", "Paste"]], toolset: nil)), endTurn("ok")], SafetyPolicy(mode: .everyAction))
        _ = await loop2.run("x")
        #expect(d2.confirmations.count == 1, "every action asks")
    }

    @Test func edgePixelStaysOnTheDisplay() {
        let g = ScreenshotGeometry(display: FakeScreen.display, imageWidth: 500, imageHeight: 250)
        let p = CGPoint(x: 500, y: 100)
        #expect(!g.contains(screenshotPoint: p) || g.display.frame.contains(g.landing(p)))
    }

    @Test func mouseDownOutsideIsRefused() async {
        let (loop, _, input, _) = make([toolTurn(call("left_mouse_down", ["coordinate": [900, 50]]), call("left_mouse_up", ["coordinate": [900, 50]])), endTurn("ok")])
        _ = await loop.run("x")
        #expect(input.ops.isEmpty)
    }

    @Test func dontSaveIsNotARequestToSave() {
        let p = SafetyPolicy(everydayWithoutAsking: false)
        let a = ComputerAction.key(KeyCombo(modifiers: .command, keyCode: 1, keyName: "s"), raw: "cmd+s", repeat: 1)
        #expect(!SafetyPolicy.explicitlyRequested(a, assessment: p.assess(a, context: RiskContext(frontmostBundleID: "x")), words: "תתקן את הטקסט אבל אל תשמור"))
    }

    @Test func hugeNumbers() async {
        await #expect(processExitsWith: .success) {
            _ = try? ComputerAction.parse(name: "scroll", input: ["scroll_direction": "down", "scroll_amount": 1e19])
        }
        await #expect(processExitsWith: .success) {
            await MainActor.run { () }
            let d = await ApprovalDelegate()
            let loop = await AgentLoop(session: FakeSession([toolTurn(call("left_click", ["coordinate": [1e19, 5]])), endTurn("ok")]), screen: FakeScreen(), input: FakeInput(), delegate: d, policy: SafetyPolicy(), options: AgentOptions(settleDelay: 0))
            _ = await loop.run("x")
        }
    }

    @Test func oldFiles() throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("kite-test-\(UUID())")
        defer { try? FileManager.default.removeItem(at: dir) }
        let store = JSONFileStore(directory: dir)
        var m = MemoryState(); Memory.remember(&m, kind: .fact, text: "likes tea")
        try store.save(m, to: "memory.json")
        #expect(store.load(MemoryState.self, from: "memory.json")?.items.count == 1)
        try Data(#"{"policy":{"mode":"later","blockedApps":["com.a.bank"]}}"#.utf8).write(to: dir.appendingPathComponent("s.json"))
        #expect(store.load(AppSettings.self, from: "s.json")?.policy.blockedApps.contains("com.a.bank") == true, "own blocked apps lost")
    }

    // MARK: What an approval covers

    let term = RiskContext(frontmostBundleID: "com.apple.Terminal", frontmostAppName: "Terminal")

    @Test func anotherCommandThatBeginsTheSameWayIsAskedAbout() async {
        let a = "rm -rf /Users/dana/Projects/old/build/output/a", b = "rm -rf /Users/dana/Projects/old/build/output/../../../.."
        let (loop, _, input, d) = make([toolTurn(call("type", ["text": .string(a)])), toolTurn(call("open_app", ["name": "Terminal"], toolset: nil)),
            toolTurn(call("type", ["text": .string(b)]), call("key", ["text": "Return"])), endTurn("ok")])
        d.context = term; d.opens = term
        d.decisions = [.approve, .deny(reason: nil)]
        d.onConfirm = { if d.confirmations.count == 1 { d.context = RiskContext(frontmostBundleID: "com.apple.Notes", frontmostAppName: "Notes") } }
        _ = await loop.run("x")
        #expect(d.confirmations.count == 2)
        #expect(input.ops.isEmpty)
    }

    @Test func theSameStepIsNotAskedAboutTwice() async {
        let (loop, _, input, d) = make([toolTurn(call("type", ["text": "rm -rf ~/old"])), toolTurn(call("open_app", ["name": "Terminal"], toolset: nil)),
            toolTurn(call("type", ["text": "rm -rf ~/old"]), call("key", ["text": "Return"])), endTurn("ok")])
        d.context = term; d.opens = term
        d.onConfirm = { d.context = RiskContext(frontmostBundleID: "com.apple.Notes", frontmostAppName: "Notes") }
        _ = await loop.run("x")
        #expect(d.confirmations.count == 1)
        #expect(input.ops.count == 2)
    }

    @Test func aButtonThatChangedMeanwhileIsNotClicked() async {
        let (loop, _, input, d) = make([toolTurn(call("left_click", ["coordinate": [100, 50]])), endTurn("ok")])
        d.labels = [button: "Send"]; d.onConfirm = { d.labels = [self.button: "Delete account"] }
        _ = await loop.run("x")
        #expect(input.ops.isEmpty)
    }

    @Test func nothingGoesToAPasswordWindow() async {
        let (loop, _, input, d) = make([toolTurn(call("type", ["text": "hello\n"])), endTurn("ok")])
        d.context = RiskContext(frontmostBundleID: "net.whatsapp.WhatsApp", frontmostAppName: "WhatsApp")
        d.onConfirm = { d.context = RiskContext(frontmostBundleID: "com.apple.SecurityAgent", frontmostAppName: "SecurityAgent") }
        _ = await loop.run("x")
        #expect(input.ops.isEmpty)
    }

    @Test func aPauseWhileTheCursorTravelsHoldsTheClick() async {
        let (loop, _, input, d) = make([toolTurn(call("left_click", ["coordinate": [100, 50]])), endTurn("ok")])
        d.onWill = { loop.pause() }
        let t = Task { await loop.run("x") }
        // (Until it is paused, however busy the Mac is.)
        for _ in 0..<500 where !loop.isPaused { try? await Task.sleep(nanoseconds: 10_000_000) }
        #expect(loop.isPaused)
        try? await Task.sleep(nanoseconds: 200_000_000)
        #expect(input.ops.isEmpty)
        loop.stop(); _ = await t.value
    }

    @Test func aCommandCutInTheMiddleIsNotRunByTheNextReturn() async {
        let (loop, _, input, d) = make([toolTurn(call("type", ["text": "rm -rf ~/old project"])), toolTurn(call("key", ["text": "Return"])), endTurn("ok")])
        d.context = term
        d.decisions = [.approve, .deny(reason: nil)]
        input.onPerform = { op in if case .typeText = op { input.failNext = true } }
        _ = await loop.run("x")
        #expect(d.confirmations.count == 2)
    }

    @Test func approvingASendIsNotApprovingADelete() async {
        let (loop, _, input, d) = make([toolTurn(call("request_confirmation", ["action_summary": "Send the email to Dana"], toolset: nil)), toolTurn(call("left_click", ["coordinate": [100, 50]])), endTurn("ok")])
        d.labels = [button: "Delete account"]
        d.decisions = [.approve, .deny(reason: nil)]
        _ = await loop.run("x")
        #expect(d.confirmations.count == 2 && input.ops.isEmpty)
    }

    @Test(arguments: [("Send the email to Dana", "Send", true), ("לשלוח את המייל לדנה", "Send", true), ("לשלם 50 ₪", "Pay now", true), ("תשלום של 50 ₪", "שלם", true),
                      ("Order the laptop stand", "Buy now", true), ("מחיקת הקובץ", "Delete", true), ("Delete the draft", "Discard", true),
                      ("Send the email", "Pay now", false), ("לשלוח את המייל", "מחק", false), ("Rename the file", "Delete", false)])
    func whatAnApprovalCovers(_ summary: String, _ label: String, _ covers: Bool) {
        #expect(SafetyPolicy.approval(summary, covers: label) == covers, "\(summary) / \(label)")
    }
}
