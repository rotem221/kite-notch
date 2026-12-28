import Foundation
import Testing
@testable import KitteKit

/// The work starts when there is something to do in the words, not by their number.
@Suite struct StartsWhenThereIsSomethingToDo {
    /// The words at which a sentence said in one flow starts the work.
    private func starts(_ sentence: String) -> String? {
        var u = UtteranceTracker(quick: true); let w = sentence.split(separator: " ")
        for i in 1...w.count { if case .startTask(let t) = u.flow(w.prefix(i).joined(separator: " ")) { return t } }
        return nil
    }

    @Test func clearWordsStartAtOnce() {
        #expect(starts("תפתח את הפתקים ותכתוב פתק חדש עם רשימת קניות") == "תפתח את הפתקים")
        #expect(starts("open the calculator and add five to seven") == "open the calculator")
        #expect(starts("אני רוצה שתפתח לי את ספארי ותחפש מתכון") == "אני רוצה שתפתח לי את ספארי")
        #expect(starts("open the edit form of the second row and save") == "open the edit form of the second")
        #expect(starts("תשנה את הכמות של העגבניות לעשר ותשמור") == "תשנה את הכמות של העגבניות")
        #expect(starts("תפתח את העריכה של המלפפון ותשמור") == "תפתח את העריכה של המלפפון")
    }

    @Test func theWayInDoesNot() {
        #expect(starts("אני רוצה שתעשה לי משהו עכשיו") == nil)
        #expect(starts("תקשיב רגע אני צריך שתעזור לי עם") == nil)
        #expect(starts("אני רוצה שאתה תעשה לי רגע תפתח את המחשבון ותחשב") == "אני רוצה שאתה תעשה לי רגע תפתח את המחשבון")
        #expect(starts("i want you to please just open") == nil)
    }

    @Test func neverHeldBackForGood() {
        #expect(starts("אני רוצה עכשיו לספר לך על הדוח של אתמול כי הוא לא נראה טוב בכלל") != nil)
    }

    @Test func aShortClearRequestStartsAtABreath() {
        var u = UtteranceTracker(quick: true)
        #expect(u.pause("תפתח ספארי") == .startTask("תפתח ספארי"))
        #expect(u.end("תפתח ספארי") == .none)
        #expect(u.pause("תפתח לי") == .none)
        #expect(u.pause("כן") == .none)
        #expect(u.pause("תעצור") == .none)
        #expect(u.pause("scroll down") == .startTask("scroll down"))
        #expect(u.end("scroll down") == .none)
        #expect(u.pause("תכתוב", minWords: .max) == .none)
    }

    @Test func whatEachWordIs() {
        for t in ["תלחץ על הכפתור", "תגלול למטה", "ותמחק את השורה", "אתה יכול לפתוח את המייל", "send it to dana"] { #expect(FirstStep.clarity(t) == .clear, "\(t)") }
        for t in ["תפתח", "תפתח את", "אני רוצה", "תקשיב", "אתה יכול", "תעשה לי", "תפתח לי בבקשה את"] { #expect(FirstStep.clarity(t) == .opening, "\(t)") }
        for t in ["מה כתוב כאן", "how much is it"] { #expect(FirstStep.clarity(t) == .unknown, "\(t)") }
    }
}

/// "Wait" at the start of a spoken request ends with the words, not with the clock.
@MainActor @Suite struct WaitingForTheRestOfTheWords {
    private func run(_ act: @escaping @MainActor (AgentLoop, FakeDelegate) async -> Void) async -> (String, Double) {
        let session = FakeSession([ModelTurn(toolCalls: [call("wait", ["duration": 2], id: "w")], stopReason: .toolUse), ModelTurn(text: ["ok"], stopReason: .endTurn)])
        let d = FakeDelegate(); d.speaking = true
        let loop = AgentLoop(session: session, screen: FakeScreen(), input: FakeInput(), delegate: d, policy: SafetyPolicy(), options: AgentOptions())
        let t = Date()
        async let end = loop.run(SpeechIntent.earlyTask("אני רוצה שתעשה"))
        await act(loop, d)
        _ = await end
        var texts: [String] = []
        for r in session.inputs.dropFirst().first?.toolResults ?? [] { for c in r.content { if case .text(let x) = c { texts.append(x) } } }
        return (texts.joined(separator: "\n"), Date().timeIntervalSince(t))
    }

    @Test func goesOnWhenThereIsSomethingToDo() async {
        let (text, took) = await run { loop, d in
            try? await Task.sleep(nanoseconds: 150_000_000)
            loop.note(SpeechIntent.stillSpeaking("אני רוצה שתעשה לי"), said: "אני רוצה שתעשה לי")
            try? await Task.sleep(nanoseconds: 300_000_000)
            loop.note(SpeechIntent.stillSpeaking("אני רוצה שתעשה לי סדר תפתח את הפתקים"), said: "אני רוצה שתעשה לי סדר תפתח את הפתקים")
            d.speaking = false
        }
        #expect(!text.contains("finished speaking"))
        #expect(took > 0.4)
    }

    @Test func isToldThatTheSentenceIsOver() async {
        let (text, took) = await run { loop, d in
            try? await Task.sleep(nanoseconds: 200_000_000)
            loop.finishedSpeaking(); d.speaking = false
        }
        #expect(text.contains("finished speaking"))
        #expect(took < 1.5)
    }
}

@Suite struct PausesByWhatTheActionDoes {
    @Test func onlyWhatOpensNothingIsShort() throws {
        func k(_ s: String) throws -> Double { ScreenSettling.work(after: .key(try KeyMapping.parse(s), raw: s, repeat: 1)).idle }
        for s in ["Tab", "Left", "Escape", "BackSpace", "shift+Down"] { #expect(try k(s) == 0.3, "\(s)") }
        for s in ["Return", "cmd+t", "cmd+v", "cmd+shift+a", "space"] { #expect(try k(s) == 0.6, "\(s)") }
        #expect(ScreenSettling.work(after: .click(button: .left, count: 1, at: nil, modifiers: [])).idle == 0.6)
    }

    /// "All of them except…": what limits the request is still being said.
    @Test func aLimitIsWaitedFor() {
        for t in ["תמחק את כל הקבצים חוץ", "delete all the files except", "תשלח לדני את הדוח אבל", "תקנה את הכרטיס הזה רק", "send the report to Dan but", "תמחק את הקובץ הזה אם"] {
            #expect(!FirstStep.ready(t, next: nil), "\(t)")
            #expect(FirstStep.clarity(t) != .clear, "\(t)")
        }
        #expect(!FirstStep.ready("תמחק את כל הקבצים", next: "חוץ"))
        #expect(!FirstStep.ready("delete all the files", next: "unless"))
        #expect(VoiceCommands.mayTurn("חוץ מהראשון") && VoiceCommands.mayTurn("only if it is cheap"))
        #expect(FirstStep.ready("תמחק את כל הקבצים חוץ מהקובץ הראשון", next: nil))
    }

    @Test func theSameRequestSaidAgain() {
        #expect(SpeechIntent.isAgain("תפתח את הפתקים", "נו תפתח את הפתקים"))
        #expect(!SpeechIntent.isAgain("תפתח את זה", "תסגור את זה"))
        #expect(!SpeechIntent.isAgain("דנה תביאי לי מים", "יוסי מתי הפגישה"))
    }
}
