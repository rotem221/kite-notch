import CoreGraphics
import Foundation
import Testing
@testable import KitteKit

@MainActor final class ListedControls: ElementProvider {
    /// What the screen shows at each reading; the last one stays.
    var readings: [[UIElement]]
    /// So many first readings were cut short.
    var partial = 0
    init(_ r: [[UIElement]]) { readings = r }
    func snapshot() async -> UISnapshot? {
        let now = readings.count > 1 ? readings.removeFirst() : readings[0]
        partial -= 1
        return UISnapshot(app: "TextEdit", window: "Letter", elements: now, complete: partial < 0)
    }
}

/// Clicking by name and checking inside a block (`press`, `expect`).
@MainActor @Suite struct NamedStepsTests {
    static func control(_ label: String, _ x: Double, _ y: Double, role: String = "button", value: String? = nil, enabled: Bool = true) -> UIElement {
        UIElement(role: role, label: label, frame: CGRect(x: x - 30, y: y - 10, width: 60, height: 20), value: value, enabled: enabled)
    }
    let area = FakeScreen.display.frame
    func shot(_ e: [UIElement]) -> UISnapshot { UISnapshot(app: "TextEdit", window: "Letter", elements: e) }

    func run(_ readings: [[UIElement]], _ calls: ToolCall..., prepare: (ApprovalDelegate, AgentLoop) -> Void = { _, _ in }) async -> (FakeInput, ApprovalDelegate, FakeSession, FakeScreen) {
        let s = FakeSession([ModelTurn(toolCalls: calls, stopReason: .toolUse), endTurn("ok")]), i = FakeInput(), d = ApprovalDelegate(), screen = FakeScreen(), list = ListedControls(readings)
        let loop = AgentLoop(session: s, screen: screen, input: i, delegate: d, policy: SafetyPolicy(), options: AgentOptions(settleDelay: 0))
        loop.elements = list
        prepare(d, loop)
        _ = await loop.run("write the letter")
        withExtendedLifetime(list) {}
        return (i, d, s, screen)
    }
    func press(_ name: String, near: [Double]? = nil) -> ToolCall {
        var input: [String: JSONValue] = ["name": .string(name)]
        if let near { input["near"] = .array(near.map { .number($0) }) }
        return call("press", .object(input), toolset: nil)
    }
    func answers(_ s: FakeSession) -> String { s.inputs.last!.toolResults.flatMap(\.content).compactMap { if case .text(let t) = $0 { return t } else { return nil } }.joined(separator: "\n") }

    @Test func pressesWhatAppearsOnlyLater() async {
        let first = [Self.control("Format", 300, 100)], later = first + [Self.control("Save", 700, 300)]
        let (input, _, _, _) = await run([first, first, first, later], press("Save"))
        #expect(input.ops == [.click(button: .left, count: 1, at: CGPoint(x: 700, y: 300), modifiers: [])])
    }

    @Test func onlyTheWholeName() {
        #expect(NamedTarget.find("Save", in: shot([Self.control("Save and send", 300, 100)]), on: area) == .none)
        let save = Self.control("Save…", 300, 100)
        #expect(NamedTarget.find("save", in: shot([save]), on: area) == .one(save))
        let hebrew = Self.control("\u{200F}שמור", 300, 100)
        #expect(NamedTarget.find("שמור", in: shot([hebrew]), on: area) == .one(hebrew))
    }

    @Test func aButtonAndItsTextAreOneThing() {
        let b = Self.control("Save", 300, 100), t = Self.control("Save", 301, 100, role: "text")
        #expect(NamedTarget.find("Save", in: shot([t, b]), on: area) == .one(b))
    }

    @Test func severalWithTheSameNameNeedAPlace() async {
        let two = [Self.control("Edit", 300, 100), Self.control("Edit", 300, 300)]
        let (none, _, s, screen) = await run([two], press("Edit"), call("type", ["text": "12"]))
        #expect(none.ops.isEmpty)
        #expect(answers(s).contains("2 controls are named") && screen.captures == 2, "the brain is shown the screen")
        // (100, 150) in the picture is (300, 300) on the display.
        let (one, _, _, _) = await run([two], press("Edit", near: [100, 150]))
        #expect(one.ops == [.click(button: .left, count: 1, at: CGPoint(x: 300, y: 300), modifiers: [])])
    }

