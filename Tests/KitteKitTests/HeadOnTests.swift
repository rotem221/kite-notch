import Foundation
import Testing
@testable import KitteKit

/// The shown cursor sets out for the next place while the screen settles.
@MainActor @Suite struct HeadOnTests {
    private func click(_ x: Double) -> ToolCall { call("left_click", ["coordinate": [.number(x), 50]]) }
    private func run(_ turns: [ModelTurn], fail: Int? = nil, stopAt: Int? = nil) async -> (FakeDelegate, FakeInput) {
        let input = FakeInput(), delegate = FakeDelegate()
        var n = 0
        let loop = AgentLoop(session: FollowTalkTests.Brain(turns), screen: FakeScreen(), input: input, delegate: delegate, policy: SafetyPolicy(), options: AgentOptions(settleDelay: 0))
        input.onPerform = { op in if case .click = op { n += 1; if n == fail { input.failNext = true }; if n == stopAt { loop.stop() } } }
        _ = await loop.run("תעבור על הרשימה")
        return (delegate, input)
    }
    private func places(_ d: FakeDelegate) -> [CGPoint] { d.performed.compactMap(\.1) }

    @Test func itSetsOutForThePlaceOfTheNextStep() async {
        let (d, input) = await run([toolTurn(click(10), click(50), click(90))])
        #expect(places(d).count == 3 && input.ops.count == 3)
        #expect(d.heads.map(\.to) == Array(places(d).dropFirst()), "each next place, exactly where the click lands")
        #expect(d.heads.map(\.after) == [1, 2], "after the click before it, never before that one")
    }

    @Test func alsoOverAWait() async {
        let (d, _) = await run([toolTurn(click(10), call("wait", ["duration": 0.01]), click(50))])
        #expect(Set(d.heads.map(\.after)) == [1] && d.heads.allSatisfy { $0.to == places(d)[1] } && !d.heads.isEmpty)
    }

    /// What the next step is not known for: keys, a look, the end of the block.
    @Test func notOverOtherSteps() async {
        let (d, _) = await run([toolTurn(click(10), call("key", ["text": "Return"]), click(50))])
        #expect(d.heads.map(\.after) == [2])
        let (e, _) = await run([toolTurn(click(10)), toolTurn(click(50))])
        #expect(e.heads.isEmpty)
    }

    @Test func notAfterAStopOrAStepThatFailed() async {
        let (d, _) = await run([toolTurn(click(10), click(50), click(90))], fail: 1)
        #expect(d.heads.isEmpty)
        let (e, _) = await run([toolTurn(click(10), click(50), click(90))], stopAt: 1)
        #expect(e.heads.isEmpty)
    }
}
