import CoreGraphics
import Foundation

/// A card the model puts on the screen: text in any size and colour, with
/// or without a background, optionally with a small drawing, placed
/// anywhere. The user can select its text, drag it, pin it, resize it or
/// close it.
public struct ScreenCard: Sendable, Equatable {
    /// Keeps an on-screen answer short: at most `maxLines` lines and about
    /// `maxChars` characters, ending with "…" when something was cut.
    public static func condense(_ text: String, maxLines: Int = 6, maxChars: Int = 360) -> String {
        let lines = text.split(separator: "\n", omittingEmptySubsequences: false)
            .map { $0.trimmingCharacters(in: .whitespaces) }
        var kept: [String] = []
        var count = 0
        var cut = false
        for line in lines {
            if line.isEmpty { if !(kept.last?.isEmpty ?? true) { kept.append("") }; continue }
            if kept.filter({ !$0.isEmpty }).count >= maxLines || count + line.count > maxChars { cut = true; break }
            kept.append(line)
            count += line.count
        }
        while kept.last?.isEmpty == true { kept.removeLast() }
        if kept.isEmpty, let first = lines.first(where: { !$0.isEmpty }) {
            return String(first.prefix(maxChars)) + "…"
        }
        return kept.joined(separator: "\n") + (cut ? "\n…" : "")
    }

    public enum Size: String, Sendable, CaseIterable {
        case small, medium, large, huge
        public var points: Double {
            switch self {
            case .small: return 15
            case .medium: return 19
            case .large: return 26
            case .huge: return 38
            }
        }
    }

    public enum Place: String, Sendable, CaseIterable {
        case top, center, bottom
        case topLeft = "top_left", topRight = "top_right", bottomLeft = "bottom_left", bottomRight = "bottom_right"
        case nearCursor = "near_cursor"
    }

    /// Where the card goes, in global points (top-left origin).
    public enum Placement: Sendable, Equatable {
        /// Next to something on the screen (below it, or above it near the bottom edge).
        case near(CGRect)
        /// The card's top-left corner.
        case at(CGPoint)
        case place(Place)
    }

    public var id: String
    public var text: String
    public var fontSize: Double
    public var bold: Bool
    /// One for the whole card, or one for each line of the text. None: the regular one.
    public var fonts: [String] = []
    public var textHex: String?
    /// nil = the user's answer style; "none" = no background (text only).
    public var backgroundHex: String?
    public var opacity: Double
    public var borderHex: String?
    public var maxWidth: Double
    public var placement: Placement
    /// The display the card belongs to (global frame).
    public var display: CGRect
    /// Draw a ring around the `near` region.
    public var ring: Bool
    /// 0 = stays until the user or the model closes it.
    public var seconds: Double
    /// A drawing, and its size on the screen.
    public var picture: Drawing?
    public var pictureSize = CGSize.zero
    /// After a correction: the elements the pen draws, the others stay (nil: all are new).
    public var pen: Set<Int>?
    public var isError: Bool

    public init(id: String, text: String, fontSize: Double = Size.medium.points, bold: Bool = false, textHex: String? = nil,
                backgroundHex: String? = nil, opacity: Double = 1, borderHex: String? = nil, maxWidth: Double = 420,
                placement: Placement, display: CGRect, ring: Bool = false, seconds: Double = 0, picture: Drawing? = nil, isError: Bool = false) {
        self.id = id
        self.text = text
        self.fontSize = fontSize
        self.bold = bold
        self.textHex = textHex
        self.backgroundHex = backgroundHex
        self.opacity = opacity
        self.borderHex = borderHex
        self.maxWidth = maxWidth
        self.placement = placement
        self.display = display
        self.ring = ring
        self.seconds = seconds
        self.picture = picture
        self.isError = isError
    }

    public var hasBackground: Bool { backgroundHex?.lowercased() != "none" }

    /// Reading time for text this long: 6 s + 70 ms a character, at most 40 s.
    public static func readingTime(_ text: String) -> Double {
        min(40, 9 + Double(text.count) * 0.08)
    }

    // MARK: Parsing the model's tool call

    public struct ParseError: Error, LocalizedError, Equatable {
        public var message: String
        public var errorDescription: String? { message }
    }

    static let named: [String: String] = [
        "black": "#000000", "white": "#FFFFFF", "red": "#FF3B30", "orange": "#FF9500", "yellow": "#FFCC00",
        "green": "#34C759", "mint": "#00C7BE", "teal": "#30B0C7", "cyan": "#32ADE6", "blue": "#007AFF",
        "indigo": "#5856D6", "purple": "#AF52DE", "pink": "#FF2D55", "brown": "#A2845E", "gray": "#8E8E93", "grey": "#8E8E93",
    ]

