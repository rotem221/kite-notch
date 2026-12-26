import SwiftUI

/// The kite writes "Kitte" with its tail behind it, and flies to its place in the notch. Not a film: it is drawn from the
/// official shapes of the logo, sharp in every size. The motion is in
/// `Resources/Intro/kitte-intro.json`: 60 moments a second, in points; between two
/// moments everything moves in a straight line, so a screen of 120 Hz gets 120
/// different pictures. Without the file there is no intro, and nothing else changes.
struct KitteIntro {
    static let folder = Bundle.main.resourceURL?.appendingPathComponent("Intro", isDirectory: true)
    static var sound: URL? { folder?.appendingPathComponent("kitte-intro.m4a") }

    struct Colour: Decodable {
        var r = 0.0, g = 0.0, b = 0.0
        init(from decoder: Decoder) throws { self.init(try decoder.singleValueContainer().decode(String.self)) }
        init(_ hex: String) {
            let v = Int(hex.dropFirst(), radix: 16) ?? 0
            (r, g, b) = (Double(v >> 16 & 255) / 255, Double(v >> 8 & 255) / 255, Double(v & 255) / 255)
        }
        func mix(_ o: Colour, _ u: Double) -> Color { Color(.sRGB, red: r + (o.r - r) * u, green: g + (o.g - g) * u, blue: b + (o.b - b) * u) }
    }
    /// A shape at one moment: its place (from the logo's units to points) and its colour.
    struct Pose: Decodable {
        var m = CGAffineTransform.identity
        var colour = Colour("#000000")
        var letter = 0, clipped = false
        init(from decoder: Decoder) throws {
            var c = try decoder.unkeyedContainer()
            // Seven values are a wing of the kite; nine are a letter: its number first, and at the end 1 while it rises from behind the line.
            if c.count == 9 { letter = try c.decode(Int.self) }
            m.a = try c.decode(Double.self); m.b = try c.decode(Double.self)
            m.c = try c.decode(Double.self); m.d = try c.decode(Double.self)
            m.tx = try c.decode(Double.self); m.ty = try c.decode(Double.self)
            colour = try c.decode(Colour.self)
            if !c.isAtEnd { clipped = try c.decode(Int.self) == 1 }
        }
        func place(_ o: Pose, _ u: Double) -> CGAffineTransform {
            func mix(_ a: CGFloat, _ b: CGFloat) -> CGFloat { a + (b - a) * u }
            return CGAffineTransform(a: mix(m.a, o.m.a), b: mix(m.b, o.m.b), c: mix(m.c, o.m.c), d: mix(m.d, o.m.d), tx: mix(m.tx, o.m.tx), ty: mix(m.ty, o.m.ty))
        }
    }
    struct Moment: Decodable {
        /// The card it was made on: its size (x, y) and how far down it moved are used.
        var c: [Double]
        /// The two wings of the kite, its tail (an outline, in tenths of a point) and the tail's colour.
        var a: Pose, b: Pose, t: [Double], tc: Colour
        /// The kite: how opaque, how high over the card, how dark its shadow.
        var k: [Double]
        var l: [Pose]?
    }
    private struct File: Decodable {
        struct Shapes: Decodable { var a: String, b: String, letters: [String], baseline: Double }
        struct Card: Decodable { var centre: [Double] }
        var fps: Double, card: Card, shapes: Shapes, moments: [Moment]
    }

    private let moments: [Moment], fps: Double
    private let centre: CGPoint, baseline: CGFloat
    private let wings: (Path, Path), letters: [Path]

    init?(folder: URL? = Self.folder) {
        guard let folder, let data = try? Data(contentsOf: folder.appendingPathComponent("kitte-intro.json")),
              let file = try? JSONDecoder().decode(File.self, from: data), file.moments.count > Int(Self.leaves * file.fps) else { return nil }
        moments = file.moments
        fps = file.fps
        centre = CGPoint(x: file.card.centre[0], y: file.card.centre[1])
        baseline = file.shapes.baseline
        wings = (Self.path(file.shapes.a), Self.path(file.shapes.b))
        letters = file.shapes.letters.map(Self.path)
    }

