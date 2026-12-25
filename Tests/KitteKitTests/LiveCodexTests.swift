import AppKit
import Testing
@testable import KitteKit

/// Talks to the real Codex on this Mac (uses an OpenAI API key, touches no
/// screen), so only on request: KITTE_LIVE=1 swift test --filter LiveCodex
@MainActor @Suite(.enabled(if: ProcessInfo.processInfo.environment["KITTE_LIVE"] == "1"))
struct LiveCodex {
    private func session(_ tier: RequestTier) -> any EarlyModelSession {
        var config = ProviderConfig.codexDefault
        let choice = tier.choice(base: config)
        config.model = choice.model
        config.effort = choice.effort
        let system = SystemPrompt.build(contextNotes: [], displays: [], activeIndex: 0)
        return SessionFactory.make(config: config, system: system, tools: KitteTools.all) as! any EarlyModelSession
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

    /// A request that comes in parts while the user talks: it starts on the
    /// first words, takes the rest, and writes nothing before its actions.
    /// `old`: as it was when the brain wrote a note before each step.
    @Test(arguments: [true, false]) func aRequestInParts(_ old: Bool) async throws {
        SystemPrompt.stepNotes = old; SystemPrompt.sparseWaits = !old
        let session = session(.standard)
        SystemPrompt.stepNotes = false; SystemPrompt.sparseWaits = true
        var times: [Double] = [], words = 0, did: [String] = []
        func say(_ input: TurnInput) async throws -> ModelTurn {
            let t = Date()
            let turn = try await session.send(input)
            times.append(Date().timeIntervalSince(t))
            if !turn.toolCalls.isEmpty { words += turn.text.joined(separator: " ").split(separator: " ").count }
            did += turn.toolCalls.map { "\($0.name) \($0.input.encodedString())" }
            return turn
        }
        let window = try drawnWindow(1920, 1200, button: CGRect(x: 1043, y: 742, width: 90, height: 30))
        var turn = try await say(TurnInput(userText: [SpeechIntent.earlyTask("תפתח לי את המחשבון")], images: [window]))
        #expect(did.joined().lowercased().contains("calculator") || did.joined().contains("מחשבון"))
        turn = try await say(TurnInput(toolResults: turn.toolCalls.map { .text($0, "OK. Calculator is open and in front.") },
                                       userText: [SpeechIntent.stillSpeaking("תפתח לי את המחשבון ותחשב כמה זה 12")]))
        turn = try await say(TurnInput(toolResults: turn.toolCalls.map { .text($0, "OK") },
                                       userText: [SpeechIntent.finished("תפתח לי את המחשבון ותחשב כמה זה 12 ועוד 30")]))
        print("CODEX \(old ? "before" : "now") rounds \(times.map { String(format: "%.1f", $0) }) words before actions \(words) | \(did.joined(separator: "; ").prefix(420)) | \(turn.text)")
        // Typed at once or key by key: 12+30 in the end.
        let typed = did.filter { $0.hasPrefix("key") || $0.hasPrefix("type") }.joined().filter(\.isNumber)
        #expect(typed.contains("1230") || turn.text.joined().contains("42"))
        if !old { #expect(words == 0) }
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
