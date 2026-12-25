import Testing
@testable import KitteKit

@Suite struct AddresseeTests {
    let idle = AddressContext()
    let engaged = AddressContext(engaged: true)

    @Test func wakeWordOpensAndIsRemoved() {
        #expect(Addressee.afterWakeWord("קייט תפתח את הפתקים") == "תפתח את הפתקים")
        #expect(Addressee.afterWakeWord("היי קייט, מה כתוב פה") == "מה כתוב פה")
        #expect(Addressee.afterWakeWord("Hey Kitte open Safari") == "open safari")
        #expect(Addressee.afterWakeWord("קייט") == "")
        #expect(Addressee.afterWakeWord("Kitte, open Notes") == Addressee.afterWakeWord("Kite, open Notes"))
        #expect(Addressee.afterWakeWord("Kitte, open Notes") != nil)
        #expect(Addressee.afterWakeWord("קייט תפתח את הפתקים") == "תפתח את הפתקים")
        #expect(Addressee.afterWakeWord("היי קייט מה השעה") == "מה השעה")
        #expect(Addressee.afterWakeWord("Hey Kitte open Safari") == "open safari")
        #expect(Addressee.afterWakeWord("כעת מה השעה") == "מה השעה") // how Hebrew hears "קייט"
        #expect(Addressee.afterWakeWord("תפתח את הפתקים") == nil)
        #expect(Addressee.decide("קייט", context: idle) == .addressed(""))
    }

    @Test func clearComputerRequestsCountWithoutTheName() {
        #expect(Addressee.decide("תפתח את הכרום", context: idle) == .addressed("תפתח את הכרום"))
        #expect(Addressee.decide("מה כתוב פה על המסך", context: idle) == .addressed("מה כתוב פה על המסך"))
        #expect(Addressee.decide("אתה שומע אותי?", context: idle) == .addressed("אתה שומע אותי?"))
        #expect(Addressee.decide("open the settings window", context: idle) == .addressed("open the settings window"))
    }

    @Test func talkToOthersIsIgnored() {
        if case .ignore = Addressee.decide("כן אני אחזור אליך עוד מעט", context: idle) {} else { Issue.record("call talk not ignored") }
        if case .ignore = Addressee.decide("מה אתה אוכל היום בערב", context: idle) {} else { Issue.record("chat not ignored") }
        if case .ignore = Addressee.decide("אממ", context: engaged) {} else { Issue.record("filler not ignored") }
        if case .ignore = Addressee.decide("אני בשיחה רגע", context: engaged) {} else { Issue.record("call phrase not ignored") }
    }

    @Test func halfClearRequestAsksFirst() {
        // An imperative with nothing on the screen named.
        #expect(Addressee.decide("תבדוק מתי זה מתחיל", context: idle) == .maybe("תבדוק מתי זה מתחיל"))
    }

    @Test func inAConversationEverythingCounts() {
        #expect(Addressee.decide("ועכשיו את השני", context: engaged) == .addressed("ועכשיו את השני"))
        #expect(Addressee.decide("תודה", context: engaged) == .endConversation)
        #expect(Addressee.decide("זהו", context: engaged) == .endConversation)
    }

    @Test func roomTalkDuringAConversationIsNotAnInstruction() {
        if case .ignore = Addressee.decide("לא נראה לי שיש ברירה", context: engaged) {} else { Issue.record("room talk acted on") }
        if case .ignore = Addressee.decide("אני לא יודע רק האח שלי עם הכלב שלו אומר הוא בגינה", context: engaged) {} else { Issue.record("room talk acted on") }
        #expect(Addressee.decide("תגדיל את זה", context: engaged) == .addressed("תגדיל את זה"))
        #expect(Addressee.decide("ועכשיו תפתח את השני", context: engaged) == .addressed("ועכשיו תפתח את השני"))
    }

    @Test func directionMarksFromSpeechAreIgnored() {
        // The recognizer writes "\u{200F}תפתחי את המחשבון": still a clear request, no name needed.
        #expect(Addressee.decide("\u{200F}תפתחי את המחשבון", context: AddressContext()) == .addressed("\u{200F}תפתחי את המחשבון"))
    }

