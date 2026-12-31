import CoreGraphics
import Foundation

/// A drawing as a list of strokes and fills, in the order they are drawn.
/// The model writes it as SVG; `init(svg:)` also reads one that is still
/// being written, up to its last whole element, so Kitte can draw along.
public struct Drawing: Sendable, Equatable {
    public enum Step: Sendable, Equatable {
        case move(CGPoint), line(CGPoint), curve(CGPoint, CGPoint, CGPoint), close
    }

    public struct Ink: Sendable, Equatable {
        /// nil: the ink of the paper it is on ("currentColor").
        public var hex: String?
        public var alpha: Double
    }

    public enum Paint: Sendable, Equatable {
        case ink(Ink)
        case linear([Stop], from: CGPoint, to: CGPoint)
        case radial([Stop], center: CGPoint, radius: Double)
    }

    public struct Stop: Sendable, Equatable {
        public var at: Double
        public var ink: Ink
    }

    public struct Words: Sendable, Equatable {
        public enum Anchor: Sendable { case start, middle, end }
        public var text: String
        /// On the baseline.
        public var at: CGPoint
        public var size: Double
        public var bold: Bool
        public var anchor: Anchor
        /// As it was written, one name or several (`Fonts.family`).
        public var font: String?
    }

    public struct Element: Sendable, Equatable {
        public var path: [Step] = []
        public var words: Words?
        public var fill: Paint?
        public var stroke: Paint?
        public var width: Double = 1
        public var roundCap = true, roundJoin = true
        public var dash: [Double] = []
        public var opacity: Double = 1
        public var evenOdd = false
        /// The ids it was written in, from the outermost group to its own.
        public var parts: [String] = []
    }

    /// The drawing's own coordinates.
    public var box: CGRect
    public var elements: [Element]
    /// The whole drawing is written.
    public var complete: Bool
    /// For a later change (DrawingChange.swift): how each part was written
    /// (its group's colours and place; "" is the whole sheet), and the gradients.
    var places: [String: SVGReader.Style] = [:]
    var defs = ""

    public init(box: CGRect, elements: [Element], complete: Bool = true) {
        self.box = box
        self.elements = elements
        self.complete = complete
    }

    /// nil until the opening tag with its size is there.
    public init?(svg: String) {
        var reader = SVGReader(svg)
        guard let p = reader.read() else { return nil }
        self = p
    }
}

/// Reads the part of SVG that drawings are made of. Anything else in it
/// (scripts, links, images, filters) is skipped.
struct SVGReader {
    struct Style: Sendable, Equatable {
        var fill: String? = "black", stroke: String?
        var fillAlpha = 1.0, strokeAlpha = 1.0, opacity = 1.0, width = 1.0
        var cap = "", join = "", dash: [Double] = [], evenOdd = false
        var fontSize = 16.0, bold = false, anchor = Drawing.Words.Anchor.start, font: String?
        var transform = CGAffineTransform.identity
        var parts: [String] = []
        /// The known part that is written anew here.
        var owner: String?
    }
    private struct Gradient {
        var radial = false
        var attributes: [String: String] = [:]
        var stops: [Drawing.Stop] = []
    }

    private let s: [Character]
    private var i = 0
    private var stack = [Style()]
    private var gradients: [String: Gradient] = [:]
    private var openGradient: String?
    private var box: CGRect?
    private var out: [Drawing.Element] = []
    /// Which known part each of them belongs to, when a drawing is changed.
    private(set) var owners: [String?] = []
    private var places: [String: Style] = [:]
    private var defs = ""
    private var defsFrom: Int?
    /// The drawing that is being changed.
    private var old: [String: Style]?
    /// Text waiting for its closing tag.
    private var words: (style: Style, at: CGPoint, text: String)?
    static let most = 600

    init(_ svg: String) { s = Array(svg) }

    /// Parts for a drawing that is there.
    init(_ svg: String, in d: Drawing) {
        s = Array("<svg viewBox='\(d.box.minX) \(d.box.minY) \(d.box.width) \(d.box.height)'>" + d.defs + svg + "</svg>")
        old = d.places
        places = d.places
    }

    mutating func read() -> Drawing? {
        var ended = false
        while i < s.count, out.count < Self.most {
            guard s[i] == "<" else {
                if words != nil { words!.text.append(s[i]) }
                i += 1
                continue
            }
            if starts("<!--") {
                guard let end = find("-->") else { break }
                i = end; continue
            }
            guard let close = tagEnd() else { break } // still being written
            let tag = String(s[(i + 1)..<close]), from = i
            i = close + 1
            if tag.hasPrefix("?") || tag.hasPrefix("!") { continue }
            if tag.hasPrefix("/") {
                let name = tag.dropFirst().trimmingCharacters(in: .whitespaces)
                switch name {
                case "svg": ended = true
                case "g", "a": if stack.count > 1 { stack.removeLast() }
                case "text": endWords()
                case "linearGradient", "radialGradient":
                    openGradient = nil
                    if let f = defsFrom { defs += String(s[f..<i]); defsFrom = nil }
                default: break
                }
                if ended { break }
                continue
            }
            if tag.hasPrefix("linearGradient") || tag.hasPrefix("radialGradient") {
                if tag.hasSuffix("/") { defs += String(s[from..<i]) } else { defsFrom = from }
            }
            open(tag)
        }
        guard let box else { return nil }
        var d = Drawing(box: box, elements: out, complete: ended)
        d.places = places
        d.defs = defs
        return d
    }

