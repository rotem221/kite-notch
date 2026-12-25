import AppKit
import Foundation
import Testing
@testable import KitteKit

/// Where the time of one round of a long task goes, with the real brain on
/// drawn, made-up screens (KITTE_ROUNDS=1). Nothing on the real screen is read
/// or clicked. KITTE_ARMS: "model/effort/edge", comma separated.
@MainActor @Suite(.enabled(if: ProcessInfo.processInfo.environment["KITTE_ROUNDS"] == "1"), .serialized)
struct LiveRound {
    static let names = ["tomato", "cucumber", "carrot", "pepper", "onion", "potato", "lettuce", "radish"]

    /// A plain file window with `done` rows ticked, drawn at the given width.
    static func screen(edge: Int, done: Int) -> ImagePayload {
        let w = edge, h = edge * 935 / 1440, k = CGFloat(edge) / 1440
        let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: w, pixelsHigh: h, bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
        NSColor(calibratedRed: 0.3, green: 0.45, blue: 0.6, alpha: 1).setFill(); NSRect(x: 0, y: 0, width: w, height: h).fill()
        NSColor.white.setFill(); NSRect(x: 200 * k, y: 80 * k, width: 1000 * k, height: 780 * k).fill()
        func text(_ s: String, _ x: CGFloat, _ top: CGFloat, _ size: CGFloat = 16) {
            (s as NSString).draw(at: NSPoint(x: x * k, y: CGFloat(h) - (top + size) * k), withAttributes: [.font: NSFont.systemFont(ofSize: size * k), .foregroundColor: NSColor.black])
        }
        text("Garden plan: open each row, set its amount to 12, press Save", 230, 100, 20)
        for (i, n) in names.enumerated() {
            text("\(i + 1).  \(n)", 240, 170 + CGFloat(i) * 70)
            text(i < done ? "Amount: 12   saved" : "Amount: 0", 520, 170 + CGFloat(i) * 70)
            text("[ Edit ]", 900, 170 + CGFloat(i) * 70)
        }
        NSGraphicsContext.restoreGraphicsState()
        let data = rep.representation(using: .jpeg, properties: [.compressionFactor: 0.8])!
        return ImagePayload(base64: data.base64EncodedString(), mediaType: "image/jpeg", width: w, height: h)
    }

    static func controls(edge: Int, done: Int) -> String {
        let k = Double(edge) / 1440
        return "Screen elements (Garden, window \"Garden plan\"): " + names.enumerated().map { i, n in
            "[row \(i + 1) \(n), amount \(i < done ? "12, saved" : "0") (\(Int(300 * k)),\(Int(Double(180 + i * 70) * k)))] [Edit \(n) (\(Int(925 * k)),\(Int(Double(180 + i * 70) * k)))]"
        }.joined(separator: " ") + "\nApp in front (receives keys and typing): Garden"
    }

    @Test func whereARoundGoes() async throws {
        let env = ProcessInfo.processInfo.environment
        guard env["KITTE_TASK"] == nil else { return }
        let arms = (env["KITTE_ARMS"] ?? "claude-opus-5-6/medium/1920,claude-opus-5-6/low/1920,claude-opus-5-6/low/1440,claude-sonnet-5-6/low/1920").split(separator: ",").map { $0.split(separator: "/").map(String.init) }
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("kite-live-round")
        let exe = try #require(ClaudeCodeProcess.findExecutable())
        for pass in 1...(Int(env["KITTE_PASSES"] ?? "2") ?? 2) {
            for arm in pass % 2 == 1 ? arms : arms.reversed() {
                let edge = Int(arm[2])!
                let shot = Self.screen(edge: edge, done: 0)
                let display = DisplayInfo(id: 1, name: "Main", frame: CGRect(x: 0, y: 0, width: 1440, height: 935), scaleFactor: 2, isMain: true)
                let system = SystemPrompt.build(contextNotes: [], displays: [display], activeIndex: 0) + ClaudeCodeSession.protocolPrompt(customTools: KitteTools.all)
                var c = ProviderConfig(kind: .claudeCode); c.model = arm[0]; c.effort = arm[1]
                let p = ClaudeCodeProcess(executable: exe, arguments: ClaudeCodeProcess.arguments(config: c, system: system), workingDirectory: dir)
                let runner = Stopwatch(p)
                let s = ClaudeCodeSession(config: c, customTools: KitteTools.all, runner: runner)
                let ask = "תעבור על כל השורות ברשימה: בכל שורה תלחץ Edit, תשנה את הכמות ל-12, תשמור, ותבדוק שנשמר לפני השורה הבאה."
                var input = TurnInput(userText: [ask + SpeechIntent.languageHint(ask), Self.controls(edge: edge, done: 0)], images: [shot])
                for round in 0..<6 {
                    let turn = try await s.send(input) { _ in }
                    let r = runner.last
                    print("ROUND \(arm.joined(separator: "/")) pass \(pass) #\(round)", String(format: "server %.2f thinkStart %.2f text %.2f call %.2f stop %.2f result %.2f | calls %d in %d cached %d out %d", r.message, r.thinking, r.text, r.call, r.stop, r.result, turn.toolCalls.count, turn.usage?.inputTokens ?? 0, turn.usage?.cacheReadTokens ?? 0, turn.usage?.outputTokens ?? 0))
                    guard !turn.toolCalls.isEmpty else { break }
                    let next = min(round + 1, Self.names.count)
                    var results = turn.toolCalls.map { ToolResult(toolUseID: $0.id, toolset: $0.toolset, content: [.text("OK")]) }
                    results[results.count - 1].content += [.image(Self.screen(edge: edge, done: next)), .text(Self.controls(edge: edge, done: next))]
                    input = TurnInput(toolResults: results)
                }
                p.stop()
            }
        }
    }

