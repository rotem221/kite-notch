import Foundation
import Testing
@testable import KitteKit

/// Working along with what the user says to others, while they say it.
@MainActor @Suite struct FollowTalkTests {
    /// A brain that writes its steps early, as the real one does.
    final class Brain: EarlyModelSession {
        var turns: [ModelTurn], inputs: [TurnInput] = [], imageCount = 0
        var onSend: ((Int) -> Void)?
        init(_ turns: [ModelTurn]) { self.turns = turns }
        func send(_ input: TurnInput) async throws -> ModelTurn { try await send(input) { _ in } }
        func send(_ input: TurnInput, early: @escaping (EarlyPart) -> Void) async throws -> ModelTurn {
            inputs.append(input)
            onSend?(inputs.count)
            let turn = turns.isEmpty ? ModelTurn(text: ["-"], stopReason: .endTurn) : turns.removeFirst()
            for c in turn.toolCalls { early(.call(c)) }
            return turn
        }
        var heard: [String] { inputs.map { $0.userText.filter { $0.hasPrefix("[Heard]") }.joined(separator: "|") } }
    }
    private func follow(_ on: Bool = true) -> ToolCall { call(KitteTools.followTalk, ["on": .bool(on)], toolset: nil) }
    private func click(_ x: Double) -> ToolCall { call("left_click", ["coordinate": [.number(x), 50]]) }
    private func make(_ brain: ModelSession, _ delegate: FakeDelegate, _ input: FakeInput = FakeInput()) -> AgentLoop {
        AgentLoop(session: brain, screen: FakeScreen(), input: input, delegate: delegate, policy: SafetyPolicy(), options: AgentOptions(settleDelay: 0))
    }
    private func until(_ ok: () -> Bool) async { for _ in 0..<200 where !ok() { try? await Task.sleep(nanoseconds: 20_000_000) } }

    @Test func newWordsGoOnBeforeTheSentenceEnds() {
        var f = TalkFeed()
        let t = Date()
        f.hear("השמש מחממת את", at: t)
        #expect(f.take(at: t) == nil)
        f.hear("השמש מחממת את הים והמים עולים למעלה אל", at: t)
        #expect(f.take(at: t) == "השמש מחממת את הים והמים עולים למעלה")
        f.hear("השמש מחממת את הים והמים עולים למעלה אל השמיים", at: t)
        #expect(f.take(at: t) == nil)
        #expect(f.take(at: t.addingTimeInterval(1)) == "אל השמיים")
        f.end("השמש מחממת את הים והמים עולים למעלה אל השמיים", at: t)
        #expect(f.take(at: t.addingTimeInterval(1)) == nil)
        // The next sentence is new from its first word.
        f.end("יורד גשם", at: t)
        #expect(f.take(at: t) == "יורד גשם")
    }

    @Test func theTalkGoesOnFromTheMiddleOfTheSentenceThatAsked() {
        var f = TalkFeed()
        let t = Date()
        f.goOn("תצייר מה שאני אומר אז הנה הבית", known: "תצייר מה שאני אומר", at: t)
        #expect(f.take(at: t.addingTimeInterval(1)) == "אז הנה הבית")
    }