    /// "#RGB", "#RRGGBB", "RRGGBB" or a colour name → "#RRGGBB"; "none"/"transparent" → "none".
    public static func color(_ raw: String?) -> String? {
        guard var s = raw?.trimmingCharacters(in: .whitespaces).lowercased(), !s.isEmpty else { return nil }
        if s == "none" || s == "transparent" || s == "clear" { return "none" }
        if let n = named[s] { return n }
        if s.hasPrefix("#") { s.removeFirst() }
        if s.count == 3 { s = s.map { "\($0)\($0)" }.joined() }
        if s.count == 8 { s = String(s.prefix(6)) }
        guard s.count == 6, UInt64(s, radix: 16) != nil else { return nil }
        return "#" + s.uppercased()
    }

    static func point(_ v: JSONValue?) -> CGPoint? {
        guard let a = v?.arrayValue, a.count >= 2, let x = a[0].doubleValue, let y = a[1].doubleValue else { return nil }
        return CGPoint(x: x, y: y)
    }

    /// Builds a card from `show_card` input. Screen positions are in
    /// screenshot pixels; the card keeps global points.
    public static func parse(_ input: JSONValue, geometry geo: ScreenshotGeometry, cursor: CGPoint? = nil, defaultID: String, picture: Drawing? = nil) throws -> ScreenCard {
        let text = input["text"]?.stringValue ?? ""
        if text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty, picture == nil {
            throw ParseError(message: "show_card needs text.")
        }
        var fontSize = Size.medium.points
        if let n = input["font_size"]?.doubleValue {
            fontSize = min(300, max(9, n))
        } else if let s = input["size"]?.stringValue, let size = Size(rawValue: s.lowercased()) {
            fontSize = size.points
        }

        var placement: Placement = .place(.top)
        var ring = false
        if let r = input["near"]?.arrayValue, r.count == 4, let x0 = r[0].doubleValue, let y0 = r[1].doubleValue,
           let x1 = r[2].doubleValue, let y1 = r[3].doubleValue {
            let a = geo.toGlobal(CGPoint(x: min(x0, x1), y: min(y0, y1)))
            let b = geo.toGlobal(CGPoint(x: max(x0, x1), y: max(y0, y1)))
            placement = .near(CGRect(x: a.x, y: a.y, width: b.x - a.x, height: b.y - a.y))
            ring = input["ring"]?.boolValue ?? false
        } else if let p = point(input["at"]) {
            placement = .at(geo.toGlobal(p))
        } else if let s = input["place"]?.stringValue, let place = Place(rawValue: s.lowercased()) {
            if place == .nearCursor, let c = cursor {
                placement = .at(CGPoint(x: c.x + 18, y: c.y + 18))
            } else {
                placement = .place(place)
            }
        }

        let opacity = min(1, max(0.1, input["opacity"]?.doubleValue ?? 1))
        var width = min(1400, max(120, input["width"]?.doubleValue ?? (fontSize > 60 ? 1400 : fontSize > 20 ? 640 : 420)))
        var fonts = input["fonts"]?.arrayValue?.map { $0.stringValue ?? "" } ?? [(input["fonts"] ?? input["font"])?.stringValue].compactMap { $0 }
        // (An empty one is a line in the regular font, unless there are more fonts than lines.)
        if fonts.count > text.components(separatedBy: .newlines).count(where: { !$0.allSatisfy(\.isWhitespace) }) || fonts.allSatisfy(\.isEmpty) { fonts.removeAll(where: \.isEmpty) }
        // A table or code is several lines that are one thing.
        if fonts.count > 1, CardBlock.parse(text).contains(where: { switch $0 { case .table, .code: true; default: false } }) { fonts = [fonts.first { !$0.isEmpty } ?? ""] }
        if fontSize > 60, picture == nil { (fontSize, width) = fitted(fontSize, width: width, text: text, fonts: fonts, display: geo.display.frame.size) }
        var card = ScreenCard(
            id: input["id"]?.stringValue ?? defaultID,
            text: text,
            fontSize: fontSize,
            bold: input["bold"]?.boolValue ?? false,
            textHex: color(input["text_color"]?.stringValue),
            backgroundHex: color(input["background"]?.stringValue),
            opacity: opacity,
            borderHex: color(input["border"]?.stringValue),
            maxWidth: width,
            placement: placement,
            display: geo.display.frame,
            ring: ring,
            seconds: max(0, input["seconds"]?.doubleValue ?? readingTime(text)),
            picture: picture
        )
        card.fonts = fonts
        return card
    }