    /// Natural requests that no rule names one by one: the form of the verb,
    /// "לי", and things on a computer carry them.
    @Test func unlistedRequestsAreUnderstood() {
        let idle = AddressContext()
        for t in ["תארגני לי את הקבצים בתיקייה", "תצייר סמיילי באמצע המסך", "תציג על המסך את התשובה",
                  "אני רוצה שתפתח לי את היומן", "תשמיע לי שיר בספוטיפיי"] {
            #expect(Addressee.decide(t, context: idle) == .addressed(t), "\(t)")
        }
        // An unlisted verb with nothing else: asks, does not act on its own.
        #expect(Addressee.decide("תזמין לי מונית", context: idle) == .maybe("תזמין לי מונית"))
        // Once in a conversation, the same form is enough.
        #expect(Addressee.decide("ועכשיו תכווץ אותו", context: AddressContext(engaged: true)) == .addressed("ועכשיו תכווץ אותו"))
    }

    @Test func roomTalkWithTheSameLettersIsNot() {
        let idle = AddressContext()
        for t in ["תמיד אמרתי לך שזה יקר", "תודה רבה על הארוחה", "תביא לי את המים", "אני רוצה ללכת לישון",
                  "תמונה יפה יצאה לך", "תגיד לו שאני מגיע"] {
            if case .ignore = Addressee.decide(t, context: idle) {} else { Issue.record("room talk acted on: \(t)") }
        }
    }

    /// While a task runs, a longer sentence from the room must not slip into it.
    @Test func longRoomSentencesDoNotCorrectARunningTask() {
        let engaged = AddressContext(engaged: true)
        for t in ["הוא אמר שהמסך שלו נשבר אתמול", "אני חושב שהחלון בסלון פתוח"] {
            if case .ignore = Addressee.decide(t, context: engaged) {} else { Issue.record("slipped in: \(t)") }
        }
        #expect(Addressee.decide("לא, תפתח את הקובץ השני", context: engaged) == .addressed("לא, תפתח את הקובץ השני"))
        #expect(Addressee.decide("תעשה אותו יותר גדול בבקשה", context: engaged) == .addressed("תעשה אותו יותר גדול בבקשה"))
    }

    /// Talk to another app must not slip into a running task.
    @Test func shortTalkToOthersDoesNotSlipIntoATask() {
        let engaged = AddressContext(engaged: true)
        for t in ["תגיד חולצה של", "אתה יכול", "כן נכון"] {
            if case .ignore = Addressee.decide(t, context: engaged) {} else { Issue.record("slipped in: \(t)") }
        }
        for t in ["לא, ההוא", "דווקא השני", "יותר גדול"] {
            #expect(Addressee.decide(t, context: engaged) == .addressed(t), "\(t)")
        }
    }

    /// A stray word from the room must not cancel an approval.
    @Test func strayWordsDoNotSettleAnApproval() {
        let approving = AddressContext(engaged: true, awaitingAnswer: true, awaitingYesNo: true)
        for t in ["אין", "רגע אני בטלפון", "מה נשמע אצלך"] {
            if case .ignore = Addressee.decide(t, context: approving) {} else { Issue.record("settled by: \(t)") }
        }
        #expect(Addressee.decide("כן", context: approving) == .addressed("כן"))
        #expect(Addressee.decide("לא", context: approving) == .addressed("לא"))
        #expect(Addressee.decide("עצור", context: approving) == .addressed("עצור"))
    }

    @Test func hearingCheckIsAnsweredAtOnce() {
        #expect(Addressee.decide("\u{200F}שומע אותי", context: AddressContext()) == .addressed("\u{200F}שומע אותי"))
    }

