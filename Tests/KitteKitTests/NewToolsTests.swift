import CoreGraphics
import Foundation
import Testing
@testable import KitteKit

@MainActor
private final class Marked: ElementProvider {
    var now: TextSelection?
    private(set) var fullReads = 0
    init(_ now: TextSelection?) { self.now = now }
    func snapshot() async -> UISnapshot? { fullReads += 1; return UISnapshot(app: "TextEdit", window: "Notes", elements: []) }
    func selection() async -> TextSelection? { now }
}

@MainActor
private func makeLoop(_ turns: [ModelTurn], _ marked: Marked, delegate: FakeDelegate = FakeDelegate()) -> (AgentLoop, FakeSession, FakeInput, FakeDelegate) {
    let session = FakeSession(turns), input = FakeInput()
    let loop = AgentLoop(session: session, screen: FakeScreen(), input: input, delegate: delegate, policy: SafetyPolicy(), options: AgentOptions(settleDelay: 0))
    loop.elements = marked
    return (loop, session, input, delegate)
}

@Suite @MainActor struct GuideToolTests {
    @Test(arguments: [("all", nil), ("tell", Ability.tell)] as [(String, Ability?)])
    func theBrainOpensItInOneRound(_ about: String, _ page: Ability?) async {
        let (loop, session, input, delegate) = makeLoop([toolTurn(call(KitteTools.showGuide, ["about": .string(about)], toolset: nil))], Marked(nil))
        #expect(await loop.run("explain how to work with you") == .completed(""))
        #expect(delegate.guides == [page] && session.inputs.count == 1 && input.ops.isEmpty)
    }
}

@Suite @MainActor struct SelectedTextTests {
    @Test func theBrainGetsTheTextWithTheRequestAndOneRoundIsEnough() async throws {
        let marked = Marked(TextSelection("A very long sentence.\nAnd another.", editable: true))
        let (loop, session, input, delegate) = makeLoop([toolTurn(call(KitteTools.replaceSelection, ["text": "Short.\nTwo.", "last": true], toolset: nil))], marked)
        input.onPerform = { if case .paste = $0 { marked.now = nil } }
        let out = await loop.run("shorten it")
        #expect(out == .completed(say("סיימתי", "Done")))
        #expect(session.inputs.count == 1) // no second round
        let told = session.inputs[0].userText.joined(separator: "\n")
        #expect(told.contains("[Selected text]") && told.contains("And another.") && told.contains("TextEdit"))
        // In one go: a line break is not a Return.
        #expect(input.ops == [.paste("Short.\nTwo.")])
        #expect(marked.fullReads == 1)
        withExtendedLifetime(delegate) {}
    }

    @Test func theUnsentResultGoesWithTheNextRequest() async {
        let marked = Marked(TextSelection("old", editable: true))
        let (loop, session, input, d) = makeLoop([toolTurn(call(KitteTools.replaceSelection, ["text": "new", "last": true], toolset: nil)), endTurn("ok")], marked)
        input.onPerform = { if case .paste = $0 { marked.now = nil } }
        _ = await loop.run("fix")
        _ = await loop.run("thanks")
        #expect(session.inputs.count == 2 && session.inputs[1].toolResults.count == 1)
        withExtendedLifetime(d) {}
    }

    @Test func nothingIsReplacedWhenTheSelectionIsNotWhatItWas() async {
        let marked = Marked(TextSelection("one", editable: true))
        let (loop, session, input, d) = makeLoop([toolTurn(call(KitteTools.replaceSelection, ["text": "x", "last": true], toolset: nil)), endTurn("no")], marked)
        session.onSend = { _ in marked.now = TextSelection("two", editable: true) }
        _ = await loop.run("fix")
        #expect(input.ops.isEmpty)
        #expect(session.inputs.last?.toolResults.first?.isError == true)
        withExtendedLifetime(d) {}
    }

