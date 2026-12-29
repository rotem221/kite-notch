import AppKit
import Foundation
import Testing
@testable import KitteKit

/// Corrections of a drawing with the real brain (KITTE_MEND=<folder>): how
/// much of it stands after each, and how long it took. Made-up wishes, a
/// blank screen; what it drew is kept for `--draw-demo`.
@MainActor @Suite(.enabled(if: ProcessInfo.processInfo.environment["KITTE_MEND"] != nil))
struct LiveMend {
    static let sets: [(String, [String])] = [
        ("cat", ["תצייר לי חתול יושב", "האוזניים קטנות מדי, תגדיל אותן", "תוסיף לו כובע אדום", "הזנב לא נראה טוב, תתקן אותו"]),
        ("house", ["תצייר לי בית כפרי עם עץ ושמש", "תעביר את השמש לצד השני", "תוריד את העץ", "הדלת צריכה להיות כחולה"]),
        ("diagram", ["תשרטט לי תרשים של הזמנה באתר: לקוח, אתר, תשלום, משלוח", "במקום תשלום תכתוב סליקה", "תוסיף חשבונית אחרי המשלוח"]),
    ]

    @Test(arguments: 0..<3) func keepsTheRest(_ n: Int) async throws {
        let env = ProcessInfo.processInfo.environment
        let (name, wishes) = Self.sets[n]
        if let only = env["KITTE_MEND_ONLY"], only != name { return }
        var c = env["KITTE_MEND_CODEX"] == "1" ? ProviderConfig.codexDefault : ProviderConfig(kind: .claudeCode)
        let choice = RequestTier.classify(wishes[0]).choice(base: c)
        c.model = choice.model; c.effort = choice.effort
        let sheet = BlankScreen()
        let session = SessionFactory.make(config: c, system: SystemPrompt.build(contextNotes: [], displays: [BlankScreen.display], activeIndex: 0), tools: KitteTools.all,
                                          workingDirectory: FileManager.default.temporaryDirectory.appendingPathComponent("kitte-live-mend-\(name)"))
        let loop = AgentLoop(session: session, screen: sheet, input: FakeInput(), delegate: sheet, policy: SafetyPolicy())
        var before: Drawing?
        for (i, wish) in wishes.enumerated() {
            let began = Date(), shown = sheet.shown
            let end = Task { try await Task.sleep(nanoseconds: 120_000_000_000); loop.stop() }
            let outcome = await loop.run(wish)
            end.cancel()
            let now = sheet.last?.picture
            let kept = before.map { b in b.elements.filter { e in now?.elements.contains { $0.path == e.path && $0.fill == e.fill && $0.stroke == e.stroke && $0.words == e.words } == true }.count } ?? 0
            print(String(format: "MEND %@ %d %5.1f s  stood %d of %d, now %d, shown %d times, parts %@ | %@ | %@", name, i, Date().timeIntervalSince(began), kept, before?.elements.count ?? 0,
                         now?.elements.count ?? 0, sheet.shown - shown, sheet.partsText, wish, "\(outcome)"))
            if let now { sheet.picture(now).map { try? $0.write(to: URL(fileURLWithPath: env["KITTE_MEND"]!).appendingPathComponent("\(name)-\(i).png")) } }
            if i > 0, env["KITTE_MEND_OLD"] == nil { #expect(kept * 2 > (before?.elements.count ?? 0), "\(wish)") }
            before = now
        }
    }
}

/// The same on a drawing board in an app, with the mouse (KITTE_MEND=…).
@MainActor @Suite(.enabled(if: ProcessInfo.processInfo.environment["KITTE_MEND"] != nil))
struct LiveMendBoard {
    @Test func keepsTheRest() async throws {
        if let only = ProcessInfo.processInfo.environment["KITTE_MEND_ONLY"], only != "board" { return }
        var c = ProviderConfig(kind: .claudeCode)
        let choice = RequestTier.standard.choice(base: c)
        c.model = choice.model; c.effort = choice.effort
        let board = PretendBoard()
        let session = SessionFactory.make(config: c, system: SystemPrompt.build(contextNotes: [], displays: [PretendBoard.display], activeIndex: 0), tools: KitteTools.all,
                                          workingDirectory: FileManager.default.temporaryDirectory.appendingPathComponent("kitte-live-mend-board"))
        let loop = AgentLoop(session: session, screen: board, input: board, delegate: board, policy: SafetyPolicy())
        loop.elements = board
        for (i, wish) in ["תשרטט כאן על הלוח תרשים של הזמנה: לקוח, אתר, משלוח, עם חצים ביניהם", "במקום משלוח צריך להיות איסוף", "תזיז את המלבן של האתר קצת למטה"].enumerated() {
            let before = board.shapes, began = Date(), acts = board.acts
            let end = Task { try await Task.sleep(nanoseconds: 90_000_000_000); loop.stop() }
            let outcome = await loop.run(wish)
            end.cancel()
            let stood = before.filter { b in board.shapes.contains { $0.at == b.at } }.count
            print(String(format: "MEND board %d %5.1f s  %d steps, stood %d of %d, now %d | %@ | %@", i, Date().timeIntervalSince(began), board.acts - acts, stood, before.count, board.shapes.count, wish, "\(outcome)"))
            if i > 0, ProcessInfo.processInfo.environment["KITTE_MEND_OLD"] == nil { #expect(stood * 2 > before.count) }
        }
    }
}

@MainActor final class BlankScreen: ScreenProvider, AgentDelegate {
    static let display = DisplayInfo(id: 1, name: "Main", frame: CGRect(x: 0, y: 0, width: 1440, height: 900), scaleFactor: 2, isMain: true)
    var last: ScreenCard?, shown = 0
    /// The last card of words only.
    var words: ScreenCard?
    var partsText: String { last?.picture.map { "\($0.box)" } ?? "-" }

