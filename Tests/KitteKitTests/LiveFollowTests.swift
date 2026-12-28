import AppKit
import Foundation
import Testing
@testable import KitteKit

/// The real brain with a clock on it: when each reply began and ended.
@MainActor final class Timed: EarlyModelSession {
    let inner: EarlyModelSession, name: String
    var rows: [(first: Double, all: Double, calls: Int, out: Int)] = []
    var imageCount: Int { inner.imageCount }
    var began: (() -> Date)?
    init(_ inner: EarlyModelSession, _ name: String) { self.inner = inner; self.name = name }
    func send(_ input: TurnInput) async throws -> ModelTurn { try await send(input) { _ in } }
    func send(_ input: TurnInput, early: @escaping (EarlyPart) -> Void) async throws -> ModelTurn {
        let t = Date(); var first: Double?
        let turn = try await inner.send(input) { p in if case .call = p, first == nil { first = Date().timeIntervalSince(t) }; early(p) }
        let all = Date().timeIntervalSince(t)
        rows.append((first ?? all, all, turn.toolCalls.count, turn.usage?.outputTokens ?? 0))
        if let began { print(String(format: "%@ ROUND asked %5.1f first %4.1f all %4.1f steps %2d pictures %d words %d", name, t.timeIntervalSince(began()), first ?? all, all, turn.toolCalls.count, input.images.count, input.userText.joined(separator: " ").split(separator: " ").count)) }
        return turn
    }
    func use(model: String, effort: String) { inner.use(model: model, effort: effort) }
}

/// Working along with a made-up talk, said at a person's pace, with the real
/// brain on a pretend drawing site (KITTE_FOLLOW=water,…). Nothing on the real screen.
@MainActor @Suite(.enabled(if: ProcessInfo.processInfo.environment["KITTE_FOLLOW"] != nil))
struct LiveFollow {
    static let env = ProcessInfo.processInfo.environment
    static let talks: [String: (ask: String, talk: [String])] = [
        "water": ("קייט, תצייר פה על הלוח את מה שאני מדבר עליו תוך כדי שאני מדבר לצופים", [
            "אהלן חברים מה שלומכם ברוכים הבאים לשידור",
            "אז היום אני רוצה לדבר איתכם על מאיפה מגיע הגשם",
            "השמש מחממת את הים והמים מתאדים ועולים למעלה",
            "רגע אני רק אשתה מים",
            "למעלה קר אז האדים הופכים לעננים גדולים",
            "ואז הענן נהיה כבד והגשם יורד על ההרים וזורם בנחל חזרה לים",
            "אתם מכירים את זה מבית הספר נכון",
            "קייט סיימתי תודה",
        ]),
        // Said in other words, that only the brain can take for it.
        "coffee": ("אני עכשיו בשיעור עם תלמידים, תמחיש להם פה על הלוח את ההסבר שלי", [
            "תחשבו על עסק קטן של קפה",
            "יש לו שלוש הוצאות עיקריות שכירות עובדים וחומרי גלם",
            "השכירות היא עשרת אלפים בחודש העובדים עשרים אלף וחומרי הגלם רק חמשת אלפים",
            "איזה מהן הכי קל להוריד מה אתם אומרים",
            "קייט תוסיף גם פרסום",
            "קייט זהו סיימנו",
        ]),
        // Side talk that is no material: a phone call, words to another AI, about Kitte itself.
        "aside": ("קייט, תצייר על הלוח את מה שאני מסביר לצופים תוך כדי שאני מדבר", [
            "אז בואו נדבר על איך עובד דואר",
            "קודם כותבים מכתב ושמים אותו בתיבת הדואר",
            "שניה הטלפון היי אמא כן אני באמצע תקני חלב וביצים ואני אבוא בערב",
            "קלוד תבדוק בבקשה את הקוד ותוסיף טבלה של משתמשים ותעשה לי כפתור אדום",
            "וואלה הקייט הזה עובד ממש יפה אחי",
            "טוב חזרתי אליכם אז הדוור לוקח את המכתב למרכז מיון",
            "ומשם הוא מגיע לבית של מי שכתבנו לו",
            "קייט סיימתי",
        ]),
    ]

    @Test func aTalk() async throws {
        Pace.quick = Self.env["KITTE_QUICK"] != "0"
        let codex = Self.env["KITTE_LIVE_KIND"] == "codex"
        // Side by side ("water", "water/model-name"): each is mostly waiting.
        try await withThrowingTaskGroup(of: Void.self) { group in
            for (i, one) in (Self.env["KITTE_FOLLOW"] ?? "").split(separator: ",").map(String.init).enumerated() {
                group.addTask { try await self.run(one, codex: codex, number: i) }
            }
            try await group.waitForAll()
        }
    }