    @Test func anAppThatDidNotTakeItIsNotCalledDone() async {
        let marked = Marked(TextSelection("one", editable: true))
        let (loop, session, _, d) = makeLoop([toolTurn(call(KitteTools.replaceSelection, ["text": "x", "last": true], toolset: nil)), endTurn("no")], marked)
        _ = await loop.run("fix")
        #expect(session.inputs.count == 2 && session.inputs[1].toolResults[0].isError)
        withExtendedLifetime(d) {}
    }

    @Test func textThatCannotBeEditedIsAnsweredNotReplaced() async {
        let marked = Marked(TextSelection("a web page", editable: false))
        let (loop, session, input, d) = makeLoop([toolTurn(call(KitteTools.replaceSelection, ["text": "x"], toolset: nil)), endTurn("here")], marked)
        _ = await loop.run("translate")
        #expect(input.ops.isEmpty && session.inputs[0].userText.joined().contains("cannot be edited"))
        withExtendedLifetime(d) {}
    }

    @Test func aBlockedAppsTextIsNeverTold() async {
        let d = FakeDelegate()
        d.context = RiskContext(frontmostBundleID: "com.apple.Passwords", frontmostAppName: "Passwords")
        let marked = Marked(TextSelection("private words", editable: true))
        let (loop, session, _, _) = makeLoop([endTurn("ok")], marked, delegate: d)
        loop.policy.blockedApps = ["com.apple.Passwords"]
        _ = await loop.run("shorten")
        #expect(!session.inputs[0].userText.joined().contains("private words"))
    }

    @Test func withoutASelectionTheMessageIsAsBefore() async {
        let (loop, session, _, d) = makeLoop([endTurn("ok")], Marked(nil))
        _ = await loop.run("hello")
        #expect(!session.inputs[0].userText.joined().contains("Selected text"))
        withExtendedLifetime(d) {}
    }

    @Test func emptyAndVeryLongSelections() {
        #expect(TextSelection(" \n", editable: true) == nil)
        #expect(TextSelection("\u{FFFC}", editable: true) == nil)
        let long = TextSelection(String(repeating: "a", count: TextSelection.longest + 1), editable: true)
        #expect(long?.cut == true && long?.text.count == TextSelection.longest)
        #expect(long?.described(app: "X").contains("only its beginning") == true)
    }
}

@Suite struct ScreenWatchTests {
    func grid(_ v: UInt8) -> LumaGrid { LumaGrid(cols: 2, rows: 1, values: [0, v]) }
    let t0 = Date(timeIntervalSince1970: 1_000_000)

    @Test func nothingNewIsNeverAsked() {
        var p = WatchPace(start: grid(0))
        let asked = (0..<500).filter { p.look(grid(UInt8($0 % 3)), now: t0 + Double($0) * 2) }
        #expect(asked.isEmpty)
    }

    @Test func aChangeAtRestIsAskedWithinSeconds() {
        var p = WatchPace(start: grid(0))
        let asked = (0..<10).first { p.look(grid(100), now: t0 + Double($0) * 2) }
        #expect(asked != nil && asked! <= 2)
    }

    @Test func aPlaceThatNeverRestsIsAskedLessAndLess() {
        var p = WatchPace(start: grid(0)), asks = 0
        for i in 0..<3600 { // two hours, always moving
            let g = LumaGrid(cols: 2, rows: 1, values: [UInt8((i * 37) % 251), UInt8((i * 91) % 251)])
            if p.look(g, now: t0 + Double(i) * 2) { p.asked(g, now: t0 + Double(i) * 2); asks += 1 }
        }
        #expect(asks > 20 && asks < 90)
    }

    @Test func aBlinkingCaretIsAskedOnce() {
        var p = WatchPace(start: grid(0)), asks = 0
        for i in 0..<600 where p.look(grid(i % 2 == 0 ? 0 : 60), now: t0 + Double(i) * 2) { p.asked(grid(60), now: t0 + Double(i) * 2); asks += 1 }
        #expect(asks <= 1)
    }

