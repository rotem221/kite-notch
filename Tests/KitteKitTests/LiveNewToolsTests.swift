import AppKit
import Foundation
import Testing
@testable import KitteKit

/// The new tools with the real brain, on made-up texts and drawn screens
/// (KITTE_NEW=1). Nothing on the real screen is read or changed.
@MainActor @Suite(.enabled(if: ProcessInfo.processInfo.environment["KITTE_NEW"] != nil))
struct LiveNewTools {
    static let display = PretendApp.display
    nonisolated static let only = ProcessInfo.processInfo.environment["KITTE_NEW"] ?? ""

    static func page(_ lines: [String], w: Int = 1440, h: Int = 935, bar: Double? = nil) -> ImagePayload {
        let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: w, pixelsHigh: h, bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
        NSColor.white.setFill(); NSRect(x: 0, y: 0, width: w, height: h).fill()
        for (i, l) in lines.enumerated() {
            (l as NSString).draw(at: NSPoint(x: 60, y: h - 70 - i * 44), withAttributes: [.font: NSFont.systemFont(ofSize: 20), .foregroundColor: NSColor.black])
        }
        if let bar {
            NSColor.lightGray.setFill(); NSRect(x: 60, y: 60, width: 600, height: 14).fill()
            NSColor.systemBlue.setFill(); NSRect(x: 60, y: 60, width: 600 * bar, height: 14).fill()
        }
        NSGraphicsContext.restoreGraphicsState()
        return ImagePayload(base64: rep.representation(using: .jpeg, properties: [.compressionFactor: 0.8])!.base64EncodedString(), mediaType: "image/jpeg", width: w, height: h)
    }

    /// The first reply of the brain to a request.
    static func first(_ ask: String, extra: [String], images: [ImagePayload], tools: [CustomToolSpec] = KitteTools.all, model: String? = nil) async throws -> (turn: ModelTurn, seconds: Double) {
        let codex = ProcessInfo.processInfo.environment["KITTE_LIVE_KIND"] == "codex"
        var c = codex ? ProviderConfig.codexDefault : ProviderConfig(kind: .claudeCode)
        let choice = RequestTier.classify(ask).choice(base: c)
        c.model = codex ? choice.model : model ?? choice.model; c.effort = choice.effort
        let system = SystemPrompt.build(contextNotes: [], displays: [display], activeIndex: 0)
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("kite-live-round")
        let s = SessionFactory.make(config: c, system: system, tools: tools, workingDirectory: dir)
        try await Task.sleep(nanoseconds: 4_000_000_000) // warm, as in the app
        let t = Date()
        let turn = try await s.send(TurnInput(userText: [ask + SpeechIntent.languageHint(ask)] + extra, images: images))
        return (turn, Date().timeIntervalSince(t))
    }

    static func show(_ turn: ModelTurn) -> String {
        (turn.text + turn.toolCalls.map { "\($0.name) \($0.input.encodedString())" }).joined(separator: " | ").replacingOccurrences(of: "\n", with: "⏎")
    }

    /// Wordings the local recognition leaves to the brain, and near ones that are work.
    @Test(.enabled(if: only.contains("guide")), arguments: [
        ("אני חדש פה, תסביר לי מה בכלל אפשר לעשות עם העוזר הזה", true), ("לא הבנתי איך עובדים איתך, אפשר להראות לי?", true), ("I just installed you, walk me through what you do", true), ("תפתח את ההדרכה שלך", true), ("תן לי דוגמאות למה שאתה יודע", true),
        ("תסביר לי איך עושים תרשים באקסל", false), ("מה אפשר לעשות בתל אביב בשבת?", false), ("how do I use pivot tables?", false),
    ])
    func theGuideIsOpenedByTheBrain(_ ask: String, _ wanted: Bool) async throws {
        #expect(GuideTalk.asks(ask) == nil)
        let r = try await Self.first(ask, extra: [], images: [Self.page(["Desktop"])])
        print(String(format: "guide %.1f s %@ → %@", r.seconds, ask, Self.show(r.turn)))
        #expect(r.turn.toolCalls.contains { $0.name == KitteTools.showGuide } == wanted)
    }