    /// The blocks of the text, each with the font it is in.
    public var blocks: [(block: CardBlock, font: String?)] {
        guard fonts.count > 1 else { return CardBlock.parse(text).map { ($0, Fonts.family(fonts.first)) } }
        return text.components(separatedBy: .newlines).flatMap { CardBlock.parse($0) }.enumerated()
            .map { ($1, $0 < fonts.count ? Fonts.family(fonts[$0]) : nil) }
    }

    /// Big words as big as asked, and whole on the screen: no word cut in the
    /// middle, no line past the edge.
    static func fitted(_ asked: Double, width: Double, text: String, fonts: [String] = [], display: CGSize) -> (size: Double, width: Double) {
        var lines: [(words: [Double], scale: Double)] = []
        for line in text.components(separatedBy: .newlines) where !line.isEmpty {
            let family = Fonts.family(fonts.count > 1 ? (lines.count < fonts.count ? fonts[lines.count] : nil) : fonts.first)
            let words = line.components(separatedBy: " ").filter { !$0.isEmpty && !$0.allSatisfy { $0 == "#" } }
            lines.append((words.map { w in family.map { Fonts.width(w, in: $0) / 0.6 } ?? Double(w.count) }, line.hasPrefix("# ") ? 1.45 : line.hasPrefix("#") ? 1.2 : 1))
        }
        var size = asked
        while true {
            // A letter is about 0.62 of the size; around the words, 0.8 on each side.
            let room = min(width, Double(display.width) - size * 1.6 - 60)
            var rows = 0.0, longest = 0.0
            for line in lines {
                let letter = 0.62 * size * line.scale
                let long = line.words.reduce(0, +) + 0.5 * Double(line.words.count)
                rows += line.scale * max(1, (long * letter / room).rounded(.up))
                longest = max(longest, (line.words.max() ?? 0) * letter)
            }
            let height = rows * size * 1.4 + size * 1.1
            if size <= 60 || (longest <= room && height <= Double(display.height) * 0.8) { return (size, max(120, room)) }
            size = max(60, size - 4)
        }
    }

    /// Builds the card of a `draw` call: a sheet of paper with the drawing,
    /// or the drawing right on the screen. `complete`: the whole call is written.
    public static func drawing(_ input: JSONValue, geometry geo: ScreenshotGeometry, defaultID: String, complete: Bool = true) throws -> ScreenCard {
        guard var picture = Drawing(svg: input["svg"]?.stringValue ?? ""), !complete || !picture.elements.isEmpty else {
            throw ParseError(message: "Nothing to draw: give svg, one <svg viewBox='0 0 W H'>…</svg> with shapes in it.")
        }
        if complete { picture.complete = true }
        var card = try parse(.object((input.objectValue ?? [:]).merging(["text": input["caption"] ?? " "]) { $1 }), geometry: geo, defaultID: defaultID, picture: picture)
        let shape = picture.box.size
        let paper = color(input["paper"]?.stringValue)
        var room = CGSize(width: min(1200, max(80, input["width"]?.doubleValue ?? 460)), height: geo.display.frame.height * 0.62)
        room.width = min(room.width, geo.display.frame.width * 0.7)
        card.backgroundHex = paper ?? "#FFFFFF"
        if let r = input["region"]?.arrayValue?.compactMap(\.doubleValue), r.count == 4 {
            // Exactly there, on the screen itself.
            let a = geo.toGlobal(CGPoint(x: min(r[0], r[2]), y: min(r[1], r[3]))), b = geo.toGlobal(CGPoint(x: max(r[0], r[2]), y: max(r[1], r[3])))
            room = CGSize(width: min(geo.display.frame.width * 2, max(20, b.x - a.x)), height: min(geo.display.frame.height * 2, max(20, b.y - a.y)))
            card.placement = .at(a)
            card.backgroundHex = paper ?? "none"
        } else if input["place"] == nil, input["at"] == nil, input["near"] == nil {
            card.placement = .place(.center)
        }
        let k = min(room.width / shape.width, room.height / shape.height)
        card.pictureSize = CGSize(width: shape.width * k, height: shape.height * k)
        if case .at(let p) = card.placement, input["region"] != nil {
            card.placement = .at(CGPoint(x: p.x + (room.width - card.pictureSize.width) / 2, y: p.y + (room.height - card.pictureSize.height) / 2))
        }
        card.text = input["caption"]?.stringValue ?? ""
        card.fontSize = 17
        card.textHex = nil
        card.maxWidth = max(120, card.pictureSize.width)
        card.seconds = max(0, input["seconds"]?.doubleValue ?? 0)
        return card
    }
}