    // MARK: Tags

    private func starts(_ t: String) -> Bool {
        let c = Array(t)
        return i + c.count <= s.count && Array(s[i..<(i + c.count)]) == c
    }

    /// The index after `t`, from here.
    private func find(_ t: String) -> Int? {
        let c = Array(t)
        var j = i
        while j + c.count <= s.count {
            if s[j] == c[0], Array(s[j..<(j + c.count)]) == c { return j + c.count }
            j += 1
        }
        return nil
    }

    private func tagEnd() -> Int? {
        var quote: Character?
        var j = i + 1
        while j < s.count {
            if let q = quote { if s[j] == q { quote = nil } } else if s[j] == "\"" || s[j] == "'" { quote = s[j] } else if s[j] == ">" { return j }
            j += 1
        }
        return nil
    }

    private static func attributes(_ tag: String) -> (name: String, [String: String]) {
        var body = tag[...]
        if body.hasSuffix("/") { body.removeLast() }
        let name = body.prefix { !$0.isWhitespace }
        body = body.dropFirst(name.count)
        var out: [String: String] = [:]
        while let eq = body.firstIndex(of: "=") {
            let key = body[..<eq].trimmingCharacters(in: .whitespacesAndNewlines)
            let rest = body[body.index(after: eq)...].drop { $0.isWhitespace }
            guard let q = rest.first, q == "\"" || q == "'" else { break }
            let value = rest.dropFirst().prefix { $0 != q }
            out[key] = String(value)
            body = rest.dropFirst(value.count + 2)
        }
        // style="fill:red; stroke:blue" says the same as the attributes, louder.
        for part in (out["style"] ?? "").split(separator: ";") {
            let kv = part.split(separator: ":", maxSplits: 1).map { $0.trimmingCharacters(in: .whitespaces) }
            if kv.count == 2 { out[kv[0]] = kv[1] }
        }
        return (String(name), out)
    }

    private mutating func open(_ tag: String) {
        let (name, a) = Self.attributes(tag)
        let alone = tag.hasSuffix("/")
        func n(_ key: String, _ d: Double = 0) -> Double { Self.number(a[key]) ?? d }
        switch name {
        case "svg":
            guard box == nil else { return }
            let v = Self.numbers(a["viewBox"] ?? "")
            if v.count == 4, v[2] > 0, v[3] > 0 { box = CGRect(x: v[0], y: v[1], width: v[2], height: v[3]) }
            else { box = CGRect(x: 0, y: 0, width: max(1, n("width", 400)), height: max(1, n("height", 400))) }
            // (The sheet's own id names no part.)
            stack = [old?[""] ?? styled(a.filter { $0.key != "id" })]
            places[""] = stack[0]
        case "g", "a": if !alone { stack.append(styled(a)) }
        case "clipPath", "mask", "filter", "symbol", "pattern", "marker", "style", "script", "foreignObject", "title", "desc", "metadata":
            guard !alone else { return }
            // Not drawn: go on after it (or stop here until it is written).
            i = find("</\(name)>") ?? s.count
        case "linearGradient", "radialGradient":
            guard let id = a["id"] else { return }
            gradients[id] = Gradient(radial: name == "radialGradient", attributes: a, stops: a["href"].flatMap { gradients[String($0.dropFirst())]?.stops } ?? [])
            openGradient = alone ? nil : id
        case "stop":
            guard let id = openGradient, let c = Self.color(a["stop-color"] ?? "black") else { return }
            let at = a["offset"].map { $0.hasSuffix("%") ? (Self.number($0) ?? 0) / 100 : (Self.number($0) ?? 0) } ?? 0
            gradients[id]?.stops.append(.init(at: min(1, max(0, at)), ink: .init(hex: c.hex, alpha: c.alpha * n("stop-opacity", 1))))
        case "path": add(Self.path(a["d"] ?? ""), a)
        case "rect":
            let w = n("width"), h = n("height")
            guard w > 0, h > 0 else { return }
            let r = min(max(n("rx", n("ry")), 0), min(w, h) / 2)
            add(Self.rounded(CGRect(x: n("x"), y: n("y"), width: w, height: h), r), a)
        case "circle": add(Self.ellipse(n("cx"), n("cy"), n("r"), n("r")), a)
        case "ellipse": add(Self.ellipse(n("cx"), n("cy"), n("rx"), n("ry")), a)
        case "line": add([.move(CGPoint(x: n("x1"), y: n("y1"))), .line(CGPoint(x: n("x2"), y: n("y2")))], a)
        case "polyline", "polygon":
            let v = Self.numbers(a["points"] ?? "")
            guard v.count >= 4 else { return }
            var steps: [Drawing.Step] = stride(from: 0, to: v.count - 1, by: 2).map { k in k == 0 ? .move(CGPoint(x: v[0], y: v[1])) : .line(CGPoint(x: v[k], y: v[k + 1])) }
            if name == "polygon" { steps.append(.close) }
            add(steps, a)
        case "text": if !alone { words = (styled(a), CGPoint(x: n("x"), y: n("y")), "") }
        default: break
        }
    }