    @Test(.enabled(if: only.contains("text")), arguments: [
        ("תקצר", true, KitteTools.replaceSelection), ("תתרגם לאנגלית", true, KitteTools.replaceSelection), ("תתקן את השגיאות", true, KitteTools.replaceSelection),
        ("מה הטון של זה?", true, ""), ("תתרגם את זה", false, ""), ("תפתח את המחשבון", true, KitteTools.openApp),
        ("make it shorter", true, KitteTools.replaceSelection), ("תכתוב את זה יותר רשמי", true, KitteTools.replaceSelection), ("תסביר לי את זה במשפט", true, ""),
    ]) func selectedText(_ ask: String, _ editable: Bool, _ tool: String) async throws {
        let lines = editable ? ["שלום לכולם, רציתי לעדכן שהמפגש של חוג הגינון שהיה אמור להתקיים ביום שלישי נדחה,", "ואנחנו נפגש במקום זה ביום חמישי באותה שעה, אז תגיעו בזמן ותביאו כפפות ומשפך."] : ["The garden club meeting moves to Thursday. Bring gloves and a watering can."]
        let marked = TextSelection(lines.joined(separator: "\n"), editable: editable)!
        let r = try await Self.first(ask, extra: ["Screen elements (Accessibility). [text area \"\" (700,200)]\nApp in front: \(editable ? "Notes" : "Safari")", marked.described(app: editable ? "Notes" : "Safari")], images: [Self.page([editable ? "Notes" : "Garden club"] + lines)])
        print("TEXT", ask, editable, String(format: "%.1fs", r.seconds), Self.show(r.turn))
        #expect(r.turn.toolCalls.first?.name ?? "" == tool)
    }

    @Test(.enabled(if: only.contains("watch")), arguments: ["תגיד לי כשההורדה נגמרת", "תעדכן אותי כשנועה עונה", "let me know when the download is done"]) func watching(_ ask: String) async throws {
        let r = try await Self.first(ask, extra: ["App in front: \(ask.contains("נועה") ? "Messages" : "Safari")"], images: [Self.page(ask.contains("נועה") ? ["Messages: Noa", "Noa: are you coming on Thursday?", "Me: yes, at five. Should I bring tomatoes?"] : ["Downloads", "garden-video.mov   412 MB of 980 MB, 6 minutes left"], bar: 0.42)])
        print("WATCH", ask, String(format: "%.1fs", r.seconds), Self.show(r.turn))
        #expect(r.turn.toolCalls.first?.name == KitteTools.watchScreen && r.turn.toolCalls.count == 1)
    }

    @Test(.enabled(if: only.contains("judge"))) func judging() async throws {
        let start = Self.page(["Downloads", "garden-video.mov   412 MB of 980 MB, 6 minutes left"], w: 800, h: 300, bar: 0.42)
        let watch = ScreenWatch(id: 1, event: "The download of garden-video.mov is complete (now: 412 of 980 MB, 6 minutes left)", title: "ההורדה", region: nil, minutes: nil)
        let c = ProviderConfig(kind: .claudeCode); var fast = ProcessInfo.processInfo.environment["KITTE_LIVE_KIND"] == "codex" ? ProviderConfig.codexDefault : c; fast.model = fast.quickModel; fast.effort = "low"
        let cases: [(ImagePayload, String)] = [
            (Self.page(["Downloads", "garden-video.mov   961 MB of 980 MB, 4 seconds left"], w: 800, h: 300, bar: 0.98), "no"),
            (Self.page(["Downloads", "garden-video.mov   980 MB   Show in Finder"], w: 800, h: 300), "yes"),
            (Self.page(["Downloads", "garden-video.mov   Failed: network connection lost   Retry"], w: 800, h: 300), "yes"),
            (Self.page(["Recipes", "Tomato soup for four", "Cut the tomatoes and the onion"], w: 800, h: 300), "gone"),
        ]
        let config = fast
        let asked = cases.enumerated().map { i, one in
            Task { @MainActor in
                let t = Date()
                let reply = await TextModel.complete(config: config, system: ScreenWatch.system, prompt: watch.prompt(language: .hebrew), images: [start, one.0], keepReady: false, timeout: 40)
                return (i, ScreenWatch.parse(reply), Date().timeIntervalSince(t))
            }
        }
        for task in asked {
            let (i, a, s) = await task.value
            print("JUDGE", cases[i].1, a, String(format: "%.1fs", s))
            switch (cases[i].1, a) {
            case ("no", .notYet), ("yes", .happened), ("gone", .outOfSight): break
            default: Issue.record("case \(i): \(a)")
            }
        }
    }

