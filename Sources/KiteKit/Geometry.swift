import CoreGraphics
import Foundation

/// One physical display, in global Quartz coordinates: points, origin at the
/// top-left of the main display, y grows downward (what `CGDisplayBounds`
/// returns and what `CGEvent` mouse positions use).
public struct DisplayInfo: Sendable, Equatable, Codable, Identifiable {
    public var id: UInt32
    public var name: String
    public var frame: CGRect
    /// Backing pixels per point (2 on Retina).
    public var scaleFactor: Double
    public var isMain: Bool

    public init(id: UInt32, name: String, frame: CGRect, scaleFactor: Double, isMain: Bool) {
        self.id = id
        self.name = name
        self.frame = frame
        self.scaleFactor = scaleFactor
        self.isMain = isMain
    }

    public var pixelWidth: Int { Int((frame.width * scaleFactor).rounded()) }
    public var pixelHeight: Int { Int((frame.height * scaleFactor).rounded()) }
}

/// Image limits for screenshots sent to the model.
public struct ImageLimits: Sendable, Equatable, Codable {
    /// Longest edge in pixels. 1920 keeps requests with more than 20 images
    /// under the stricter per-image limit.
    public var maxLongEdge: Int
    /// Visual-token budget: ceil(w/28) * ceil(h/28). 4784 is the limit for
    /// models that accept high-resolution images.
    public var maxVisualTokens: Int
    public var patchSize: Int

    public init(maxLongEdge: Int = 1920, maxVisualTokens: Int = 4784, patchSize: Int = 28) {
        self.maxLongEdge = maxLongEdge
        self.maxVisualTokens = maxVisualTokens
        self.patchSize = patchSize
    }

    public static let standard = ImageLimits()

    public func visualTokens(width: Int, height: Int) -> Int {
        let p = Double(patchSize)
        return Int(ceil(Double(width) / p) * ceil(Double(height) / p))
    }
}

public enum ScreenshotSizing {
    /// The largest size with the source's aspect ratio that fits `limits`,
    /// never upscaling past the source.
    public static func fit(width: Int, height: Int, limits: ImageLimits) -> (width: Int, height: Int) {
        guard width > 0, height > 0 else { return (1, 1) }
        let long = Double(max(width, height))
        var scale = min(1.0, Double(limits.maxLongEdge) / long)
        // Analytic first guess for the token budget, then step down.
        let area = Double(width * height) * scale * scale
        let budgetArea = Double(limits.maxVisualTokens) * Double(limits.patchSize * limits.patchSize)
        if area > budgetArea {
            scale *= (budgetArea / area).squareRoot()
        }
        var w = max(1, Int((Double(width) * scale).rounded(.down)))
        var h = max(1, Int((Double(height) * scale).rounded(.down)))
        while limits.visualTokens(width: w, height: h) > limits.maxVisualTokens, w > 1, h > 1 {
            scale *= 0.99
            w = max(1, Int((Double(width) * scale).rounded(.down)))
            h = max(1, Int((Double(height) * scale).rounded(.down)))
        }
        return (w, h)
    }
}

/// Maps between a screenshot's pixel space (what the model sees and answers in)
/// and global screen points (where input events go).
public struct ScreenshotGeometry: Sendable, Equatable, Codable {
    public var display: DisplayInfo
    public var imageWidth: Int
    public var imageHeight: Int

    public init(display: DisplayInfo, imageWidth: Int, imageHeight: Int) {
        self.display = display
        self.imageWidth = imageWidth
        self.imageHeight = imageHeight
    }

    public var pointsPerPixelX: Double { display.frame.width / Double(imageWidth) }
    public var pointsPerPixelY: Double { display.frame.height / Double(imageHeight) }

    public func contains(screenshotPoint p: CGPoint) -> Bool {
        p.x >= 0 && p.y >= 0 && p.x <= Double(imageWidth) && p.y <= Double(imageHeight)
    }

    /// Where a click or a move lands: the picture's far edge is still on this
    /// display, not the first point of the one beside it.
    public func landing(_ p: CGPoint) -> CGPoint {
        toGlobal(CGPoint(x: min(p.x, Double(imageWidth) - 0.5), y: min(p.y, Double(imageHeight) - 0.5)))
    }

    /// Screenshot pixel -> global point.
    public func toGlobal(_ p: CGPoint) -> CGPoint {
        CGPoint(
            x: display.frame.minX + p.x * pointsPerPixelX,
            y: display.frame.minY + p.y * pointsPerPixelY
        )
    }

    /// Global point -> screenshot pixel.
    public func toScreenshot(_ g: CGPoint) -> CGPoint {
        CGPoint(
            x: (g.x - display.frame.minX) / pointsPerPixelX,
            y: (g.y - display.frame.minY) / pointsPerPixelY
        )
    }

    /// A `[x0, y0, x1, y1]` region in screenshot pixels -> global rect, clipped
    /// to the display. Corners may come in any order.
    public func globalRect(fromScreenshotRegion r: CGRect) -> CGRect {
        let a = toGlobal(CGPoint(x: r.minX, y: r.minY))
        let b = toGlobal(CGPoint(x: r.maxX, y: r.maxY))
        let rect = CGRect(x: min(a.x, b.x), y: min(a.y, b.y), width: abs(b.x - a.x), height: abs(b.y - a.y))
        return rect.intersection(display.frame)
    }
}

/// Where to put the floating panel so it does not cover what the agent is
/// about to touch. Works in any single coordinate system.
public enum PanelPlacement {
    /// Returns a new origin for `panel` inside `screen` that keeps it clear of
    /// `target` (inflated by `margin`), or nil when the panel is already clear.
    public static func avoid(panel: CGRect, target: CGRect, screen: CGRect, margin: Double = 48, inset: Double = 16) -> CGPoint? {
        let danger = target.insetBy(dx: -margin, dy: -margin)
        guard panel.intersects(danger) else { return nil }
        let w = panel.width, h = panel.height
        let candidates = [
            CGPoint(x: screen.maxX - w - inset, y: screen.minY + inset),
            CGPoint(x: screen.minX + inset, y: screen.minY + inset),
            CGPoint(x: screen.maxX - w - inset, y: screen.maxY - h - inset),
            CGPoint(x: screen.minX + inset, y: screen.maxY - h - inset),
        ]
        let clear = candidates.filter { !CGRect(origin: $0, size: panel.size).intersects(danger) }
        // Prefer the clear corner closest to where the panel is now.
        let best = clear.min { a, b in
            hypot(a.x - panel.minX, a.y - panel.minY) < hypot(b.x - panel.minX, b.y - panel.minY)
        }
        return best ?? candidates.max { a, b in
            distance(CGRect(origin: a, size: panel.size), danger) < distance(CGRect(origin: b, size: panel.size), danger)
        }
    }

    private static func distance(_ a: CGRect, _ b: CGRect) -> Double {
        hypot(a.midX - b.midX, a.midY - b.midY)
    }
}