    /// A whole task in a made-up app, with and without the steps by name.
    /// KITTE_TASK: amounts or pictures. KITTE_NAMED: 1 or 0.
    @Test func wholeTask() async throws {
        let env = ProcessInfo.processInfo.environment
        guard let task = env["KITTE_TASK"] else { return }
        let named = env["KITTE_NAMED"] != "0"
        SystemPrompt.namedSteps = named
        let tools = named ? KitteTools.all : KitteTools.all.filter { ![KitteTools.press, KitteTools.expect].contains($0.name) }
        let ask = task == "amounts" ? "תעבור על כל השורות ברשימה ותשנה בכל אחת את הכמות ל-12 ותשמור" : "תעבור על כל השקופיות ובכל אחת תמרכז את התמונה לגובה דרך התפריט Arrange"
        let system = SystemPrompt.build(contextNotes: [], displays: [PretendApp.display], activeIndex: 0) + ClaudeCodeSession.protocolPrompt(customTools: tools)
        var c = ProviderConfig(kind: .claudeCode); c.model = env["KITTE_MODELS"] ?? "claude-opus-5-6"; c.effort = env["KITTE_EFFORT"] ?? "medium"
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("kite-live-round")
        let runner = Stopwatch(ClaudeCodeProcess(executable: try #require(ClaudeCodeProcess.findExecutable()), arguments: ClaudeCodeProcess.arguments(config: c, system: system), workingDirectory: dir))
        let app = PretendApp(task == "amounts" ? .amounts : .pictures)
        var brain: ModelSession = ClaudeCodeSession(config: c, customTools: tools, runner: runner)
        if env["KITTE_LIVE_KIND"] == "codex" {
            c = ProviderConfig.codexDefault
            brain = SessionFactory.make(config: c, system: SystemPrompt.build(contextNotes: [], displays: [PretendApp.display], activeIndex: 0), tools: tools, workingDirectory: dir.appendingPathComponent("codex"))
        }
        let loop = AgentLoop(session: brain, screen: app, input: app, delegate: app, policy: SafetyPolicy(), options: AgentOptions())
        loop.elements = app
        let t = Date()
        let end = await loop.run(ask)
        print("TASK \(task) \(named ? "named " : "before") \(c.model) \(c.effort)", String(format: "all %.1fs brain %.1fs rounds %d looks %d clicks %d", Date().timeIntervalSince(t), runner.total, runner.rounds, app.captures, app.clicks), "done \(app.done) errors \(app.errors) | \(end)".prefix(160))
        if env["KITTE_SHOW"] == "1" { for l in runner.replies { print("  >", l.replacingOccurrences(of: "\n", with: " ").prefix(1500)) } }
        #expect(app.done)
        runner.inner.stop()
    }

    /// Amounts that show only in the first picture, copied one by one while
    /// the conversation passes the point where it is renewed. KITTE_COPY=1.
    @Test func whatWasReadEarlyIsStillKnown() async throws {
        let env = ProcessInfo.processInfo.environment
        guard env["KITTE_COPY"] == "1" else { return }
        let names = ["tomato", "cucumber", "carrot", "pepper", "onion", "potato", "lettuce", "radish", "beet", "leek", "corn", "pumpkin", "garlic", "celery", "fennel", "turnip"]
        let amounts = names.map { _ in String(Int.random(in: 1000...9999)) }
        func page(_ title: String, _ lines: [String]) -> ImagePayload {
            let w = 1920, h = 1246
            let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: w, pixelsHigh: h, bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
            NSGraphicsContext.saveGraphicsState()
            NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
            NSColor.white.setFill(); NSRect(x: 0, y: 0, width: w, height: h).fill()
            for (i, l) in ([title] + lines).enumerated() {
                (l as NSString).draw(at: NSPoint(x: 200, y: h - 100 - i * 62), withAttributes: [.font: NSFont.systemFont(ofSize: 30), .foregroundColor: NSColor.black])
            }
            NSGraphicsContext.restoreGraphicsState()
            return ImagePayload(base64: rep.representation(using: .jpeg, properties: [.compressionFactor: 0.8])!.base64EncodedString(), mediaType: "image/jpeg", width: w, height: h)
        }
        let display = DisplayInfo(id: 1, name: "Main", frame: CGRect(x: 0, y: 0, width: 1440, height: 935), scaleFactor: 2, isMain: true)
        let system = SystemPrompt.build(contextNotes: [], displays: [display], activeIndex: 0) + ClaudeCodeSession.protocolPrompt(customTools: KitteTools.all)
        var c = ProviderConfig(kind: .claudeCode); c.model = "claude-opus-5-6"; c.effort = "medium"
        let runner = Stopwatch(ClaudeCodeProcess(executable: try #require(ClaudeCodeProcess.findExecutable()), arguments: ClaudeCodeProcess.arguments(config: c, system: system), workingDirectory: FileManager.default.temporaryDirectory.appendingPathComponent("kite-live-round")))
        let s = ClaudeCodeSession(config: c, customTools: KitteTools.all, runner: runner)
        func form(_ i: Int) -> ImagePayload { i < names.count ? page("Stock form", ["", "Item: \(names[i])", "", "Amount: [ the field has the focus ]", "", "Type the amount and press Return. The next item then shows by itself.", "(The list is closed and cannot be opened again.)"]) : page("Stock form", ["", "All items are saved. Nothing is left to do."]) }
        var typed: [String] = []
        var input = TurnInput(userText: ["בתמונה הזאת יש רשימה עם כמויות. היא תיסגר מיד. תעתיק את כל הכמויות לטופס Stock form שייפתח אחריה, פריט אחרי פריט."], images: [page("List of amounts", zip(names, amounts).map { "\($0): \($1)" })])
        for round in 1...40 {
            let turn = try await s.send(input) { _ in }
            print("COPY round \(round)", String(format: "%.1f s", runner.last.result), "calls", turn.toolCalls.map(\.name).joined(separator: ","), "in \(turn.usage?.inputTokens ?? 0) cached \(turn.usage?.cacheReadTokens ?? 0)")
            for n in turn.toolCalls where n.name == KitteTools.notes { print("NOTES", n.input["text"]?.stringValue ?? "") }
            guard !turn.toolCalls.isEmpty else { break }
            // One amount for each look: the form moves on only then.
            if let t = turn.toolCalls.first(where: { $0.name == "type" })?.input["text"]?.stringValue { typed.append(t.trimmingCharacters(in: .whitespacesAndNewlines)) }
            var results = turn.toolCalls.map { ToolResult(toolUseID: $0.id, toolset: $0.toolset, content: [.text("OK")]) }
            // Several pictures a round, as in a real task with zooms.
            results[results.count - 1].content += (0..<5).map { _ in .image(form(typed.count)) } + [.text("The form now shows the next item. (One item is entered for each look.)")]
            input = TurnInput(toolResults: results)
        }
        runner.inner.stop()
        print("COPY right \(zip(typed, amounts).filter { $0 == $1 }.count) of \(names.count), typed \(typed.count)")
        #expect(typed == amounts)
    }

    struct Times { var message = -1.0, thinking = -1.0, text = -1.0, call = -1.0, stop = -1.0, result = -1.0 }

    /// Passes everything on, and notes when each part of a reply came.
    @MainActor final class Stopwatch: ClaudeCodeRunner {
        let inner: ClaudeCodeProcess
        var last = Times(), total = 0.0, rounds = 0, replies: [String] = []
        init(_ inner: ClaudeCodeProcess) { self.inner = inner }
        func use(model: String, effort: String) { inner.use(model: model, effort: effort) }
        var keepsPictures: Bool { inner.keepsPictures }
        func getReadyToRenew() { inner.getReadyToRenew() }
        func renew() -> Bool { print("RENEW before round", rounds + 1); return inner.renew() }
        func carryOn(from soFar: @escaping () -> String?) { inner.carryOn(from: soFar) }
        func exchange(_ line: String) async throws -> [JSONValue] { try await exchange(line) { _ in } }
        func exchange(_ line: String, onEvent: @escaping (JSONValue) -> Void) async throws -> [JSONValue] {
            let t = Date(); var x = Times(); var written = ""
            func now() -> Double { Date().timeIntervalSince(t) }
            let events = try await inner.exchange(line) { e in
                onEvent(e)
                if e["type"]?.stringValue == "result" { x.result = now() }
                guard let s = e["event"] else { return }
                switch s["type"]?.stringValue {
                case "message_start": if x.message < 0 { x.message = now() }
                case "content_block_start" where s["content_block"]?["type"]?.stringValue == "thinking": if x.thinking < 0 { x.thinking = now() }
                case "content_block_delta":
                    guard let piece = s["delta"]?["text"]?.stringValue else { return }
                    if x.text < 0 { x.text = now() }
                    written += piece
                    if x.call < 0, written.contains("\"tool\""), written.contains("}") { x.call = now() }
                case "message_stop": x.stop = now()
                default: break
                }
            }
            last = x; total += x.result; rounds += 1; replies.append(written)
            return events
        }
    }
}
