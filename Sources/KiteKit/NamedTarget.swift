import CoreGraphics
import Foundation

/// Finds a control by the name it shows, at the moment it is needed. A step can
/// then be written before its control is on the screen (what an "Edit" button
/// opens, an item of a menu), instead of looking at the screen in between.
public enum NamedTarget {
    public enum Found: Equatable, Sendable {
        case one(UIElement)
        /// Several fit: the caller must say which.
        case several([UIElement])
        /// It is there but cannot be pressed now.
        case disabled(UIElement)
        case none
    }

    static let plain: Set<String> = ["text", "heading", "image", "group"]

    static func normal(_ s: String) -> String {
        s.replacingOccurrences(of: #"[\u200E\u200F\u202A-\u202E\u2066-\u2069]"#, with: "", options: .regularExpression)
            .replacingOccurrences(of: "...", with: "…")
            .trimmingCharacters(in: .whitespacesAndNewlines.union(CharacterSet(charactersIn: "…:")))
            .lowercased()
    }

    /// Only the whole name counts: "Save" never presses "Save and send".
    public static func find(_ name: String, in snapshot: UISnapshot, on display: CGRect, near: CGPoint? = nil) -> Found {
        let wanted = normal(name)
        guard !wanted.isEmpty else { return .none }
        var fit = snapshot.elements.filter { $0.frame.width > 0 && $0.frame.height > 0 && display.contains($0.center) && $0.role != "dock item" && normal($0.label) == wanted }
        // A button and the text on it are one thing.
        let controls = fit.filter { !plain.contains($0.role) }
        if !controls.isEmpty { fit = controls }
        var apart: [UIElement] = []
        for e in fit where !apart.contains(where: { $0.frame.insetBy(dx: -2, dy: -2).contains(e.center) || e.frame.insetBy(dx: -2, dy: -2).contains($0.center) }) { apart.append(e) }
        fit = apart
        if let near, fit.count > 1 {
            let byDistance = fit.sorted { hypot($0.center.x - near.x, $0.center.y - near.y) < hypot($1.center.x - near.x, $1.center.y - near.y) }
            let a = hypot(byDistance[0].center.x - near.x, byDistance[0].center.y - near.y), b = hypot(byDistance[1].center.x - near.x, byDistance[1].center.y - near.y)
            // Clearly the nearer one, or it is not known which is meant.
            if b - a > 8 { fit = [byDistance[0]] }
        }
        guard let first = fit.first else { return .none }
        if fit.count > 1 { return .several(fit) }
        return first.enabled ? .one(first) : .disabled(first)
    }

    /// Whether these words show anywhere in the list (a name or a value).
    public static func shows(_ text: String, in snapshot: UISnapshot, on display: CGRect, near: CGPoint? = nil) -> Bool {
        let wanted = normal(text)
        guard !wanted.isEmpty else { return false }
        return snapshot.elements.contains { e in
            guard display.contains(e.center), e.role != "dock item" else { return false }
            if let near, abs(e.center.y - near.y) > 40 { return false }
            return normal(e.label).contains(wanted) || e.value.map { normal($0).contains(wanted) } == true
        } || (near == nil && snapshot.window.map { normal($0).contains(wanted) } == true)
    }
}
