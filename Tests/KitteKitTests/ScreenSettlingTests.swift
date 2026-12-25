import Foundation
import Testing
@testable import KitteKit

/// The next step comes as soon as the screen is ready, and not before.
@Suite struct NoWaitingForNothing {
    let t = Date(timeIntervalSince1970: 1000)
    func at(_ s: Double) -> Date { t.addingTimeInterval(s) }
    func settled(_ now: Double, change: Double, idle: Double = 0.6) -> Bool? {
        ScreenSettling.settled(now: at(now), start: t, lastChange: at(change), quiet: 0.2, idle: idle, maximum: 2)
    }

    @Test func afterAnAction() {
        #expect(settled(0.3, change: 0.2) == nil)       // still moving
        #expect(settled(0.41, change: 0.2) == true)     // still again
        #expect(settled(0.4, change: -5) == nil)        // may still come
        #expect(settled(0.6, change: -5) == false)      // nothing came
        #expect(settled(0.36, change: -5, idle: 0.35) == false)
        #expect(settled(2.0, change: 1.95) == true)     // never still: go on
    }

    @Test func aShortWaitRightAfterAnActionGoesOnFromIt() {
        #expect(ScreenSettling.waitCounts(from: at(0.65), maximum: 1, actionAt: t, watchedUntil: at(0.6)) == t)
    }

    @Test func otherWaitsCountFromNow() {
        #expect(ScreenSettling.waitCounts(from: at(0.65), maximum: 3, actionAt: t, watchedUntil: at(0.6)) == at(0.65)) // loading
        #expect(ScreenSettling.waitCounts(from: at(4), maximum: 1, actionAt: t, watchedUntil: at(0.6)) == at(4))       // the brain looked meanwhile
        #expect(ScreenSettling.waitCounts(from: at(4), maximum: 1, actionAt: nil, watchedUntil: nil) == at(4))
    }

    @Test func onlyKeysThatChangeNothingAreShort() throws {
        func idle(_ k: String) throws -> Double { ScreenSettling.idle(after: .key(try KeyMapping.parse(k), raw: k, repeat: 1)) }
        for k in ["Escape", "cmd+a", "cmd+c", "Left"] { #expect(try idle(k) == 0.35, "\(k)") }
        for k in ["Return", "cmd+v", "cmd+d", "cmd+shift+a", "cmd+t", "Tab"] { #expect(try idle(k) == 0.6, "\(k)") }
    }
}