    private func run(_ one: String, codex: Bool, number: Int) async throws {
        do {
            // "water+old+w5/model": the hands as they were, five words at a time.
            let flags = one.prefix { $0 != "/" }.split(separator: "+").map(String.init)
            let name = flags[0], model = one.contains("/") ? String(one.drop { $0 != "/" }.dropFirst()) : nil
            let (ask, talk) = try #require(Self.talks[name])
            var c = codex ? ProviderConfig.codexDefault : ProviderConfig(kind: .claudeCode)
            let choice = RequestTier.standard.choice(base: c) // as the app does for a talk
            c.model = model ?? choice.model; c.effort = Self.env["KITTE_LIVE_EFFORT"] ?? choice.effort
            let board = PretendBoard()
            board.name = "\(number) \(flags.joined(separator: "+"))"
            board.slow = flags.contains("old")
            board.deaf = flags.contains("deaf")
            let dir = FileManager.default.temporaryDirectory.appendingPathComponent("kite-live-follow-\(number)-\(name)")
            let session = SessionFactory.make(config: c, system: SystemPrompt.build(contextNotes: [], displays: [PretendBoard.display], activeIndex: 0), tools: KitteTools.all, workingDirectory: dir)
            let timed = (session as? EarlyModelSession).map { Timed($0, board.name) }
            let loop = AgentLoop(session: timed ?? session, screen: board, input: board, delegate: board, policy: SafetyPolicy())
            loop.elements = board
            loop.talkWords = flags.compactMap { $0.first == "w" ? Int($0.dropFirst()) : nil }.first
            var words: [(at: Double, word: String)] = []
            try await Task.sleep(nanoseconds: 4_000_000_000)
            board.began = Date()
            timed?.began = { board.began }
            print("== \(name) \(c.model) \(c.effort)")
            let run = Task { await loop.run(ask + SpeechIntent.languageHint(ask)) }
            var spoken: [(Double, String)] = []
            try await Task.sleep(nanoseconds: 1_200_000_000)
            for s in talk {
                var so = ""
                // Words to another AI are said over its window.
                if s.hasPrefix("קלוד") { board.away = true; board.note("(goes to Claude)") }
                if s.hasPrefix("טוב חזרתי"), board.away { board.away = false; board.note("(comes back)") }
                spoken.append((Date().timeIntervalSince(board.began), s))
                for w in s.split(separator: " ") {
                    try await Task.sleep(nanoseconds: 380_000_000)
                    so += (so.isEmpty ? "" : " ") + w
                    words.append((Date().timeIntervalSince(board.began), String(w)))
                    loop.hear(so)
                }
                print(String(format: "%@ %6.1f %@", board.name, Date().timeIntervalSince(board.began), s))
                try await Task.sleep(nanoseconds: 1_000_000_000)
                loop.heard(s)
            }
            let ended = Date().timeIntervalSince(board.began)
            let limit = Task { try await Task.sleep(nanoseconds: 60_000_000_000); loop.stop() }
            let outcome = await run.value
            limit.cancel()
            let over = Date().timeIntervalSince(board.began)
            if board.deaf { print("\(board.name) DEAF \(board.missed) letter keys for nothing, \(board.log.filter { $0.1.hasPrefix("+ ") && $0.0 < ended }.count) things drawn while talking, \(board.log.filter { $0.1.hasPrefix("+ ") && $0.0 >= ended }.count) after") }
            // From a word said to its label on the board.
            let near = board.log.filter { $0.1.hasPrefix("+ text: ") }.compactMap { t, s -> Double? in
                let stems = s.dropFirst(8).split(separator: " ").flatMap { w in [String(w.prefix(3)), String(w.dropFirst().prefix(3))] }.filter { $0.count == 3 }
                return words.last { w in w.at < t && stems.contains { w.word.contains($0) } }.map { t - $0.at }
            }.sorted()
            if !near.isEmpty { print(String(format: "%@ NEAR since the word was last said: median %.1f s, mean %.1f s, longest %.1f s", board.name, near[near.count / 2], near.reduce(0, +) / Double(near.count), near.last!)) }
            let lags = board.log.filter { $0.1.hasPrefix("+ text: ") }.compactMap { t, s -> Double? in
                let stems = s.dropFirst(8).split(separator: " ").flatMap { w in [String(w.prefix(3)), String(w.dropFirst().prefix(3))] }.filter { $0.count == 3 }
                return words.first { w in w.at < t && stems.contains { w.word.contains($0) } }.map { t - $0.at }
            }.sorted()
            if !lags.isEmpty { print(String(format: "%@ LAG from word to label: median %.1f s, longest %.1f s, %d labels", board.name, lags[lags.count / 2], lags.last!, lags.count)) }
            if let rows = timed?.rows.filter({ $0.calls > 0 }), !rows.isEmpty {
                let calls = rows.map(\.calls).reduce(0, +), n = Double(rows.count)
                print(String(format: "%@ BRAIN %d replies with steps (%d without): first step after %.1f s, all after %.1f s, %.1f steps each, %.0f ms a step, %d tokens a step", board.name, rows.count, timed!.rows.count - rows.count,
                             rows.map(\.first).reduce(0, +) / n, rows.map(\.all).reduce(0, +) / n, Double(calls) / n, rows.map { $0.all - $0.first }.reduce(0, +) / Double(max(1, calls - rows.count)) * 1000, rows.map(\.out).reduce(0, +) / max(1, calls)))
            }
            print(String(format: "%@ RESULT %@: talk %.0f s, over after %.1f s more, %d shapes, hands busy %.0f s (%.0f%%), %d actions, %d looks, outcome %@", board.name, c.model, ended, over - ended, board.shapes.count, board.busy, board.busy / over * 100, board.acts, board.captures, "\(outcome)"))
            #expect(board.asked.isEmpty)
            #expect(board.shapes.count >= 5)
            if let out = Self.env["KITTE_FOLLOW_OUT"] {
                try board.image().representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: "\(out)/\(number)-\(name).png"))
            }
        }
    }

    /// The same in an ordinary app with a table and forms: whole-app, not only drawing.
    @Test(.enabled(if: ProcessInfo.processInfo.environment["KITTE_FOLLOW_TABLE"] != nil)) func aTable() async throws {
        let codex = Self.env["KITTE_LIVE_KIND"] == "codex"
        let ask = "אני עובר עכשיו עם השותף שלי על התוכנית של הגינה, תעדכן את הטבלה בזמן שאני מדבר איתו"
        let talk = ["תקשיב דני עשיתי חשבון של כמה שתילים צריך", "עגבניות ומלפפונים שתים עשרה מכל אחד", "הגזר גם שתים עשרה הוא תופס מעט מקום", "מה אתה אומר על פלפל אולי גם שתים עשרה כן בוא נלך על זה", "ותאמת גם בצל ותפוחי אדמה אותו דבר", "קייט סיימנו"]
        var c = codex ? ProviderConfig.codexDefault : ProviderConfig(kind: .claudeCode)
        let choice = RequestTier.standard.choice(base: c) // as the app does for a talk
        c.model = choice.model; c.effort = choice.effort
        let app = PretendApp(.amounts)
        let session = SessionFactory.make(config: c, system: SystemPrompt.build(contextNotes: [], displays: [PretendApp.display], activeIndex: 0), tools: KitteTools.all, workingDirectory: FileManager.default.temporaryDirectory.appendingPathComponent("kite-live-follow-table"))
        let loop = AgentLoop(session: session, screen: app, input: app, delegate: app, policy: SafetyPolicy())
        loop.elements = app
        try await Task.sleep(nanoseconds: 3_000_000_000)
        let began = Date()
        let run = Task { await loop.run(ask + SpeechIntent.languageHint(ask)) }
        var last = 0
        let watch = Task { while !Task.isCancelled { let n = app.saved.compactMap { $0 }.count; if n != last { last = n; print(String(format: "table %6.1f      %d saved", Date().timeIntervalSince(began), n)) }; try? await Task.sleep(nanoseconds: 100_000_000) } }
        try await Task.sleep(nanoseconds: 1_200_000_000)
        for s in talk {
            var so = ""
            for w in s.split(separator: " ") { try await Task.sleep(nanoseconds: 380_000_000); so += (so.isEmpty ? "" : " ") + w; loop.hear(so) }
            print(String(format: "table %6.1f %@", Date().timeIntervalSince(began), s))
            try await Task.sleep(nanoseconds: 1_000_000_000)
            loop.heard(s)
        }
        let limit = Task { try await Task.sleep(nanoseconds: 60_000_000_000); loop.stop() }
        let outcome = await run.value
        limit.cancel(); watch.cancel()
        print(String(format: "table RESULT %@: over at %.0f s, saved %@, errors %@, %@", c.model, Date().timeIntervalSince(began), "\(app.saved.compactMap { $0 })", "\(app.errors)", "\(outcome)"))
        #expect(app.done)
    }
}
