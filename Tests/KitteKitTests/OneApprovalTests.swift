import CoreGraphics
import Foundation
import Testing
@testable import KitteKit

/// A sensitive app asks once in a task; after that only what matters asks.
@MainActor @Suite struct OneApprovalTests {
    let claude = RiskContext(frontmostBundleID: "com.anthropic.claudefordesktop", frontmostAppName: "Claude")
    let mail = RiskContext(frontmostBundleID: "com.apple.mail", frontmostAppName: "Mail")
    let button = CGPoint(x: 300, y: 100) // screenshot (100, 50)

    func make(_ turns: [ModelTurn], _ context: RiskContext, _ policy: SafetyPolicy = SafetyPolicy()) -> (AgentLoop, FakeInput, ApprovalDelegate) {
        let i = FakeInput(), d = ApprovalDelegate()
        d.context = context
        return (AgentLoop(session: FakeSession(turns), screen: FakeScreen(), input: i, delegate: d, policy: policy, options: AgentOptions(settleDelay: 0, autoScreenshotAfterBatch: false)), i, d)
    }
    var work: [ToolCall] { [
        call("scroll", ["coordinate": [100, 50], "scroll_direction": "down", "scroll_amount": 3]),
        call("left_click", ["coordinate": [100, 60]]), call("type", ["text": "שלום"]), call("scroll", ["coordinate": [100, 50], "scroll_direction": "up", "scroll_amount": 3]),
    ] }
    func ask(_ s: String) -> ToolCall { call("request_confirmation", ["action_summary": .string(s)], toolset: nil) }
    func key(_ s: String) -> ToolCall { call("key", ["text": .string(s)]) }

    @Test(arguments: SafetyPolicy.defaultSensitiveApps + Array(SafetyPolicy.agentApps) + ["com.my.bank"])
    func workingInASensitiveAppAsksOnce(_ id: String) async {
        let (loop, input, d) = make([toolTurn(work[0]), toolTurn(work[1], work[2]), toolTurn(work[3]), endTurn("ok")],
                                    RiskContext(frontmostBundleID: id, frontmostAppName: "App"), SafetyPolicy(sensitiveApps: SafetyPolicy.defaultSensitiveApps + ["com.my.bank"]))
        _ = await loop.run("x")
        #expect(d.confirmations.count == 1, "\(id): \(d.confirmations.map(\.title))")
        #expect(input.ops.count >= 4)
    }

    @Test func thenOnceMoreBeforeSending() async {
        let (loop, _, d) = make([toolTurn(work[0]), toolTurn(work[1], work[2]), toolTurn(key("Return")), endTurn("ok")], claude)
        _ = await loop.run("x")
        #expect(d.confirmations.count == 2, "\(d.confirmations.map(\.title))")
        #expect(d.confirmations.first?.title.contains("Claude") == true)
    }

    @Test(arguments: ["com.anthropic.claudefordesktop", "net.whatsapp.WhatsApp", "com.apple.MobileSMS"])
    func theBrainsQuestionCoversTheReturn(_ id: String) async {
        let (loop, _, d) = make([toolTurn(work[1], work[2]), toolTurn(ask("לשלוח את ההודעה לדנה")), toolTurn(key("Return")), endTurn("ok")], RiskContext(frontmostBundleID: id, frontmostAppName: "Chat"))
        _ = await loop.run("x")
        #expect(d.confirmations.filter { $0.source == .model }.count == 1)
        #expect(d.confirmations.count == (id == "net.whatsapp.WhatsApp" ? 1 : 2), "\(d.confirmations.map(\.title))")
    }

    @Test func oneYesSendsOneMessage() async {
        let (loop, _, d) = make([toolTurn(ask("Send the message to Dana")), toolTurn(key("Return")), toolTurn(work[2], key("Return")), endTurn("ok")], RiskContext(frontmostBundleID: "net.whatsapp.WhatsApp", frontmostAppName: "WhatsApp"))
        _ = await loop.run("x")
        #expect(d.confirmations.count == 2)
    }

    @Test func aYesToSomethingElseDoesNotSend() async {
        let (loop, _, d) = make([toolTurn(ask("Delete the old draft")), toolTurn(key("Return")), endTurn("ok")], RiskContext(frontmostBundleID: "net.whatsapp.WhatsApp", frontmostAppName: "WhatsApp"))
        _ = await loop.run("x")
        #expect(d.confirmations.count == 2)
    }

    @Test func anotherSensitiveAppAsksForItself() async {
        let (loop, _, d) = make([toolTurn(work[1]), toolTurn(call("open_app", ["name": "Mail"], toolset: nil)), toolTurn(work[1]), toolTurn(work[2]), endTurn("ok")], claude)
        d.opens = mail
        _ = await loop.run("x")
        #expect(d.confirmations.count == 2)
    }