    @Test func duringACallItAsksInsteadOfActing() {
        let call = AddressContext(inCall: true)
        // A clear request asks "for me?"; call talk is ignored; nothing runs on its own.
        #expect(Addressee.decide("תפתח את הכרום", context: call) == .maybe("תפתח את הכרום"))
        if case .ignore = Addressee.decide("כן אני שומע אותך מה שלומך", context: call) {} else { Issue.record("call talk acted on") }
        if case .ignore = Addressee.decide("נדבר על זה מחר בבוקר", context: call) {} else { Issue.record("call talk acted on") }
        #expect(Addressee.decide("קייט תפתח את הכרום", context: call) == .addressed("תפתח את הכרום"))
        let answering = AddressContext(inCall: true, awaitingAnswer: true)
        #expect(Addressee.decide("כן", context: answering) == .addressed("כן"))
    }

    @Test func appNamesHelp() {
        let ctx = AddressContext(appNames: ["spotify"])
        #expect(Addressee.score("תפעיל את spotify", appNames: ["spotify"]) > Addressee.score("תפעיל את זה"))
        if case .addressed = Addressee.decide("תפעיל את spotify", context: ctx) {} else { Issue.record("app request not addressed") }
    }
}

@Suite struct AnswerOrWorkTests {
    @Test func questionsGetAnAnswer() {
        #expect(SpeechIntent.wantsAnswer("מה מזג האוויר מחר"))
        #expect(SpeechIntent.wantsAnswer("כמה זה 9 כפול 6?"))
        #expect(SpeechIntent.wantsAnswer("תסביר לי מה כתוב פה"))
        #expect(SpeechIntent.wantsAnswer("\u{200F}איך מגיעים לתל אביב"))
    }
    @Test func workOrdersEndQuietly() {
        #expect(!SpeechIntent.wantsAnswer("תפתח את המחשבון"))
        #expect(!SpeechIntent.wantsAnswer("תשלח לדני הודעה שאני מאחר"))
        #expect(!SpeechIntent.wantsAnswer("תסגור את כל החלונות"))
    }
}

/// Long requests in the
/// middle of a conversation, and talk to people in the room.
@Suite struct LongRequestsInConversation {
    let engaged = AddressContext(engaged: true)
    func addressed(_ t: String) -> Bool { if case .addressed = Addressee.decide(t, context: engaged) { return true }; return false }

    @Test func requestsAreHeard() {
        #expect(addressed("תשמע אני רוצה בבקשה שתיכנס לאינטרנט ובעצם תבדוק לי אילו מסלולי הליכה יש בצפון"))
        #expect(addressed("לך רגע לעשות מחקר באינטרנט איך אנחנו אופים לחם שיהיה פריך מבחוץ"))
        #expect(addressed("יופי עכשיו אני רוצה בעצם שתחפש לי מידע הדוד מחר טס לחופשה ביוון"))
        #expect(addressed("אני אשמח שתחפש"))
        #expect(addressed("טוב אז ככה מה שאני צריך זה לבדוק לי כמה עולה כרטיס רכבת לחיפה ביום ראשון"))
    }

    @Test func roomTalkIsNot() {
        #expect(!addressed("נועה נועה תראי של יואב תראי מה שרון תסתכלי היא מראה לך איך היא מציירת את הבית"))
        #expect(!addressed("אני אמרתי היא לא בכיוון שלהם אין מה לעשות אי אפשר לסיים עד הבוקר תראה איזה גשם"))
        #expect(!addressed("היה לנו טיול ממש נחמד בשבת ליד האגם והמים היו קרים"))
    }
}

/// "שומע, אני רוצה שתגלול למטה" right after a task (heard as
/// "תגיד לו למטה") was ignored.
@Suite struct FollowUpAfterTask {
    let engaged = AddressContext(engaged: true, afterTask: true)
    func addressed(_ t: String) -> Bool { if case .addressed = Addressee.decide(t, context: engaged) { return true }; return false }

    @Test func scrollFollowUps() {
        #expect(addressed("שומע אני רוצה שתגיד לו למטה"))
        #expect(addressed("שומע אני רוצה שתגלול למטה"))
        #expect(addressed("תגלול למטה"))
        #expect(addressed("שומע תעלה למעלה"))
    }
}
