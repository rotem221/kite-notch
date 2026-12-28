import AppKit
import Foundation
@testable import KitteKit

/// A made-up drawing site that works like the common ones (tools with letter
/// keys, drag to draw, Return to write inside a box) at the pace of Kitte's
/// real hands, so that drawing along with a talk can be timed off the screen.
@MainActor final class PretendBoard: ScreenProvider, InputDriver, ElementProvider, AgentDelegate {
    struct Shape { var kind: String; var a: CGPoint; var b: CGPoint; var text = ""; var at = Date()
        var rect: CGRect { CGRect(x: min(a.x, b.x), y: min(a.y, b.y), width: abs(a.x - b.x), height: abs(a.y - b.y)) } }
    static let display = DisplayInfo(id: 1, name: "Main", frame: CGRect(x: 0, y: 0, width: 1800, height: 1130), scaleFactor: 2, isMain: true)
    static let tools: [(name: String, key: String)] = [("Hand", "h"), ("Selection", "v"), ("Rectangle", "r"), ("Diamond", "d"), ("Ellipse", "o"), ("Arrow", "a"), ("Line", "l"), ("Draw", "p"), ("Text", "t"), ("Eraser", "e")]
    var shapes: [Shape] = []
    var tool = "Selection", selected: Int?, editing: Int?
    var acts = 0, busy = 0.0, asked: [String] = [], said: [String] = [], captures = 0
    var began = Date(), name = ""
    /// The user went to a chat with an AI, over the board.
    var away = false
    var slow = false
    /// Letter keys do nothing (a page that does not know them, or gets them in another language).
    var deaf = false, missed = 0
    /// (seconds from the beginning, what came on the board)
    var log: [(Double, String)] = []
    func note(_ s: String) { let t = Date().timeIntervalSince(began); log.append((t, s)); print(String(format: "%@ %6.1f      %@", name, t, s)) }

    private func tab(_ i: Int) -> CGRect { CGRect(x: 640 + Double(i) * 46, y: 140, width: 40, height: 40) }

    func perform(_ op: InputOperation) async throws {
        let t = Date()
        acts += 1
        if away { note("INTO THE OTHER APP: \(op)"); return }
        // The cursor's way and the press; keys have no way to go.
        // (As Kitte's own log showed them; `slow`: before the pauses were shortened.)
        let keys = switch op { case .key, .typeText, .paste: true; default: false }
        try? await Task.sleep(nanoseconds: UInt64((keys ? slow ? 0.36 : 0.08 : slow ? 0.45 : 0.29) * 1e9))
        switch op {
        case .move(let p): cursor = p
        case .click(_, let n, let p, _):
            cursor = p
            finishText()
            if let i = Self.tools.indices.first(where: { tab($0).contains(p) }) { tool = Self.tools[i].name; break }
            if tool == "Text" { shapes.append(Shape(kind: "Text", a: p, b: p)); editing = shapes.count - 1; tool = "Selection"; break }
            selected = shapes.lastIndex { $0.kind == "Text" ? textRect($0).contains(p) : $0.rect.insetBy(dx: -6, dy: -6).contains(p) }
            if n >= 2 {
                if let s = selected { editing = s } else { shapes.append(Shape(kind: "Text", a: p, b: p)); editing = shapes.count - 1 }
            }
        case .drag(let a, let b, _):
            try? await Task.sleep(nanoseconds: slow ? 300_000_000 : 180_000_000)
            cursor = b
            finishText()
            switch tool {
            case "Rectangle", "Diamond", "Ellipse", "Arrow", "Line", "Draw":
                shapes.append(Shape(kind: tool, a: a, b: b)); selected = shapes.count - 1
                note("+ \(tool)")
                tool = "Selection"
            case "Selection":
                if let i = shapes.lastIndex(where: { $0.rect.insetBy(dx: -4, dy: -4).contains(a) }) {
                    let d = CGPoint(x: b.x - a.x, y: b.y - a.y)
                    shapes[i].a = CGPoint(x: shapes[i].a.x + d.x, y: shapes[i].a.y + d.y); shapes[i].b = CGPoint(x: shapes[i].b.x + d.x, y: shapes[i].b.y + d.y)
                }
            default: break
            }
        case .typeText(let t), .paste(let t):
            try? await Task.sleep(nanoseconds: UInt64(Double(t.count) * (slow ? 0.045e9 : 0.022e9)))
            if let e = editing { if allSelected { shapes[e].text = "" }; allSelected = false; shapes[e].text += t } else if t.count == 1 { key(t) }
        case .key(let combo, _):
            let k = combo.canonicalName?.lowercased() ?? ""
            if combo.modifiers == .command { if k == "a" { allSelected = editing != nil }; if k == "z", !shapes.isEmpty { shapes.removeLast() }; break }
            key(k)
        default: break
        }
        busy += Date().timeIntervalSince(t)
    }
    private var allSelected = false
    private func key(_ k: String) {
        if k == "escape" || k == "esc" { finishText(); selected = nil; tool = "Selection"; return }
        if k == "return" || k == "enter" { if editing != nil { shapes[editing!].text += "\n" } else if let s = selected { editing = s }; return }
        if ["delete", "backspace"].contains(k) { if let s = selected, editing == nil { shapes.remove(at: s); selected = nil }; return }
        guard editing == nil else { return }
        if let n = Int(k), let name = [1: "Selection", 2: "Rectangle", 3: "Diamond", 4: "Ellipse", 5: "Arrow", 6: "Line", 7: "Draw", 8: "Text"][n] { tool = name }
        else if let t = Self.tools.first(where: { $0.key == k }) { if deaf { missed += 1 } else { tool = t.name } }
    }
    private func finishText() {
        guard let e = editing else { return }
        editing = nil; allSelected = false
        if shapes[e].text.isEmpty { if shapes[e].kind == "Text" { shapes.remove(at: e); selected = nil } } else { note("+ text: \(shapes[e].text.replacingOccurrences(of: "\n", with: " "))") }
    }
    private func textRect(_ s: Shape) -> CGRect { CGRect(x: s.a.x - 10, y: s.a.y - 18, width: Double(s.text.count) * 13 + 20, height: 36) }

