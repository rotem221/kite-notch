import Testing
import Foundation
import CoreGraphics
@testable import KitteKit

@MainActor
@Suite struct SpokenAnswerTests {
    let approving = AddressContext(engaged: true, awaitingAnswer: true, awaitingYesNo: true)

    @Test(arguments: ["do not approve", "not ok", "don\u{2019}t approve it", "never go", "okay stop", "okay wait", "ok cancel it", "cancel go back",
                      "אוקיי רגע", "בסדר תעצור", "כן? רגע חכה", "בטל אישור"])
    func refusalOrStopDoesNotApprove(_ t: String) {
        #expect(VoiceCommands.confirmation(t) != true, "\(t)")
    }

    @Test(arguments: ["okay I'm coming", "let's go home", "Kate said yes", "אוקיי אני בא", "בסדר אמא"])
    func roomTalkDoesNotApprove(_ t: String) {
        if case .addressed(let x) = Addressee.decide(t, context: approving) {
            #expect(VoiceCommands.confirmation(x) != true, "\(t)")
        }
    }

    /// nil here makes AppModel.handleUserText deny the step.
    @Test(arguments: ["sure", "yep", "do it", "yes please send it now", "go ahead", "בטח", "כן תשלח את זה עכשיו", "yes", "כן", "אני מאשר", "אני מאשרת", "כן אני מאשר", "I approve",
                      "yes run it", "כן תריץ", "yes close it", "כן תסגור", "yes click it", "כן תלחץ", "of course", "yes that\u{2019}s fine", "כן מעולה"])
    func clearYesApproves(_ t: String) {
        #expect(VoiceCommands.confirmation(t) == true, "\(t)")
    }

    /// Words that change what is approved, or put it off, are no yes.
    @Test(arguments: ["yes but to Dana", "כן אבל לדנה", "yes send it to Dana instead", "רגע", "wait"])
    func aYesWithAChangeDoesNotApprove(_ t: String) {
        #expect(VoiceCommands.confirmation(t) != true, "\(t)")
    }

    @Test(arguments: ["stop", "wait", "hold on", "pause", "עצור", "רגע", "חכה", "תחכה", "שנייה"])
    func waitWhileWorkingIsHeard(_ t: String) {
        #expect(Addressee.decide(t, context: AddressContext(engaged: true, working: true)) == .addressed(t), "\(t) \(Addressee.decide(t, context: AddressContext(engaged: true, working: true)))")
    }

    @Test func anUnclearYesKeepsTheQuestionOpen() {
        for t in ["כן אמא", "yes mom", "okay I'm coming"] { #expect(VoiceCommands.isUnclearYes(t), "\(t)") }
        for t in ["yes but to Dana", "כן אבל לדנה", "כן תשלח לדנה", "no", "כן", "send it later"] { #expect(!VoiceCommands.isUnclearYes(t), "\(t)") }
    }
}
