import CoreGraphics
import Foundation

/// A correction of a drawing that is there already: only the parts it names
/// change, and everything else stays as the user knows it. A part is what
/// carries an id in the SVG, an element or a whole group.
public struct DrawingChange: Sendable {
    public struct Adjust: Sendable, Equatable {
        public var part: String
        public var move = CGVector.zero
        /// Around the middle of the part.
        public var scale = 1.0, turn = 0.0
        public var fill: Drawing.Ink?, stroke: Drawing.Ink?
    }

    public var remove: [String] = []
    public var adjust: [Adjust] = []
    /// New and rewritten parts, without the <svg> around them.
    public var svg = ""
    /// New parts go under this one (default: on top).
    public var under: String?
    /// A larger (or smaller) sheet, in the drawing's coordinates.
    public var sheet: CGRect?

    public init(_ input: JSONValue) {
        remove = input["remove"]?.arrayValue?.compactMap(\.stringValue) ?? []
        svg = input["svg"]?.stringValue ?? ""
        under = input["under"]?.stringValue
        if let r = input["sheet"]?.arrayValue?.compactMap(\.doubleValue), r.count == 4, r[2] - r[0] > 1, r[3] - r[1] > 1 {
            sheet = CGRect(x: r[0], y: r[1], width: r[2] - r[0], height: r[3] - r[1])
        }
        adjust = (input["adjust"]?.arrayValue ?? []).compactMap { a in
            guard let part = a["part"]?.stringValue else { return nil }
            var out = Adjust(part: part)
            if let m = a["move"]?.arrayValue?.compactMap(\.doubleValue), m.count == 2 { out.move = CGVector(dx: m[0], dy: m[1]) }
            if let s = a["scale"]?.doubleValue, s > 0 { out.scale = min(50, s) }
            out.turn = a["turn"]?.doubleValue ?? 0
            out.fill = a["fill"]?.stringValue.flatMap(SVGReader.color)
            out.stroke = a["stroke"]?.stringValue.flatMap(SVGReader.color)
            return out
        }
    }

    public var isEmpty: Bool { sheet == nil && remove.isEmpty && adjust.isEmpty && svg.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }
}

public extension Drawing {
    struct ChangeError: Error, Equatable { public var message: String }

    /// The parts by their names, in the order they lie on each other.
    var parts: [String] {
        var seen = Set<String>()
        return elements.flatMap(\.parts).filter { seen.insert($0).inserted }
    }

    /// Where a part is, in the drawing's own coordinates.
    func bounds(of part: String) -> CGRect? {
        let all = elements.filter { $0.parts.contains(part) }.map(\.shape)
        return all.isEmpty ? nil : all.dropFirst().reduce(all[0]) { $0.union($1) }
    }

    /// "head 60,40,140,120 · ear-left 62,30,84,66": for a brain that did not draw it itself.
    var partsText: String {
        parts.compactMap { p in bounds(of: p).map { "\(p) \(Int($0.minX)),\(Int($0.minY)),\(Int($0.maxX)),\(Int($0.maxY))" } }.joined(separator: " · ")
    }

    /// Its parts as they are now, whatever groups they were first written in.
    func settled() -> Drawing {
        var d = self
        for k in d.places.keys { d.places[k]!.transform = .identity }
        return d
    }

    /// The whole drawing written once more: what the pen draws is only what
    /// differs from `old`. nil: it is another picture.
    func differs(from old: Drawing) -> Set<Int>? {
        guard box == old.box else { return nil }
        func bare(_ e: Element) -> Element { var e = e; e.parts = []; return e }
        var left = old.elements.map(bare)
        let new = elements.indices.filter { i in
            guard let k = left.firstIndex(of: bare(elements[i])) else { return true }
            left.remove(at: k)
            return false
        }
        return new.count * 3 <= elements.count * 2 ? Set(new) : nil
    }

