import Testing
@testable import KitteKit

/// "Listening" comes with the first word when Kitte is spoken to, and goes away
/// when it is not.
@Suite struct ListeningShown {
    func shows(_ text: String, toKitte: Bool = false, running: Bool = false, withOthers: Bool = false, inCall: Bool = false) -> Bool {
        WorkState.showsListening(toKitte: toKitte, running: running, withOthers: withOthers, inCall: inCall,
                                 score: Addressee.score(text), words: SpeechIntent.words(text).count)
    }

    @Test func fromTheFirstWord() {
        for t in ["תפתח", "אז", "תפתח לי את המחשבון בבקשה"] {
            #expect(shows(t), "\(t)")
            #expect(shows(t, running: true), "\(t)")
            #expect(shows(t, toKitte: true, withOthers: true, inCall: true), "\(t)")
        }
        #expect(WorkState.now(running: true, hearing: true, step: 2, of: 3) == .listening)
    }

    @Test func aRequestInTheMiddleOfATalkShowsIt() {
        #expect(!shows("אז", withOthers: true))
        #expect(shows("תפתח לי את המחשבון בבקשה", withOthers: true))
        #expect(shows("תפתח לי את המחשבון בבקשה", running: true, withOthers: true))
    }

    @Test func notOverATalkWithSomeoneElse() {
        let story = "היא הייתה אתמול אצל אמא והיה ממש נחמד"
        #expect(!shows(story))
        #expect(!shows(story, withOthers: true))
        #expect(!shows(story, running: true, withOthers: true))
        #expect(!shows("אני בשיחה אחזור אליך", running: true))
        #expect(!shows("תפתח לי את המחשבון בבקשה", inCall: true))
    }

    @Test func onlyCallAppsMeanACall() {
        for a in ["zoom.us", "Microsoft Teams", "Google Chrome", "FaceTime", "WhatsApp"] { #expect(CallApps.isCall(a), "\(a)") }
        for a in ["Task Board", "Voice Memos", "Superwhisper", "Research Notes"] { #expect(!CallApps.isCall(a), "\(a)") }
    }
}