    private mutating func styled(_ a: [String: String]) -> Style {
        var t = stack.last ?? Style()
        if let id = a["id"], !id.isEmpty {
            // Written anew: in the group, the colours and the place it had.
            if t.owner == nil, let was = old?[id] { t = was; t.owner = id } else if !t.parts.contains(id) { places[id] = t; places[id]!.owner = nil }
            t.parts.append(id)
        }
        if let v = a["fill"] { t.fill = v == "none" ? nil : v }
        if let v = a["stroke"] { t.stroke = v == "none" ? nil : v }
        if let v = Self.number(a["fill-opacity"]) { t.fillAlpha = v }
        if let v = Self.number(a["stroke-opacity"]) { t.strokeAlpha = v }
        if let v = Self.number(a["opacity"]) { t.opacity *= v }
        if let v = Self.number(a["stroke-width"]) { t.width = v }
        if let v = a["stroke-linecap"] { t.cap = v }
        if let v = a["stroke-linejoin"] { t.join = v }
        if let v = a["stroke-dasharray"] { t.dash = v == "none" ? [] : Self.numbers(v).filter { $0 >= 0 } }
        if let v = a["fill-rule"] { t.evenOdd = v == "evenodd" }
        if let v = Self.number(a["font-size"]) { t.fontSize = v }
        if let v = a["font-weight"] { t.bold = v == "bold" || (Double(v) ?? 400) >= 600 }
        if let v = a["font-family"] { t.font = v }
        if let v = a["text-anchor"] { t.anchor = v == "middle" ? .middle : v == "end" ? .end : .start }
        if let v = a["transform"] { t.transform = Self.transform(v).concatenating(t.transform) }
        return t
    }

    private mutating func add(_ steps: [Drawing.Step], _ a: [String: String]) {
        guard steps.count > 1 else { return }
        let t = styled(a)
        let own = Self.bounds(steps)
        let path = steps.map { Self.apply(t.transform, $0) }
        var e = Drawing.Element(path: path)
        e.fill = paint(t.fill, t.fillAlpha, own, t.transform)
        e.stroke = t.width > 0 ? paint(t.stroke, t.strokeAlpha, own, t.transform) : nil
        guard e.fill != nil || e.stroke != nil, t.opacity > 0 else { return }
        let grown = sqrt(abs(t.transform.a * t.transform.d - t.transform.b * t.transform.c))
        e.width = t.width * grown
        // (Dashes too small to be seen make a whole line: hundreds of thousands of them hold up the drawing.)
        e.dash = t.dash.reduce(0, +) / Double(max(1, t.dash.count)) * grown >= 0.25 ? t.dash.map { $0 * grown } : []
        e.roundCap = t.cap != "butt" && t.cap != "square"
        e.roundJoin = t.join != "miter" && t.join != "bevel"
        e.opacity = min(1, t.opacity)
        e.evenOdd = t.evenOdd
        e.parts = t.parts
        out.append(e)
        owners.append(t.owner)
    }

    private mutating func endWords() {
        guard let w = words else { return }
        words = nil
        let text = w.text.split(whereSeparator: \.isWhitespace).joined(separator: " ")
            .replacingOccurrences(of: "&lt;", with: "<").replacingOccurrences(of: "&gt;", with: ">")
            .replacingOccurrences(of: "&quot;", with: "\"").replacingOccurrences(of: "&#39;", with: "'").replacingOccurrences(of: "&amp;", with: "&")
        guard !text.isEmpty else { return }
        let t = w.style, grown = sqrt(abs(t.transform.a * t.transform.d - t.transform.b * t.transform.c))
        var e = Drawing.Element()
        e.words = .init(text: text, at: w.at.applying(t.transform), size: min(400, max(1, t.fontSize * grown)), bold: t.bold, anchor: t.anchor, font: t.font)
        e.fill = paint(t.fill, t.fillAlpha, CGRect(origin: w.at, size: CGSize(width: 1, height: 1)), t.transform)
        e.opacity = min(1, t.opacity)
        e.parts = t.parts
        out.append(e)
        owners.append(t.owner)
    }

    // MARK: Colours