    @Test func aDisabledOrHiddenOneIsNotPressed() async {
        let (off, _, s, _) = await run([[Self.control("Save", 300, 100, enabled: false)]], press("Save"))
        #expect(off.ops.isEmpty && answers(s).contains("disabled"))
        let (covered, _, t, _) = await run([[Self.control("Save", 300, 100)]], press("Save")) { d, _ in
            d.owners = [WindowOwner(frame: FakeScreen.display.frame, bundleID: "com.apple.Notes", name: "Notes")]
        }
        #expect(covered.ops.isEmpty && answers(t).contains("covers"))
    }

    @Test func sendingByNameStillAsks() async {
        // The app says nothing about what is under the point.
        let (denied, d, _, _) = await run([[Self.control("Send", 300, 100)]], press("Send")) { d, _ in d.decisions = [.deny(reason: nil)] }
        #expect(d.confirmations.count == 1 && denied.ops.isEmpty)
        let (sent, e, _, _) = await run([[Self.control("Send", 300, 100)]], press("Send"))
        #expect(e.confirmations.count == 1 && sent.ops.count == 1)
    }

    @Test func aPictureOnAButtonDoesNotHideWhatItDoes() async {
        let at = CGPoint(x: 300, y: 100)
        let (denied, d, _, _) = await run([[Self.control("Send", 300, 100)]], press("Send")) { d, _ in d.labels = [at: "paperplane"]; d.decisions = [.deny(reason: nil)] }
        #expect(d.confirmations.count == 1 && denied.ops.isEmpty)
        let (sent, e, _, _) = await run([[Self.control("Send", 300, 100)]], press("Send")) { d, _ in d.labels = [at: "paperplane"] }
        #expect(e.confirmations.count == 1 && sent.ops.count == 1)
        // Something else came to lie there while the user answered.
        let (moved, _, _, _) = await run([[Self.control("Send", 300, 100)]], press("Send")) { d, _ in d.labels = [at: "paperplane"]; d.onConfirm = { [weak d] in d?.labels = [at: "Delete"] } }
        #expect(moved.ops.isEmpty)
    }

    @Test func aPageReadInPartIsNotTrustedAtOnce() async {
        // The first reading (after the look itself) stops before "Loading".
        let some = [Self.control("Format", 300, 100)], all = some + [Self.control("Loading", 500, 300, role: "text")]
        let gone = call("expect", ["text": "Loading", "gone": true, "seconds": 0.4], toolset: nil)
        let (early, _, s, _) = await run([some, some, all], gone, call("left_click", ["coordinate": [100, 50]])) { _, loop in (loop.elements as? ListedControls)?.partial = 2 }
        #expect(early.ops.isEmpty && answers(s).contains("still shows"))
        let (went, _, _, _) = await run([all, some], gone, call("left_click", ["coordinate": [100, 50]]))
        #expect(went.ops.count == 1)
        // The second "Edit" comes only when the whole page is read.
        let one = [Self.control("Edit", 300, 100)], two = one + [Self.control("Edit", 300, 300)]
        let (none, _, t, _) = await run([one, one, two], press("Edit")) { _, loop in (loop.elements as? ListedControls)?.partial = 2 }
        #expect(none.ops.isEmpty && answers(t).contains("2 controls are named"))
    }

    @Test func aStepThatDidNotWorkStopsTheBlock() async {
        let wait = call("expect", ["text": "saved", "seconds": 0.3], toolset: nil)
        let (input, _, s, screen) = await run([[Self.control("Format", 300, 100)]], wait, call("left_click", ["coordinate": [100, 50]]))
        #expect(input.ops.isEmpty && answers(s).contains("does not show") && screen.captures == 2)
        let (went, _, _, _) = await run([[Self.control("Format", 300, 100)], [Self.control("Amount", 300, 100, role: "text", value: "12, Saved")]], wait, call("left_click", ["coordinate": [100, 50]]))
        #expect(went.ops.count == 1)
    }

    @Test func onItsOwnLineAndGone() {
        let s = shot([Self.control("Amount 12, saved", 300, 100, role: "text"), Self.control("Amount 0", 300, 300, role: "text")])
        #expect(NamedTarget.shows("saved", in: s, on: area, near: CGPoint(x: 500, y: 110)))
        #expect(!NamedTarget.shows("saved", in: s, on: area, near: CGPoint(x: 500, y: 300)))
        #expect(NamedTarget.shows("letter", in: s, on: area) && !NamedTarget.shows("", in: s, on: area))
    }

    @Test func stoppingEndsTheWaitAtOnce() async {
        let t = Date()
        _ = await run([[Self.control("Format", 300, 100)]], call("expect", ["text": "never", "seconds": 15], toolset: nil)) { _, loop in
            Task { @MainActor in try? await Task.sleep(nanoseconds: 300_000_000); loop.stop() }
        }
        #expect(Date().timeIntervalSince(t) < 3)
    }
}
