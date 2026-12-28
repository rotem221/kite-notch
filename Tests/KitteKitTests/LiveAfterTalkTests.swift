import AppKit
import Foundation
import Testing
@testable import KitteKit

/// Short requests to Kitte after it worked along with a talk, in the same
/// conversation: none may be met with silence (KITTE_AFTER=1). Made-up words,
/// a pretend board, nothing on the real screen.
@MainActor @Suite(.enabled(if: ProcessInfo.processInfo.environment["KITTE_AFTER"] != nil))
struct LiveAfterTalk {
    static let sets: [[String]] = [
        ["תכתוב כותרת למעלה", "תקשיב לי שוב", "תמחק את הכול", "אתה איתי עכשיו"],
        ["אני ממשיך להסביר עכשיו", "תצייר בית קטן", "בוא נתחיל מחדש", "מה כתוב כאן"],
        ["תמשיך להקשיב ולצייר", "תוסיף עיגול ליד", "תראה מה עשית", "תעשה את זה"],
    ]

    @Test func nothingIsMetWithSilence() async throws {
        try await withThrowingTaskGroup(of: Void.self) { group in
            for (i, set) in Self.sets.enumerated() { group.addTask { try await self.run(i, set) } }
            try await group.waitForAll()
        }
    }

    /// Words that reached the brain and were for someone else still end with
    /// nothing done and nothing said, also when it is asked once more.
    @Test(arguments: ["דני בוא הנה רגע", "אמא אני כבר בא", "תביא לי בבקשה את המלח", "קלוד תבדוק את הקוד שוב", "רגע אני בטלפון נדבר אחר כך", "תגיד לה שאני מאחר"])
    func othersAreLeftAlone(_ t: String) async throws {
        var c = ProviderConfig(kind: .claudeCode)
        let choice = RequestTier.standard.choice(base: c)
        c.model = choice.model; c.effort = choice.effort
        let board = PretendBoard()
        let session = SessionFactory.make(config: c, system: SystemPrompt.build(contextNotes: [], displays: [PretendBoard.display], activeIndex: 0), tools: KitteTools.all,
                                          workingDirectory: FileManager.default.temporaryDirectory.appendingPathComponent("kitte-live-others-\(abs(t.hashValue))"))
        let loop = AgentLoop(session: session, screen: board, input: board, delegate: board, policy: SafetyPolicy())
        loop.elements = board
        let began = Date(), outcome = await loop.run(t)
        print(String(format: "OTHERS %@ -> %d steps in %.1f s, %@", t, board.acts, Date().timeIntervalSince(began), "\(outcome)"))
        #expect(board.acts == 0)
    }

    private func run(_ number: Int, _ asks: [String]) async throws {
        var c = ProviderConfig(kind: .claudeCode)
        let choice = RequestTier.standard.choice(base: c)
        c.model = choice.model; c.effort = choice.effort
        let board = PretendBoard()
        let session = SessionFactory.make(config: c, system: SystemPrompt.build(contextNotes: [], displays: [PretendBoard.display], activeIndex: 0), tools: KitteTools.all,
                                          workingDirectory: FileManager.default.temporaryDirectory.appendingPathComponent("kitte-live-after-\(number)"))
        let loop = AgentLoop(session: session, screen: board, input: board, delegate: board, policy: SafetyPolicy())
        loop.elements = board
        let ask = "קייט, תצייר על הלוח את מה שאני מסביר לצופים תוך כדי שאני מדבר"
        let talk = Task { await loop.run(ask + SpeechIntent.languageHint(ask)) }
        try await Task.sleep(nanoseconds: 2_500_000_000)
        for s in ["אז בואו נדבר על איך עובד דואר כותבים מכתב", "שניה הטלפון היי אמא כן אני באמצע תקני חלב", "קלוד תבדוק את הקוד ותוסיף טבלה", "וואלה זה עובד ממש יפה", "קייט סיימתי"] {
            var so = ""
            for w in s.split(separator: " ") { try await Task.sleep(nanoseconds: 180_000_000); so += (so.isEmpty ? "" : " ") + w; loop.hear(so) }
            loop.heard(s)
            try await Task.sleep(nanoseconds: 900_000_000)
        }
        let limit = Task { try await Task.sleep(nanoseconds: 20_000_000_000); loop.stop() }
        _ = await talk.value
        limit.cancel()
        for t in asks {
            let acts = board.acts, said = board.said.count
            let one = Task { await loop.run(SpeechIntent.earlyTask(t), said: t) }
            try await Task.sleep(nanoseconds: 700_000_000)
            loop.finishedSpeaking()
            loop.note(SpeechIntent.finished(t), said: t)
            let end = Task { try await Task.sleep(nanoseconds: 14_000_000_000); loop.stop() }
            let outcome = await one.value
            end.cancel()
            let silent = board.acts == acts && !loop.following && { if case .completed(let r) = outcome { r.isEmpty } else { false } }()
            print("AFTER \(number) \(silent ? "SILENT" : "ok    ") \(t) -> \(board.acts - acts) steps, said \(board.said.count - said), \(outcome)")
            #expect(!silent, "\(t)")
        }
    }
}
