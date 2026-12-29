import Foundation
import Testing
@testable import KitteKit

/// Made-up requests said word by word at the user's own pace (2.8 words a
/// second), with the real brain on a made-up app: how long from the first word
/// to the first step, and was the work right. KITTE_START=1; KITTE_QUICK=0 for
/// the way it was. "|" is a second of silence in the middle of the sentence.
@MainActor @Suite(.enabled(if: ProcessInfo.processInfo.environment["KITTE_START"] == "1"))
struct LiveStart {
    struct Said { let words: String; let row: Int?; let amount: String }
    static let said: [Said] = [
        .init(words: "תשנה את הכמות של carrot ל-12 ותשמור", row: 2, amount: "12"),
        .init(words: "תפתח את העריכה של pepper", row: 3, amount: ""),
        .init(words: "אני רוצה שאתה תעשה לי טובה קטנה ותיכנס לעריכה של onion ותשנה שם את הכמות ל-7 ואז תשמור", row: 4, amount: "7"),
        .init(words: "תקשיב רגע יש לי פה רשימה של הגינה | ואני צריך שתשנה את tomato ל-15 ותשמור את זה בבקשה", row: 0, amount: "15"),
        .init(words: "תלחץ על Edit של cucumber | ותכתוב שם 9 ותשמור", row: 1, amount: "9"),
        .init(words: "אז מה שאני צריך ממך עכשיו זה שתעבור לשורה של potato ותעדכן את הכמות ל-20 ותשמור", row: 5, amount: "20"),
        .init(words: "open the edit form of pepper and set the amount to 6 and then save it", row: 3, amount: "6"),
        .init(words: "תפתח בבקשה את השורה של cucumber לא רגע את השורה של carrot ותשנה שם ל-8 ותשמור", row: 2, amount: "8"),
    ]

    /// Not looked at while the rules were made.
    static let more: [Said] = [
        .init(words: "יאללה בוא נתחיל תיכנס לי ל-lettuce", row: nil, amount: ""),
        .init(words: "תעדכן לי את cucumber ל-11", row: 1, amount: "11"),
        .init(words: "שמע אני רוצה לשנות את הכמות של onion | תשים שם 30 ותשמור לי את זה", row: 4, amount: "30"),
        .init(words: "אפשר לפתוח את tomato ולרשום שם 5 ואז לשמור", row: 0, amount: "5"),
        .init(words: "i think the potato amount is wrong please change it to 14 and save", row: 5, amount: "14"),
        .init(words: "הכמות של pepper לא נכונה צריך להיות שם 18 תתקן ותשמור", row: 3, amount: "18"),
        .init(words: "תפתח את carrot | תכתוב 21 | ותשמור", row: 2, amount: "21"),
        .init(words: "תעזור לי רגע עם הרשימה הזאת | בשורה הראשונה צריך להיות 13 במקום 0 ותשמור", row: 0, amount: "13"),
    ]

    @Test func fromTheFirstWord() async throws {
        let env = ProcessInfo.processInfo.environment
        Pace.quick = env["KITTE_QUICK"] != "0"
        let codex = env["KITTE_START_CODEX"] == "1"
        var c = ProviderConfig.defaults(for: codex ? .codex : .claudeCode); c.effort = env["KITTE_LIVE_EFFORT"] ?? "low"
        if let model = env["KITTE_LIVE_MODEL"] { c.model = model }
        let system = SystemPrompt.build(contextNotes: [], displays: [PretendApp.display], activeIndex: 0)
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("kite-live-start-\(Pace.quick)")
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        var runs: [Task<(Double, Double, Int, Bool, String), Never>] = []
        let only = env["KITTE_ONLY"].flatMap(Int.init)
        let said = (env["KITTE_SET"] == "more" ? Array(Self.more.dropFirst()) : Self.said).enumerated().filter { only == nil || $0.offset < only! }.map(\.element)
        for s in said {
            SessionFactory.prewarm(config: c, system: system, tools: KitteTools.all, workingDirectory: dir)
            try await Task.sleep(nanoseconds: 3_500_000_000)
            let brain = SessionFactory.make(config: c, system: system, tools: KitteTools.all, workingDirectory: dir)
            runs.append(Task { await Self.play(s, brain) })
            if runs.count >= 3 { _ = await runs[runs.count - 3].value }
        }
        var firsts: [Double] = [], alls: [Double] = [], right = 0, waits = 0
        for (s, r) in zip(said, runs) {
            let (first, all, w, ok, what) = await r.value
            firsts.append(first); alls.append(all); right += ok ? 1 : 0; waits += w
            print(String(format: "START %@ first %.1f all %.1f waits %d %@", Pace.quick ? "new" : "old", first, all, w, ok ? "right" : "WRONG"), "| \(what) | \(s.words.prefix(40))")
        }
        print(String(format: "START %@ SUM first %.1f all %.1f waits %d right %d/%d", Pace.quick ? "new" : "old", firsts.reduce(0, +) / Double(firsts.count), alls.reduce(0, +) / Double(alls.count), waits, right, said.count))
    }

