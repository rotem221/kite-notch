import AppKit
import CoreImage
import Foundation
import Vision

/// The lines the mouse follows when Kitte draws in the app that is open.
public enum MousePen {
    /// The largest place in `room` with the proportions of `size`, in its middle.
    static func fit(_ size: CGSize, in room: CGRect) -> CGRect {
        let k = min(room.width / max(size.width, 0.0001), room.height / max(size.height, 0.0001))
        let s = CGSize(width: size.width * k, height: size.height * k)
        return CGRect(x: room.midX - s.width / 2, y: room.midY - s.height / 2, width: s.width, height: s.height)
    }

    /// Reads the lines of an SVG. One written with neither a colour nor a fill
    /// is a line too: here the app's pen gives the colour.
    static func read(_ svg: String) -> Drawing? {
        guard let open = svg.range(of: "<svg"), let end = svg.range(of: ">", range: open.upperBound..<svg.endIndex) else { return nil }
        var inked = svg
        if let close = inked.range(of: "</svg>", options: .backwards) { inked.insert(contentsOf: "</g>", at: close.lowerBound) }
        inked.insert(contentsOf: "<g stroke='#000000'>", at: end.upperBound)
        return Drawing(svg: inked)
    }

    /// Every line of a drawing in its place on the screen. With a brush, what
    /// has a fill is also painted in.
    static func lines(_ drawing: Drawing, in room: CGRect, brush: Double? = nil) -> [[CGPoint]] {
        let place = fit(drawing.box.size, in: room), k = place.width / max(drawing.box.width, 0.0001)
        func at(_ p: CGPoint) -> CGPoint { CGPoint(x: place.minX + (p.x - drawing.box.minX) * k, y: place.minY + (p.y - drawing.box.minY) * k) }
        return drawing.elements.filter { !$0.path.isEmpty }.flatMap { e -> [[CGPoint]] in
            let own = flat(e.path, at)
            let shown = own.flatMap { clipped($0, to: room) }
            guard let brush, e.fill != nil else { return shown }
            return painted(own, brush: brush, in: room) + shown
        }
    }

    /// The parts of a line inside its place: as in any SVG, what is outside is not drawn.
    static func clipped(_ line: [CGPoint], to room: CGRect) -> [[CGPoint]] {
        // (A point more is no cut: a curve along the edge stays whole.)
        let r = room.insetBy(dx: -1, dy: -1)
        func inside(_ p: CGPoint) -> CGPoint { CGPoint(x: min(room.maxX, max(room.minX, p.x)), y: min(room.maxY, max(room.minY, p.y))) }
        var out: [[CGPoint]] = [], part: [CGPoint] = []
        func end() { if part.count > 1 { out.append(part) }; part = [] }
        for (a, b) in zip(line, line.dropFirst()) {
            var t0 = 0.0, t1 = 1.0
            let dx = b.x - a.x, dy = b.y - a.y
            for (d, room) in [(-dx, a.x - r.minX), (dx, r.maxX - a.x), (-dy, a.y - r.minY), (dy, r.maxY - a.y)] {
                if d == 0 { if room < 0 { t1 = -1 } } else if d < 0 { t0 = max(t0, room / d) } else { t1 = min(t1, room / d) }
            }
            guard t0 < t1 else { end(); continue }
            if part.isEmpty { part = [inside(CGPoint(x: a.x + dx * t0, y: a.y + dy * t0))] }
            part.append(inside(CGPoint(x: a.x + dx * t1, y: a.y + dy * t1)))
            if t1 < 1 { end() }
        }
        end()
        return out
    }

    /// Curves as points close enough for a smooth line.
    static func flat(_ path: [Drawing.Step], _ at: (CGPoint) -> CGPoint) -> [[CGPoint]] {
        var out: [[CGPoint]] = [], line: [CGPoint] = []
        // One point is only a place to go on from (after a move or a close): that is no line.
        func end() {
            line.removeAll { !(abs($0.x) < 1e9 && abs($0.y) < 1e9) }
            if line.count > 1 { out.append(line) }
            line = []
        }
        for step in path {
            switch step {
            case .move(let p): end(); line = [at(p)]
            case .line(let p): line.append(at(p))
            case .curve(let c1, let c2, let p):
                guard let a = line.last else { line = [at(p)]; continue }
                let b = at(c1), c = at(c2), d = at(p)
                let long = hypot(b.x - a.x, b.y - a.y) + hypot(c.x - b.x, c.y - b.y) + hypot(d.x - c.x, d.y - c.y)
                let n = long.isFinite ? Int(min(80, max(3, long / 7))) : 3
                for i in 1...n {
                    let t = Double(i) / Double(n), u = 1 - t
                    let w = (u * u * u, 3 * u * u * t, 3 * u * t * t, t * t * t)
                    line.append(CGPoint(x: w.0 * a.x + w.1 * b.x + w.2 * c.x + w.3 * d.x, y: w.0 * a.y + w.1 * b.y + w.2 * c.y + w.3 * d.y))
                }
            case .close:
                guard let first = line.first else { continue }
                if line.count == 1 || line.last != first { line.append(first) } // (alone: a dot)
                end()
                line = [first]
            }
        }
        end()
        return out
    }

