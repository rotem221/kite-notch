import AppKit
import Foundation
@testable import KitteKit

/// A small made-up app that answers clicks and keys, so that a whole task can
/// run with the real brain without touching the real screen.
@MainActor final class PretendApp: ScreenProvider, InputDriver, ElementProvider, AgentDelegate {
    enum Kind { case amounts, pictures }
    let kind: Kind
    static let names = ["tomato", "cucumber", "carrot", "pepper", "onion", "potato"]
    var saved: [String?] = Array(repeating: nil, count: 6)
    var editing: Int?, field = "0", focused = false, selected = false, warning = false, warned = false
    var slide = 0, picked = false, menu = 0, centred: Set<Int> = []
    /// The row that shows a warning first (what the brain cannot foresee).
    var surprise: Int? = 3
    var captures = 0, clicks = 0, errors: [String] = []
    init(_ kind: Kind) { self.kind = kind }

    static let display = DisplayInfo(id: 1, name: "Main", frame: CGRect(x: 0, y: 0, width: 1440, height: 935), scaleFactor: 2, isMain: true)
    var done: Bool { kind == .amounts ? saved.allSatisfy { $0 == "12" } : centred.count == 6 }

    private func e(_ role: String, _ label: String, _ x: Double, _ y: Double, _ w: Double = 90, value: String? = nil, focused: Bool = false) -> UIElement {
        UIElement(role: role, label: label, frame: CGRect(x: x, y: y, width: w, height: 28), value: value, focused: focused)
    }
    /// Later ones lie over earlier ones.
    var all: [UIElement] {
        var out: [UIElement] = []
        switch kind {
        case .amounts:
            out.append(e("text", "Garden plan", 60, 40, 200))
            for (i, n) in Self.names.enumerated() {
                let y = 110 + Double(i) * 70
                out += [e("text", n, 80, y, 160), e("text", saved[i].map { "Amount \($0), saved" } ?? "Amount 0", 300, y, 200), e("button", "Edit", 620, y)]
            }
            if let i = editing {
                let x = 860.0, y = 140 + Double(i) * 45
                out += [e("text", "Amount of \(Self.names[i])", x, y, 260), e("text field", "New amount", x, y + 50, 200, value: field, focused: focused), e("button", "Cancel", x, y + 110), e("button", "Save", x + 120, y + 110)]
                if warning { out += [e("text", "This row is locked. Unlock it to save.", x, y + 180, 320), e("button", "Unlock and save", x, y + 230, 160)] }
            }
        case .pictures:
            for i in 0..<6 { out.append(e("row", "Slide \(i + 1)", 60, 110 + Double(i) * 70, 160)) }
            out += [e("text", "Slide \(slide + 1) of 6", 420, 60, 200), e("image", "Picture of \(Self.names[slide])", 520, centred.contains(slide) ? 430 : 700, 200), e("menu button", "Arrange", 760, 20)]
            if centred.contains(slide) { out.append(e("text", "Picture is centred", 900, 60, 200)) }
            if menu >= 1 { out += [e("menu item", "Order", 760, 60, 180), e("menu item", "Centre on page", 760, 92, 180), e("menu item", "Rotate", 760, 124, 180)] }
            if menu >= 2 { out += [e("menu item", "Horizontally", 950, 92, 150), e("menu item", "Vertically", 950, 124, 150)] }
        }
        return out
    }

    func click(_ p: CGPoint, count: Int) {
        clicks += 1
        guard let hit = all.last(where: { $0.frame.contains(p) }) else { menu = 0; focused = false; return }
        switch (kind, hit.label) {
        case (.amounts, "Edit") where editing == nil: editing = Int((p.y - 105) / 70); field = "0"; focused = false; selected = false; warning = false
        case (.amounts, "New amount"): focused = true; selected = count >= 2
        case (.amounts, "Cancel"): editing = nil
        case (.amounts, "Save"):
            if editing == surprise, !warned { warning = true; warned = true } else if !warning { saved[editing!] = field; editing = nil }
        case (.amounts, "Unlock and save"): saved[editing!] = field; editing = nil; warning = false
        case (.pictures, let l) where l.hasPrefix("Slide ") && hit.role == "row": slide = Int(l.dropFirst(6))! - 1; picked = false; menu = 0
        case (.pictures, let l) where l.hasPrefix("Picture of"): picked = true; menu = 0
        case (.pictures, "Arrange"): menu = menu > 0 ? 0 : 1
        case (.pictures, "Centre on page"): menu = 2
        case (.pictures, "Vertically"): if picked { centred.insert(slide) } else { errors.append("centred nothing") }; menu = 0
        case (.pictures, "Order"), (.pictures, "Rotate"), (.pictures, "Horizontally"): errors.append("wrong item"); menu = 0
        default: break
        }
    }

