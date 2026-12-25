// Draws Kitte's logo as shapes: swift tools/media/logo.swift <Bricolage Grotesque.ttf> <folder>
// Writes logo.svg, logo-white.svg and kite.svg, and prints the word's shapes for the page.
import CoreText
import Foundation

let arguments = CommandLine.arguments
let data = try! Data(contentsOf: URL(fileURLWithPath: arguments[1])) as CFData
let base = CTFontManagerCreateFontDescriptorFromData(data)!
func axis(_ name: String) -> NSNumber { NSNumber(value: name.utf8.reduce(0) { $0 << 8 + Int($1) }) }
let look = CTFontDescriptorCreateCopyWithAttributes(base, [kCTFontVariationAttribute: [axis("wght"): 700, axis("opsz"): 96, axis("wdth"): 100]] as CFDictionary)
let size: CGFloat = 320, font = CTFontCreateWithFontDescriptor(look, size, nil)
let line = CTLineCreateWithAttributedString(NSAttributedString(string: "Kitte", attributes: [NSAttributedString.Key(kCTFontAttributeName as String): font, NSAttributedString.Key(kCTKernAttributeName as String): -0.02 * size]))
func n(_ v: CGFloat) -> String { let r = (v * 10).rounded() / 10; return r == r.rounded() ? "\(Int(r))" : "\(r)" }
var letters: [String] = []
for run in CTLineGetGlyphRuns(line) as! [CTRun] {
    for i in 0..<CTRunGetGlyphCount(run) {
        var glyph = CGGlyph(), place = CGPoint()
        CTRunGetGlyphs(run, CFRange(location: i, length: 1), &glyph); CTRunGetPositions(run, CFRange(location: i, length: 1), &place)
        var d = ""
        func p(_ q: CGPoint) -> String { "\(n(q.x + place.x + 404)) \(n(243 - q.y))" }
        CTFontCreatePathForGlyph(font, glyph, nil)?.applyWithBlock { e in
            let q = e.pointee.points
            switch e.pointee.type {
            case .moveToPoint: d += "M\(p(q[0]))"
            case .addLineToPoint: d += "L\(p(q[0]))"
            case .addQuadCurveToPoint: d += "Q\(p(q[0])) \(p(q[1]))"
            case .addCurveToPoint: d += "C\(p(q[0])) \(p(q[1])) \(p(q[2]))"
            default: d += "Z"
            }
        }
        letters.append(d)
    }
}
let top = "M86 214 134 74Q140 61 158 54L318 2Q338-5 337 10 336 15 328 22 204 106 86 214Z", side = "M89 218Q213 144 335 18L284 160Q279 177 263 184Z", tail = "M0 264C22 278 63 274 86 224 65 247 38 263 0 264Z"
let width = 404 + CTLineGetTypographicBounds(line, nil, nil, nil) + 6
func kite(_ a: String, _ b: String) -> String { "<path fill=\"\(a)\" d=\"\(top)\(tail)\"/><path fill=\"\(b)\" d=\"\(side)\"/>" }
func write(_ name: String, _ box: String, _ body: String) { try! "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"\(box)\">\(body)</svg>\n".write(toFile: arguments[2] + "/" + name, atomically: true, encoding: .utf8) }
let box = "-6 -8 \(Int(width.rounded(.up))) 290"
write("logo.svg", box, kite("#6589ff", "#9fcbff") + "<path fill=\"#101c35\" d=\"\(letters.joined())\"/>")
write("logo-white.svg", box, kite("#fff", "#b5d8ff") + "<path fill=\"#fff\" d=\"\(letters.joined())\"/>")
write("kite.svg", "-6 -38 350 350", kite("#6589ff", "#9fcbff"))
print(box); letters.forEach { print($0) }