    private func paint(_ value: String?, _ alpha: Double, _ box: CGRect, _ t: CGAffineTransform) -> Drawing.Paint? {
        guard let value else { return nil }
        if value.hasPrefix("url("), let from = value.firstIndex(of: "#"), let to = value.firstIndex(of: ")") {
            let id = value[value.index(after: from)..<to].trimmingCharacters(in: CharacterSet(charactersIn: "\"' "))
            guard let g = gradients[id], let last = g.stops.last else { return nil }
            let stops = g.stops.map { Drawing.Stop(at: $0.at, ink: .init(hex: $0.ink.hex, alpha: $0.ink.alpha * alpha)) }
            if stops.count == 1 { return .ink(.init(hex: last.ink.hex, alpha: last.ink.alpha * alpha)) }
            let absolute = g.attributes["gradientUnits"] == "userSpaceOnUse"
            func n(_ key: String, _ d: Double) -> Double {
                guard let v = g.attributes[key], let x = Self.number(v) else { return d }
                return v.hasSuffix("%") ? x / 100 : x
            }
            func place(_ x: Double, _ y: Double) -> CGPoint {
                (absolute ? CGPoint(x: x, y: y) : CGPoint(x: box.minX + x * box.width, y: box.minY + y * box.height)).applying(t)
            }
            if g.radial {
                let c = place(n("cx", 0.5), n("cy", 0.5)), r = n("r", 0.5)
                let edge = place(n("cx", 0.5) + r, n("cy", 0.5)), low = place(n("cx", 0.5), n("cy", 0.5) + r)
                return .radial(stops, center: c, radius: max(0.01, max(hypot(edge.x - c.x, edge.y - c.y), hypot(low.x - c.x, low.y - c.y))))
            }
            return .linear(stops, from: place(n("x1", 0), n("y1", 0)), to: place(n("x2", 1), n("y2", 0)))
        }
        guard let c = Self.color(value), c.alpha * alpha > 0 else { return nil }
        return .ink(.init(hex: c.hex, alpha: c.alpha * alpha))
    }

    static func color(_ value: String) -> Drawing.Ink? {
        let v = value.trimmingCharacters(in: .whitespaces).lowercased()
        if v == "currentcolor" { return .init(hex: nil, alpha: 1) }
        if v == "none" || v == "transparent" { return nil }
        if v.hasPrefix("rgb") || v.hasPrefix("hsl") {
            let n = numbers(v.drop { $0 != "(" }.filter { $0 != "(" && $0 != ")" && $0 != "/" && $0 != "%" }.description)
            guard n.count >= 3 else { return nil }
            var rgb = Array(n.prefix(3))
            if v.hasPrefix("hsl") {
                let s = n[1] / 100, l = n[2] / 100, c = s * min(l, 1 - l)
                rgb = [0, 8, 4].map { k in
                    let m = (k + n[0] / 30).truncatingRemainder(dividingBy: 12)
                    return 255 * (l - c * max(-1, min(m - 3, 9 - m, 1)))
                }
            } else if v.contains("%") { rgb = rgb.map { $0 * 2.55 } }
            let hex = "#" + rgb.map { String(format: "%02X", Int(min(255, max(0, $0.rounded())))) }.joined()
            return .init(hex: hex, alpha: n.count > 3 ? min(1, max(0, n[3])) : 1)
        }
        if v.hasPrefix("#"), v.count == 9, let a = UInt8(v.suffix(2), radix: 16) {
            return .init(hex: ScreenCard.color(v), alpha: Double(a) / 255)
        }
        if let hex = more[v] { return .init(hex: hex, alpha: 1) }
        return .init(hex: ScreenCard.color(v) ?? "#000000", alpha: 1)
    }

    /// CSS names that drawings use and cards do not know.
    private static let more = [
        "tan": "#D2B48C", "beige": "#F5F5DC", "ivory": "#FFFFF0", "gold": "#FFD700", "goldenrod": "#DAA520", "orange": "#FFA500", "darkorange": "#FF8C00",
        "coral": "#FF7F50", "tomato": "#FF6347", "salmon": "#FA8072", "crimson": "#DC143C", "maroon": "#800000", "brown": "#A52A2A", "sienna": "#A0522D",
        "saddlebrown": "#8B4513", "chocolate": "#D2691E", "peru": "#CD853F", "wheat": "#F5DEB3", "khaki": "#F0E68C", "olive": "#808000",
        "darkgreen": "#006400", "forestgreen": "#228B22", "seagreen": "#2E8B57", "limegreen": "#32CD32", "lightgreen": "#90EE90", "teal": "#008080",
        "turquoise": "#40E0D0", "skyblue": "#87CEEB", "lightblue": "#ADD8E6", "steelblue": "#4682B4", "royalblue": "#4169E1", "navy": "#000080",
        "darkblue": "#00008B", "indigo": "#4B0082", "violet": "#EE82EE", "plum": "#DDA0DD", "lavender": "#E6E6FA", "hotpink": "#FF69B4", "lightpink": "#FFB6C1",
        "silver": "#C0C0C0", "lightgray": "#D3D3D3", "lightgrey": "#D3D3D3", "darkgray": "#A9A9A9", "darkgrey": "#A9A9A9", "dimgray": "#696969",
        "slategray": "#708090", "whitesmoke": "#F5F5F5", "snow": "#FFFAFA", "peachpuff": "#FFDAB9", "bisque": "#FFE4C4", "linen": "#FAF0E6",
    ]

    // MARK: Numbers and shapes

