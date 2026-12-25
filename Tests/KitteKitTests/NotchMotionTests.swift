import Testing
@testable import KitteKit

@Suite struct NotchMotionTests {
    @Test(arguments: [NotchMotion.arriving, .leaving], [false, true])
    func startsAndEndsDark(_ motion: NotchMotion, still: Bool) {
        #expect(motion.light(at: 0, still: still).strength == 0)
        #expect(motion.light(at: motion.length, still: still).strength == 0)
        #expect(motion.light(at: motion.length - 0.01, still: still).strength < 0.05)
        let steps = stride(from: 0.0, through: motion.length, by: 1.0 / 120).map { motion.light(at: $0, still: still) }
        #expect(steps.contains { $0.strength > 0.9 })
        for light in steps {
            #expect((0...1).contains(light.reach) && (0...1).contains(light.strength) && (0...1).contains(light.spread))
        }
        // No flashes: the light never jumps between two frames.
        for (a, b) in zip(steps, steps.dropFirst()) { #expect(abs(a.strength - b.strength) < 0.2) }
    }

    @Test func opensOutwardsAndClosesInwards() {
        #expect(NotchMotion.arriving.light(at: 0.1).reach < NotchMotion.arriving.light(at: 0.5).reach)
        #expect(NotchMotion.leaving.light(at: 0.1).reach > NotchMotion.leaving.light(at: 0.4).reach)
        #expect(NotchMotion.arriving.light(at: 0.1, still: true).reach == 1)
    }

    @Test func theWingsAreInBeforeTheLightIsOut() {
        #expect(NotchMotion.foldDelay + NotchMotion.fold < NotchMotion.leaving.length)
    }
}
