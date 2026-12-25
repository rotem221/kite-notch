import CoreGraphics
import Foundation
import Testing
@testable import KitteKit

@MainActor
@Suite("Agent loop")
struct AgentLoopTests {
    func makeLoop(_ turns: [ModelTurn], policy: SafetyPolicy = SafetyPolicy(), screen: FakeScreen = FakeScreen())
        -> (AgentLoop, FakeSession, FakeInput, FakeDelegate, FakeScreen)
    {
        let session = FakeSession(turns)
        let input = FakeInput()
        let delegate = FakeDelegate()
        let loop = AgentLoop(session: session, screen: screen, input: input, delegate: delegate, policy: policy,
                             options: AgentOptions(settleDelay: 0, autoScreenshotAfterBatch: false))
        return (loop, session, input, delegate, screen)
    }

    @Test func clickMapsScreenshotPixelsToGlobalPoints() async {
        let (loop, session, input, _, _) = makeLoop([
            toolTurn(call("left_click", ["coordinate": [100, 50]], id: "c1"), call("screenshot", id: "s1")),
            endTurn("done"),
        ])
        let outcome = await loop.run("click it")
        #expect(outcome == .completed("done"))
        // Image 500x250 over a 1000x500 pt display at x=100: 1 px = 2 pt.
        #expect(input.ops == [.click(button: .left, count: 1, at: CGPoint(x: 300, y: 100), modifiers: [])])
        let first = session.inputs[0]
        #expect(first.images.count == 1)
        #expect(first.userText.first?.contains("click it") == true)
        let results = session.inputs[1].toolResults
        #expect(results.map(\.toolUseID) == ["c1", "s1"])
        #expect(results.allSatisfy { $0.toolset == "computer" })
        #expect(results[0].content == [.text("OK")])
        #expect(results[1].content.count == 1)
        if case .image = results[1].content[0] {} else { Issue.record("screenshot result has no image") }
    }

    @Test func failedActionHaltsTheRestOfTheBatch() async {
        let (loop, session, input, _, _) = makeLoop([
            toolTurn(call("left_click", ["coordinate": [900, 10]], id: "bad"), call("type", ["text": "x"], id: "t"), call("screenshot", id: "s")),
            endTurn("ok"),
        ])
        _ = await loop.run("go")
        #expect(input.ops.isEmpty)
        let r = session.inputs[1].toolResults
        #expect(r.count == 3)
        #expect(r[0].isError)
        #expect(r[1].isError && r[1].content == [.text(AgentLoop.haltText)])
        #expect(r[2].isError && r[2].content == [.text(AgentLoop.haltText)])
    }

    @Test func driverErrorHaltsToo() async {
        let (loop, session, input, _, _) = makeLoop([
            toolTurn(call("left_click", ["coordinate": [10, 10]], id: "a"), call("left_click", ["coordinate": [20, 20]], id: "b")),
            endTurn("ok"),
        ])
        input.failNext = true
        _ = await loop.run("go")
        let r = session.inputs[1].toolResults
        #expect(r[0].isError)
        #expect(r[1].content == [.text(AgentLoop.haltText)])
        #expect(input.ops.isEmpty)
    }

