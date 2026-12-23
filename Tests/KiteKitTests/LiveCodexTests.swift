import AppKit
import Testing
@testable import KiteKit

/// Talks to the real Codex on this Mac (uses an OpenAI API key, touches no
/// screen), so only on request: KITE_LIVE=1 swift test --filter LiveCodex
@MainActor @Suite(.enabled(if: ProcessInfo.processInfo.environment["KITE_LIVE"] == "1"))
struct LiveCodex {
    private func session(_ tier: RequestTier) -> any EarlyModelSession {
        var config = ProviderConfig.codexDefault
        let choice = tier.choice(base: config)
        config.model = choice.model
        config.effort = choice.effort
        let system = SystemPrompt.build(contextNotes: [], displays: [], activeIndex: 0)
        return SessionFactory.make(config: config, system: system, tools: KiteTools.all) as! any EarlyModelSession
    }

    @Test(arguments: [RequestTier.quick, .standard, .deep]) func seesPressesAndEnds(_ tier: RequestTier) async throws {
        let button = CGRect(x: 1043, y: 742, width: 90, height: 30)
        let (w, h) = tier == .quick ? (1440, 900) : (1920, 1200)
        let session = session(tier)
        let start = Date()
        var first: TimeInterval?
        var turn = try await session.send(TurnInput(userText: ["תלחץ על שמירה"], images: [try drawnWindow(w, h, button: button)])) { _ in first = first ?? Date().timeIntervalSince(start) }
        print("LIVE \(tier) \(turn.model ?? "?") first \(first ?? -1) all \(Date().timeIntervalSince(start)) \(turn.text) \(turn.toolCalls.map { "\($0.name) \($0.input.encodedString())" }) in \(turn.usage?.inputTokens ?? 0)+\(turn.usage?.cacheReadTokens ?? 0)")
        let click = try #require(turn.toolCalls.first { $0.name == "left_click" })
        let at = try #require(click.input["coordinate"]?.pointValue)
        #expect(button.contains(CGPoint(x: at.0, y: at.1)))
        let again = Date()
        turn = try await session.send(TurnInput(toolResults: turn.toolCalls.map { .text($0, "OK. The window closed: the file is saved.") }))
        print("LIVE \(tier) then \(Date().timeIntervalSince(again)) \(turn.text) \(turn.toolCalls.map(\.name))")
        #expect(turn.toolCalls.allSatisfy { ["screenshot", "zoom", "wait"].contains($0.name) })
    }

    @Test func searchesTheWeb() async throws {
        var config = ProviderConfig.codexDefault
        config.model = config.quickModel
        config.effort = "low"
        let start = Date()
        let answer = await TextModel.complete(config: config, system: WebResearch.system, prompt: "מה הגרסה היציבה האחרונה של Swift לפי swift.org?", webTools: true, timeout: 90)
        print("LIVE web \(Date().timeIntervalSince(start)) \(answer?.prefix(300) ?? "nil")")
        #expect(answer?.range(of: #"\d+\.\d+"#, options: .regularExpression) != nil)
    }
}

/// A drawn window with a Save button at a known place.
@MainActor func drawnWindow(_ w: Int, _ h: Int, button: CGRect) throws -> ImagePayload {
    let rep = try #require(NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: w, pixelsHigh: h, bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0))
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
    NSColor(white: 0.93, alpha: 1).setFill()
    CGRect(x: 0, y: 0, width: w, height: h).fill()
    func box(_ r: CGRect, _ color: NSColor, _ text: String) {
        let flipped = CGRect(x: r.minX, y: CGFloat(h) - r.maxY, width: r.width, height: r.height)
        color.setFill()
        NSBezierPath(roundedRect: flipped, xRadius: 6, yRadius: 6).fill()
        (text as NSString).draw(at: CGPoint(x: flipped.minX + 12, y: flipped.minY + 5), withAttributes: [.font: NSFont.systemFont(ofSize: 15)])
    }
    box(CGRect(x: 300, y: 120, width: 900, height: 700), .white, "")
    box(button, .systemBlue, "שמירה")
    box(button.offsetBy(dx: -140, dy: 0), .lightGray, "ביטול")
    NSGraphicsContext.current = nil
    let data = try #require(rep.representation(using: .png, properties: [:]))
    return ImagePayload(base64: data.base64EncodedString(), mediaType: "image/png", width: w, height: h)
}
