import Foundation
import Testing
@testable import KitteKit

/// What the user says for the new tools reaches Kitte, and the talk around does not.
@Suite struct NewToolsSpokenTests {
    @Test(arguments: ["תקצר", "תקצר את זה", "תתרגם לאנגלית", "תתרגם את זה", "תענה לו", "תנסח את זה יותר יפה", "תתקן את השגיאות", "תגיד לי כשההורדה נגמרת", "תעדכן אותי כשהוא עונה", "תודיע לי כשזה מסתיים",
                      "תראה איך אני מוציא חשבונית", "תפסיק לעקוב", "shorten this", "translate it to Hebrew", "tell me when the download is done", "watch how I do it"])
    func isARequest(_ text: String) {
        for c in [AddressContext(engaged: true), AddressContext(justCalled: true)] {
            if case .addressed = Addressee.decide(text, context: c) {} else { Issue.record("\(text): \(Addressee.decide(text, context: c)), score \(Addressee.score(text))") }
        }
        #expect(SmallTalk.kind(text) == nil)
    }

    @Test(arguments: ["תגיד לי כשאתה מגיע הביתה", "הוא אמר לי שהוא יענה מחר", "היא תרגמה את זה כבר"]) func talkIsNot(_ text: String) {
        if case .addressed = Addressee.decide(text, context: AddressContext()) { Issue.record("\(text)") }
        #expect(TeachingTalk.begins("תראה איך אני נראה היום") == nil)
    }
}