    func displays() async throws -> [DisplayInfo] { [Self.display] }
    func capture(display: DisplayInfo, limits: ImageLimits, marks: [Annotation]) async throws -> ImagePayload { captures += 1; return draw() }
    func captureRegion(_ r: CGRect, display: DisplayInfo, limits: ImageLimits) async throws -> ImagePayload { draw() }
    func waitForScreen(since start: Date, minimum: Double) async -> Bool? { try? await Task.sleep(nanoseconds: UInt64(max(0.12, minimum) * 1e9)); return true }
    func waitUntilQuiet(maximum: Double) async -> Bool { try? await Task.sleep(nanoseconds: UInt64(min(maximum, 0.5) * 1e9)); return true }
    func snapshot() async -> UISnapshot? {
        UISnapshot(app: "Google Chrome", window: "Drawing board", elements: Self.tools.enumerated().map { i, t in UIElement(role: "radio button", label: "\(t.name) — \(t.key.uppercased())", frame: tab(i), value: tool == t.name ? "1" : "0", focused: false) })
    }

    func image(chat: Bool = false) -> NSBitmapImageRep {
        let w = 1800, h = 1130
        let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: w, pixelsHigh: h, bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
        NSGraphicsContext.saveGraphicsState(); NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
        func f(_ r: CGRect) -> NSRect { NSRect(x: r.minX, y: Double(h) - r.maxY, width: r.width, height: r.height) }
        func p(_ q: CGPoint) -> NSPoint { NSPoint(x: q.x, y: Double(h) - q.y) }
        NSColor.white.setFill(); NSRect(x: 0, y: 0, width: w, height: h).fill()
        NSColor(white: 0.2, alpha: 1).setFill(); f(CGRect(x: 0, y: 0, width: 1800, height: 110)).fill()
        for (i, t) in Self.tools.enumerated() {
            (tool == t.name ? NSColor.systemPurple.withAlphaComponent(0.3) : NSColor(white: 0.94, alpha: 1)).setFill(); f(tab(i)).fill()
            (t.key.uppercased() as NSString).draw(at: p(CGPoint(x: tab(i).minX + 12, y: tab(i).maxY - 8)), withAttributes: [.font: NSFont.systemFont(ofSize: 16)])
        }
        if chat { NSColor(white: 0.97, alpha: 1).setFill(); NSRect(x: 0, y: 0, width: w, height: h).fill(); ("Claude — how can I help you today?" as NSString).draw(at: NSPoint(x: 700, y: 600), withAttributes: [.font: NSFont.systemFont(ofSize: 30)]) }
        for s in chat ? [] : shapes {
            NSColor.black.setStroke()
            let path = NSBezierPath(); path.lineWidth = 3
            switch s.kind {
            case "Rectangle": path.appendRoundedRect(f(s.rect), xRadius: 14, yRadius: 14)
            case "Ellipse": path.appendOval(in: f(s.rect))
            case "Diamond": let r = f(s.rect); path.move(to: NSPoint(x: r.midX, y: r.minY)); for q in [NSPoint(x: r.maxX, y: r.midY), NSPoint(x: r.midX, y: r.maxY), NSPoint(x: r.minX, y: r.midY)] { path.line(to: q) }; path.close()
            case "Arrow", "Line", "Draw":
                path.move(to: p(s.a)); path.line(to: p(s.b))
                if s.kind == "Arrow" {
                    let g = atan2(s.b.y - s.a.y, s.b.x - s.a.x)
                    for d in [2.6, -2.6] { path.move(to: p(s.b)); path.line(to: p(CGPoint(x: s.b.x + cos(g + d) * 22, y: s.b.y + sin(g + d) * 22))) }
                }
            default: break
            }
            path.stroke()
            guard !s.text.isEmpty else { continue }
            let style = NSMutableParagraphStyle(); style.alignment = .center
            let a: [NSAttributedString.Key: Any] = [.font: NSFont.systemFont(ofSize: 24), .paragraphStyle: style]
            if s.kind == "Text" { (s.text as NSString).draw(at: p(CGPoint(x: s.a.x, y: s.a.y + 16)), withAttributes: a) } else {
                let r = f(s.rect).insetBy(dx: 8, dy: 4), z = (s.text as NSString).boundingRect(with: r.size, options: .usesLineFragmentOrigin, attributes: a)
                (s.text as NSString).draw(with: NSRect(x: r.minX, y: r.midY - z.height / 2, width: r.width, height: z.height), options: .usesLineFragmentOrigin, attributes: a)
            }
        }
        NSGraphicsContext.restoreGraphicsState()
        return rep
    }
    private func draw() -> ImagePayload { ImagePayload(base64: image(chat: away).representation(using: .jpeg, properties: [.compressionFactor: 0.7])!.base64EncodedString(), mediaType: "image/jpeg", width: 1800, height: 1130) }

