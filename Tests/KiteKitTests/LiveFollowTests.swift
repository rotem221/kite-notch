import AppKit
import Foundation
import Testing
@testable import KiteKit

/// Working along with a made-up talk, said at a person's pace, with the real
/// brain on a pretend drawing site (KITE_FOLLOW=water,…). Nothing on the real screen.
@MainActor @Suite(.enabled(if: ProcessInfo.processInfo.environment["KITE_FOLLOW"] != nil))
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
        // Side talk that is no material: a phone call, words to another AI, about Kite itself.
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
        let codex = Self.env["KITE_LIVE_KIND"] == "codex"
        // Side by side ("water", "water/model-name"): each is mostly waiting.
        try await withThrowingTaskGroup(of: Void.self) { group in
            for (i, one) in (Self.env["KITE_FOLLOW"] ?? "").split(separator: ",").map(String.init).enumerated() {
                group.addTask { try await self.run(one, codex: codex, number: i) }
            }
            try await group.waitForAll()
        }
    }

    private func run(_ one: String, codex: Bool, number: Int) async throws {
        do {
            let name = String(one.prefix { $0 != "/" }), model = one.contains("/") ? String(one.drop { $0 != "/" }.dropFirst()) : nil
            let (ask, talk) = try #require(Self.talks[name])
            var c = codex ? ProviderConfig.codexDefault : ProviderConfig(kind: .claudeCode)
            let choice = RequestTier.standard.choice(base: c) // as the app does for a talk
            c.model = model ?? choice.model; c.effort = Self.env["KITE_LIVE_EFFORT"] ?? choice.effort
            let board = PretendBoard()
            board.name = "\(number) \(name)"
            let dir = FileManager.default.temporaryDirectory.appendingPathComponent("kite-live-follow-\(number)-\(name)")
            let session = SessionFactory.make(config: c, system: SystemPrompt.build(contextNotes: [], displays: [PretendBoard.display], activeIndex: 0), tools: KiteTools.all, workingDirectory: dir)
            let loop = AgentLoop(session: session, screen: board, input: board, delegate: board, policy: SafetyPolicy())
            loop.elements = board
            try await Task.sleep(nanoseconds: 4_000_000_000)
            board.began = Date()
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
            print(String(format: "%@ RESULT %@: talk %.0f s, over after %.1f s more, %d shapes, hands busy %.0f s (%.0f%%), %d actions, %d looks, outcome %@", board.name, c.model, ended, over - ended, board.shapes.count, board.busy, board.busy / over * 100, board.acts, board.captures, "\(outcome)"))
            #expect(board.asked.isEmpty)
            #expect(board.shapes.count >= 5)
            if let out = Self.env["KITE_FOLLOW_OUT"] {
                try board.image().representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: "\(out)/\(number)-\(name).png"))
            }
        }
    }

    /// The same in an ordinary app with a table and forms: whole-app, not only drawing.
    @Test(.enabled(if: ProcessInfo.processInfo.environment["KITE_FOLLOW_TABLE"] != nil)) func aTable() async throws {
        let codex = Self.env["KITE_LIVE_KIND"] == "codex"
        let ask = "אני עובר עכשיו עם השותף שלי על התוכנית של הגינה, תעדכן את הטבלה בזמן שאני מדבר איתו"
        let talk = ["תקשיב דני עשיתי חשבון של כמה שתילים צריך", "עגבניות ומלפפונים שתים עשרה מכל אחד", "הגזר גם שתים עשרה הוא תופס מעט מקום", "מה אתה אומר על פלפל אולי גם שתים עשרה כן בוא נלך על זה", "ותאמת גם בצל ותפוחי אדמה אותו דבר", "קייט סיימנו"]
        var c = codex ? ProviderConfig.codexDefault : ProviderConfig(kind: .claudeCode)
        let choice = RequestTier.standard.choice(base: c) // as the app does for a talk
        c.model = choice.model; c.effort = choice.effort
        let app = PretendApp(.amounts)
        let session = SessionFactory.make(config: c, system: SystemPrompt.build(contextNotes: [], displays: [PretendApp.display], activeIndex: 0), tools: KiteTools.all, workingDirectory: FileManager.default.temporaryDirectory.appendingPathComponent("kite-live-follow-table"))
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