    /// A number that can be drawn with, and turned into a whole one.
    static func sane(_ v: Double) -> Double { v.isFinite ? min(1e6, max(-1e6, v)) : 0 }

    /// Whether `color` really knows it, and does not just take black.
    static func known(_ value: String) -> Bool {
        let v = value.trimmingCharacters(in: .whitespaces).lowercased()
        return v == "currentcolor" || v.hasPrefix("rgb") || v.hasPrefix("hsl") || more[v] != nil || ScreenCard.color(v) != nil
    }

    static func number(_ v: String?) -> Double? { v.flatMap { numbers($0).first } }

    /// "10-5.5.3 1e2" is four numbers: SVG lets them touch.
    static func numbers(_ v: String) -> [Double] {
        var scan = Scan(v)
        var out: [Double] = []
        while !scan.atEnd { if let n = scan.number() { out.append(n) } else { scan.skip() } }
        return out
    }

    private struct Scan {
        private let u: [UInt8]
        private var i = 0
        init(_ v: String) { u = Array(v.utf8) }
        mutating func gap() { while i < u.count, u[i] <= 32 || u[i] == 44 { i += 1 } }
        var atEnd: Bool { mutating get { gap(); return i >= u.count } }
        mutating func skip() { i += 1 }

        mutating func letter() -> Character? {
            gap()
            guard i < u.count, (65...90).contains(u[i]) || (97...122).contains(u[i]) else { return nil }
            defer { i += 1 }
            return Character(UnicodeScalar(u[i]))
        }

        /// One digit: the flags of an arc may touch what follows.
        mutating func flag() -> Double? {
            gap()
            guard i < u.count, u[i] == 48 || u[i] == 49 else { return nil }
            defer { i += 1 }
            return Double(u[i] - 48)
        }

        mutating func number() -> Double? {
            gap()
            var j = i, digits = false, dot = false
            if j < u.count, u[j] == 43 || u[j] == 45 { j += 1 }
            while j < u.count {
                if (48...57).contains(u[j]) { digits = true } else if u[j] == 46, !dot { dot = true } else { break }
                j += 1
            }
            guard digits else { return nil }
            if j + 1 < u.count, u[j] == 101 || u[j] == 69 {
                var k = j + 1
                if u[k] == 43 || u[k] == 45 { k += 1 }
                if k < u.count, (48...57).contains(u[k]) {
                    while k < u.count, (48...57).contains(u[k]) { k += 1 }
                    j = k
                }
            }
            defer { i = j }
            return Double(String(decoding: u[i..<j], as: UTF8.self)).flatMap { $0.isFinite ? min(1e6, max(-1e6, $0)) : nil }
        }
    }

    static func path(_ d: String) -> [Drawing.Step] {
        var scan = Scan(d), out: [Drawing.Step] = []
        var at = CGPoint.zero, start = CGPoint.zero
        /// The last control point, for the smooth commands.
        var cubic: CGPoint?, quad: CGPoint?
        var command: Character = " "
        func off(_ p: CGPoint, _ rel: Bool) -> CGPoint { rel ? CGPoint(x: at.x + p.x, y: at.y + p.y) : p }
        while !scan.atEnd {
            if let c = scan.letter() { command = c } else if command == " " { return out }
            let rel = command.isLowercase
            func point() -> CGPoint? {
                guard let x = scan.number(), let y = scan.number() else { return nil }
                return off(CGPoint(x: x, y: y), rel)
            }
            func quadTo(_ c: CGPoint, _ p: CGPoint) {
                out.append(.curve(CGPoint(x: at.x + (c.x - at.x) * 2 / 3, y: at.y + (c.y - at.y) * 2 / 3), CGPoint(x: p.x + (c.x - p.x) * 2 / 3, y: p.y + (c.y - p.y) * 2 / 3), p))
                at = p; quad = c; cubic = nil
            }
            func mirrored(_ c: CGPoint?) -> CGPoint { c.map { CGPoint(x: 2 * at.x - $0.x, y: 2 * at.y - $0.y) } ?? at }
            switch command.uppercased() {
            case "M":
                guard let p = point() else { return out }
                out.append(.move(p)); at = p; start = p
                command = rel ? "l" : "L" // more points are lines
                cubic = nil; quad = nil
            case "L":
                guard let p = point() else { return out }
                out.append(.line(p)); at = p; cubic = nil; quad = nil
            case "H":
                guard let x = scan.number() else { return out }
                at.x = rel ? at.x + x : x
                out.append(.line(at)); cubic = nil; quad = nil
            case "V":
                guard let y = scan.number() else { return out }
                at.y = rel ? at.y + y : y
                out.append(.line(at)); cubic = nil; quad = nil
            case "C":
                guard let a = point(), let b = point(), let p = point() else { return out }
                out.append(.curve(a, b, p)); at = p; cubic = b; quad = nil
            case "S":
                let a = mirrored(cubic)
                guard let b = point(), let p = point() else { return out }
                out.append(.curve(a, b, p)); at = p; cubic = b; quad = nil
            case "Q":
                guard let c = point(), let p = point() else { return out }
                quadTo(c, p)
            case "T":
                let c = mirrored(quad)
                guard let p = point() else { return out }
                quadTo(c, p)
            case "A":
                guard let rx = scan.number(), let ry = scan.number(), let turn = scan.number(), let large = scan.flag(), let sweep = scan.flag(), let p = point() else { return out }
                out += arc(from: at, to: p, rx: abs(rx), ry: abs(ry), turn: turn * .pi / 180, large: large == 1, sweep: sweep == 1)
                at = p; cubic = nil; quad = nil
            case "Z":
                out.append(.close); at = start; cubic = nil; quad = nil
                command = " "
            default: return out
            }
        }
        return out
    }