    /// The same moments as in the app: words as they come, a breath, the end.
    static func play(_ s: Said, _ brain: ModelSession) async -> (Double, Double, Int, Bool, String) {
        let app = PretendApp(.amounts); app.surprise = nil
        let loop = AgentLoop(session: brain, screen: app, input: app, delegate: app, policy: SafetyPolicy(), options: AgentOptions())
        loop.elements = app
        var u = UtteranceTracker(), partial = "", running: Task<AgentOutcome, Never>?
        app.adding = { u.hasUnsent(partial) }
        var took: [String] = []
        let zero = Date(); app.born = zero
        func take(_ step: UtteranceTracker.Step) {
            if step != .none { took.append(String(format: "%.1f:%d", Date().timeIntervalSince(zero), partial.split(separator: " ").count)) }
            switch step {
            case .startTask(let t): running = Task { await loop.run(SpeechIntent.earlyTask(t), said: t) }
            case .stillSpeaking(let t): loop.note(SpeechIntent.stillSpeaking(t), said: t)
            case .finished(let t):
                if loop.isRunning { loop.note(SpeechIntent.finished(t), said: t) } else { running = Task { await loop.run(SpeechIntent.finished(t), said: t) } }
            case .complete(let t): running = Task { await loop.run(t + SpeechIntent.languageHint(t)) }
            default: break
            }
        }
        let began = zero
        app.speaking = true
        var breath: Task<Void, Never>?
        let tokens = s.words.split(separator: " ")
        for (i, w) in tokens.enumerated() {
            if w == "|" { try? await Task.sleep(nanoseconds: 1_000_000_000); continue }
            try? await Task.sleep(nanoseconds: 360_000_000)
            breath?.cancel()
            partial += partial.isEmpty ? String(w) : " " + w
            take(u.flow(partial, waited: loop.wantsWords))
            let now = partial
            // (The microphone tells silence from a slow word.)
            let silent = i + 1 == tokens.count || tokens[i + 1] == "|"
            breath = Task {
                let clear = Pace.quick && silent && FirstStep.clarity(now) == .clear
                try? await Task.sleep(nanoseconds: clear ? 350_000_000 : 650_000_000)
                if !Task.isCancelled { take(u.pause(now)) }
            }
        }
        try? await Task.sleep(nanoseconds: 1_600_000_000)
        app.speaking = false
        let begun = u.sent != nil
        take(u.end(partial))
        if begun, Pace.quick { loop.finishedSpeaking() }
        _ = await running?.value
        let all = Date().timeIntervalSince(began)
        let ok = s.amount.isEmpty ? app.editing == s.row : app.saved.enumerated().allSatisfy { i, v in v == (i == s.row ? s.amount : nil) } && app.editing == nil
        return (app.firstAct.map { $0.at.timeIntervalSince(began) } ?? all, all, app.waits, ok, app.log.joined(separator: " ; ") + " ; took " + took.joined(separator: " "))
    }
}