    /// The drawing after the change, and which of its elements the pen draws:
    /// the new and the rewritten ones. The others are the very same.
    func changed(_ c: DrawingChange) throws(ChangeError) -> (drawing: Drawing, pen: Set<Int>) {
        let known = Set(parts)
        let named = c.remove + c.adjust.map(\.part) + (c.under.map { [$0] } ?? [])
        if let wrong = named.first(where: { !known.contains($0) }) {
            throw ChangeError(message: "There is no part \"\(wrong)\" in it. " + (known.isEmpty ? "None of its parts has a name: draw it again with an id on every part." : "Its parts: \(partsText)"))
        }
        var out = self
        if let sheet = c.sheet { out.box = sheet }
        let written = c.svg.isEmpty ? [] : out.write(c.svg)
        if !c.svg.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty, written.isEmpty { throw ChangeError(message: "There is no shape in svg: give the new or changed elements, each with its id.") }
        let owners = Set(written.compactMap(\.owner))
        // (One that is removed and written anew keeps its place.)
        let gone = Set(c.remove).subtracting(owners)
        var now = out.elements.filter { gone.isDisjoint(with: $0.parts) }.map { (element: $0, new: false) }
        for a in c.adjust {
            guard let box = bounds(of: a.part) else { continue }
            let t = CGAffineTransform(translationX: -box.midX, y: -box.midY).concatenating(CGAffineTransform(scaleX: a.scale, y: a.scale))
                .concatenating(CGAffineTransform(rotationAngle: a.turn * .pi / 180)).concatenating(CGAffineTransform(translationX: box.midX + a.move.dx, y: box.midY + a.move.dy))
            for i in now.indices where now[i].element.parts.contains(a.part) { now[i].element.adjust(t, by: a) }
            // What is written of it later comes with this move.
            for (k, place) in out.places where k == a.part || place.parts.contains(a.part) { out.places[k]!.transform = place.transform.concatenating(t) }
        }
        var loose: [(element: Element, new: Bool)] = [], placed = Set<String>()
        for w in written {
            guard let p = w.owner, let at = now.firstIndex(where: { $0.element.parts.contains(p) && !$0.new }) ?? (placed.contains(p) ? 0 : nil) else { loose.append((w.element, true)); continue }
            guard placed.insert(p).inserted else { continue }
            now.removeAll { $0.element.parts.contains(p) && !$0.new }
            now.insert(contentsOf: written.filter { $0.owner == p }.map { ($0.element, true) }, at: min(at, now.count))
        }
        let place = c.under.flatMap { u in now.firstIndex { $0.element.parts.contains(u) } } ?? now.count
        now.insert(contentsOf: loose, at: place)
        guard !now.isEmpty else { throw ChangeError(message: "Nothing would be left of it: close it with clear_cards instead.") }
        out.elements = now.prefix(SVGReader.most).map(\.element)
        return (out, Set(now.indices.filter { now[$0].new && $0 < SVGReader.most }))
    }

    /// Reads parts as if they were written in this drawing, each in its old place.
    private mutating func write(_ svg: String) -> [(element: Element, owner: String?)] {
        var reader = SVGReader(svg, in: self)
        guard let p = reader.read() else { return [] }
        places = p.places
        defs = p.defs
        return Array(zip(p.elements, reader.owners))
    }
}

extension Drawing.Element {
    /// The room it takes, words by their usual width.
    var shape: CGRect {
        guard let w = words else { return SVGReader.bounds(path) }
        let wide = Double(w.text.count) * w.size * 0.55
        let x = w.anchor == .start ? w.at.x : w.anchor == .middle ? w.at.x - wide / 2 : w.at.x - wide
        return CGRect(x: x, y: w.at.y - w.size * 0.8, width: wide, height: w.size)
    }

    mutating func adjust(_ t: CGAffineTransform, by a: DrawingChange.Adjust) {
        path = path.map { SVGReader.apply(t, $0) }
        if var w = words {
            w.at = w.at.applying(t)
            w.size = min(400, max(1, w.size * a.scale))
            words = w
        }
        if a.scale != 1 {
            width *= a.scale
            dash = dash.map { $0 * a.scale }
        }
        func moved(_ p: Drawing.Paint?) -> Drawing.Paint? {
            switch p {
            case .linear(let s, let from, let to): .linear(s, from: from.applying(t), to: to.applying(t))
            case .radial(let s, let c, let r): .radial(s, center: c.applying(t), radius: r * a.scale)
            default: p
            }
        }
        // (A shape without a fill stays a line.)
        fill = fill == nil ? nil : a.fill.map { .ink($0) } ?? moved(fill)
        stroke = stroke == nil ? nil : a.stroke.map { .ink($0) } ?? moved(stroke)
    }
}