    // The times of the sound, in seconds: the name is written (the island opens), the kite
    // sets off, it is in its place, and nothing of the intro is left.
    static let written = 2.75, leaves = 3.1, lands = 3.8, over = 4.15
    /// The middle of the kite, in the logo's units, as `KiteShape` centres it.
    private static let middle = CGPoint(x: 169, y: 137)

    private static func ease(_ x: Double) -> Double { let c = min(1, max(0, x)); return c * c * (3 - 2 * c) }

    /// Draws one moment.
    /// - Parameters:
    ///   - middle: the middle of the card, and `home` the middle of the kite in the island; `size` is its frame there.
    func draw(in context: GraphicsContext, middle card: CGPoint, scale: CGFloat, at time: Double, home: CGPoint, size: CGSize) {
        guard time < Self.over else { return }
        var stage = context
        stage.translateBy(x: card.x, y: card.y)
        stage.scaleBy(x: scale, y: scale)
        stage.translateBy(x: -centre.x, y: -centre.y)
        drawLetters(in: stage, at: min(time, Self.leaves), opacity: 1 - Self.ease((time - Self.leaves - 0.05) / 0.4))
        drawKite(in: stage, at: time, home: CGPoint(x: (home.x - card.x) / scale + centre.x, y: (home.y - card.y) / scale + centre.y),
                 homeScale: min(size.width / 350, size.height / 290) * 0.9 / scale)
    }

    private func at(_ time: Double) -> (m: Moment, n: Moment, u: Double) {
        let x = min(max(0, time * fps), Double(moments.count - 1)), i = Int(x)
        return (moments[i], moments[min(i + 1, moments.count - 1)], x - Double(i))
    }

    private func drawLetters(in stage: GraphicsContext, at time: Double, opacity: Double) {
        let (m, n, u) = at(time)
        guard let all = m.l, opacity > 0 else { return }
        func mix(_ a: Double, _ b: Double) -> Double { a + (b - a) * u }
        var g = stage
        g.opacity = opacity
        g.translateBy(x: centre.x, y: centre.y + mix(m.c[4], n.c[4]))
        g.scaleBy(x: mix(m.c[2], n.c[2]), y: mix(m.c[3], n.c[3]))
        g.translateBy(x: -centre.x, y: -centre.y)
        for l in all {
            let next = n.l?.first { $0.letter == l.letter } ?? l
            var h = g
            if l.clipped { h.clip(to: Path(CGRect(x: 0, y: 0, width: 4000, height: baseline))) }
            h.fill(letters[l.letter].applying(l.place(next, u)), with: .color(l.colour.mix(next.colour, u)))
        }
    }