    /// The question about the very first picture: already over, or still to come?
    @Test(.enabled(if: only.contains("first"))) func theFirstPicture() async throws {
        let fast: ProviderConfig = { var c = ProcessInfo.processInfo.environment["KITTE_LIVE_KIND"] == "codex" ? ProviderConfig.codexDefault : ProviderConfig(kind: .claudeCode); c.model = c.quickModel; c.effort = "low"; return c }()
        let download = "The download of garden-video.mov is complete (now: 961 of 980 MB, 4 seconds left)", mail = "A new message from Dana arrives in the inbox (now the newest is from Noa, 9:12)"
        let cases: [(String, ImagePayload, Bool)] = [
            (download, Self.page(["Downloads", "garden-video.mov   980 MB   Show in Finder"], w: 800, h: 300), true),
            (download, Self.page(["Downloads", "garden-video.mov   972 MB of 980 MB, 2 seconds left"], w: 800, h: 300, bar: 0.99), false),
            (mail, Self.page(["Inbox", "Noa   9:12   Seeds for the spring", "Dana   Yesterday   Watering cans"], w: 800, h: 300), false),
            ("The export is finished (now: exporting, 90%)", Self.page(["Export", "Export failed: the disk is full"], w: 800, h: 300), true),
            ("Someone replies in the chat (now the last message is the user's own: see you)", Self.page(["Garden club", "Dana: great", "You: see you"], w: 800, h: 300), false),
        ]
        let asked = cases.map { c in
            Task { @MainActor in
                let watch = ScreenWatch(id: 1, event: c.0, title: "", region: nil, minutes: nil), t = Date()
                let reply = await TextModel.complete(config: fast, system: ScreenWatch.system, prompt: watch.firstPrompt(language: .hebrew), images: [c.1], keepReady: false, timeout: 40)
                return (ScreenWatch.parse(reply), Date().timeIntervalSince(t))
            }
        }
        for (i, task) in asked.enumerated() {
            let (a, s) = await task.value
            var yes = false
            if case .happened = a { yes = true }
            print("FIRST", i, cases[i].2, a, String(format: "%.1fs", s))
            #expect(yes == cases[i].2, "case \(i): \(a)")
        }
    }

    @Test(.enabled(if: only.contains("lesson"))) func lesson() async throws {
        var d = Demonstration(topic: "מוציא דוח השקיה שבועי")
        d.add(.app("Garden"), app: "Garden", window: "Garden plan")
        for t in ["Reports", "New report"] { let i = d.add(.click(count: 1), app: "Garden"); d.setTarget(t, of: i) }
        d.add(.said("כאן אני בוחר תמיד את השבוע שעבר"))
        let i = d.add(.click(count: 1), app: "Garden"); d.setTarget("Last week", of: i)
        let j = d.add(.click(count: 1), app: "Garden"); d.setTarget("Report name", of: j)
        d.add(.typed("השקיה 14-20 בדצמבר"), app: "Garden")
        let k = d.add(.click(count: 1), app: "Garden"); d.setTarget("Export PDF", of: k)
        d.add(.keys("⌘S", times: 1), app: "Garden")
        let r = try await Self.first("הראיתי לך: \(d.topic)", extra: [d.lesson(pictures: 0)], images: [Self.page(["Garden plan", "Report exported: השקיה 14-20 בדצמבר.pdf"])], model: "claude-opus-5-6")
        print("LESSON", String(format: "%.1fs", r.seconds), Self.show(r.turn))
        let way = try #require(r.turn.toolCalls.first { $0.name == KitteTools.saveWay })
        var m = MemoryState()
        let steps = (way.input["steps"]?.arrayValue ?? []).compactMap(\.stringValue)
        let problem = Memory.teach(&m, name: way.input["name"]?.stringValue ?? "", also: (way.input["also"]?.arrayValue ?? []).compactMap(\.stringValue), steps: steps)
        #expect(problem == nil)
        for again in ["תוציא דוח השקיה", "תוציא לי את הדוח השבועי של ההשקיה"] { print("FOUND", again, Memory.routine(for: again, in: m)?.isTaught == true) }
    }

