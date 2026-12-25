import CoreGraphics
import Foundation

/// A coarse brightness grid of one video frame, for telling where the
/// screen changed between frames.
public struct LumaGrid: Sendable, Equatable {
    public let cols: Int
    public let rows: Int
    public var values: [UInt8]

    public init(cols: Int, rows: Int, values: [UInt8]) {
        precondition(values.count == cols * rows)
        self.cols = cols
        self.rows = rows
        self.values = values
    }

    /// Bounding box (0...1 in both axes, top-left origin) of the cells whose
    /// brightness moved by more than `threshold`, or nil when nothing did.
    public static func changedRect(_ a: LumaGrid, _ b: LumaGrid, threshold: Int = 10) -> CGRect? {
        guard a.cols == b.cols, a.rows == b.rows else { return CGRect(x: 0, y: 0, width: 1, height: 1) }
        var minC = Int.max, minR = Int.max, maxC = -1, maxR = -1
        for r in 0..<a.rows {
            for c in 0..<a.cols {
                let i = r * a.cols + c
                if abs(Int(a.values[i]) - Int(b.values[i])) > threshold {
                    minC = min(minC, c); maxC = max(maxC, c)
                    minR = min(minR, r); maxR = max(maxR, r)
                }
            }
        }
        guard maxC >= 0 else { return nil }
        let w = Double(a.cols), h = Double(a.rows)
        return CGRect(x: Double(minC) / w, y: Double(minR) / h, width: Double(maxC - minC + 1) / w, height: Double(maxR - minR + 1) / h)
    }
}

/// Recent changes on one display (normalized rects), so "has the screen
/// settled?" can ignore motion elsewhere, such as a video or a game playing
/// in another window.
public struct ChangeLog: Sendable {
    public struct Event: Sendable { public let time: Date; public let rect: CGRect }
    public private(set) var events: [Event] = []
    let capacity: Int

    public init(capacity: Int = 240) { self.capacity = capacity }

    public mutating func add(_ rect: CGRect, at time: Date) {
        events.append(Event(time: time, rect: rect))
        if events.count > capacity { events.removeFirst(events.count - capacity) }
    }

    public mutating func reset() { events = [] }

    /// Time of the latest change that touches `region` (normalized), or of
    /// any change when `region` is nil. `area`: smaller ones (a caret, a
    /// spinner) are passed over, as a share of the display.
    public func lastChange(in region: CGRect?, area: Double = 0) -> Date {
        for e in events.reversed() where (region == nil || e.rect.intersects(region!)) && e.rect.width * e.rect.height >= area {
            return e.time
        }
        return .distantPast
    }

    /// `global` (a rect in global points) in the 0...1 space of `display`.
    public static func normalize(_ global: CGRect, in display: CGRect) -> CGRect {
        CGRect(x: (global.minX - display.minX) / display.width, y: (global.minY - display.minY) / display.height,
               width: global.width / display.width, height: global.height / display.height)
    }
}
