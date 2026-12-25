import AppKit

/// The Kitte symbol from the brand kit.
enum KiteGlyph {
    /// The three shapes of the symbol (viewBox -6 -8 350 290).
    nonisolated private static func path() -> NSBezierPath {
        let p = NSBezierPath()
        var cur = NSPoint.zero
        func pt(_ x: CGFloat, _ y: CGFloat) -> NSPoint { NSPoint(x: x + 6, y: y + 8) }
        func move(_ x: CGFloat, _ y: CGFloat) { cur = pt(x, y); p.move(to: cur) }
        func line(_ x: CGFloat, _ y: CGFloat) { cur = pt(x, y); p.line(to: cur) }
        func quad(_ cx: CGFloat, _ cy: CGFloat, _ x: CGFloat, _ y: CGFloat) {
            let c = pt(cx, cy), e = pt(x, y)
            let c1 = NSPoint(x: cur.x + 2 / 3 * (c.x - cur.x), y: cur.y + 2 / 3 * (c.y - cur.y))
            let c2 = NSPoint(x: e.x + 2 / 3 * (c.x - e.x), y: e.y + 2 / 3 * (c.y - e.y))
            p.curve(to: e, controlPoint1: c1, controlPoint2: c2); cur = e
        }
        func cubic(_ a: CGFloat, _ b: CGFloat, _ c: CGFloat, _ d: CGFloat, _ x: CGFloat, _ y: CGFloat) {
            cur = pt(x, y); p.curve(to: cur, controlPoint1: pt(a, b), controlPoint2: pt(c, d))
        }
        move(86, 214); line(134, 74); quad(140, 61, 158, 54); line(318, 2); quad(338, -5, 337, 10)
        quad(336, 15, 328, 22); quad(204, 106, 86, 214); p.close()
        move(89, 218); quad(213, 144, 335, 18); line(284, 160); quad(279, 177, 263, 184); p.close()
        move(0, 264); cubic(22, 278, 63, 274, 86, 224); cubic(65, 247, 38, 263, 0, 264); p.close()
        return p
    }

    /// The kite as a CGPath fitted (90 %) into `rect`, top-left origin.
    nonisolated static func cgPath(in rect: CGRect) -> CGPath {
        let shape = path()
        let scale = min(rect.width / 350, rect.height / 290) * 0.9
        var t = AffineTransform(scale: scale)
        t.append(AffineTransform(translationByX: rect.minX + (rect.width - 350 * scale) / 2, byY: rect.minY + (rect.height - 290 * scale) / 2))
        shape.transform(using: t)
        return shape.cgPath
    }

}
