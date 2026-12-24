import AppKit
import Foundation
import Testing
@testable import KiteKit

/// Where the time of one round of a long task goes, with the real brain on
/// drawn, made-up screens (KITE_ROUNDS=1). Nothing on the real screen is read
/// or clicked. KITE_ARMS: "model/effort/edge", comma separated.
@MainActor @Suite(.enabled(if: ProcessInfo.processInfo.environment["KITE_ROUNDS"] == "1"), .serialized)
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
        guard env["KITE_TASK"] == nil else { return }
        let arms = (env["KITE_ARMS"] ?? "claude-opus-5-6/medium/1920,claude-opus-5-6/low/1920,claude-opus-5-6/low/1440,claude-sonnet-5-6/low/1920").split(separator: ",").map { $0.split(separator: "/").map(String.init) }
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("kite-live-round")
        let exe = try #require(ClaudeCodeProcess.findExecutable())
        for pass in 1...(Int(env["KITE_PASSES"] ?? "2") ?? 2) {
            for arm in pass % 2 == 1 ? arms : arms.reversed() {
                let edge = Int(arm[2])!
                let shot = Self.screen(edge: edge, done: 0)
                let display = DisplayInfo(id: 1, name: "Main", frame: CGRect(x: 0, y: 0, width: 1440, height: 935), scaleFactor: 2, isMain: true)
                let system = SystemPrompt.build(contextNotes: [], displays: [display], activeIndex: 0) + ClaudeCodeSession.protocolPrompt(customTools: KiteTools.all)
                var c = ProviderConfig(kind: .claudeCode); c.model = arm[0]; c.effort = arm[1]
                let p = ClaudeCodeProcess(executable: exe, arguments: ClaudeCodeProcess.arguments(config: c, system: system), workingDirectory: dir)
                let runner = Stopwatch(p)
                let s = ClaudeCodeSession(config: c, customTools: KiteTools.all, runner: runner)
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
    /// KITE_TASK: amounts or pictures. KITE_NAMED: 1 or 0.
    @Test func wholeTask() async throws {
        let env = ProcessInfo.processInfo.environment
        guard let task = env["KITE_TASK"] else { return }
        let named = env["KITE_NAMED"] != "0"
        SystemPrompt.namedSteps = named
        let tools = named ? KiteTools.all : KiteTools.all.filter { ![KiteTools.press, KiteTools.expect].contains($0.name) }
        let ask = task == "amounts" ? "תעבור על כל השורות ברשימה ותשנה בכל אחת את הכמות ל-12 ותשמור" : "תעבור על כל השקופיות ובכל אחת תמרכז את התמונה לגובה דרך התפריט Arrange"
        let system = SystemPrompt.build(contextNotes: [], displays: [PretendApp.display], activeIndex: 0) + ClaudeCodeSession.protocolPrompt(customTools: tools)
        var c = ProviderConfig(kind: .claudeCode); c.model = env["KITE_MODELS"] ?? "claude-opus-5-6"; c.effort = env["KITE_EFFORT"] ?? "medium"
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("kite-live-round")
        let runner = Stopwatch(ClaudeCodeProcess(executable: try #require(ClaudeCodeProcess.findExecutable()), arguments: ClaudeCodeProcess.arguments(config: c, system: system), workingDirectory: dir))
        let app = PretendApp(task == "amounts" ? .amounts : .pictures)
        var brain: ModelSession = ClaudeCodeSession(config: c, customTools: tools, runner: runner)
        if env["KITE_LIVE_KIND"] == "codex" {
            c = ProviderConfig.codexDefault
            brain = SessionFactory.make(config: c, system: SystemPrompt.build(contextNotes: [], displays: [PretendApp.display], activeIndex: 0), tools: tools, workingDirectory: dir.appendingPathComponent("codex"))
        }
        let loop = AgentLoop(session: brain, screen: app, input: app, delegate: app, policy: SafetyPolicy(), options: AgentOptions())
        loop.elements = app
        let t = Date()
        let end = await loop.run(ask)
        print("TASK \(task) \(named ? "named " : "before") \(c.model) \(c.effort)", String(format: "all %.1fs brain %.1fs rounds %d looks %d clicks %d", Date().timeIntervalSince(t), runner.total, runner.rounds, app.captures, app.clicks), "done \(app.done) errors \(app.errors) | \(end)".prefix(160))
        if env["KITE_SHOW"] == "1" { for l in runner.replies { print("  >", l.replacingOccurrences(of: "\n", with: " ").prefix(1500)) } }
        #expect(app.done)
        runner.inner.stop()
    }

    struct Times { var message = -1.0, thinking = -1.0, text = -1.0, call = -1.0, stop = -1.0, result = -1.0 }

    /// Passes everything on, and notes when each part of a reply came.
    @MainActor final class Stopwatch: ClaudeCodeRunner {
        let inner: ClaudeCodeProcess
        var last = Times(), total = 0.0, rounds = 0, replies: [String] = []
        init(_ inner: ClaudeCodeProcess) { self.inner = inner }
        func use(model: String, effort: String) { inner.use(model: model, effort: effort) }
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