    @Test func theNextTaskAsksAgain() async {
        let (loop, _, d) = make([toolTurn(work[1]), endTurn("ok"), toolTurn(work[2]), endTurn("ok")], claude)
        _ = await loop.run("x"); _ = await loop.run("y")
        #expect(d.confirmations.count == 2)
    }

    @Test func aNoIsNotAYesForLater() async {
        let (loop, input, d) = make([toolTurn(work[1]), toolTurn(work[2]), endTurn("ok")], claude)
        d.decisions = [.deny(reason: nil), .deny(reason: nil)]
        _ = await loop.run("x")
        #expect(d.confirmations.count == 2 && input.ops.isEmpty)
    }

    @Test(arguments: ["Allow once", "Always allow", "Yes, and don't ask again", "Approve", "אפשר פעם אחת", "Send", "Delete", "Bypass permissions"])
    func aPermissionOfAnotherAgentAlwaysAsks(_ label: String) async {
        let (loop, _, d) = make([toolTurn(work[2]), toolTurn(call("left_click", ["coordinate": [100, 50]])), endTurn("ok")], claude)
        d.labels = [button: label]
        _ = await loop.run("x")
        #expect(d.confirmations.count == 2, "\(label)")
    }

    @Test func aWaitingQuestionIsTheUsersToAnswer() throws {
        let p = SafetyPolicy(); var c = claude; c.admitted = true
        func asks(_ a: ComputerAction) -> Bool { p.needsConfirmation(a, assessment: p.assess(a, context: c)) }
        let click = ComputerAction.click(button: .left, count: 1, at: .zero, modifiers: []), one = try ComputerAction.parse(name: "key", input: ["text": "1"])
        #expect(!asks(click) && !asks(one) && !asks(.type("שלום לך")))
        c.questionShown = true
        #expect(asks(click) && asks(one) && asks(.type("y")))
        #expect(!asks(.type("שלום לך")))
        c.targetLabel = "New chat"
        #expect(!asks(click))
        #expect(SafetyPolicy.keyWord(try ComputerAction.parse(name: "key", input: ["text": "Return"]), in: c) == nil)
    }

    @Test func whatStillAsksOnceLetIn() throws {
        let p = SafetyPolicy(sensitiveApps: SafetyPolicy.defaultSensitiveApps + ["com.my.bank"])
        func asks(_ keys: String, _ id: String) throws -> Bool {
            var c = RiskContext(frontmostBundleID: id, frontmostAppName: "A"); c.admitted = true
            let a = try ComputerAction.parse(name: "key", input: ["text": .string(keys)])
            return p.needsConfirmation(a, assessment: p.assess(a, context: c))
        }
        #expect(try asks("shift+cmd+d", "com.apple.mail")); #expect(try asks("BackSpace", "com.apple.mail")); #expect(try asks("Delete", "com.apple.mail"))
        #expect(try asks("cmd+Return", "com.apple.mail")); #expect(try asks("cmd+r", "com.apple.ScriptEditor2")); #expect(try asks("Return", "com.my.bank"))
        #expect(try asks("Return", "com.apple.Terminal")); #expect(try asks("Return", "com.apple.MobileSMS")); #expect(try asks("cmd+q", "com.apple.mail"))
        for (k, id) in [("Return", "com.apple.mail"), ("Return", "com.apple.systempreferences"), ("cmd+n", "com.apple.mail"), ("Tab", "com.my.bank"), ("cmd+s", "com.apple.mail"), ("Down", "com.openai.chat"), ("shift+Return", "com.openai.chat")] {
            #expect(try !asks(k, id), "\(k) \(id)")
        }
    }

    @Test func everyCommandStillAsksOnceEach() async {
        let (loop, _, d) = make([toolTurn(call("type", ["text": "ls"]), key("Return")), toolTurn(call("type", ["text": "pwd"]), key("Return")), endTurn("ok")], RiskContext(frontmostBundleID: "com.apple.Terminal", frontmostAppName: "Terminal"))
        _ = await loop.run("x")
        #expect(d.confirmations.count == 2, "\(d.confirmations.map(\.title))")
        #expect(d.confirmations.allSatisfy { $0.title.contains("ls") || $0.title.contains("pwd") })
    }

    @Test func menusAskOnceToo() async {
        let menu = call("choose_menu", ["path": ["View", "Sidebar"]], toolset: nil)
        let (loop, _, d) = make([toolTurn(menu), toolTurn(work[0]), toolTurn(menu), endTurn("ok")], mail)
        _ = await loop.run("x")
        #expect(d.confirmations.count == 1 && d.menus.count == 2)
    }