    /// Strokes side by side that paint what lies inside closed lines (a line
    /// inside another one is a hole). Unlike a paint bucket nothing leaks.
    static func painted(_ closed: [[CGPoint]], brush: Double, in room: CGRect) -> [[CGPoint]] {
        let all = closed.flatMap { $0 }
        guard brush >= 1, let top = all.map(\.y).min().map({ max($0, room.minY) }), let bottom = all.map(\.y).max().map({ min($0, room.maxY) }) else { return [] }
        // Row after row in one stroke, as a hand shades, as long as the shape
        // goes on below: far fewer strokes than one for each row.
        var out: [[CGPoint]] = [], open: [(stroke: [CGPoint], from: Double, to: Double)] = []
        var y = top + brush / 2
        while y < bottom {
            var x: [Double] = []
            for line in closed where line.count > 2 {
                for (a, b) in zip(line, line.dropFirst() + [line[0]]) where (a.y <= y) != (b.y <= y) {
                    x.append(a.x + (y - a.y) / (b.y - a.y) * (b.x - a.x))
                }
            }
            x.sort()
            let rows = stride(from: 0, to: x.count - 1, by: 2).map { (from: max(room.minX, x[$0]), to: min(room.maxX, x[$0 + 1])) }.filter { $0.to - $0.from > brush * 0.6 }
            var next: [(stroke: [CGPoint], from: Double, to: Double)] = []
            for r in rows {
                let trim = min(brush / 2, (r.to - r.from) / 2), a = CGPoint(x: r.from + trim, y: y), b = CGPoint(x: r.to - trim, y: y)
                func over(_ o: (stroke: [CGPoint], from: Double, to: Double)) -> Bool { min(o.to, r.to) - max(o.from, r.from) > 0 }
                // Only where one part goes on as one part, and the way down stays in the shape.
                if let k = open.firstIndex(where: over), open.filter(over).count == 1, rows.filter({ min(open[k].to, $0.to) - max(open[k].from, $0.from) > 0 }).count == 1,
                   let last = open[k].stroke.last {
                    let left = abs(last.x - a.x) < abs(last.x - b.x)
                    if abs(last.x - (left ? a : b).x) < brush * 2 {
                        next.append((open[k].stroke + (left ? [a, b] : [b, a]), r.from, r.to))
                        open.remove(at: k)
                        continue
                    }
                }
                next.append(([a, b], r.from, r.to))
            }
            out += open.map(\.stroke)
            open = next
            y += brush * 0.7
        }
        return out + open.map(\.stroke)
    }

    static func length(_ lines: [[CGPoint]]) -> Double {
        lines.reduce(0) { $0 + zip($1, $1.dropFirst()).reduce(0) { $0 + hypot($1.0.x - $1.1.x, $1.0.y - $1.1.y) } }
    }
}

/// The outlines of a shape in a picture (a logo, a sign, a figure), taken from
/// the picture itself and not from an estimate by eye.
public struct ShapeCopy: Sendable, Equatable {
    /// Closed lines, in a box as wide as 1 (y downwards).
    public var lines: [[CGPoint]]
    public var size: CGSize

