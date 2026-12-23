import CoreGraphics

/// Where a bubble goes so it does not cover the window the user is working
/// in: beside it, above or below it, or in a free corner. All rects are
/// global, top-left origin.
public enum FreeSpot {
    public static func origin(size: CGSize, display d: CGRect, avoid: [CGRect], preferred: CGPoint, margin: CGFloat = 12) -> CGPoint {
        func clamp(_ p: CGPoint) -> CGPoint {
            CGPoint(x: min(max(p.x, d.minX + 8), d.maxX - size.width - 8),
                    y: min(max(p.y, d.minY + 30), d.maxY - size.height - 8))
        }
        var spots = [preferred]
        for a in avoid {
            let y = min(max(preferred.y, a.minY), a.maxY - size.height)
            let x = min(max(preferred.x, a.minX), a.maxX - size.width)
            spots += [
                CGPoint(x: a.maxX + margin, y: y), CGPoint(x: a.minX - margin - size.width, y: y),
                CGPoint(x: x, y: a.minY - margin - size.height), CGPoint(x: x, y: a.maxY + margin),
            ]
        }
        spots += [
            CGPoint(x: d.midX - size.width / 2, y: d.minY + 50),
            CGPoint(x: d.minX + 16, y: d.minY + 50), CGPoint(x: d.maxX - size.width - 16, y: d.minY + 50),
            CGPoint(x: d.minX + 16, y: d.maxY - size.height - 100), CGPoint(x: d.maxX - size.width - 16, y: d.maxY - size.height - 100),
            CGPoint(x: d.midX - size.width / 2, y: d.maxY - size.height - 100),
        ]
        func cost(_ p: CGPoint) -> CGFloat {
            let r = CGRect(origin: p, size: size)
            let covered = avoid.reduce(CGFloat(0)) { sum, a in
                let i = r.intersection(a)
                return sum + (i.isNull ? 0 : i.width * i.height)
            }
            return covered * 10 + hypot(p.x - preferred.x, p.y - preferred.y)
        }
        return spots.map(clamp).min { cost($0) < cost($1) } ?? clamp(preferred)
    }

    /// How much of `card` the rect covers, 0...1.
    public static func coverage(of card: CGRect, by r: CGRect) -> CGFloat {
        let i = card.intersection(r)
        guard !i.isNull, card.width > 0, card.height > 0 else { return 0 }
        return (i.width * i.height) / (card.width * card.height)
    }

    /// Snaps a mark to the control under it: the smallest element that holds
    /// the mark's centre and is about the mark's size. Models estimate
    /// positions from a scaled image; the element frame is exact.
    public static func snap(_ region: CGRect, to elements: [CGRect], pad: CGFloat = 6) -> CGRect {
        let c = CGPoint(x: region.midX, y: region.midY)
        let area = max(1, region.width * region.height)
        let fits = elements.filter { e in
            let a = e.width * e.height
            let i = e.intersection(region)
            let overlap = i.isNull ? 0 : (i.width * i.height) / (a + area - i.width * i.height)
            return e.insetBy(dx: -4, dy: -4).contains(c) && a > area * 0.2 && a < area * 5 && overlap > 0.3
        }
        guard let best = fits.min(by: { $0.width * $0.height < $1.width * $1.height }) else { return region }
        return best.insetBy(dx: -pad, dy: -pad)
    }
}