    var cursor = CGPoint(x: 900, y: 800)
    func cursorLocation() -> CGPoint { cursor }
    func releaseAll() {}
    func openURL(_ url: URL, app: String?) async -> String? { try? await Task.sleep(nanoseconds: 1_000_000_000); return nil }
    func openApp(named name: String) async -> String? { if away { note("PULLED THE USER OUT to \(name)"); away = false }; return nil }

    func agentEvent(_ e: AgentEvent) {
        switch e {
        case .assistantText(let t): said.append(t); note("KITTE SAYS: \(t)")
        case .following(let on): note(on ? "following" : "no longer following")
        default: break
        }
    }
    func confirm(_ r: ConfirmationRequest) async -> ConfirmationDecision { asked.append(r.title); return .approve }
    func ask(_ q: String) async -> String? { asked.append(q); note("ASKED: \(q)"); return nil }
    func showCard(_ card: ScreenCard) { note("CARD: \(card.text.prefix(60))") }
    func showAnnotations(_ a: [Annotation], clearPrevious: Bool, seconds: Double) {}
    func willPerform(_ a: ComputerAction, at g: CGPoint?, display: DisplayInfo) async {}
    func riskContext() -> RiskContext { away ? RiskContext(frontmostBundleID: "com.anthropic.claudefordesktop", frontmostAppName: "Claude") : RiskContext(frontmostBundleID: "com.google.Chrome", frontmostAppName: "Google Chrome") }
    func userMarks() -> [Annotation] { [] }
    func windowOwners() -> [WindowOwner] { [away ? WindowOwner(frame: Self.display.frame, bundleID: "com.anthropic.claudefordesktop", name: "Claude") : WindowOwner(frame: Self.display.frame, bundleID: "com.google.Chrome", name: "Google Chrome")] }
}