    /// An arc as curves of at most a quarter turn each (SVG 2, appendix B.2.4).
    static func arc(from a: CGPoint, to b: CGPoint, rx: Double, ry: Double, turn: Double, large: Bool, sweep: Bool) -> [Drawing.Step] {
        guard rx > 0, ry > 0, a != b else { return [.line(b)] }
        let c = cos(turn), s = sin(turn)
        let hx = (a.x - b.x) / 2, hy = (a.y - b.y) / 2
        let x = c * hx + s * hy, y = -s * hx + c * hy
        var rx = rx, ry = ry
        let need = x * x / (rx * rx) + y * y / (ry * ry)
        if need > 1 { rx *= sqrt(need); ry *= sqrt(need) }
        let under = rx * rx * y * y + ry * ry * x * x
        let k = (large == sweep ? -1.0 : 1.0) * sqrt(max(0, (rx * rx * ry * ry - under) / under))
        let mx = k * rx * y / ry, my = -k * ry * x / rx
        let center = CGPoint(x: c * mx - s * my + (a.x + b.x) / 2, y: s * mx + c * my + (a.y + b.y) / 2)
        let first = atan2((y - my) / ry, (x - mx) / rx)
        var sweepBy = atan2((-y - my) / ry, (-x - mx) / rx) - first
        if sweep, sweepBy < 0 { sweepBy += 2 * .pi } else if !sweep, sweepBy > 0 { sweepBy -= 2 * .pi }
        let count = max(1, Int((abs(sweepBy) / (.pi / 2)).rounded(.up)))
        let part = sweepBy / Double(count), reach = 4 / 3 * tan(part / 4)
        func on(_ t: Double, _ along: Double) -> CGPoint {
            let px = rx * (cos(t) - along * sin(t)), py = ry * (sin(t) + along * cos(t))
            return CGPoint(x: center.x + c * px - s * py, y: center.y + s * px + c * py)
        }
        return (0..<count).map { n in
            let t = first + Double(n) * part
            return .curve(on(t, reach), on(t + part, -reach), n == count - 1 ? b : on(t + part, 0))
        }
    }

    static func ellipse(_ cx: Double, _ cy: Double, _ rx: Double, _ ry: Double) -> [Drawing.Step] {
        guard rx > 0, ry > 0 else { return [] }
        let l = CGPoint(x: cx - rx, y: cy), r = CGPoint(x: cx + rx, y: cy)
        return [.move(l)] + arc(from: l, to: r, rx: rx, ry: ry, turn: 0, large: false, sweep: true) + arc(from: r, to: l, rx: rx, ry: ry, turn: 0, large: false, sweep: true) + [.close]
    }

    static func rounded(_ r: CGRect, _ c: Double) -> [Drawing.Step] {
        func p(_ x: Double, _ y: Double) -> CGPoint { CGPoint(x: x, y: y) }
        guard c > 0 else { return [.move(p(r.minX, r.minY)), .line(p(r.maxX, r.minY)), .line(p(r.maxX, r.maxY)), .line(p(r.minX, r.maxY)), .close] }
        func corner(_ a: CGPoint, _ b: CGPoint) -> [Drawing.Step] { arc(from: a, to: b, rx: c, ry: c, turn: 0, large: false, sweep: true) }
        return [.move(p(r.minX + c, r.minY)), .line(p(r.maxX - c, r.minY))] + corner(p(r.maxX - c, r.minY), p(r.maxX, r.minY + c))
            + [.line(p(r.maxX, r.maxY - c))] + corner(p(r.maxX, r.maxY - c), p(r.maxX - c, r.maxY))
            + [.line(p(r.minX + c, r.maxY))] + corner(p(r.minX + c, r.maxY), p(r.minX, r.maxY - c))
            + [.line(p(r.minX, r.minY + c))] + corner(p(r.minX, r.minY + c), p(r.minX + c, r.minY)) + [.close]
    }

    static func apply(_ t: CGAffineTransform, _ s: Drawing.Step) -> Drawing.Step {
        switch s {
        case .move(let p): .move(p.applying(t))
        case .line(let p): .line(p.applying(t))
        case .curve(let a, let b, let p): .curve(a.applying(t), b.applying(t), p.applying(t))
        case .close: .close
        }
    }