    /// `detail`: 1 the main lines, 2 as usual, 3 also the small ones.
    public init?(_ picture: ImagePayload, detail: Int = 2) {
        guard let data = Data(base64Encoded: picture.base64), let source = CGImageSourceCreateWithData(data as CFData, nil),
              let raw = CGImageSourceCreateImageAtIndex(source, 0, nil), raw.width > 7, raw.height > 7 else { return nil }
        let light = Self.lightAround(raw)
        // A small picture is enlarged first, or its edges come out as stairs.
        var image = CIImage(cgImage: raw)
        let long = Double(max(raw.width, raw.height)), k = max(1, min(6, 1200 / long))
        if k > 1 {
            image = image.applyingFilter("CILanczosScaleTransform", parameters: [kCIInputScaleKey: k, kCIInputAspectRatioKey: 1])
            let whole = image.extent
            image = image.clampedToExtent().applyingGaussianBlur(sigma: (k - 1) * 0.9).cropped(to: whole)
        }
        let request = VNDetectContoursRequest()
        request.detectsDarkOnLight = light
        request.contrastAdjustment = 1.5
        request.maximumImageDimension = 1200
        guard (try? VNImageRequestHandler(ciImage: image).perform([request])) != nil, let found = request.results?.first else { return nil }
        let w = Double(raw.width), h = Double(raw.height), small = [0.05, 0.015, 0.006][min(3, max(1, detail)) - 1]
        var out: [[CGPoint]] = []
        for i in 0..<found.contourCount {
            guard let c = try? found.contour(at: i), let s = try? c.polygonApproximation(epsilon: Float(0.0012 * max(1, k / 5))) else { continue }
            var line = s.normalizedPoints.map { CGPoint(x: Double($0.x), y: (1 - Double($0.y)) * h / w) }
            guard line.count > 2, let x0 = line.map(\.x).min(), let x1 = line.map(\.x).max(), let y0 = line.map(\.y).min(), let y1 = line.map(\.y).max() else { continue }
            let long = max(1, h / w)
            guard max(x1 - x0, y1 - y0) > small * long else { continue }
            // The edge of the picture itself is no line of it.
            if x1 - x0 > 0.985, y1 - y0 > 0.985 * h / w { continue }
            line.append(line[0])
            out.append(line)
        }
        guard !out.isEmpty else { return nil }
        // The box is that of the shape, not of the margin around it.
        let all = out.flatMap { $0 }
        let x0 = all.map(\.x).min()!, y0 = all.map(\.y).min()!, x1 = all.map(\.x).max()!, y1 = all.map(\.y).max()!
        size = CGSize(width: x1 - x0, height: y1 - y0)
        lines = out.sorted { MousePen.length([$0]) > MousePen.length([$1]) }.prefix(300).map { $0.map { CGPoint(x: $0.x - x0, y: $0.y - y0) } }
    }

    func lines(in room: CGRect, brush: Double? = nil) -> [[CGPoint]] {
        let place = MousePen.fit(size, in: room), k = place.width / max(size.width, 0.0001)
        let own = lines.map { $0.map { CGPoint(x: place.minX + $0.x * k, y: place.minY + $0.y * k) } }
        return (brush.map { MousePen.painted(own, brush: $0, in: room) } ?? []) + own
    }

    /// How it came out, for the brain to compare with the picture.
    func preview() -> ImagePayload? {
        let long = 420.0, k = long / max(size.width, size.height), w = Int(size.width * k) + 20, h = Int(size.height * k) + 20
        guard let c = CGContext(data: nil, width: w, height: h, bitsPerComponent: 8, bytesPerRow: 0, space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue) else { return nil }
        c.setFillColor(.white); c.fill(CGRect(x: 0, y: 0, width: w, height: h))
        c.translateBy(x: 10, y: Double(h) - 10); c.scaleBy(x: k, y: -k)
        for l in lines { c.addLines(between: l) }
        c.setLineWidth(1.5 / k); c.setStrokeColor(.black); c.strokePath()
        guard let image = c.makeImage(), let png = NSBitmapImageRep(cgImage: image).representation(using: .png, properties: [:]) else { return nil }
        return ImagePayload(base64: png.base64EncodedString(), mediaType: "image/png", width: w, height: h)
    }

    /// Is the picture's edge light (a dark shape on it) or dark?
    private static func lightAround(_ image: CGImage) -> Bool {
        let n = 48
        var v = [UInt8](repeating: 0, count: n * n)
        guard let c = CGContext(data: &v, width: n, height: n, bitsPerComponent: 8, bytesPerRow: n, space: CGColorSpaceCreateDeviceGray(), bitmapInfo: CGImageAlphaInfo.none.rawValue) else { return true }
        c.draw(image, in: CGRect(x: 0, y: 0, width: n, height: n))
        let edge = (0..<n * n).filter { let x = $0 % n, y = $0 / n; return x < 2 || y < 2 || x > n - 3 || y > n - 3 }.map { Int(v[$0]) }.sorted()
        return edge[edge.count / 2] > 127
    }
}