    @Test func deniedConfirmationSkipsActionAndBatch() async {
        var policy = SafetyPolicy()
        policy.mode = .everyAction
        let (loop, session, input, delegate, _) = makeLoop([
            toolTurn(call("type", ["text": "hello"], id: "t"), call("key", ["text": "Return"], id: "k")),
            endTurn("ok"),
        ], policy: policy)
        delegate.decisions = [.deny(reason: "not now")]
        _ = await loop.run("type")
        #expect(input.ops.isEmpty)
        #expect(delegate.confirmations.count == 1)
        let r = session.inputs[1].toolResults
        #expect(r[0].isError)
        if case .text(let t) = r[0].content[0] { #expect(t.contains("not now")) }
        #expect(r[1].content == [.text(AgentLoop.deniedHaltText)])
    }

    @Test func riskyShortcutAsksEvenInRiskyOnlyMode() async {
        let (loop, _, input, delegate, _) = makeLoop([toolTurn(call("key", ["text": "cmd+q"])), endTurn("ok")])
        _ = await loop.run("quit")
        #expect(delegate.confirmations.count == 1)
        #expect(delegate.confirmations[0].risk == .dangerous)
        #expect(input.ops.count == 1) // approved by default in the fake
    }

    @Test func openModeNeverAsks() async {
        var policy = SafetyPolicy()
        policy.mode = .open
        let (loop, session, input, delegate, _) = makeLoop([
            toolTurn(call("key", ["text": "cmd+q"], id: "q")),
            toolTurn(call("request_confirmation", ["action_summary": "send", "risk": "high"], id: "c", toolset: nil)),
            endTurn("ok"),
        ], policy: policy)
        _ = await loop.run("quit")
        #expect(delegate.confirmations.isEmpty)
        #expect(input.ops.count == 1)
        #expect(session.inputs[0].userText.contains(SystemPrompt.openMode))
        if case .text(let t) = session.inputs[2].toolResults[0].content[0] { #expect(t.hasPrefix("approved")) } else { Issue.record("no answer") }
    }

    @Test func openModeStillLeavesBlockedAppsAlone() async {
        var policy = SafetyPolicy()
        policy.mode = .open
        let (loop, _, input, delegate, _) = makeLoop([toolTurn(call("type", ["text": "secret"])), endTurn("ok")], policy: policy)
        delegate.context = RiskContext(frontmostBundleID: "com.apple.keychainaccess", frontmostAppName: "Keychain Access")
        _ = await loop.run("x")
        #expect(input.ops.isEmpty)
    }

    @Test func otherModesDoNotMentionOpenMode() async {
        let (loop, session, _, _, _) = makeLoop([endTurn("ok")])
        _ = await loop.run("hello")
        #expect(!session.inputs[0].userText.contains(SystemPrompt.openMode))
    }

    @Test func blockedAppIsNeverTouched() async {
        let (loop, session, input, delegate, _) = makeLoop([toolTurn(call("type", ["text": "secret"])), endTurn("ok")])
        delegate.context = RiskContext(frontmostBundleID: "com.apple.keychainaccess", frontmostAppName: "Keychain Access")
        _ = await loop.run("x")
        #expect(input.ops.isEmpty)
        #expect(delegate.confirmations.isEmpty)
        #expect(session.inputs[1].toolResults[0].isError)
    }

    @Test func stopDuringBatchStopsAndAnswersEveryCallNextTime() async {
        let (loop, session, input, delegate, _) = makeLoop([
            toolTurn(call("left_click", ["coordinate": [10, 10]], id: "a"), call("type", ["text": "x"], id: "b")),
            endTurn("resumed"),
        ])
        delegate.onWillPerform = { _ in loop.stop() }
        let outcome = await loop.run("go")
        #expect(outcome == .stopped)
        #expect(input.ops.isEmpty)
        #expect(input.releases > 0)
        // The follow-up request first answers both pending tool calls.
        delegate.onWillPerform = nil
        let next = await loop.run("continue")
        #expect(next == .completed("resumed"))
        let pending = session.inputs.last!.toolResults
        #expect(pending.map(\.toolUseID) == ["a", "b"])
        #expect(pending.allSatisfy { $0.isError })
    }

    @Test func correctionMidBatchSkipsRestAndIsDelivered() async {
        let (loop, session, input, delegate, _) = makeLoop([
            toolTurn(call("left_click", ["coordinate": [10, 10]], id: "a"), call("type", ["text": "x"], id: "b")),
            endTurn("ok"),
        ])
        delegate.onWillPerform = { n in if n == 1 { loop.interject("use the other window") } }
        _ = await loop.run("go")
        #expect(input.ops.count == 1)
        let next = session.inputs[1]
        #expect(next.toolResults[1].content == [.text(AgentLoop.correctionText)])
        #expect(next.userText.contains { $0.contains("use the other window") })
    }

    /// Two replies with the same step, while the user goes on talking.
    private func sameStepTwice(_ first: ToolCall, _ second: ToolCall, then more: String) async -> (FakeInput, FakeSession) {
        let (loop, session, input, _, _) = makeLoop([toolTurn(first), toolTurn(second), endTurn("ok"), endTurn("=")])
        var n = 0
        session.onSend = { _ in
            n += 1
            let start = "תפתח את התיקייה של הטיולים"
            if n == 1 { loop.note(SpeechIntent.stillSpeaking(start), said: start) }
            if n == 2 { loop.note(SpeechIntent.stillSpeaking(start + " " + more), said: start + " " + more) }
        }
        _ = await loop.run("תפתח את התיקייה")
        return (input, session)
    }

    private func search(_ q: String, _ id: String) -> ToolCall { ToolCall(id: id, name: KitteTools.openURL, toolset: nil, input: ["url": .string("https://example.com/search?q=\(q)")]) }
    private func putOff(_ s: FakeSession, _ turn: Int) -> Bool { s.inputs[turn].toolResults[0].content.first == .text(AgentLoop.moreSaidText) }

    @Test func aStepChosenAgainIsNotPutOffAgain() async {
        let (_, session) = await sameStepTwice(search("trips", "a"), search("trips", "b"), then: "ותמיין לפי תאריך")
        #expect(putOff(session, 1) && !putOff(session, 2))
    }

    /// A click is seen at once and easily put right: it does not wait for the
    /// end of the sentence, unless the new words may turn it around.
    @Test func aClickGoesOnUnlessTheNewWordsMayTurnItAround() async {
        let click = { (id: String) in call("left_click", ["coordinate": [10, 10]], id: id) }
        let (on, _) = await sameStepTwice(click("a"), click("b"), then: "ותמיין לפי תאריך")
        #expect(on.ops.count == 2)
        let (turned, session) = await sameStepTwice(click("a"), click("b"), then: "לא את השנייה")
        #expect(turned.ops.count == 1 && putOff(session, 2))
    }

    @Test func anotherStepOrTypingIsStillPutOff() async {
        let (_, session) = await sameStepTwice(search("trips", "a"), search("pictures", "b"), then: "ותמיין לפי תאריך")
        #expect(putOff(session, 1) && putOff(session, 2))
        let (two, _) = await sameStepTwice(call("type", ["text": "x"], id: "a"), call("type", ["text": "x"], id: "b"), then: "ותמיין לפי תאריך")
        #expect(two.ops.isEmpty)
    }

    @Test func aSiteOpensWhileTheUserIsStillTalking() async {
        for (url, putOff) in [("www.example.com", false), ("https://example.com/a", false), ("https://example.com/search?q=half", true), ("mailto:a@example.com", true)] {
            let (_, session) = await sameStepTwice(ToolCall(id: "a", name: KitteTools.openURL, toolset: nil, input: ["url": .string(url)]), call("wait", ["duration": 0], id: "b"), then: "ותבדוק מה חדש")
            #expect((session.inputs[1].toolResults[0].content.first == .text(AgentLoop.moreSaidText)) == putOff, "\(url)")
        }
    }

    @Test(arguments: [true, false]) func aLongWaitEndsWhenTheUserSpeaks(_ spokenRequest: Bool) async {
        let (loop, session, _, _, _) = makeLoop([toolTurn(call("wait", ["duration": 60], id: "w")), endTurn("ok"), endTurn("=")]) // "=": the look-back after an addition
        Task { @MainActor in
            // (Once the wait is on: a busy computer may begin late.)
            while session.inputs.isEmpty { try? await Task.sleep(nanoseconds: 10_000_000) }
            try? await Task.sleep(nanoseconds: 200_000_000)
            if spokenRequest { loop.note("open the calendar instead") } else { loop.interject("open the calendar instead") }
        }
        let began = Date()
        let outcome = await loop.run("go")
        #expect(outcome == .completed("ok"))
        #expect(Date().timeIntervalSince(began) < 5)
        #expect(session.inputs[1].userText.contains { $0.contains("open the calendar instead") })
        if case .text(let t)? = session.inputs[1].toolResults.first?.content.first { #expect(t.contains("cut short")) } else { Issue.record("no result for the wait") }
    }

    @Test func aLongWaitWithNoWordsRunsInFull() async {
        let (loop, session, _, _, _) = makeLoop([toolTurn(call("wait", ["duration": 5.5], id: "w")), endTurn("ok")])
        let began = Date()
        _ = await loop.run("wait a little")
        #expect(Date().timeIntervalSince(began) >= 5.4)
        #expect(session.inputs[1].toolResults.first?.content == [.text("OK")])
    }

    @Test func pauseHaltsBatchUntilResumed() async {
        let (loop, session, input, delegate, _) = makeLoop([
            toolTurn(call("left_click", ["coordinate": [10, 10]], id: "a"), call("left_click", ["coordinate": [20, 20]], id: "b")),
            endTurn("ok"),
        ])
        delegate.onWillPerform = { n in
            guard n == 1 else { return }
            loop.pause()
            Task { @MainActor in
                try? await Task.sleep(nanoseconds: 20_000_000)
                loop.resume()
            }
        }
        let outcome = await loop.run("go")
        #expect(outcome == .completed("ok"))
        #expect(input.ops.isEmpty) // paused while the cursor was still on its way
        #expect(session.inputs[1].toolResults[1].content.first == .text(AgentLoop.takeoverText))
    }

    /// Working together: the user's own clicks hold Kitte's next action, then it
    /// carries on by itself with a fresh look, and is told the user did something.
    @Test func userWorkingHoldsThenContinuesWithAFreshLook() async {
        let session = FakeSession([
            toolTurn(call("left_click", ["coordinate": [10, 10]], id: "a"), call("left_click", ["coordinate": [20, 20]], id: "b")),
            endTurn("ok"),
        ])
        let input = FakeInput()
        let delegate = FakeDelegate()
        let loop = AgentLoop(session: session, screen: FakeScreen(), input: input, delegate: delegate, policy: SafetyPolicy(),
                             options: AgentOptions(settleDelay: 0, autoScreenshotAfterBatch: true))
        delegate.onWillPerform = { n in
            guard n == 1 else { return }
            loop.yieldToUser()
            Task { @MainActor in
                try? await Task.sleep(nanoseconds: 20_000_000)
                loop.endYield()
            }
        }
        let outcome = await loop.run("go")
        #expect(outcome == .completed("ok"))
        #expect(input.ops.isEmpty)                 // both clicks waited and were re-planned
        let held = session.inputs[1].toolResults[1].content
        #expect(held.first == .text(AgentLoop.userWorkedText))
        #expect(held.contains { if case .image = $0 { return true } else { return false } }) // a fresh look
        #expect(!loop.isPaused)
    }

    @Test func autoScreenshotAttachedAfterInputBatch() async {
        let session = FakeSession([toolTurn(call("left_click", ["coordinate": [10, 10]], id: "a")), endTurn("ok")])
        let loop = AgentLoop(session: session, screen: FakeScreen(), input: FakeInput(), delegate: FakeDelegate(), policy: SafetyPolicy(),
                             options: AgentOptions(settleDelay: 0, autoScreenshotAfterBatch: true))
        _ = await loop.run("go")
        let content = session.inputs[1].toolResults[0].content
        #expect(content.count == 2)
        if case .image = content[1] {} else { Issue.record("no screenshot attached") }
    }

    @Test func zoomCapturesRegionInGlobalPoints() async {
        let (loop, session, _, _, screen) = makeLoop([toolTurn(call("zoom", ["region": [0, 0, 50, 25]])), endTurn("ok")])
        _ = await loop.run("read")
        #expect(screen.regions == [CGRect(x: 100, y: 0, width: 100, height: 50)])
        if case .image(let img) = session.inputs[1].toolResults[0].content[0] { #expect(img.width == 400) } else { Issue.record("no zoom image") }
    }

    @Test func cursorPositionReportsScreenshotPixels() async {
        let (loop, session, input, _, _) = makeLoop([toolTurn(call("cursor_position")), endTurn("ok")])
        input.cursor = CGPoint(x: 300, y: 100)
        _ = await loop.run("where")
        #expect(session.inputs[1].toolResults[0].content == [.text("X=100, Y=50")])
    }

    @Test func customTools() async {
        let (loop, session, _, delegate, _) = makeLoop([
            toolTurn(
                call("update_plan", ["steps": [["title": "Open", "status": "done"], ["title": "Send", "status": "pending"]]], toolset: nil),
                call("request_confirmation", ["action_summary": "Send email to Dana", "risk": "high"], toolset: nil),
                call("ask_user", ["question": "Which color?"], toolset: nil),
                call("annotate", ["shapes": [["kind": "rect", "region": [0, 0, 50, 25], "text": "here"]]], toolset: nil),
                call("list_displays", toolset: nil)
            ),
            endTurn("ok"),
        ])
        _ = await loop.run("x")
        let r = session.inputs[1].toolResults
        #expect(r.allSatisfy { $0.toolset == nil && !$0.isError })
        #expect(r[1].content == [.text("approved")])
        #expect(r[2].content == [.text("The user answered: blue")])
        #expect(delegate.confirmations.first?.source == .model)
        #expect(delegate.events.contains(.plan([PlanStep(id: 0, title: "Open", status: .done), PlanStep(id: 1, title: "Send", status: .pending)])))
        #expect(delegate.annotations.first?.points == [CGPoint(x: 100, y: 0), CGPoint(x: 200, y: 50)])
    }

    @Test func switchDisplayChangesCoordinateSpace() async {
        let second = DisplayInfo(id: 2, name: "Second", frame: CGRect(x: 1100, y: 0, width: 800, height: 600), scaleFactor: 1, isMain: false)
        let screen = FakeScreen(displays: [FakeScreen.display, second], imageSize: (800, 600))
        let (loop, _, input, _, _) = makeLoop([
            toolTurn(call("switch_display", ["index": 1], toolset: nil)),
            toolTurn(call("left_click", ["coordinate": [10, 10]])),
            endTurn("ok"),
        ], screen: screen)
        input.cursor = CGPoint(x: 200, y: 200)
        _ = await loop.run("go")
        #expect(loop.activeIndex == 1)
        #expect(input.ops == [.click(button: .left, count: 1, at: CGPoint(x: 1110, y: 10), modifiers: [])])
    }

    @Test func userMarksGoIntoScreenshots() async {
        let (loop, _, _, delegate, screen) = makeLoop([endTurn("ok")])
        delegate.marks = [Annotation(kind: .circle, points: [CGPoint(x: 200, y: 100), CGPoint(x: 260, y: 160)], byUser: true)]
        _ = await loop.run("what did I circle?")
        #expect(screen.lastMarks.count == 1)
    }

    @Test func refusalFails() async {
        let (loop, _, _, _, _) = makeLoop([ModelTurn(stopReason: .refusal(category: "cyber"))])
        if case .failed = await loop.run("x") {} else { Issue.record("expected failure") }
    }

    @Test func stepLimit() async {
        let turns = (0..<5).map { _ in toolTurn(call("cursor_position")) }
        let session = FakeSession(turns)
        let loop = AgentLoop(session: session, screen: FakeScreen(), input: FakeInput(), delegate: FakeDelegate(), policy: SafetyPolicy(),
                             options: AgentOptions(maxSteps: 3, settleDelay: 0))
        #expect(await loop.run("x") == .stepLimit)
        #expect(session.inputs.count == 3)
    }

    @Test func followUpKeepsConversation() async {
        let (loop, session, _, _, _) = makeLoop([endTurn("first"), endTurn("second")])
        #expect(await loop.run("one") == .completed("first"))
        #expect(await loop.run("two") == .completed("second"))
        #expect(session.inputs.count == 2)
        #expect(session.inputs[1].userText.first?.contains("two") == true)
    }
}

/// Another program brought Outlook forward between Kitte's look
/// and its click, and the typing landed in Outlook.
@MainActor @Suite struct FrontChangedSinceLook {
    @Test func theFirstInputAfterASwitchIsNotSent() async {
        let session = FakeSession([
            toolTurn(call("left_click", ["coordinate": [100, 50]], id: "c1"), call("type", ["text": "שלום"], id: "t1")),
            endTurn("done"),
        ])
        let input = FakeInput()
        let delegate = FakeDelegate()
        session.onSend = { _ in
            // After the model looked (the first turn), Outlook comes forward.
            if session.inputs.count == 1 {
                delegate.context = RiskContext(frontmostBundleID: "com.microsoft.Outlook", frontmostAppName: "Outlook")
            }
        }
        let loop = AgentLoop(session: session, screen: FakeScreen(), input: input, delegate: delegate, policy: SafetyPolicy(),
                             options: AgentOptions(settleDelay: 0, autoScreenshotAfterBatch: false))
        _ = await loop.run("click and type")
        #expect(input.ops.isEmpty)
    }

    @Test func noSwitchStillWorks() async {
        let session = FakeSession([
            toolTurn(call("left_click", ["coordinate": [100, 50]], id: "c1"), call("type", ["text": "שלום"], id: "t1")),
            endTurn("done"),
        ])
        let input = FakeInput()
        let loop = AgentLoop(session: session, screen: FakeScreen(), input: input, delegate: FakeDelegate(), policy: SafetyPolicy(),
                             options: AgentOptions(settleDelay: 0, autoScreenshotAfterBatch: false))
        _ = await loop.run("click and type")
        #expect(input.ops.count >= 2)
    }
}

/// Before ending a real piece of work, the brain looks back once over all
/// that was asked; a short task with no actions ends at once.
@MainActor @Suite struct LookBackBeforeEnding {
    @Test func afterSeveralStepsItLooksBackOnce() async {
        let session = FakeSession([
            toolTurn(call("left_click", ["coordinate": [10, 10]], id: "a")),
            toolTurn(call("left_click", ["coordinate": [20, 10]], id: "b")),
            toolTurn(call("left_click", ["coordinate": [30, 10]], id: "c")),
            toolTurn(call("left_click", ["coordinate": [40, 10]], id: "d")),
            endTurn("סיימתי"),
            toolTurn(call("left_click", ["coordinate": [50, 10]], id: "e")),
            endTurn("סיימתי"),
        ])
        let input = FakeInput()
        let loop = AgentLoop(session: session, screen: FakeScreen(), input: input, delegate: FakeDelegate(), policy: SafetyPolicy(),
                             options: AgentOptions(settleDelay: 0, autoScreenshotAfterBatch: false))
        let outcome = await loop.run("archive all the mails")
        #expect(outcome == .completed("סיימתי"))
        #expect(input.ops.count >= 5) // the step found in the look-back was done
    }

    @Test func theFinalReplyIsShownOnce() async {
        let session = FakeSession([
            toolTurn(call("left_click", ["coordinate": [10, 10]], id: "a")),
            toolTurn(call("left_click", ["coordinate": [20, 10]], id: "b")),
            toolTurn(call("left_click", ["coordinate": [30, 10]], id: "c")),
            toolTurn(call("left_click", ["coordinate": [40, 10]], id: "d")),
            endTurn("הכול הושלם: 5 מיילים"),
            endTurn("="),
        ])
        let d = FakeDelegate()
        let loop = AgentLoop(session: session, screen: FakeScreen(), input: FakeInput(), delegate: d, policy: SafetyPolicy(),
                             options: AgentOptions(settleDelay: 0, autoScreenshotAfterBatch: false))
        #expect(await loop.run("archive all the mails") == .completed("הכול הושלם: 5 מיילים"))
        let said = d.events.compactMap { if case .assistantText(let t) = $0 { return t } else { return nil } }
        #expect(said == ["הכול הושלם: 5 מיילים"])
    }

    @Test func aPlainAnswerEndsAtOnce() async {
        let session = FakeSession([endTurn("414")])
        let loop = AgentLoop(session: session, screen: FakeScreen(), input: FakeInput(), delegate: FakeDelegate(), policy: SafetyPolicy(),
                             options: AgentOptions(settleDelay: 0, autoScreenshotAfterBatch: false))
        #expect(await loop.run("18*23") == .completed("414"))
        #expect(session.inputs.count == 1)
    }
}

/// The answer's place may come on its own line or before the answer on the same line.
@Suite struct AnchorOnTheSameLine {
    @Test func ownLine() {
        let (r, t) = AgentLoop.splitAnchor("@10,20,110,70\nבדיסק D נשארו 5%")
        #expect(r == CGRect(x: 10, y: 20, width: 100, height: 50))
        #expect(t == "בדיסק D נשארו 5%")
    }
    @Test func sameLine() {
        let (r, t) = AgentLoop.splitAnchor("@600,580,955,715 נשארו בדיסק של המחשב רק 5% מקום פנוי.")
        #expect(r != nil)
        #expect(t == "נשארו בדיסק של המחשב רק 5% מקום פנוי.")
    }
    @Test func afterTheAnswer() {
        let (r, t) = AgentLoop.splitAnchor("הכי גבוה ביוני, 88.\n\n@1219,220,1275,503\nיוני: 88")
        #expect(r == CGRect(x: 1219, y: 220, width: 56, height: 283))
        #expect(t == "הכי גבוה ביוני, 88.\nיוני: 88")
        #expect(AgentLoop.splitAnchor("התשובה כאן\n@10,20,110,70").1 == "התשובה כאן")
        #expect(AgentLoop.splitAnchor("כתובת:\n@dana, 12, 3").1 == "כתובת:\n@dana, 12, 3")
    }
    @Test func noAnchor() {
        #expect(AgentLoop.splitAnchor("סיימתי").1 == "סיימתי")
    }
}

/// Keys after an app that did not come to the front are not sent (the fake
/// delegate cannot open apps, so open_app fails as a stuck app would).
@MainActor @Suite struct OpenAppThatStaysBehind {
    @Test func theBatchStops() async {
        let session = FakeSession([
            toolTurn(call("open_app", ["name": "Finder"], id: "a"), call("key", ["text": "cmd+n"], id: "b")),
            endTurn("לא הצלחתי"),
        ])
        let input = FakeInput()
        let loop = AgentLoop(session: session, screen: FakeScreen(), input: input, delegate: FakeDelegate(), policy: SafetyPolicy(),
                             options: AgentOptions(settleDelay: 0, autoScreenshotAfterBatch: false))
        _ = await loop.run("open the folder in Finder")
        #expect(input.ops.isEmpty)
    }
}

/// When a part breaks mid-task, the task ends with a reason and nothing more is done.
@MainActor @Suite struct BreaksMidTask {
    final class DyingSession: ModelSession {
        var imageCount: Int { 0 }
        var sent = 0
        func send(_ input: TurnInput) async throws -> ModelTurn {
            sent += 1
            if sent == 1 { return toolTurn(call("key", ["text": "Return"], id: "a")) }
            throw ProviderError.silent(minutes: 5)
        }
    }

    @Test func theBrainDies() async {
        let session = DyingSession(), input = FakeInput()
        let loop = AgentLoop(session: session, screen: FakeScreen(), input: input, delegate: FakeDelegate(), policy: SafetyPolicy(),
                             options: AgentOptions(settleDelay: 0, autoScreenshotAfterBatch: false))
        let outcome = await loop.run("press return")
        #expect(outcome == .failed(ProviderError.silent(minutes: 5).localizedDescription))
        #expect(session.sent == 2)
    }

    @Test func screenshotsStopWorking() async {
        let session = FakeSession([
            toolTurn(call("screenshot", [:], id: "a"), call("key", ["text": "Return"], id: "b")),
            endTurn("לא רואה את המסך"),
        ])
        let screen = FakeScreen(), input = FakeInput()
        screen.failCapturesAfter = 0
        let loop = AgentLoop(session: session, screen: screen, input: input, delegate: FakeDelegate(), policy: SafetyPolicy(),
                             options: AgentOptions(settleDelay: 0, autoScreenshotAfterBatch: false))
        _ = await loop.run("press return")
        // Blind: the key after the failed look is not sent.
        #expect(input.ops.isEmpty)
    }
}