    /// "Again", with the same words: it is done again, never only said to be.
    @Test(.enabled(if: only.contains("again")), arguments: 0..<4) func theSameThingAgain(_ n: Int) async throws {
        let codex = ProcessInfo.processInfo.environment["KITTE_LIVE_KIND"] == "codex"
        var c = codex ? ProviderConfig.codexDefault : ProviderConfig.claudeCodeDefault
        c.effort = "low"; if n % 2 == 1 { c.model = c.quickModel }
        let s = SessionFactory.make(config: c, system: SystemPrompt.build(contextNotes: [], displays: [Self.display], activeIndex: 0), tools: KitteTools.all, workingDirectory: FileManager.default.temporaryDirectory.appendingPathComponent("kite-live-round"))
        let form = Self.page(["Garden club: new member", "Name:   [                    ]", "City:     [                    ]", "Members in the list: 14"])
        let controls = "Screen elements (Accessibility). [text field \"Name\" (240,115)] [text field \"City\" (240,160)] [button \"Add\" (900,160)]\nApp in front: Garden"
        let ask = "תכתוב בטופס את השם יוסי ואת העיר אילת, בלי ללחוץ על Add"
        var next = TurnInput(userText: [ask + SpeechIntent.languageHint(ask), controls], images: [form])
        var quiet: [String] = []
        for turn in 1...5 {
            var reply = try await s.send(next)
            let acted = reply.toolCalls.contains { !["screenshot", "zoom", "wait"].contains($0.name) }
            if !acted { quiet.append("turn \(turn): " + Self.show(reply)) }
            // The work is seen done, and it ends; then the user asks once more.
            for _ in 0..<3 where !reply.toolCalls.isEmpty {
                reply = try await s.send(TurnInput(toolResults: reply.toolCalls.map { .text($0, "OK") }, userText: ["App in front: Garden. Screen elements: [text field \"Name\" = \"יוסי\" (240,115)] [text field \"City\" = \"אילת\" (240,160)] [button \"Add\" (900,160)]"], images: [Self.page(["Garden club: new member", "Name:   [ יוסי              ]", "City:     [ אילת             ]", "Members in the list: 14"])]))
            }
            next = TurnInput(toolResults: reply.toolCalls.map { .text($0, "OK") }, userText: ["שוב. " + ask, controls], images: [form])
        }
        print("AGAIN", c.model, quiet.isEmpty ? "acted every time" : quiet.joined(separator: " || "))
        #expect(quiet.isEmpty)
    }

    /// The same request with and without the new tools in the prompt.
    @Test(.enabled(if: only.contains("speed"))) func speed() async throws {
        let new = [KitteTools.replaceSelection, KitteTools.watchScreen, KitteTools.stopWatching, KitteTools.watchMe, KitteTools.saveWay, KitteTools.recallWay]
        var times: [Bool: [Double]] = [true: [], false: []], tokens: [Bool: Int] = [:]
        for i in 0..<10 {
            let with = i % 2 == 0
            let r = try await Self.first("תפתח את המחשבון", extra: ["App in front: Notes"], images: [Self.page(["Notes"])], tools: with ? KitteTools.all : KitteTools.all.filter { !new.contains($0.name) })
            times[with]!.append(r.seconds)
            tokens[with] = (r.turn.usage?.inputTokens ?? 0) + (r.turn.usage?.cacheReadTokens ?? 0)
        }
        for w in [true, false] { let s = times[w]!.sorted(); print("SPEED", w ? "with new tools" : "without", String(format: "median %.2fs", s[s.count / 2]), s.map { String(format: "%.2f", $0) }, "tokens", tokens[w] ?? 0) }
    }
}