    static func bounds(_ steps: [Drawing.Step]) -> CGRect {
        var xs: [Double] = [], ys: [Double] = []
        func take(_ p: CGPoint) { xs.append(p.x); ys.append(p.y) }
        for s in steps {
            switch s {
            case .move(let p), .line(let p): take(p)
            case .curve(let a, let b, let p): take(a); take(b); take(p)
            case .close: break
            }
        }
        guard let x = xs.min(), let y = ys.min() else { return .zero }
        return CGRect(x: x, y: y, width: xs.max()! - x, height: ys.max()! - y)
    }

    static func transform(_ v: String) -> CGAffineTransform {
        var out = CGAffineTransform.identity
        for part in v.split(separator: ")") {
            guard let open = part.firstIndex(of: "(") else { continue }
            let n = numbers(String(part[part.index(after: open)...]))
            guard let x = n.first else { continue }
            let y = n.count > 1 ? n[1] : nil
            let t: CGAffineTransform
            switch part[..<open].trimmingCharacters(in: CharacterSet(charactersIn: " ,\n\t")) {
            case "translate": t = .init(translationX: x, y: y ?? 0)
            case "scale": t = .init(scaleX: x, y: y ?? x)
            case "rotate":
                let c = n.count >= 3 ? CGPoint(x: n[1], y: n[2]) : .zero
                t = CGAffineTransform(translationX: c.x, y: c.y).rotated(by: x * .pi / 180).translatedBy(x: -c.x, y: -c.y)
            case "skewX": t = .init(a: 1, b: 0, c: tan(x * .pi / 180), d: 1, tx: 0, ty: 0)
            case "skewY": t = .init(a: 1, b: tan(x * .pi / 180), c: 0, d: 1, tx: 0, ty: 0)
            case "matrix" where n.count >= 6: t = .init(a: n[0], b: n[1], c: n[2], d: n[3], tx: n[4], ty: n[5])
            default: continue
            }
            out = t.concatenating(out) // the last one written is applied first
        }
        return out
    }
}

// MARK: - Drawing it

public extension Drawing.Element {
    /// How far the pen travels, in the drawing's own units.
    var length: Double {
        if let words { return Double(words.text.count) * words.size * 0.6 }
        var total = 0.0, at = CGPoint.zero, start = CGPoint.zero
        func to(_ p: CGPoint) { total += hypot(p.x - at.x, p.y - at.y); at = p }
        for step in path {
            switch step {
            case .move(let p): at = p; start = p
            case .line(let p): to(p)
            case .curve(let a, let b, let p):
                let from = at
                for k in 1...8 {
                    let t = Double(k) / 8, u = 1 - t
                    let w = (u * u * u, 3 * u * u * t, 3 * u * t * t, t * t * t)
                    to(CGPoint(x: w.0 * from.x + w.1 * a.x + w.2 * b.x + w.3 * p.x, y: w.0 * from.y + w.1 * a.y + w.2 * b.y + w.3 * p.y))
                }
            case .close: to(start)
            }
        }
        return total
    }

    var bounds: CGRect { SVGReader.bounds(path) }

    /// A mark on the screen as the same kind of stroke. A path runs smoothly
    /// through its points, and keeps the corners that are meant as corners.
    init(_ mark: Annotation) {
        self.init()
        let p = mark.points
        guard let first = p.first, mark.kind != .text else { return }
        let color = Drawing.Paint.ink(.init(hex: mark.colorHex, alpha: 1))
        stroke = color
        width = mark.lineWidth ?? (mark.byUser ? 4 : 5)
        fill = mark.fillHex.map { .ink(.init(hex: $0, alpha: 1)) }
        let box = SVGReader.bounds(p.map { .line($0) })
        // A ring or a box around something leaves it some room; a drawn shape keeps its size.
        func room(_ d: Double) -> CGRect { mark.fillHex == nil ? box.insetBy(dx: -d, dy: -d) : box }
        switch mark.kind {
        case .freehand:
            path = Self.through(p, closed: mark.closed == true)
            if mark.closed != true { fill = nil }
        case .circle: path = SVGReader.ellipse(box.midX, box.midY, room(6).width / 2, room(6).height / 2)
        case .rect: path = SVGReader.rounded(room(4), 8)
        case .highlight:
            path = SVGReader.rounded(box, min(6, min(box.width, box.height) / 2))
            fill = .ink(.init(hex: mark.colorHex, alpha: 0.28))
            width = 2
        case .arrow:
            guard let end = p.last, end != first else { return }
            // Slightly bent, as a hand draws it, with the head last.
            let dx = end.x - first.x, dy = end.y - first.y, far = hypot(dx, dy)
            let bend = min(24, far * 0.1) / far
            let mid = CGPoint(x: (first.x + end.x) / 2 - dy * bend, y: (first.y + end.y) / 2 + dx * bend)
            let angle = atan2(end.y - mid.y, end.x - mid.x), head = min(max(18, width * 3.6), far * 0.5)
            func side(_ a: Double) -> CGPoint { CGPoint(x: end.x - head * cos(angle + a), y: end.y - head * sin(angle + a)) }
            path = [.move(first), .curve(CGPoint(x: first.x + (mid.x - first.x) * 2 / 3, y: first.y + (mid.y - first.y) * 2 / 3),
                                         CGPoint(x: end.x + (mid.x - end.x) * 2 / 3, y: end.y + (mid.y - end.y) * 2 / 3), end),
                    .move(side(0.45)), .line(end), .line(side(-0.45))]
        case .text: break
        }
    }

