import Testing
@testable import KiteKit

@Suite struct HandsStopAnywhereInTheSentence {
    /// The word at which the hands stop, as the sentence comes in.
    private func heldAt(_ sentence: String) -> (String, VoiceCommands.Hold)? {
        let w = sentence.split(separator: " ")
        for n in 1...w.count { if let h = VoiceCommands.holdsHands(w.prefix(n).joined(separator: " ")) { return (String(w[n - 1]), h) } }
        return nil
    }

    @Test func inTheMiddleOfALongSentence() {
        #expect(heldAt("יש לי בעיה עם הצבעים של המצגת הזאת לפני שאתה שולח אותה רגע אני רוצה לבדוק")?.0 == "רגע")
        #expect(heldAt("אני חושב שהמסמך הזה עוד לא מוכן אז תעצור ונבדוק אותו")! == ("תעצור", .strong))
        #expect(heldAt("המצגת לא נראית טוב אז אל תשלח אותה עדיין")! == ("תשלח", .soft))
        #expect(heldAt("המצגת לא נראית טוב אז אל לשלוח אותה עדיין")! == ("לשלוח", .soft))
        #expect(heldAt("the slides look wrong so please don't send them yet")?.1 == .soft)
        #expect(heldAt("שומע תעצור")! == ("תעצור", .strong))
    }

    @Test func otherWordsDoNot() {
        #expect(heldAt("תפתח את הפתקים ותכתוב רשימת קניות של חלב לחם וביצים") == nil)
        #expect(heldAt("אל תשכח להוסיף גם ביצים") == nil)
        #expect(heldAt("אמרתי לו לעצור ליד הבית") == nil)
        #expect(heldAt("תפסיק להקשיב")?.0 != "להקשיב")
    }
}
