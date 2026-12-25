import AppKit
import Testing
@testable import KitteKit

/// Asks the real brain for drawings and keeps what it wrote, and when, in
/// $KITTE_DRAWINGS (uses the plan, touches no screen), only on request.
/// `--draw-demo` of the test build then shows them as the user would see them.
@MainActor @Suite(.enabled(if: ProcessInfo.processInfo.environment["KITTE_DRAWINGS"] != nil))
struct LiveDrawing {
    private static let wishes = ["cat": "תצייר לי חתול יושב", "house": "תצייר לי בית כפרי עם עץ ושמש", "diagram": "תצייר לי תרשים שמסביר איך מים מתאדים ויורדים כגשם"]

    @Test(arguments: ["cat", "house", "diagram"]) func draws(_ name: String) async throws {
        let env = ProcessInfo.processInfo.environment
        let folder = URL(fileURLWithPath: env["KITTE_DRAWINGS"]!)
        let old = env["KITTE_DRAWINGS_OLD"] == "1", codex = env["KITTE_DRAWINGS_CODEX"] == "1"
        var config = codex ? ProviderConfig.codexDefault : .claudeCodeDefault
        let choice = RequestTier.classify(Self.wishes[name]!).choice(base: config)
        config.model = env["KITTE_DRAWINGS_MODEL"] ?? choice.model
        config.effort = env["KITTE_DRAWINGS_EFFORT"] ?? choice.effort
        let (w, h) = (1440, 900)
        let rep = try #require(NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: w, pixelsHigh: h, bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0))
        let data = try #require(rep.representation(using: .png, properties: [:]))
        let screen = ImagePayload(base64: data.base64EncodedString(), mediaType: "image/png", width: w, height: h)
        let tools = old ? KitteTools.all.filter { $0.name != KitteTools.draw } : KitteTools.all
        let session = SessionFactory.make(config: config, system: SystemPrompt.build(contextNotes: [], displays: [], activeIndex: 0), tools: tools) as! any EarlyModelSession
        let start = Date()
        var steps: [JSONValue] = []
        var turn = try await session.send(TurnInput(userText: [Self.wishes[name]!], images: [screen])) { part in
            if case .drawing(let c) = part { steps.append(["at": .number(Date().timeIntervalSince(start)), "svg": c.input["svg"] ?? ""]) }
        }
        if turn.toolCalls.first?.name == "screenshot" { turn = try await session.send(TurnInput(toolResults: turn.toolCalls.map { ToolResult(toolUseID: $0.id, toolset: $0.toolset, content: [.image(screen)]) })) }
        let end = Date().timeIntervalSince(start)
        for c in turn.toolCalls where c.name == KitteTools.draw { steps.append(["at": .number(end), "svg": c.input["svg"] ?? "", "done": true]) }
        let out: JSONValue = ["model": .string(config.model + " " + config.effort), "steps": .array(steps), "calls": .array(turn.toolCalls.map { ["name": .string($0.name), "input": $0.input] })]
        try out.encoded().write(to: folder.appendingPathComponent(name + ".json"))
        print("LIVE \(name) \(config.model) \(config.effort) first stroke \(steps.dropFirst().first?["at"]?.doubleValue ?? -1) all \(end) \(turn.text) \(turn.toolCalls.map(\.name))")
        #expect(!turn.toolCalls.isEmpty)
    }
}
