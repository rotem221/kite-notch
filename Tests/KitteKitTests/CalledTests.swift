import Testing
import Foundation
@testable import KitteKit

/// The user turns listening on and talks: Kitte answers, and "do you hear me?"
/// in any wording gets a yes.
@Suite struct CalledTests {
    @Test(arguments: ["היי, אתה שומע אותי עכשיו?", "הלו הלו אתה שומע אותי?", "היי קייד אתה שומע אותי?", "אתה שומע אותי או לא?", "שומע אותי?",
                      "תגיד אתה בכלל שומע אותי?", "אתה לא שומע אותי?", "hey there can you hear me now", "hello hello do you hear me"])
    func hearingCheckInOtherWords(_ t: String) {
        #expect(SmallTalk.kind(t) == .hearingCheck)
        #expect(Addressee.decide(t, context: AddressContext()) == .addressed(t))
        #expect(Addressee.decide(t, context: AddressContext(engaged: true)) == .addressed(t))
        // On a call the question is for the person there.
        #expect(Addressee.decide(t, context: AddressContext(inCall: true)) != .addressed(t))
    }

    @Test(arguments: ["אתה שומע אותי תפתח את המחשבון בבקשה", "היא לא שומעת אותי", "דיברתי עם אמא והיא אמרה שהיא לא שומעת אותי", "hey can you hear me open the calculator please",
                      "שמעתי שהוא לא שומע אותי טוב"])
    func notOnlyAHearingCheck(_ t: String) { #expect(SmallTalk.kind(t) != .hearingCheck) }

    @Test func theFirstWordsAfterThePressAreForKitte() {
        let called = AddressContext(engaged: true, justCalled: true)
        for t in ["מה המצב איתך היום חבר", "יש לי פגישה מחר בבוקר", "what about the weather tomorrow"] {
            #expect(Addressee.decide(t, context: called) == .addressed(t))
            #expect(Addressee.decide(t, context: AddressContext(engaged: true)) != .addressed(t))
        }
    }

    @Test func thePressDoesNotOpenEverything() {
        #expect(Addressee.decide("אממ", context: AddressContext(engaged: true, justCalled: true)) == .ignore(reason: "filler"))
        // To someone else, on a call, or while an approval waits: as before.
        for (t, c) in [("אני בשיחה אחזור אליך", AddressContext(engaged: true, justCalled: true)),
                       ("יש לי פגישה מחר בבוקר", AddressContext(inCall: true, justCalled: true)),
                       ("יש לי פגישה מחר בבוקר", AddressContext(engaged: true, awaitingAnswer: true, awaitingYesNo: true, justCalled: true))] {
            if case .addressed = Addressee.decide(t, context: c) { Issue.record("taken as a request: \(t)") }
        }
    }
}