    @Test func alwaysAskStillAsksAlways() async {
        let (loop, _, d) = make([toolTurn(work[0]), toolTurn(work[1]), toolTurn(work[2]), endTurn("ok")], claude, SafetyPolicy(mode: .everyAction))
        _ = await loop.run("x")
        #expect(d.confirmations.count == 3)
    }

    @Test(arguments: [("Allow Claude to edit the file", "Allow once", true), ("Send the message", "Allow once", false), ("להריץ את הסקריפט", "Run", true), ("Send the message", "Run", false)])
    func whatAnApprovalCoversInSensitiveApps(_ summary: String, _ label: String, _ covers: Bool) {
        #expect(SafetyPolicy.approval(summary, covers: label) == covers)
    }

    // MARK: What the first version of this rule let through, or asked for nothing

    func admittedIn(_ id: String) -> RiskContext { var c = RiskContext(frontmostBundleID: id, frontmostAppName: "A"); c.admitted = true; return c }
    func asks(_ a: ComputerAction, _ c: RiskContext) -> Bool { let p = SafetyPolicy(); return p.needsConfirmation(a, assessment: p.assess(a, context: c)) }
    func press(_ s: String) throws -> ComputerAction { try ComputerAction.parse(name: "key", input: ["text": .string(s)]) }
    let click = ComputerAction.click(button: .left, count: 1, at: .zero, modifiers: [])

    @Test func pastingAndAnsweringInATerminalStillAsk() throws {
        let t = admittedIn("com.apple.Terminal")
        for k in ["cmd+v", "ctrl+j", "ctrl+m", "shift+Return", "1", "y"] { #expect(asks(try press(k), t), "\(k)") }
        #expect(asks(.type("1"), t) && asks(.type("yes"), t))
        #expect(asks(.click(button: .middle, count: 1, at: .zero, modifiers: []), t))
        var menu = t; menu.targetLabel = "Paste"
        #expect(asks(click, menu))
        for k in ["Up", "ctrl+c", "Escape", "cmd+c", "Tab"] { #expect(!asks(try press(k), t), "\(k)") }
        #expect(!asks(click, t) && !asks(.type("git status"), t))
    }

    @Test func aPermissionSwitchOfTheMacAsks() throws {
        #expect(SafetyPolicy.isSecurityPane("Privacy & Security") && SafetyPolicy.isSecurityPane("Accessibility") && SafetyPolicy.isSecurityPane(nil))
        #expect(!SafetyPolicy.isSecurityPane("Appearance") && !SafetyPolicy.isSecurityPane("Displays") && !SafetyPolicy.isSecurityPane("Wallpaper"))
        var c = admittedIn("com.apple.systempreferences"); c.onSwitch = true
        #expect(!asks(click, c)) // an ordinary page
        c.securityPane = true
        #expect(asks(click, c)); #expect(asks(try press("space"), c))
        c.onSwitch = false
        #expect(!asks(click, c))
        #expect(SafetyPolicy.approval("Turn on Screen Recording for Notes", covers: "switch") && !SafetyPolicy.approval("Open the page", covers: "switch"))
    }

    @Test func copyingInPasswordsAsks() throws {
        #expect(asks(try press("cmd+c"), admittedIn("com.apple.Passwords")))
        #expect(!asks(try press("cmd+c"), admittedIn("com.apple.mail")))
    }

    @Test func aLastingButtonIsNoQuestion() {
        #expect(!SafetyPolicy.questionWaits(["Accept edits", "New chat", "Cancel"]))
        #expect(!SafetyPolicy.questionWaits(["Bypass permissions", "Skip"]))
        #expect(!SafetyPolicy.questionWaits(["Allow once", "New chat"]))
        #expect(SafetyPolicy.questionWaits(["Allow once", "Always allow", "Deny"]))
        #expect(SafetyPolicy.questionWaits(["Yes", "No, tell it what to do"]))
    }

    @Test func aChatNamedLikeAButtonIsJustAChat() {
        var c = admittedIn("com.anthropic.claudefordesktop")
        c.targetLabel = "Install the new kitchen lamp"; #expect(!asks(click, c))
        c.targetLabel = "Run"; #expect(asks(click, c))
        c.targetLabel = "Allow for this conversation only"; #expect(asks(click, c))
    }

    @Test func aNewMessageThroughTheButtonAsksAgain() async {
        let send = call("left_click", ["coordinate": [100, 50]])
        let (loop, _, d) = make([toolTurn(ask("Send the message to Dana")), toolTurn(send), toolTurn(work[2]), toolTurn(send), endTurn("ok")], RiskContext(frontmostBundleID: "net.whatsapp.WhatsApp", frontmostAppName: "WhatsApp"))
        d.labels = [button: "Send"]
        _ = await loop.run("x")
        #expect(d.confirmations.count == 2, "\(d.confirmations.map(\.title))")
    }
}
