import CoreGraphics
import Foundation
import Testing
@testable import KitteKit

/// The brain writes the numbers, and Swift ends the program when one that is too large, or no
/// number at all, becomes a whole number. Every tool gets such numbers in every place (but the web
/// search, and the one that waits for somebody to talk).
@MainActor
@Suite("Numbers that make no sense")
struct ExtremeNumberTests {
    static let numbers: [JSONValue] = [1e300, -1e300, 1e19, -1e19, 1e12, "nan", "inf", "-inf", "1e400", 0, -5]

    /// An input as the schema describes it, with `n` wherever there is a number.
    static func input(_ schema: JSONValue, _ n: JSONValue) -> JSONValue {
        if let first = schema["enum"]?.arrayValue?.first { return first }
        let type = schema["type"]?.stringValue ?? schema["type"]?.arrayValue?.first?.stringValue
        switch type {
        case "object": return .object((schema["properties"]?.objectValue ?? [:]).mapValues { input($0, n) })
        case "array":
            let count = schema["minItems"]?.intValue ?? 4
            return .array((0..<count).map { _ in input(schema["items"] ?? ["type": "number"], n) })
        case "number", "integer": return n
        case "boolean": return true
        default: return "a"
        }
    }

    private func run(_ calls: [ToolCall]) async -> [ToolResult] {
        let session = FakeSession(calls.map { toolTurn($0) } + [endTurn("ok")]), delegate = FakeDelegate()
        let loop = AgentLoop(session: session, screen: FakeScreen(), input: FakeInput(), delegate: delegate, policy: SafetyPolicy(),
                             options: AgentOptions(settleDelay: 0, autoScreenshotAfterBatch: false))
        _ = await loop.run("go")
        // What the app does with them: a wait in nanoseconds.
        for card in delegate.cards { #expect(card.seconds.isFinite && card.seconds * 1e9 < 1e19) }
        #expect(delegate.shownFor.allSatisfy { $0.isFinite && $0 * 1e9 < 1e19 })
        for p in delegate.annotations.flatMap(\.points) { #expect(abs(p.x) < 1e9 && abs(p.y) < 1e9) }
        return session.inputs.flatMap(\.toolResults)
    }

    @Test(arguments: KitteTools.all.filter { ![KitteTools.research, KitteTools.followTalk].contains($0.name) })
    func everyToolTakesThem(_ tool: CustomToolSpec) async {
        for n in Self.numbers {
            let calls = [call("screenshot"), call(tool.name, Self.input(tool.schema, n), toolset: nil)]
            #expect(await run(calls).count >= 1)
        }
    }

    @Test func everyActionTakesThem() async {
        for n in Self.numbers {
            let two: JSONValue = .array([n, n]), four: JSONValue = .array([0, 0, n, n])
            for name in ["left_click", "right_click", "double_click", "mouse_move", "left_mouse_down", "left_mouse_up"] {
                _ = await run([call("screenshot"), call(name, ["coordinate": two])])
                if let action = try? ComputerAction.parse(name: name, input: ["coordinate": two]) { #expect(!action.summary.isEmpty) }
            }
            _ = await run([call("screenshot"), call("left_click_drag", ["start_coordinate": [1, 1], "coordinate": two])])
            _ = await run([call("screenshot"), call("zoom", ["region": four])])
            _ = await run([call("screenshot"), call("scroll", ["coordinate": two, "scroll_direction": "down", "scroll_amount": n])])
            _ = await run([call("screenshot"), call("key", ["text": "a", "repeat": n])])
        }
    }

    /// Hundreds of these in a row took minutes to look through.
    @Test func manyFencesInARow() {
        let clock = ContinuousClock.now
        #expect(ClaudeCodeSession.stripMarkup(String(repeating: "`", count: 400) + " words").hasSuffix("words"))
        #expect(ClaudeCodeSession.stripMarkup("```\n```json\n``````") == "")
        #expect(clock.duration(to: .now) < .seconds(2))
    }

    /// Dashes that nobody can see are a whole line: there would be hundreds of thousands of them.
    @Test func dashesTooSmallToSee() {
        func dashes(_ more: String) -> Int? {
            Drawing(svg: "<svg viewBox=\"0 0 100 100\"><g fill=\"none\" stroke=\"red\" \(more)><path d=\"M0 0H90\"/></g></svg>")?.elements.first?.dash.count
        }
        #expect(dashes("stroke-dasharray=\"0.01\"") == 0)
        #expect(dashes("stroke-dasharray=\"6 4\"") == 2)
        #expect(dashes("stroke-dasharray=\"0 8\"") == 2)
        #expect(dashes("stroke-dasharray=\"0.1 0.1\" transform=\"scale(10)\"") == 2)
    }
}
