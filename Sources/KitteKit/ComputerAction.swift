import CoreGraphics
import Foundation

public enum MouseButton: String, Sendable, Codable, Equatable {
    case left, right, middle
}

public enum ScrollDirection: String, Sendable, Codable, Equatable {
    case up, down, left, right
}

/// One member of the computer-use toolset, with coordinates still in the
/// screenshot pixel space the model answered in.
public enum ComputerAction: Sendable, Equatable {
    case screenshot
    case zoom(region: CGRect)
    case click(button: MouseButton, count: Int, at: CGPoint?, modifiers: Modifiers)
    case drag(from: CGPoint, to: CGPoint, modifiers: Modifiers)
    case mouseMove(CGPoint)
    case leftMouseDown(CGPoint?)
    case leftMouseUp(CGPoint?)
    case cursorPosition
    case scroll(direction: ScrollDirection, amount: Int, at: CGPoint?, modifiers: Modifiers)
    case type(String)
    case key(KeyCombo, raw: String, repeat: Int)
    case holdKey(KeyCombo, raw: String, duration: Double)
    case wait(Double)

    /// The member names of `computer_toolset_20260801`.
    public static let memberNames: [String] = [
        "screenshot", "zoom", "left_click", "right_click", "middle_click", "double_click", "triple_click",
        "left_click_drag", "mouse_move", "left_mouse_down", "left_mouse_up", "cursor_position", "scroll",
        "type", "key", "hold_key", "wait",
    ]

    /// A click is expected to change something visible; when nothing changed
    /// the model is told, so it does not assume success.
    public var expectsVisibleChange: Bool {
        if case .click = self { return true }
        return false
    }

    /// True when the action changes anything on screen (needs input permission
    /// and goes through the safety policy).
    public var isInput: Bool {
        switch self {
        case .screenshot, .zoom, .cursorPosition, .wait: return false
        default: return true
        }
    }

    /// The screenshot-space point the action targets, if any.
    public var targetPoint: CGPoint? {
        switch self {
        case .click(_, _, let p, _): return p
        case .drag(_, let to, _): return to
        case .mouseMove(let p): return p
        case .leftMouseDown(let p), .leftMouseUp(let p): return p
        case .scroll(_, _, let p, _): return p
        default: return nil
        }
    }

    public var pointsToValidate: [CGPoint] {
        switch self {
        case .click(_, _, let p?, _), .mouseMove(let p), .scroll(_, _, let p?, _), .leftMouseDown(let p?), .leftMouseUp(let p?): return [p]
        case .drag(let a, let b, _): return [a, b]
        case .zoom(let r): return [CGPoint(x: r.minX, y: r.minY), CGPoint(x: r.maxX, y: r.maxY)]
        default: return []
        }
    }

    public enum ParseError: Error, Equatable, LocalizedError {
        case unknownMember(String)
        case missing(String, member: String)
        case invalid(String, member: String)

        public var errorDescription: String? {
            switch self {
            case .unknownMember(let n): return "Unknown computer action '\(n)'"
            case .missing(let f, let m): return "Missing '\(f)' for \(m)"
            case .invalid(let f, let m): return "Invalid '\(f)' for \(m)"
            }
        }
    }

    /// Parses a toolset member call (`name`, `input`).
    public static func parse(name: String, input: JSONValue) throws -> ComputerAction {
        func point(_ key: String, required: Bool) throws -> CGPoint? {
            guard let v = input[key], v != .null else {
                if required { throw ParseError.missing(key, member: name) }
                return nil
            }
            guard let (x, y) = v.pointValue else { throw ParseError.invalid(key, member: name) }
            return CGPoint(x: x, y: y)
        }
        func modifiers() throws -> Modifiers {
            guard let text = input["text"]?.stringValue, !text.isEmpty else { return [] }
            let combo = try KeyMapping.parse(text)
            guard combo.keyCode == nil else { throw ParseError.invalid("text", member: name) }
            return combo.modifiers
        }
        func text(_ key: String = "text") throws -> String {
            guard let s = input[key]?.stringValue else { throw ParseError.missing(key, member: name) }
            return s
        }
        func duration() throws -> Double {
            guard let d = input["duration"]?.doubleValue else { throw ParseError.missing("duration", member: name) }
            guard d >= 0, d <= 300 else { throw ParseError.invalid("duration", member: name) }
            return d
        }

        switch name {
        case "screenshot":
            return .screenshot
        case "zoom":
            guard let r = input["region"]?.arrayValue?.compactMap(\.doubleValue), r.count == 4 else {
                throw ParseError.missing("region", member: name)
            }
            let rect = CGRect(x: min(r[0], r[2]), y: min(r[1], r[3]), width: abs(r[2] - r[0]), height: abs(r[3] - r[1]))
            guard rect.width >= 1, rect.height >= 1 else { throw ParseError.invalid("region", member: name) }
            return .zoom(region: rect)
        case "left_click", "right_click", "middle_click", "double_click", "triple_click":
            let button: MouseButton = name == "right_click" ? .right : name == "middle_click" ? .middle : .left
            let count = name == "double_click" ? 2 : name == "triple_click" ? 3 : 1
            return .click(button: button, count: count, at: try point("coordinate", required: false), modifiers: try modifiers())
        case "left_click_drag":
            return .drag(
                from: try point("start_coordinate", required: true)!,
                to: try point("coordinate", required: true)!,
                modifiers: try modifiers()
            )
        case "mouse_move":
            return .mouseMove(try point("coordinate", required: true)!)
        case "left_mouse_down":
            return .leftMouseDown(try point("coordinate", required: false))
        case "left_mouse_up":
            return .leftMouseUp(try point("coordinate", required: false))
        case "cursor_position":
            return .cursorPosition
        case "scroll":
            guard let dirText = input["scroll_direction"]?.stringValue else {
                throw ParseError.missing("scroll_direction", member: name)
            }
            guard let dir = ScrollDirection(rawValue: dirText.lowercased()) else {
                throw ParseError.invalid("scroll_direction", member: name)
            }
            let amount = input["scroll_amount"]?.intValue ?? 3
            guard amount >= 0, amount <= 100 else { throw ParseError.invalid("scroll_amount", member: name) }
            return .scroll(direction: dir, amount: amount, at: try point("coordinate", required: false), modifiers: try modifiers())
        case "type":
            return .type(try text())
        case "key":
            let raw = try text()
            let rep = input["repeat"]?.intValue ?? 1
            guard rep >= 1, rep <= 100 else { throw ParseError.invalid("repeat", member: name) }
            return .key(try KeyMapping.parse(raw), raw: raw, repeat: rep)
        case "hold_key":
            let raw = try text()
            return .holdKey(try KeyMapping.parse(raw), raw: raw, duration: try duration())
        case "wait":
            return .wait(try duration())
        default:
            throw ParseError.unknownMember(name)
        }
    }