    /// The flight was made to end in the middle of the notch, with the nose up. Here it bends to the
    /// kite's own place beside the notch, and there the kite comes to rest as the island draws it.
    private func drawKite(in stage: GraphicsContext, at time: Double, home: CGPoint, homeScale: CGFloat) {
        let (m, n, u) = at(time)
        func mix(_ a: CGFloat, _ b: CGFloat, _ q: Double) -> CGFloat { a + (b - a) * q }
        var a = m.a.place(n.a, u), b = m.b.place(n.b, u)
        var tail = Self.points(m.t, n.t, u)
        let bend = Self.ease((time - Self.leaves - 0.05) / 0.5), rest = Self.ease((time - 3.3) / (Self.lands - 3.3))
        if bend > 0 {
            let last = moments[moments.count - 1], still = moments[Int(Self.leaves * fps)]
            let end = Self.middle.applying(last.a.m), now = Self.middle.applying(a)
            let place = CGPoint(x: mix(now.x + (home.x - end.x) * bend, home.x, rest), y: mix(now.y + (home.y - end.y) * bend, home.y, rest))
            let angle = atan2(a.b, a.a)
            func settle(_ t: CGAffineTransform) -> CGAffineTransform {
                let flat = t.concatenating(CGAffineTransform(rotationAngle: -angle))
                var r = CGAffineTransform(a: mix(flat.a, homeScale, rest), b: mix(flat.b, 0, rest), c: mix(flat.c, 0, rest), d: mix(flat.d, homeScale, rest), tx: 0, ty: 0)
                    .concatenating(CGAffineTransform(rotationAngle: angle * (1 - rest)))
                let c = Self.middle.applying(r)
                (r.tx, r.ty) = (place.x - c.x, place.y - c.y)
                return r
            }
            // The tail trails behind, and hangs as in the logo when the kite rests.
            let back = a.inverted(), calm = Self.points(still.t, still.t, 0), home = still.a.m.inverted()
            (a, b) = (settle(a), settle(b))
            tail = zip(tail, calm).map { t, c in
                let t = t.applying(back), c = c.applying(home)
                return CGPoint(x: mix(t.x, c.x, rest), y: mix(t.y, c.y, rest)).applying(a)
            }
        }
        let shapes = [(outline(tail), m.tc, n.tc), (wings.0.applying(a), m.a.colour, n.a.colour), (wings.1.applying(b), m.b.colour, n.b.colour)]
        let high = mix(m.k[1], n.k[1], u)
        if high > 0.01, bend < 1 {
            var shadow = stage
            shadow.opacity = mix(m.k[2], n.k[2], u) * (1 - bend)
            shadow.translateBy(x: 7 * high, y: 20 * high)
            shadow.addFilter(.blur(radius: 2.4 + 11 * high))
            shadow.drawLayer { layer in for s in shapes { layer.fill(s.0, with: .color(Color(.sRGB, red: 0.08, green: 0.16, blue: 0.30))) } }
        }
        var g = stage
        g.opacity = 1 - Self.ease((time - Self.lands) / (Self.over - Self.lands))
        if rest > 0 { g.addFilter(.shadow(color: Color(hex: "#3A6BFF").opacity(0.8 * rest), radius: 7)) }
        g.drawLayer { layer in
            for s in shapes { layer.fill(s.0, with: .color(rest > 0 ? s.2.mix(Colour("#8FB0FF"), rest) : s.1.mix(s.2, u))) }
        }
    }

    private static func points(_ a: [Double], _ b: [Double], _ u: Double) -> [CGPoint] {
        stride(from: 0, to: a.count - 1, by: 2).map { CGPoint(x: (a[$0] + (b[$0] - a[$0]) * u) / 10, y: (a[$0 + 1] + (b[$0 + 1] - a[$0 + 1]) * u) / 10) }
    }

    /// The tail: down one side and back along the other, through the middles of the given points.
    private func outline(_ v: [CGPoint]) -> Path {
        let half = v.count / 2
        func side(_ from: Int) -> [CGPoint] { Array(v[from..<(from + half)]) }
        var p = Path()
        for (i, points) in [side(0), side(half)].enumerated() {
            if i == 0 { p.move(to: points[0]) } else { p.addLine(to: points[0]) }
            for j in 1..<(points.count - 1) {
                let end = CGPoint(x: (points[j].x + points[j + 1].x) / 2, y: (points[j].y + points[j + 1].y) / 2)
                p.addQuadCurve(to: j == points.count - 2 ? points[j + 1] : end, control: points[j])
            }
        }
        p.closeSubpath()
        return p
    }

    /// The commands of the official SVG files: M, L, Q, C, Z, all absolute.
    static func path(_ text: String) -> Path {
        var p = Path(), command: Character = "M", numbers: [Double] = [], word = ""
        func flushWord() { if let v = Double(word) { numbers.append(v) }; word = "" }
        func flush() {
            flushWord()
            var n = numbers[...]
            func point() -> CGPoint { defer { n = n.dropFirst(2) }; return CGPoint(x: n[n.startIndex], y: n[n.startIndex + 1]) }
            switch command {
            case "M": if n.count >= 2 { p.move(to: point()) }; while n.count >= 2 { p.addLine(to: point()) }
            case "L": while n.count >= 2 { p.addLine(to: point()) }
            case "Q": while n.count >= 4 { let c = point(); p.addQuadCurve(to: point(), control: c) }
            case "C": while n.count >= 6 { let c1 = point(), c2 = point(); p.addCurve(to: point(), control1: c1, control2: c2) }
            default: break
            }
            numbers = []
        }
        for ch in text {
            if "MLQCZ".contains(ch) {
                flush()
                command = ch
                if ch == "Z" { p.closeSubpath() }
            } else if ch == " " || ch == "," { flushWord() } else if ch == "-", !word.isEmpty { flushWord(); word = "-" } else { word.append(ch) }
        }
        flush()
        return p
    }
}
