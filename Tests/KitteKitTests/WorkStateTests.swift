import Testing
@testable import KitteKit

/// The bubble says what Kitte does, in a word, and never what it thinks.
@Suite struct TheBubbleSaysWhatItDoes {
    @Test func theOneThatMattersMost() {
        #expect(WorkState.now(running: false) == nil)
        #expect(WorkState.now(running: false, hearing: true) == .listening)
        #expect(WorkState.now(running: true) == .working(step: 0, of: 0))
        #expect(WorkState.now(running: true, hearing: true, correcting: true) == .listening)
        #expect(WorkState.now(running: true, handsHeld: true, hearing: true) == .stopping)
        #expect(WorkState.now(running: true, correcting: true) == .correcting)
        #expect(WorkState.now(running: true, paused: true, handsHeld: true) == .paused)
    }

    @Test func aFewWordsAtMost() {
        for s in [WorkState.stopping, .listening, .correcting, .working(step: 2, of: 5)] { #expect(s.text.count <= 16) }
        #expect(WorkState.working(step: 2, of: 5).text.hasSuffix("2/5"))
        #expect(!WorkState.working(step: 1, of: 1).text.contains("/"))
    }

    @Test func theBrainIsToldToWriteNoNotes() {
        let d = DisplayInfo(id: 1, name: "Main", frame: .init(x: 0, y: 0, width: 100, height: 100), scaleFactor: 2, isMain: true)
        #expect(SystemPrompt.build(contextNotes: [], displays: [d], activeIndex: 0).contains("not one word before or between actions"))
    }
}