    static func through(_ points: [CGPoint], closed: Bool) -> [Drawing.Step] {
        var p = points
        if closed, p.count > 2, p.first == p.last { p.removeLast() }
        guard let first = p.first else { return [] }
        let n = p.count
        guard n > 2 else { return [.move(first)] + p.dropFirst().map { .line($0) } }
        /// The way the line runs through a point; none at a corner.
        func way(_ i: Int) -> CGVector {
            if !closed, i == 0 || i == n - 1 { return .zero }
            let a = p[(i + n - 1) % n], b = p[i], c = p[(i + 1) % n]
            let turn = abs(atan2((b.x - a.x) * (c.y - b.y) - (b.y - a.y) * (c.x - b.x), (b.x - a.x) * (c.x - b.x) + (b.y - a.y) * (c.y - b.y)))
            let long = hypot(c.x - a.x, c.y - a.y)
            return turn > 1.1 || long == 0 ? .zero : CGVector(dx: (c.x - a.x) / long, dy: (c.y - a.y) / long)
        }
        var out: [Drawing.Step] = [.move(first)]
        for i in 0..<(closed ? n : n - 1) {
            let a = p[i], b = p[(i + 1) % n], u = way(i), v = way((i + 1) % n), reach = hypot(b.x - a.x, b.y - a.y) / 3
            out.append(u == .zero && v == .zero ? .line(b)
                       : .curve(CGPoint(x: a.x + u.dx * reach, y: a.y + u.dy * reach), CGPoint(x: b.x - v.dx * reach, y: b.y - v.dy * reach), b))
        }
        return out + (closed ? [.close] : [])
    }
}

/// When each stroke of a drawing is drawn. Strokes come in while the model
/// is still writing: the pen keeps a hand's pace, and hurries when it falls behind.
public struct PenPlan: Sendable, Equatable {
    public private(set) var strokes: [(start: Double, duration: Double)] = []
    private var pace: [Double] = []
    public init() {}

    public static func == (a: PenPlan, b: PenPlan) -> Bool {
        a.strokes.elementsEqual(b.strokes) { $0 == $1 }
    }

    /// A changed drawing: only the strokes in `pen` are drawn, the others are
    /// there. The pen was still at work on it (`before`, with the stroke each
    /// one `was`)? Then what it had not come to is drawn too.
    public init(_ lengths: [Double], pen: Set<Int>, now: Double, instant: Bool = false, before: PenPlan? = nil, was: [Int?] = []) {
        var pen = pen, begun: [Int: (start: Double, duration: Double)] = [:]
        if let before, !instant {
            for (i, k) in was.enumerated() where !pen.contains(i) {
                guard let k, before.strokes.indices.contains(k), before.progress(k, at: now) < 1 else { continue }
                if before.strokes[k].start < now { begun[i] = before.strokes[k] } else { pen.insert(i) }
            }
        }
        let drawn = pen.filter(lengths.indices.contains).sorted()
        var plan = PenPlan()
        plan.take(drawn.map { lengths[$0] }, now: now, complete: true, instant: instant)
        strokes = lengths.indices.map { begun[$0] ?? (0, 0) }
        for (k, i) in drawn.enumerated() { strokes[i] = plan.strokes[k] }
    }

    /// `lengths`: every stroke so far, in screen points. The ones begun keep their time.
    public mutating func take(_ lengths: [Double], now: Double, complete: Bool, instant: Bool = false) {
        guard !instant else {
            strokes = lengths.indices.map { strokes.indices.contains($0) ? strokes[$0] : (now, 0) }
            return
        }
        pace = lengths.map { min(1.5, max(0.16, $0 / 750)) }
        let begun = min(strokes.prefix { $0.start <= now }.count, lengths.count)
        strokes = Array(strokes.prefix(begun))
        var at = max(now, strokes.last.map { $0.start + $0.duration } ?? now)
        let waiting = pace[begun...].reduce(0, +)
        let hurry = min(1, (complete ? 9 : 3.5) / max(0.01, waiting))
        for d in pace[begun...] {
            strokes.append((at, d * hurry))
            at += d * hurry
        }
    }

    public var end: Double { strokes.map { $0.start + $0.duration }.max() ?? 0 }

    /// 0 before the stroke begins, 1 once it is drawn. Eased, like a hand.
    public func progress(_ i: Int, at now: Double) -> Double {
        guard strokes.indices.contains(i) else { return 0 }
        let s = strokes[i]
        guard s.duration > 0 else { return now >= s.start ? 1 : 0 }
        let t = min(1, max(0, (now - s.start) / s.duration))
        return t >= 1 ? 1 : t * (0.6 + t * (1.2 - 0.8 * t))
    }
}
