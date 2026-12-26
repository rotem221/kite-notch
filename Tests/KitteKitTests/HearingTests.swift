import Testing
@testable import KitteKit

@Suite struct HearingWithAnotherAppOnTheMicrophone {
    @Test func oneChannelStaysAsItIs() {
        var m = MicMix()
        #expect(m.next(levels: [-60], seconds: 0.02) == (0, 1))
    }

    @Test func aSilentFirstChannelIsNotUsed() {
        var m = MicMix()
        #expect(m.next(levels: [-140, -40, -42], seconds: 0.02).channel == 1)
        // A small difference does not switch; a clear one does, soon.
        for _ in 0..<50 { _ = m.next(levels: [-140, -42, -40], seconds: 0.02) }
        #expect(m.channel == 1)
        for _ in 0..<50 { _ = m.next(levels: [-140, -140, -40], seconds: 0.02) }
        #expect(m.channel == 2)
    }

    @Test func quietIsMadeLouderAndLoudIsLeft() {
        var m = MicMix()
        #expect(m.next(levels: [-48, -48, -48], seconds: 0.02).gain > 9)
        #expect(m.next(levels: [-20, -20, -20], seconds: 0.02).gain == 1)
        // The room between words does not come up at once.
        for _ in 0..<100 { _ = m.next(levels: [-60, -60, -60], seconds: 0.02) }
        #expect(m.next(levels: [-60, -60, -60], seconds: 0.02).gain == 1)
    }

    @Test func troubleIsSaidOnlyWhenThereIsSome() {
        #expect(HearingTrouble.now(open: 2, peak: -140, voice: 0, words: false) == nil)
        #expect(HearingTrouble.now(open: 5, peak: -140, voice: 0, words: false) == .silent)
        #expect(HearingTrouble.now(open: 60, peak: -50, voice: 1, words: false) == nil)   // nobody spoke
        #expect(HearingTrouble.now(open: 9, peak: -30, voice: 5, words: false) == .noWords)
        #expect(HearingTrouble.now(open: 60, peak: -30, voice: 40, words: true) == nil)
    }
}

@Suite struct TheLoudnessOfTheMicrophone {
    @Test func raisingIsOfferedOnlyWhenItWasTurnedDown() {
        #expect(MicVolume.isLow(0.47))
        #expect(MicVolume.isLow(0))
        #expect(!MicVolume.isLow(0.82))
        #expect(!MicVolume.isLow(MicVolume.good))
        // A microphone the Mac does not control.
        #expect(!MicVolume.isLow(nil))
    }

    @Test func aPercentIsALoudness() {
        #expect(MicVolume.level(percent: 80) == 0.8)
        #expect(MicVolume.level(percent: 100) == 1)
        #expect(MicVolume.level(percent: 0) == nil)
        #expect(MicVolume.level(percent: 180) == nil)
        #expect(MicVolume.level(percent: .nan) == nil)
        #expect(MicVolume.percent(0.470588) == 47)
    }

    @Test func theToolIsOffered() {
        #expect(KitteTools.all.contains { $0.name == KitteTools.microphoneVolume })
    }
}