public extension ScreenCard {
    /// The card with its drawing after a change: where it is, as large as it is.
    func changed(_ new: (drawing: Drawing, pen: Set<Int>)) -> ScreenCard {
        var card = self
        (card.picture, card.pen) = (new.drawing, new.pen)
        guard let old = picture?.box, old != new.drawing.box, old.width > 0 else { return card }
        // Another sheet: what is drawn keeps its size, and its place on the screen.
        let box = new.drawing.box, now = pictureSize.width / old.width
        let k = min(now, display.width * 0.9 / box.width, display.height * 0.8 / box.height)
        card.pictureSize = CGSize(width: box.width * k, height: box.height * k)
        card.maxWidth = max(120, card.pictureSize.width)
        if case .at(let p) = placement { card.placement = .at(CGPoint(x: p.x + (box.minX - old.minX) * k, y: p.y + (box.minY - old.minY) * k)) }
        return card
    }
}

/// Block-level layout of card text: headings, bullets, numbered steps,
/// code and plain paragraphs.
public enum CardBlock: Equatable, Sendable {
    case heading(String, level: Int)
    case bullet(String)
    case step(Int, String)
    case code(String)
    case paragraph(String)
    /// A table written in markdown ("| a | b |"): its first row is the header
    /// when a "|---|" line follows it.
    case table(header: [String]?, rows: [[String]])

    static func cells(_ line: String) -> [String] {
        var t = line.trimmingCharacters(in: .whitespaces)
        if t.hasPrefix("|") { t.removeFirst() }
        if t.hasSuffix("|") { t.removeLast() }
        return t.components(separatedBy: "|").map { $0.trimmingCharacters(in: .whitespaces) }
    }

    static func isRule(_ line: String) -> Bool {
        line.contains("-") && line.allSatisfy { "|-: ".contains($0) }
    }

    /// What one line of card text is, before lines are joined into blocks.
    private enum Line {
        case blank, fence, tableRow, plain
        case block(CardBlock)

        init(_ raw: String) {
            let t = raw.trimmingCharacters(in: .whitespaces)
            if t.isEmpty { self = .blank }
            else if t.starts(with: "```") { self = .fence }
            else if t.first == "|", t.filter({ $0 == "|" }).count > 1 { self = .tableRow }
            else if let m = t.wholeMatch(of: /(#{1,3})\s+(.+)/) { self = .block(.heading(String(m.2), level: m.1.count)) }
            else if let m = t.wholeMatch(of: /[-*•]\s+(.+)/) { self = .block(.bullet(String(m.1))) }
            else if let m = t.wholeMatch(of: /(\d{1,2})[.)]\s+(.+)/) { self = .block(.step(Int(m.1) ?? 1, String(m.2))) }
            else { self = .plain }
        }

        var isFence: Bool { if case .fence = self { true } else { false } }
        var isTableRow: Bool { if case .tableRow = self { true } else { false } }
        var isPlain: Bool { if case .plain = self { true } else { false } }
    }

    /// Takes the text one block at a time: each turn removes from `rest` the
    /// lines that belong together.
    public static func parse(_ text: String) -> [CardBlock] {
        var blocks: [CardBlock] = []
        var rest = text.components(separatedBy: "\n")[...]
        func take(while belongs: (Line) -> Bool) -> [String] {
            let run = rest.prefix { belongs(Line($0)) }
            rest = rest.dropFirst(run.count)
            return Array(run)
        }
        while let next = rest.first {
            switch Line(next) {
            case .blank:
                rest.removeFirst()
            case .block(let one):
                rest.removeFirst()
                blocks.append(one)
            case .fence:
                rest.removeFirst()
                blocks.append(.code(take { !$0.isFence }.joined(separator: "\n")))
                rest = rest.dropFirst()
            case .tableRow:
                blocks.append(table(take { $0.isTableRow }))
            case .plain:
                blocks.append(paragraph(take { $0.isPlain }))
            }
        }
        return blocks
    }

    private static func paragraph(_ lines: [String]) -> CardBlock {
        .paragraph(lines.map { $0.trimmingCharacters(in: .whitespaces) }.joined(separator: "\n"))
    }

    /// A single row is just text with bars in it, not a table.
    private static func table(_ lines: [String]) -> CardBlock {
        guard lines.count > 1 else { return paragraph(lines) }
        let hasHeader = isRule(lines[1]) && !isRule(lines[0])
        let rows = lines.filter { !isRule($0) }.map(cells)
        return .table(header: hasHeader ? rows.first : nil, rows: hasHeader ? Array(rows.dropFirst()) : rows)
    }
}

/// One of Kitte's blocks on the screen, as the brain is told about it.
public struct ScreenCardInfo: Sendable, Equatable {
    public var id: String
    public var text: String
    /// Global points.
    public var frame: CGRect
    public var isDrawing: Bool
    public init(id: String, text: String, frame: CGRect, isDrawing: Bool = false) { self.id = id; self.text = text; self.frame = frame; self.isDrawing = isDrawing }
}