    @Test func theEndIsNoticedSoonAfterALongMovement() {
        var p = WatchPace(start: grid(0)), i = 0
        while i < 900 {
            let g = LumaGrid(cols: 2, rows: 1, values: [UInt8((i * 37) % 251), UInt8((i * 91) % 251)])
            if p.look(g, now: t0 + Double(i) * 2) { p.asked(g, now: t0 + Double(i) * 2) }
            i += 1
        }
        let end = i
        while !p.look(LumaGrid(cols: 2, rows: 1, values: [255, 255]), now: t0 + Double(i) * 2), i < end + 100 { i += 1 }
        #expect((i - end) * 2 <= 32)
    }

    @Test func answers() {
        #expect(ScreenWatch.parse("NO") == .notYet)
        #expect(ScreenWatch.parse(nil) == .notYet)
        #expect(ScreenWatch.parse("I think yes") == .notYet)
        #expect(ScreenWatch.parse("GONE") == .outOfSight)
        #expect(ScreenWatch.parse("YES: ההורדה הסתיימה") == .happened("ההורדה הסתיימה"))
    }

    @Test func timeHasLimits() {
        let now = Date()
        #expect(ScreenWatch(id: 1, event: "", title: "", region: nil, minutes: nil, now: now).until == now + 7200)
        #expect(ScreenWatch(id: 1, event: "", title: "", region: nil, minutes: 99_999, now: now).until == now + 36_000)
    }

    @Test func stopWatchingIsNotAStopOfTheTask() {
        #expect(VoiceCommands.isStopWatching("תפסיק לעקוב") && !VoiceCommands.isStop("תפסיק לעקוב"))
        #expect(VoiceCommands.isStop("תפסיק") && !VoiceCommands.isStopWatching("תפסיק"))
        #expect(VoiceCommands.holdsHands("תפסיק לעקוב") == nil)
    }
}

@Suite struct TeachingTests {
    @Test func whatOpensIt() {
        #expect(TeachingTalk.begins("תראה איך אני מוציא חשבונית") == "מוציא חשבונית")
        #expect(TeachingTalk.begins("קייט, תראה איך אני עושה את זה") == "")
        #expect(TeachingTalk.begins("בוא אני אראה לך איך מייצאים דוח") == "מייצאים דוח")
        #expect(TeachingTalk.begins("Watch how I do it") == "")
        #expect(TeachingTalk.begins("let me show you how to file an expense") == "to file an expense")
        for no in ["תראה לי איך עושים את זה", "תראה לי את המיילים", "show me how to do it", "תפתח את המחשבון", "אמרתי לו אתמול בערב כשהיינו שם תראה איך אני"] {
            #expect(TeachingTalk.begins(no) == nil, "\(no)")
        }
    }