    /// Short Hebrew description for the action log and overlay.
    public var summary: String {
        func pt(_ p: CGPoint?) -> String {
            guard let p else { return "" }
            return " (\(Int(p.x)), \(Int(p.y)))"
        }
        let mods: (Modifiers) -> String = { $0.isEmpty ? "" : say(" עם \($0.displayString)", " with \($0.displayString)") }
        switch self {
        case .screenshot: return say("צילום מסך", "Screenshot")
        case .zoom(let r): return say("הגדלת אזור \(Int(r.width))×\(Int(r.height))", "Zoom into \(Int(r.width))×\(Int(r.height))")
        case .click(let b, let c, let p, let m):
            let what: String
            switch (b, c) {
            case (.right, _): what = say("לחיצה ימנית", "Right-click")
            case (.middle, _): what = say("לחיצה אמצעית", "Middle click")
            case (_, 2): what = say("לחיצה כפולה", "Double-click")
            case (_, 3): what = say("לחיצה משולשת", "Triple-click")
            default: what = say("לחיצה", "Click")
            }
            return what + pt(p) + mods(m)
        case .drag(let a, let b, let m): return say("גרירה", "Drag") + pt(a) + " →" + pt(b) + mods(m)
        case .mouseMove(let p): return say("הזזת סמן", "Move the cursor") + pt(p)
        case .leftMouseDown(let p): return say("לחיצה ממושכת (מטה)", "Press and hold") + pt(p)
        case .leftMouseUp(let p): return say("שחרור לחיצה", "Release") + pt(p)
        case .cursorPosition: return say("בדיקת מיקום הסמן", "Check the cursor’s place")
        case .scroll(let d, let a, let p, _):
            let dir = ["up": say("למעלה", "up"), "down": say("למטה", "down"), "left": say("שמאלה", "left"), "right": say("ימינה", "right")][d.rawValue] ?? d.rawValue
            return say("גלילה \(dir) ×\(a)", "Scroll \(dir) ×\(a)") + pt(p)
        case .type(let t):
            let preview = t.count > 40 ? String(t.prefix(40)) + "…" : t
            return say("הקלדה: \"\(preview)\"", "Type: “\(preview)”")
        case .key(let combo, _, let r): return say("מקש \(combo.displayString)", "Key \(combo.displayString)") + (r > 1 ? " ×\(r)" : "")
        case .holdKey(let combo, _, let d): return say("החזקת \(combo.displayString) למשך \(d) שנ׳", "Hold \(combo.displayString) for \(d) sec")
        case .wait(let d): return say("המתנה \(d) שנ׳", "Wait \(d) sec")
        }
    }

    public var symbolName: String {
        switch self {
        case .screenshot: return "camera.viewfinder"
        case .zoom: return "plus.magnifyingglass"
        case .click(.right, _, _, _): return "cursorarrow.click.2"
        case .click: return "cursorarrow.click"
        case .drag: return "hand.draw"
        case .mouseMove: return "cursorarrow.motionlines"
        case .leftMouseDown, .leftMouseUp: return "cursorarrow.rays"
        case .cursorPosition: return "location"
        case .scroll: return "scroll"
        case .type: return "keyboard"
        case .key, .holdKey: return "command"
        case .wait: return "hourglass"
        }
    }
}

/// An input operation in global screen points, ready for the input driver.
public enum InputOperation: Sendable, Equatable {
    case move(CGPoint)
    case click(button: MouseButton, count: Int, at: CGPoint, modifiers: Modifiers)
    case drag(from: CGPoint, to: CGPoint, modifiers: Modifiers)
    case leftDown(at: CGPoint)
    case leftUp(at: CGPoint)
    case scroll(direction: ScrollDirection, amount: Int, at: CGPoint, modifiers: Modifiers)
    case typeText(String)
    /// All at once, over what is selected (the clipboard is given back).
    case paste(String)
    case key(KeyCombo, repeat: Int)
    case holdKey(KeyCombo, duration: Double)
}
