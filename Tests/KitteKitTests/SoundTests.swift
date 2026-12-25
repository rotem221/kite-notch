import Foundation
import Testing
@testable import KitteKit

struct SoundTests {
    @Test(arguments: InterfaceSound.allCases)
    func everySoundIsSoftFromStartToEnd(_ sound: InterfaceSound) {
        let (left, right) = SoundDesign.samples(for: sound)
        #expect(left.count == right.count)
        #expect(left.first == 0 && right.first == 0)
        #expect(left.last == 0 && right.last == 0)

        var peak = 0.0, step = 0.0, finite = true
        for channel in [left, right] {
            for i in 1..<channel.count {
                finite = finite && channel[i].isFinite
                peak = max(peak, abs(channel[i]))
                step = max(step, abs(channel[i] - channel[i - 1]))
            }
        }
        #expect(finite)
        #expect(peak < 0.35)
        // A strike or a click is a jump between two samples.
        #expect(step < 0.03)
        // It swells in: a hundredth of a second after the start it is still quiet.
        #expect(left[0..<441].allSatisfy { abs($0) < 0.02 })
        #expect(abs(SoundDesign.loudestRMS(left, right) - sound.loudness) < 0.002)
    }

    @Test func waitingForTheUserIsLouderThanTheMicrophone() {
        #expect(InterfaceSound.wait.loudness > 2 * InterfaceSound.listen.loudness)
    }

    @Test func theWAVFileIsWellFormed() {
        let wav = SoundDesign.wav(for: .listen)
        func number<T: FixedWidthInteger>(_ at: Int, _: T.Type) -> Int {
            Int(wav[at..<(at + MemoryLayout<T>.size)].reversed().reduce(T(0)) { $0 << 8 | T(truncatingIfNeeded: $1) })
        }
        #expect(String(decoding: wav[0..<4], as: UTF8.self) == "RIFF")
        #expect(String(decoding: wav[8..<16], as: UTF8.self) == "WAVEfmt ")
        #expect(number(4, UInt32.self) == wav.count - 8)
        #expect(number(22, UInt16.self) == 2)
        #expect(number(24, UInt32.self) == 44_100)
        #expect(number(40, UInt32.self) == wav.count - 44)
    }
}
