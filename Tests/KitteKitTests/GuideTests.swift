import Testing
@testable import KitteKit

@Suite struct GuideTests {
    @Test(arguments: ["מה אתה יודע לעשות?", "קייט, מה אתה יכול לעשות", "תן לי הדרכה בבקשה", "אז איך משתמשים בך?", "תראה לי מה אתה יודע לעשות", "what can you do?", "Kitte, give me a tour", "show me how to use you please"])
    func theGuideIsAskedFor(_ t: String) { #expect(GuideTalk.asks(t) == .all, "\(t)"); #expect(Addressee.score(t) >= 2) }

    @Test func aboutOneThing() {
        #expect(GuideTalk.asks("תן לי הדרכה על טקסט מסומן") == .one(.text))
        #expect(GuideTalk.asks("תן לי הדרכה על אישורים") == .one(.approve))
        #expect(GuideTalk.asks("give me a tour of selected text") == .one(.text))
    }

    @Test(arguments: ["מה אתה יכול לעשות עם הקובץ הזה", "תן לי הדרכה איך עושים טבלה באקסל", "תראה לי דוגמאות של מצגות", "what can you do about this error", "תראה איך אני מכין דוח", "איך משתמשים במדפסת", "מה עושים היום"])
    func somethingElse(_ t: String) { #expect(GuideTalk.asks(t) == nil, "\(t)") }

    @Test func wordsWhileItRuns() {
        for t in ["הבא", "הלאה בבקשה", "תמשיך", "next one"] { #expect(GuideTalk.move(t) == .next, "\(t)") }
        for t in ["תחזור", "אחורה", "go back"] { #expect(GuideTalk.move(t) == .back, "\(t)") }
        for t in ["שוב", "עוד פעם"] { #expect(GuideTalk.move(t) == .again, "\(t)") }
        for t in ["די", "תסגור את ההדרכה", "תודה רבה", "הבנתי", "got it", "stop"] { #expect(GuideTalk.move(t) == .close, "\(t)") }
        // The example itself, tried at once.
        for t in ["כמה זה 18 כפול 23", "תסגור את החלון של ספארי", "תקצר"] { #expect(GuideTalk.move(t) == nil, "\(t)") }
    }

    @Test func everyAbilityHasWordsInBothLanguages() {
        for a in Ability.allCases { #expect(!a.title.isEmpty && !a.line.isEmpty && !a.example.isEmpty && GuideTalk.asks("תן לי הדרכה על \(a.words.first { $0.first! >= "א" }!)") == .one(a)) }
    }

    /// The guide's own sentence begins the work along with the talk.
    @Test func theExampleOfTheTalkIsUnderstood() {
        #expect(FollowTalk.asks("תצייר את מה שאני מסביר") && FollowTalk.asks("Draw while I explain"))
    }
}
