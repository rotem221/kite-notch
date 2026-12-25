import Foundation
import Testing
@testable import KitteKit

@Suite struct RoomTalkTests {
    let t0 = Date(timeIntervalSince1970: 1_000_000)
    private func at(_ s: Double) -> Date { t0.addingTimeInterval(s) }

    @Test func talkWithSomeoneElseIsRemembered() {
        var r = RoomTalk()
        #expect(!r.withOthers(now: at(0)))
        r.add("כן אמא אני אגיע בערב", side: .others, at: at(0))
        #expect(r.withOthers(now: at(20)))
        // Words nobody can place, or a stray word, change nothing.
        r.add("אולי כן אולי לא", side: .unclear, at: at(21))
        r.add("כן", side: .others, at: at(22))
        #expect(r.withOthers(now: at(23)))
        // It ends by itself.
        #expect(!r.withOthers(now: at(100)))
    }

    @Test func aRequestToKitteEndsIt() {
        var r = RoomTalk()
        r.add("כן אמא אני אגיע בערב", side: .others, at: at(0))
        r.add("תפתח לי את היומן", side: .kite, at: at(10))
        #expect(!r.withOthers(now: at(11)))
        // The brain found it was not for Kitte after all.
        r.add("תפתח לי את היומן", side: .others, at: at(14))
        #expect(r.withOthers(now: at(15)))
        #expect(r.lines.count == 2)
    }

    @Test func aStrayWordAloneIsNoTalk() {
        var r = RoomTalk()
        r.add("טוב", side: .others, at: at(0))
        #expect(!r.withOthers(now: at(1)))
    }

    @Test func onlyAFewMinutesAreKept() {
        var r = RoomTalk()
        for i in 0..<30 { r.add("משפט מספר \(i) בשיחה", side: .others, at: at(Double(i))) }
        #expect(r.lines.count == 10)
        r.add("משפט חדש לגמרי עכשיו", side: .others, at: at(400))
        #expect(r.lines.count == 1)
    }

    @Test func theQuestionCarriesTheTalkAround() {
        var r = RoomTalk()
        r.add("כן אמא אני אגיע בערב", side: .others, at: at(0))
        r.add("תבדוק את זה", side: .unclear, at: at(5))
        let q = AddresseeQuestion(sentence: "תבדוק את זה", withKitte: ["User: תפתח מייל"], secondsSinceKitte: 40,
                                  room: r.described(now: at(6), except: "תבדוק את זה"), kitteAsked: "לשלוח?", inCall: true).prompt
        #expect(q.contains("6 s ago, to someone else: כן אמא"))
        #expect(q.contains("the last of it 40 s ago"))
        #expect(q.contains("waiting for an answer to: לשלוח?"))
        #expect(q.contains("on a call"))
        #expect(q.components(separatedBy: "תבדוק את זה").count == 2)
        #expect(AddresseeQuestion.parse("KITE.") == .kite)
        #expect(AddresseeQuestion.parse("other") == .other)
        #expect(AddresseeQuestion.parse(nil) == .unsure)
    }

    /// Seen in real use: few "yes" words and many "no" words made every long
    /// sentence of new words come out as "for Kitte".
    @Test func newWordsDoNotDecide() {
        var l = AddressLearning()
        for t in ["תפתח מחשבון", "תסגור חלון", "תציג יומן"] { l.learn(t, profile: SpeechProfile(), addressed: true) }
        for i in 0..<11 { l.learn("סיפור ארוך מאוד שסיפרתי לחבר ביום מספר \(i) בעבודה אצלנו במשרד הראשי", profile: SpeechProfile(), addressed: false) }
        let odds = l.logOdds("אתמול הלכנו לים וראינו שקיעה יפה ואכלנו ארטיק קר עם הילדים והשכנים", profile: SpeechProfile())
        #expect((odds ?? 1) < 0)
    }

    @Test func aLongAsideIsNotAnAnswer() {
        let waiting = AddressContext(engaged: true, awaitingAnswer: true)
        if case .ignore = Addressee.decide("לא ראינו אותך היום בצהריים ואמרנו איפה דני", context: waiting) {} else { Issue.record("taken as an answer") }
        #expect(Addressee.decide("את השני מלמעלה", context: waiting) == .addressed("את השני מלמעלה"))
        #expect(Addressee.decide("כן תעביר את זה לתיקייה של הצוות ואז תמשיך", context: waiting) == .addressed("כן תעביר את זה לתיקייה של הצוות ואז תמשיך"))
    }
}