    func displays() async throws -> [DisplayInfo] { [Self.display] }
    func capture(display: DisplayInfo, limits: ImageLimits, marks: [Annotation]) async throws -> ImagePayload {
        let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: 1440, pixelsHigh: 900, bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
        return ImagePayload(base64: rep.representation(using: .png, properties: [:])!.base64EncodedString(), mediaType: "image/png", width: 1440, height: 900)
    }
    func captureRegion(_ rect: CGRect, display: DisplayInfo, limits: ImageLimits) async throws -> ImagePayload { try await capture(display: display, limits: limits, marks: []) }

    func showCard(_ card: ScreenCard) { if card.picture == nil { words = card }; if card.picture?.complete == true { last = card; shown += 1 } }
    func drawnCard(id: String?) -> ScreenCard? { id == nil || last?.id == id ? last : nil }
    func look(at drawing: ScreenCard) -> ImagePayload? {
        drawing.picture.flatMap(picture).map { ImagePayload(base64: $0.base64EncodedString(), mediaType: "image/png", width: 600, height: 600) }
    }
    func screenCards() -> [ScreenCardInfo] { last.map { [ScreenCardInfo(id: $0.id, text: $0.text, frame: CGRect(origin: CGPoint(x: 490, y: 220), size: $0.pictureSize))] } ?? [] }

    /// Plainly painted (gradients in their first colour): enough to look at.
    func picture(_ d: Drawing) -> Data? {
        guard let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: 600, pixelsHigh: 600, bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0),
              let g = NSGraphicsContext(bitmapImageRep: rep) else { return nil }
        NSGraphicsContext.saveGraphicsState(); NSGraphicsContext.current = NSGraphicsContext(cgContext: g.cgContext, flipped: true)
        let c = g.cgContext, k = min(600 / d.box.width, 600 / d.box.height)
        c.setFillColor(.white); c.fill(CGRect(x: 0, y: 0, width: 600, height: 600))
        c.translateBy(x: 0, y: 600); c.scaleBy(x: k, y: -k); c.translateBy(x: -d.box.minX, y: -d.box.minY)
        func color(_ p: Drawing.Paint) -> NSColor {
            let ink = switch p { case .ink(let i): i; case .linear(let s, _, _), .radial(let s, _, _): s[0].ink }
            let v = UInt32((ink.hex ?? "#000000").dropFirst(), radix: 16) ?? 0
            return NSColor(srgbRed: Double(v >> 16) / 255, green: Double(v >> 8 & 255) / 255, blue: Double(v & 255) / 255, alpha: ink.alpha)
        }
        for e in d.elements {
            c.saveGState(); c.setAlpha(e.opacity)
            if let w = e.words {
                let t = NSAttributedString(string: w.text, attributes: [.font: NSFont.systemFont(ofSize: w.size, weight: w.bold ? .bold : .medium), .foregroundColor: e.fill.map(color) ?? .black]), z = t.size()
                t.draw(at: NSPoint(x: w.anchor == .start ? w.at.x : w.anchor == .middle ? w.at.x - z.width / 2 : w.at.x - z.width, y: w.at.y - w.size * 0.95))
            } else {
                let p = CGMutablePath()
                for s in e.path { switch s { case .move(let a): p.move(to: a); case .line(let a): p.addLine(to: a); case .curve(let a, let b, let q): p.addCurve(to: q, control1: a, control2: b); case .close: p.closeSubpath() } }
                if let f = e.fill { c.addPath(p); c.setFillColor(color(f).cgColor); c.fillPath(using: e.evenOdd ? .evenOdd : .winding) }
                if let s = e.stroke { c.addPath(p); c.setStrokeColor(color(s).cgColor); c.setLineWidth(e.width); c.setLineDash(phase: 0, lengths: e.dash.map { CGFloat($0) }); c.strokePath() }
            }
            c.restoreGState()
        }
        NSGraphicsContext.restoreGraphicsState()
        return rep.representation(using: .png, properties: [:])
    }

    func agentEvent(_ event: AgentEvent) {}
    func confirm(_ request: ConfirmationRequest) async -> ConfirmationDecision { .approve }
    func ask(_ question: String) async -> String? { nil }
    func showAnnotations(_ annotations: [Annotation], clearPrevious: Bool, seconds: Double) {}
    func willPerform(_ action: ComputerAction, at global: CGPoint?, display: DisplayInfo) async {}
    func riskContext() -> RiskContext { RiskContext(frontmostBundleID: "com.apple.finder", frontmostAppName: "Finder") }
    func userMarks() -> [Annotation] { [] }
}