    @Test func whatEndsIt() {
        for t in ["סיימתי", "זהו", "זהו סיימתי", "טוב זהו", "קייט סיימתי", "that's it", "סיימתי להראות לך תודה", "I'm done"] { #expect(TeachingTalk.read(t) == .done, "\(t)") }
        for t in ["בטל", "לא משנה", "never mind", "תעצור", "עצור", "עזוב לא משנה"] { #expect(TeachingTalk.read(t) == .cancel, "\(t)") }
        for t in ["עכשיו לוחצים על בטל", "כאן אני בוחר את החודש הקודם", "ואז זהו הכפתור של השליחה"] {
            if case .explains = TeachingTalk.read(t) {} else { Issue.record("\(t)") }
        }
    }

    @Test func stepsAreJoined() {
        var d = Demonstration(topic: "x")
        #expect(d.isEmpty)
        d.add(.app("Notes"), app: "Notes")
        #expect(d.isEmpty)
        for c in "שלוםם" { d.add(.typed(String(c)), app: "Notes") }
        let back = d.takeBackLetter()
        #expect(back)
        d.add(.click(count: 1), app: "Notes"); d.add(.click(count: 2), app: "Notes")
        d.setTarget("שמור", of: 2)
        for _ in 0..<5 { d.add(.scroll("down"), app: "Notes") }
        d.add(.hidden); d.add(.hidden)
        #expect(d.steps.count == 5 && !d.isEmpty)
        let text = d.described
        #expect(text.contains("typed \"שלום\"") && text.contains("double-clicked \"שמור\"") && text.contains("private"))
    }

    @Test func aLongNumberIsNotTold() {
        var d = Demonstration(topic: "x")
        d.add(.typed("4580 1234 5678 9012"), app: "Safari")
        #expect(!d.described.contains("4580"))
    }

    @Test func itHasAnEnd() {
        var d = Demonstration(topic: "x")
        for i in 0..<500 { d.add(.keys("k\(i)", times: 1), app: "A") }
        #expect(d.steps.count == Demonstration.maxSteps && d.isFull)
    }

    @Test func aTaughtWayIsKeptFoundAndStays() {
        var m = MemoryState()
        do { let r = Memory.teach(&m, name: "להוציא חשבונית", also: ["חשבונית חדשה ללקוח"], steps: ["לפתוח את האתר", "לבחור <הלקוח>"]); #expect(r == nil) }
        #expect(Memory.routine(for: "תוציא חשבונית", in: m)?.isTaught == true || Memory.routine(for: "חשבונית חדשה ללקוח", in: m)?.isTaught == true)
        #expect(Memory.briefing(for: "חשבונית חדשה ללקוח", in: m)?.contains("The user showed you") == true)
        // Kitte's own run of it does not write over the user's steps.
        Memory.recordRun(&m, request: "חשבונית חדשה ללקוח", steps: ["משהו אחר"], seconds: 9, success: true)
        #expect(m.routines.count == 1 && m.routines[0].steps.count == 2 && m.routines[0].runs == 1)
        // Shown again: the new one takes its place.
        do { let r = Memory.teach(&m, name: "להוציא חשבונית", also: [], steps: ["אחרת"]); #expect(r == nil) }
        #expect(m.routines.count == 1 && m.routines[0].steps == ["אחרת"])
        #expect(Memory.taughtNames(m)?.contains("להוציא חשבונית") == true)
        #expect(Memory.taught("להוציא חשבונית", in: m) != nil)
    }

    @Test func numbersAreNotKept() {
        var m = MemoryState()
        do { let r = Memory.teach(&m, name: "לשלם", also: [], steps: ["להקליד 4580123456789012"]); #expect(r != nil) }
        #expect(m.routines.isEmpty)
    }

    @Test func oldMemoryStillOpens() throws {
        var old = MemoryState()
        old.routines = [Routine(request: "תפתח מייל", steps: ["a"], seconds: 3)]
        var json = try JSONSerialization.jsonObject(with: JSONEncoder().encode(old)) as! [String: Any]
        var r = json["routines"] as! [[String: Any]]
        r[0]["taught"] = nil; r[0]["also"] = nil
        json["routines"] = r
        let back = try JSONDecoder().decode(MemoryState.self, from: JSONSerialization.data(withJSONObject: json))
        #expect(back.routines.count == 1 && !back.routines[0].isTaught)
    }

    @Test func theUserIsWatchedAndTheTurnEnds() async {
        await MainActor.run {}
        let s = WorkState.now(running: true, paused: false, yielding: false, handsHeld: false, learning: true)
        #expect(s == .learning)
    }
}

@Suite struct TaughtWayFoundTests {
    @Test func inOtherWordsButNotForSomethingElse() {
        var m = MemoryState()
        #expect(Memory.teach(&m, name: "להוציא דוח השקיה", also: [], steps: ["Open Garden", "Click Report"]) == nil)
        for ask in ["תוציא לי את הדוח השבועי של ההשקיה", "תוציא דוח השקיה", "אני רוצה להוציא את דוח ההשקיה"] { #expect(Memory.likeness(m.routines[0], ask) >= 0.5, "\(ask)") }
        for ask in ["תפתח את ההשקיה", "תוציא חשבונית", "מה כתוב בדוח", "תסגור את החלון"] { #expect(Memory.likeness(m.routines[0], ask) < 0.5, "\(ask)") }
        // What Kitte learned by itself is found as before.
        m.routines[0].taught = nil
        #expect(Memory.likeness(m.routines[0], "תוציא לי את הדוח השבועי של ההשקיה") < 0.5)
    }
}

/// What a review of the new features found.
@Suite @MainActor struct NewToolsReviewTests {
    @Test(arguments: ["תראה איך אני יכול לפנות מקום בדיסק", "תסתכל איך אני יכול לשפר את המייל", "תראה איך אני צריך לכתוב את זה", "learn how I can save money"])
    func aQuestionIsNotADemonstration(_ text: String) { #expect(TeachingTalk.begins(text) == nil) }

    @Test(arguments: ["זהו עכשיו לוחצים על שמור", "עזוב אותו", "לא משנה לי איזה", "סיימתי עם השלב הזה", "פה עד כאן מסמנים"])
    func whatIsSaidWhileShowingDoesNotEndIt(_ text: String) {
        if case .explains = TeachingTalk.read(text) {} else { Issue.record("\(text): \(TeachingTalk.read(text))") }
    }

    @Test func aQuestionThatFailedIsAskedAgainOnAStillScreen() {
        let t = Date(), a = LumaGrid(cols: 8, rows: 8, values: Array(repeating: 10, count: 64)), b = LumaGrid(cols: 8, rows: 8, values: Array(repeating: 200, count: 64))
        var p = WatchPace(start: a)
        var first: Double?
        for s in stride(from: 2.0, to: 30, by: 2) where first == nil { if p.look(b, now: t.addingTimeInterval(s)) { first = s } }
        p.failed(now: t.addingTimeInterval(first ?? 0))
        var again: Double?
        for s in stride(from: (first ?? 0) + 2, to: 120, by: 2) where again == nil { if p.look(b, now: t.addingTimeInterval(s)) { again = s } }
        #expect(first != nil && again != nil)
        p.asked(b, now: t.addingTimeInterval(again ?? 0))
        #expect(!stride(from: 122.0, to: 900, by: 2).contains { p.look(b, now: t.addingTimeInterval($0)) })
    }

    @Test func nothingIsPastedWhenTheSelectionChangedDuringTheApproval() async {
        let marked = Marked(TextSelection("one", editable: true))
        let d = FakeDelegate()
        let (loop, session, input, _) = makeLoop([toolTurn(call(KitteTools.replaceSelection, ["text": "4111 1111 1111 1111", "last": true], toolset: nil)), endTurn("no")], marked, delegate: d)
        d.onConfirm = { marked.now = TextSelection("another paragraph", editable: true) }
        _ = await loop.run("fix")
        #expect(input.ops.isEmpty)
        #expect(session.inputs.last?.toolResults.first?.isError == true)
    }

    @Test func aPasteOfTwoLinesDoesNotSendAChat() {
        var c = RiskContext(frontmostBundleID: "net.whatsapp.WhatsApp", frontmostAppName: "WhatsApp")
        let typed = SafetyPolicy().assess(.type("a\nb"), context: c)
        c.pasting = true
        #expect(typed.level != .none && SafetyPolicy().assess(.type("a\nb"), context: c).level == .none)
    }

    @Test func aSlowAppIsGivenAMoment() async {
        let marked = Marked(TextSelection("one", editable: true))
        let (loop, session, input, d) = makeLoop([toolTurn(call(KitteTools.replaceSelection, ["text": "x", "last": true], toolset: nil))], marked)
        input.onPerform = { if case .paste = $0 { Task { @MainActor in try? await Task.sleep(nanoseconds: 400_000_000); marked.now = nil } } }
        #expect(await loop.run("fix") == .completed(say("סיימתי", "Done")))
        #expect(session.inputs.count == 1)
        withExtendedLifetime(d) {}
    }

    @Test func tellMeWhenYouArriveIsForSomeoneElse() {
        for t in ["תגיד לי כשתגיע", "תגיד לי כשתגיע הביתה", "תודיע לי כשתצא"] { #expect(!Addressee.asksToBeTold(SpeechIntent.normalized(t)), "\(t)") }
        for t in ["תגיד לי כשתגיע הודעה חדשה", "תגיד לי כשההורדה נגמרת"] { #expect(Addressee.asksToBeTold(SpeechIntent.normalized(t)), "\(t)") }
    }
}