    @Test(arguments: [
        ("תפתח לוח ציור ותצייר תוך כדי שאני מדבר", true), ("תמחיש את זה בזמן שאני מסביר לצופים", true), ("תרשום נקודות במקביל לזה שאני מדבר", true),
        ("draw what I say while I'm talking", true), ("take notes as I speak", true),
        ("תצייר לי בית", false), ("תפתח את המייל בזמן שהקובץ יורד", false), ("open it while the file loads", false), ("תכתוב לדנה שאני מדבר איתה מחר", false),
    ]) func askedInPlainWords(_ text: String, _ yes: Bool) { #expect(FollowTalk.asks(text) == yes) }

    @Test(arguments: [("עצור", true), ("קייט תעצור", true), ("די מגניב", false), ("ואז האוטו עצור ליד הבית", false), ("רגע אני שותה מים", false), ("stop", true)])
    func onlyAPlainStopStops(_ text: String, _ yes: Bool) { #expect(FollowTalk.isStop(text) == yes) }

    /// An approval in a talk: a yes or a no by itself settles it, as anywhere else.
    @Test(arguments: [
        ("כן", true), ("כן.", true), ("קייט, כן", true), ("קייט כן", true), ("היי קייט כן", true), ("כעת כן", true), ("כן קייט", true), ("כן, תשלח", true), ("קייט אוקיי", true), ("אני מאשר", true),
        ("yes", true), ("Kitte, yes", true), ("Hey Kitte yes", true), ("yes please", true), ("Kitte, go ahead", true),
        ("לא", false), ("קייט, לא", false), ("לא תודה", false), ("אל תשלח", false), ("no", false), ("Kitte, no", false), ("don’t send it", false),
    ]) func aPlainYesOrNoAnswersInATalk(_ text: String, _ yes: Bool) {
        #expect(FollowTalk.answer(text)?.yes == yes, "\(text)")
        var q = TalkQuestion()
        #expect(q.read(text, whole: true, asked: Date().addingTimeInterval(-3)) == .answer(yes: yes, talk: ""), "\(text)")
        #expect(q.read(text, whole: true, asked: nil) == .talk)
    }

    @Test(arguments: ["כן אמא", "כן, ואז הגשם יורד", "אוקיי", "בסדר", "קדימה", "אז זה לא ככה", "לא נכון", "okay", "sure", "yes and then the rain falls", "it is not like that", "כן אבל לדנה", "הים כעת עולה", "קיץ", ""])
    func wordsToOthersAnswerNothing(_ text: String) {
        var q = TalkQuestion()
        #expect(q.read(text, whole: true, asked: Date().addingTimeInterval(-3)) == .talk, "\(text)")
    }

    @Test func onlyWhatIsSaidAfterTheQuestionAnswersIt() {
        let asked = Date()
        var q = TalkQuestion()
        // The sentence under way when it came up is the talk's; what follows it answers.
        #expect(q.read("והמים עולים למעלה", whole: false, asked: nil, at: asked) == .talk)
        #expect(q.read("והמים עולים למעלה אל העננים", whole: false, asked: asked, at: asked.addingTimeInterval(0.4)) == .talk)
        #expect(q.read("והמים עולים למעלה אל העננים כן", whole: true, asked: asked, at: asked.addingTimeInterval(3)) == .answer(yes: true, talk: "והמים עולים למעלה אל העננים"))
        // A yes that was already in the air approves nothing, and the next one does.
        #expect(q.read("כן", whole: false, asked: asked, at: asked.addingTimeInterval(0.3)) == .talk)
        #expect(q.read("כן", whole: true, asked: asked, at: asked.addingTimeInterval(2)) == .talk)
        #expect(q.read("כן", whole: true, asked: asked, at: asked.addingTimeInterval(5)) == .answer(yes: true, talk: ""))
        // By name at the end of a sentence to others.
        #expect(q.read("אז ככה זה נראה קייט כן", whole: true, asked: asked, at: asked.addingTimeInterval(9)) == .answer(yes: true, talk: "אז ככה זה נראה"))
        // Something else by name is a correction.
        #expect(q.read("קייט, תשלח את זה לדנה במקום", whole: true, asked: asked, at: asked.addingTimeInterval(12)) == .toKitte)
    }

    @Test func wordsReachTheBrainWhileTheHandsStillWork() async {
        let brain = Brain([toolTurn(follow()), toolTurn(click(10), click(20), click(30)), toolTurn(click(40)), toolTurn(follow(false)), endTurn("סיימתי")])
        let delegate = FakeDelegate(), input = FakeInput(), l = make(brain, delegate, input)
        var given = 0
        // The second piece is said while the first of three steps is carried out.
        input.onPerform = { _ in given += 1; if given == 1 { l.heard("והגשם יורד על ההרים") } }
        var doneWhenAsked = 0
        brain.onSend = { n in if n == 4 { doneWhenAsked = input.ops.count } }
        let slow = Task { await l.run("תראה להם על הלוח") }
        await until { l.following && brain.inputs.count == 2 }
        l.heard("השמש מחממת את הים")
        await until { brain.inputs.count >= 4 }
        l.heard("קייט סיימתי")
        #expect(await slow.value == .completed("סיימתי"))
        #expect(brain.heard.contains { $0.contains("והגשם יורד") })
        #expect(input.ops.count == 4)
        #expect(!l.following)
        #expect(delegate.events.filter { $0 == .following(true) }.count == 1 && delegate.events.contains(.following(false)))
        _ = doneWhenAsked
    }

    @Test func nothingIsAskedInTheMiddleOfATalk() async {
        let brain = Brain([toolTurn(follow()), toolTurn(call(KitteTools.askUser, ["question": "באיזו אפליקציה?"], toolset: nil)), toolTurn(follow(false)), endTurn("סיימתי")])
        let delegate = FakeDelegate(), l = make(brain, delegate)
        delegate.answer = "ASKED"
        let run = Task { await l.run("תראה להם") }
        await until { brain.inputs.count == 2 }
        l.heard("אז בואו נדבר על בתים")
        _ = await run.value
        let results = brain.inputs.flatMap(\.toolResults).flatMap(\.content).compactMap { if case .text(let t) = $0 { t } else { nil } }
        #expect(!results.contains { $0.contains("ASKED") } && results.contains { $0.contains("Not asked") })
    }

    @Test func aStepThatFailsIsToldAndWhatFollowsItIsNotDone() async {
        let brain = Brain([toolTurn(follow()), toolTurn(click(10), click(20)), toolTurn(click(30)), toolTurn(follow(false)), endTurn("סיימתי")])
        let delegate = FakeDelegate(), input = FakeInput(), l = make(brain, delegate, input)
        input.failNext = true
        let run = Task { await l.run("תראה להם") }
        await until { brain.inputs.count == 2 }
        l.heard("השמש מחממת את הים")
        _ = await run.value
        // (At once, or right after a block that was already being written.)
        let told = brain.inputs.dropFirst(2).filter { $0.userText.joined().contains("boom") || $0.toolResults.contains { $0.isError } }
        #expect(!told.isEmpty && told.contains { !$0.images.isEmpty })
    }

    @Test func stoppingEndsItAtOnce() async {
        let brain = Brain([toolTurn(follow())])
        let delegate = FakeDelegate(), l = make(brain, delegate)
        let run = Task { await l.run("תראה להם") }
        await until { brain.inputs.count == 2 }
        l.stop()
        #expect(await run.value == .stopped)
        #expect(!l.isRunning && !l.following)
    }

    @Test func aClickGoesOnWhileTheUserAddsWordsUnlessTheyTurnItAround() async {
        for (more, done) in [("תפתח את המסמך הראשון ותראה לי אותו", 1), ("תפתח את המסמך הראשון לא בעצם את השני", 0)] {
            let brain = FakeSession([toolTurn(click(10)), endTurn("סיימתי"), endTurn("=")])
            let input = FakeInput(), delegate = FakeDelegate(), l = make(brain, delegate, input)
            delegate.addingWords = true
            brain.onSend = { _ in if brain.inputs.count == 1 { l.note(SpeechIntent.stillSpeaking(more), said: more) } }
            _ = await l.run("תפתח את המסמך הראשון")
            #expect(input.ops.count == done, "\(more)")
        }
    }

    @Test func theNotchSaysIt() {
        #expect(WorkState.now(running: true, hearing: true, following: true) == .following)
        #expect(WorkState.now(running: true, paused: true, following: true) == .paused)
    }

    @Test func theSentenceThatEndedTheTalkIsNoNewRequest() {
        #expect(FollowTalk.rest(of: "קייט סיימתי", after: "קייט סיימתי") == "")
        #expect(FollowTalk.rest(of: "אז זהו קייט סיימתי עכשיו תשמור את זה", after: "אז זהו קייט סיימתי") == "עכשיו תשמור את זה")
        #expect(FollowTalk.rest(of: "תפתח מייל", after: "אז זהו קייט סיימתי") == "תפתח מייל")
    }

    /// The user went to another app while steps were written ahead: it gets
    /// neither the clicks nor the keys, and the brain is told.
    @Test func anotherAppTheUserWentToIsLeftAlone() async {
        let chrome = RiskContext(frontmostBundleID: "com.google.Chrome", frontmostAppName: "Chrome"), chat = RiskContext(frontmostBundleID: "com.anthropic.claudefordesktop", frontmostAppName: "Claude")
        let all = CGRect(x: 0, y: 0, width: 2000, height: 2000)
        let brain = Brain([toolTurn(follow()), toolTurn(click(10)), toolTurn(click(20), call("type", ["text": "x"])), ModelTurn(text: ["-"], stopReason: .endTurn), toolTurn(follow(false)), endTurn("סיימתי")])
        let delegate = FakeDelegate(), input = FakeInput(), l = make(brain, delegate, input)
        delegate.context = chrome
        delegate.owners = [WindowOwner(frame: all, bundleID: "com.google.Chrome", name: "Chrome")]
        // They go to another app during the first click.
        input.onPerform = { _ in
            delegate.context = chat
            delegate.owners = [WindowOwner(frame: all, bundleID: "com.anthropic.claudefordesktop", name: "Claude")]
        }
        let run = Task { await l.run("תראה להם") }
        await until { brain.inputs.count == 2 }
        l.heard("השמש מחממת את הים")
        await until { input.ops.count == 1 }
        l.heard("תבדוק בבקשה את הקוד")
        await until { brain.inputs.count >= 4 }
        l.heard("קייט סיימתי")
        await until { !l.isRunning }
        l.stop()
        _ = await run.value
        #expect(input.ops.count == 1)
        #expect(brain.heard.contains { $0.contains("they are in another app now: Claude") })
        #expect(brain.inputs.contains { ($0.userText + $0.toolResults.flatMap(\.content).compactMap { if case .text(let t) = $0 { t } else { nil } }).joined().contains("the user went to another app") })
    }

    /// Quick, but what opens something is given its moment.
    @Test func theHandsDoNotLinger() throws {
        func brief(_ name: String, _ input: JSONValue) throws -> Double { ScreenSettling.brief(after: try ComputerAction.parse(name: name, input: input)).idle }
        #expect(try brief("key", ["text": "r"]) < 0.1 && brief("key", ["text": "escape"]) < 0.1 && brief("type", ["text": "שמש"]) < 0.1)
        #expect(try brief("key", ["text": "return"]) > 0.15 && brief("key", ["text": "cmd+l"]) > 0.15 && brief("left_click", ["coordinate": [1, 1]]) > 0.15)
    }

    /// While they talk the picture comes with the next words, with no turn of
    /// its own; once they are quiet the brain looks once more.
    @Test func noLookOfItsOwnWhileTheyTalk() async {
        let brain = Brain([toolTurn(follow())] + (1...12).map { toolTurn(click(Double($0) * 10)) })
        let l = make(brain, FakeDelegate())
        let run = Task { await l.run("תראה להם") }
        await until { brain.inputs.count == 2 }
        var said = ""
        for i in 1...16 { said += " מילה\(i)"; l.hear(said); try? await Task.sleep(nanoseconds: 80_000_000) }
        let during = brain.inputs.dropFirst(2)
        #expect(!during.contains { $0.userText.contains(FollowTalk.quiet) })
        #expect(during.contains { !$0.images.isEmpty && $0.userText.contains { $0.hasPrefix("[Heard]") } })
        await until { brain.inputs.contains { $0.userText.contains(FollowTalk.quiet) } }
        #expect(brain.inputs.contains { $0.userText.contains(FollowTalk.quiet) })
        l.stop()
        _ = await run.value
    }

    /// When it is time to look and the hands are still at work, the words do
    /// not wait for them: a picture of the work as it stands goes along.
    @Test func theLookDoesNotStopTheTalk() async {
        let block = (1...6).map { click(Double($0) * 10) }
        let brain = Brain([toolTurn(follow())] + (1...12).map { _ in toolTurn(block[0], block[1], block[2], block[3], block[4], block[5]) })
        let input = FakeInput(), l = make(brain, FakeDelegate(), input)
        input.takes = 0.12
        var opsAtGlance: Int?
        brain.onSend = { n in if opsAtGlance == nil, brain.inputs.last?.userText.contains(FollowTalk.glance) == true { opsAtGlance = input.ops.count } }
        let run = Task { await l.run("תראה להם") }
        await until { brain.inputs.count == 2 }
        var said = ""
        for i in 1...60 where opsAtGlance == nil { said += " מילה\(i)"; l.hear(said); try? await Task.sleep(nanoseconds: 60_000_000) }
        let seen = brain.inputs.first { $0.userText.contains(FollowTalk.glance) }
        #expect(seen?.images.count == 1 && seen?.userText.contains { $0.hasPrefix("[Heard]") } == true)
        #expect((opsAtGlance ?? 0) % 6 != 0, "the hands were in the middle of a block")
        l.stop()
        _ = await run.value
    }

    /// A picture that fails in the middle of the work takes no words with it.
    @Test func noWordIsLostWhenThereIsNoPicture() async {
        let brain = Brain([toolTurn(follow())] + (1...30).map { _ in toolTurn(click(10), click(20), click(30), click(40), click(50), click(60)) })
        let input = FakeInput(), screen = FakeScreen()
        let l = AgentLoop(session: brain, screen: screen, input: input, delegate: FakeDelegate(), policy: SafetyPolicy(), options: AgentOptions(settleDelay: 0, autoScreenshotAfterBatch: false))
        input.takes = 0.08
        let run = Task { await l.run("תראה להם") }
        await until { brain.inputs.count == 2 }
        var said = ""
        for i in 1...40 {
            if i == 4 { screen.failing = true }
            if i == 24 { screen.failing = false }
            said += " מילה\(i)"; l.hear(said); try? await Task.sleep(nanoseconds: 40_000_000)
        }
        l.heard(said)
        await until { brain.inputs.contains { $0.userText.joined().contains("מילה40") } }
        let heard = brain.inputs.map { $0.userText.joined(separator: " ") }.joined(separator: " ") + " "
        let lost = (1...40).filter { n in !heard.contains("מילה\(n) ") && !heard.contains("מילה\(n)”") && !heard.contains("מילה\(n)\"") }
        #expect(lost.isEmpty, "lost \(lost)")
        l.stop()
        _ = await run.value
    }

    /// With nothing in hand a few words are enough.
    @Test func idleHandsGetTheWordsSooner() {
        var f = TalkFeed()
        f.hear("השמש מחממת את הים והמים")
        #expect(f.take() == nil)
        #expect(f.take(idle: true) == "השמש מחממת את הים")
    }

    // MARK: What a review before 1.0.0 found

    private func drag(_ x: Double) -> ToolCall { call("left_click_drag", ["start_coordinate": [.number(x), 80], "coordinate": [.number(x + 30), 120]]) }
    private func told(_ b: Brain) -> String { b.inputs.map { ($0.userText + $0.toolResults.flatMap(\.content).compactMap { if case .text(let t) = $0 { t } else { nil } }).joined(separator: "\n") }.joined(separator: "\n") }

    /// Kitte's notes tell what was asked before: that is no new wish to be followed.
    @Test func anEarlierTalkInTheNotesBeginsNothing() async {
        let brain = Brain([endTurn("פתחתי")]), l = make(brain, FakeDelegate())
        var before = ShortTermMemory()
        before.begin("תפתח לוח ותצייר תוך כדי שאני מדבר")
        before.end(.done, lastStep: nil, reply: "סיימתי")
        let outcome = await l.run("תפתח את המייל\n\n" + (before.recap() ?? ""), said: "תפתח את המייל")
        #expect(outcome == .completed("פתחתי") && !l.following)
    }

    /// "Kitte, I'm done, now send it": what comes after belongs to no talk.
    @Test func whatFollowsTheEndIsNotLost() {
        var f = TalkFeed()
        f.hear("קייט סיימתי עכשיו תשלח")
        _ = f.take(at: Date().addingTimeInterval(1))
        f.hear("קייט סיימתי עכשיו תשלח את זה לדנה")
        #expect(FollowTalk.rest(of: "קייט סיימתי עכשיו תשלח את זה לדנה", after: f.heardNow) == "את זה לדנה")
        f.end("קייט סיימתי עכשיו תשלח את זה לדנה")
        #expect(f.unheard == "את זה לדנה")
    }

    @Test func aFinishedSentenceTheBrainMissedIsTold() async {
        final class Slow: EarlyModelSession {
            var n = 0, inputs: [TurnInput] = [], imageCount = 0, meanwhile: () -> Void = {}
            func send(_ input: TurnInput) async throws -> ModelTurn { try await send(input) { _ in } }
            func send(_ input: TurnInput, early: @escaping (EarlyPart) -> Void) async throws -> ModelTurn {
                n += 1; inputs.append(input)
                let c = [1: true, 2: false][n].map { call(KitteTools.followTalk, ["on": .bool($0)], toolset: nil) }
                if n == 2 { meanwhile() }
                if let c { early(.call(c)) }
                return c.map { toolTurn($0) } ?? endTurn("סיימתי")
            }
        }
        let brain = Slow(), l = make(brain, FakeDelegate())
        brain.meanwhile = { l.heard("עכשיו תשלח את זה לדנה") }
        _ = await l.run("תראה להם")
        #expect(brain.inputs.contains { $0.userText.contains { $0.contains("לדנה") } })
    }

    @Test(arguments: ["כעת די קר בחוץ", "כעת זה מספיק טוב", "קיץ די חם", "kate had enough"]) func aSentenceThatOnlySoundsLikeStopGoesOn(_ t: String) { #expect(!FollowTalk.isStop(t)) }
    @Test(arguments: ["קייט די", "קייט תעצור בבקשה", "ואז הגשם יורד על ההרים קייט תעצור", "Kitte, stop now"]) func stopByNameIsHeardAnywhere(_ t: String) { #expect(FollowTalk.isStop(t)) }

    /// A correction in writing: the steps written before it do not go on, and
    /// what the brain does about it is done.
    @Test func aCorrectionEndsTheStepsInHand() async {
        let brain = Brain([toolTurn(follow()), toolTurn(click(10), click(20), click(30), click(40), click(50), click(60)), toolTurn(drag(300)), ModelTurn(text: ["-"], stopReason: .endTurn)])
        let input = FakeInput(), l = make(brain, FakeDelegate(), input)
        input.onPerform = { _ in if input.ops.count == 1 { l.interject("לא, אל תיגע בזה") } }
        let run = Task { await l.run("תראה להם") }
        await until { brain.inputs.count >= 4 }
        // (The step under way when it came ends; then only what the brain did about it.)
        #expect(input.ops.count <= 3 && told(brain).contains("אל תיגע בזה"), "\(input.ops.count)")
        #expect(input.ops.contains { "\($0)".contains("drag") }, "\(input.ops)")
        l.stop(); _ = await run.value
    }

    /// The work still shows beside the chat they went to: no click takes them out of it.
    @Test func aClickDoesNotPullThemBack() async {
        let brain = Brain([toolTurn(follow()), toolTurn(click(10), click(20))]), delegate = FakeDelegate(), input = FakeInput(), l = make(brain, delegate, input)
        delegate.context = RiskContext(frontmostBundleID: "a.board", frontmostAppName: "Board")
        delegate.owners = [WindowOwner(frame: CGRect(x: 0, y: 0, width: 2000, height: 2000), bundleID: "a.board", name: "Board")]
        input.onPerform = { _ in delegate.context = RiskContext(frontmostBundleID: "b.chat", frontmostAppName: "Chat") }
        let run = Task { await l.run("תראה להם") }
        await until { told(brain).contains("the user is in Chat now") }
        #expect(input.ops.count == 1 && told(brain).contains("the user is in Chat now"))
        l.stop(); _ = await run.value
    }

    @Test func oneToolsButtonMayBePressedAgainAndAgain() async {
        let brain = Brain([toolTurn(follow()), toolTurn(click(10), drag(50), click(10), drag(100), click(10), drag(150))]), input = FakeInput(), l = make(brain, FakeDelegate(), input)
        let run = Task { await l.run("תראה להם") }
        await until { input.ops.count == 6 }
        #expect(input.ops.count == 6)
        l.stop(); _ = await run.value
    }

    /// A step refused after the next block was already written is still told.
    @Test func aLateRefusalIsTold() async {
        let brain = Brain([toolTurn(follow()), toolTurn(click(10), click(10), click(10)), toolTurn(click(200))]), input = FakeInput(), l = make(brain, FakeDelegate(), input)
        input.onPerform = { _ in if input.ops.count == 1 { l.heard("השמש מחממת את הים") } }
        let run = Task { await l.run("תראה להם") }
        await until { told(brain).contains("third time") }
        #expect(told(brain).contains("third time"))
        l.stop(); _ = await run.value
    }
}