    // MARK: The screen and the hands

    func displays() async throws -> [DisplayInfo] { [Self.display] }
    func capture(display: DisplayInfo, limits: ImageLimits, marks: [Annotation]) async throws -> ImagePayload { captures += 1; return draw(CGRect(x: 0, y: 0, width: 1440, height: 935)) }
    func captureRegion(_ r: CGRect, display: DisplayInfo, limits: ImageLimits) async throws -> ImagePayload { draw(r) }
    func waitForScreen(since start: Date, minimum: Double) async -> Bool? { try? await Task.sleep(nanoseconds: 250_000_000); return true }
    func waitUntilQuiet(maximum: Double) async -> Bool { try? await Task.sleep(nanoseconds: UInt64(min(maximum, 0.5) * 1e9)); return true }
    func snapshot() async -> UISnapshot? { UISnapshot(app: "Garden", window: "Garden plan", elements: all) }

    private func draw(_ r: CGRect) -> ImagePayload {
        let w = 1440, h = Int(1440 * r.height / r.width), k = 1440 / r.width
        let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: w, pixelsHigh: h, bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
        NSGraphicsContext.saveGraphicsState(); NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
        NSColor.white.setFill(); NSRect(x: 0, y: 0, width: w, height: h).fill()
        for x in all {
            let f = NSRect(x: (x.frame.minX - r.minX) * k, y: CGFloat(h) - (x.frame.maxY - r.minY) * k, width: x.frame.width * k, height: x.frame.height * k)
            NSColor(white: x.role == "text" ? 1 : 0.92, alpha: 1).setFill(); f.fill()
            if x.role != "text" { NSColor.gray.setStroke(); NSBezierPath(rect: f).stroke() }
            ((x.value.map { x.label + ": " + $0 } ?? x.label) as NSString).draw(at: NSPoint(x: f.minX + 4, y: f.minY + 5), withAttributes: [.font: NSFont.systemFont(ofSize: 15 * k), .foregroundColor: NSColor.black])
        }
        NSGraphicsContext.restoreGraphicsState()
        return ImagePayload(base64: rep.representation(using: .jpeg, properties: [.compressionFactor: 0.8])!.base64EncodedString(), mediaType: "image/jpeg", width: w, height: h)
    }

    var cursor = CGPoint(x: 700, y: 800)
    func cursorLocation() -> CGPoint { cursor }
    func releaseAll() {}
    func perform(_ op: InputOperation) async throws {
        switch op {
        case .move(let p): cursor = p
        case .click(_, let n, let p, _): cursor = p; click(p, count: n)
        case .typeText(let t) where focused: field = selected ? t : field + t; selected = false
        case .key(let combo, _):
            if combo.canonicalName == "a", !combo.modifiers.isEmpty { selected = focused }
            else if ["escape", "esc"].contains(combo.canonicalName) { menu = 0 }
            else if ["backspace", "delete"].contains(combo.canonicalName), focused { field = selected ? "" : String(field.dropLast()); selected = false }
        default: break
        }
    }

    // MARK: The user

    /// The first step that does something, and the waits before it.
    var firstAct: (at: Date, what: String)?, waits = 0, log: [String] = [], born = Date(), speaking = false, adding: () -> Bool = { false }
    func userIsSpeaking() -> Bool { speaking }
    func userIsAddingWords() -> Bool { adding() }
    func agentEvent(_ e: AgentEvent) {
        if case .actionStarted(_, let what, _, _) = e { log.append(String(format: "%.1f ", Date().timeIntervalSince(born)) + what) }
        guard case .actionStarted(_, let what, let symbol, _) = e, firstAct == nil else { return }
        if symbol == ComputerAction.wait(1).symbolName { waits += 1 } else if symbol != ComputerAction.screenshot.symbolName { firstAct = (Date(), what) }
    }
    func confirm(_ r: ConfirmationRequest) async -> ConfirmationDecision { .approve }
    func ask(_ q: String) async -> String? { "כן, תמשיך" }
    func showAnnotations(_ a: [Annotation], clearPrevious: Bool, seconds: Double) {}
    func willPerform(_ a: ComputerAction, at g: CGPoint?, display: DisplayInfo) async {}
    func riskContext() -> RiskContext { RiskContext(frontmostBundleID: "test.garden", frontmostAppName: "Garden") }
    func userMarks() -> [Annotation] { [] }
    func windowOwners() -> [WindowOwner] { [WindowOwner(frame: Self.display.frame, bundleID: "test.garden", name: "Garden")] }
}
