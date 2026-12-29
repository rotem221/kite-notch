import CoreText
import Foundation
import Synchronization

/// The fonts of this Mac, by the names people and models give them.
public enum Fonts {
    /// Asked for in every frame of a drawing, so what was found is kept for a while.
    private struct Known { var at = Date.distantPast, families: [String] = [], found: [String: String] = [:] }
    private static let known = Mutex(Known())

    public static var families: [String] {
        known.withLock { refresh(&$0); return $0.families }
    }

    private static func refresh(_ k: inout Known) {
        guard Date().timeIntervalSince(k.at) > 60 else { return }
        let all = CTFontManagerCopyAvailableFontFamilyNames() as? [String] ?? []
        k = Known(at: Date(), families: all.filter { !$0.hasPrefix(".") }.sorted())
    }

    /// The installed family for a name, or for the first that is here of
    /// several ("David, Times New Roman, serif"). nil: none of them is.
    public static func family(_ asked: String?) -> String? {
        guard let asked, !asked.isEmpty else { return nil }
        return known.withLock { k in
            refresh(&k)
            if let f = k.found[asked] { return f.isEmpty ? nil : f }
            let f = find(asked, in: k.families)
            k.found[asked] = f ?? ""
            return f
        }
    }

    private static let general = ["serif": "Times New Roman", "monospace": "Courier New", "monospaced": "Courier New", "cursive": "Snell Roundhand", "handwriting": "Bradley Hand"]

    /// The regular font, by the names web pages give it.
    private static let regular: Set = ["sans-serif", "ui-sans-serif", "system", "system-ui", "-apple-system", "blinkmacsystemfont"]
    private static func names(_ asked: String) -> [String] {
        asked.split(separator: ",").map { $0.trimmingCharacters(in: CharacterSet(charactersIn: " '\"")) }
    }

    static func find(_ asked: String, in families: [String]) -> String? {
        func plain(_ s: String) -> String { s.lowercased().filter { $0.isLetter || $0.isNumber } }
        let all = families.map { (name: $0, plain: plain($0)) }
        for name in names(asked) {
            if regular.contains(name.lowercased()) { return nil }
            let key = plain(general[name.lowercased()] ?? name)
            guard !key.isEmpty else { continue }
            if let f = all.first(where: { $0.plain == key }) { return f.name }
            guard key.count >= 4 else { continue }
            // "Frank Ruhl" for "Frank Ruhl Libre", and "Helvetica Neue Light" for its family.
            if let f = all.filter({ $0.plain.hasPrefix(key) }).min(by: { $0.plain.count < $1.plain.count }) { return f.name }
            if let f = all.filter({ $0.plain.count >= 4 && key.hasPrefix($0.plain) }).max(by: { $0.plain.count < $1.plain.count }) { return f.name }
        }
        return nil
    }

    static func font(_ family: String, _ size: Double) -> CTFont {
        CTFontCreateWithFontDescriptor(CTFontDescriptorCreateWithAttributes([kCTFontFamilyNameAttribute: family] as CFDictionary), size, nil)
    }

    /// How wide words are in it, in units of the font's size.
    static func width(_ text: String, in family: String) -> Double {
        let line = CTLineCreateWithAttributedString(NSAttributedString(string: text, attributes: [.init(kCTFontAttributeName as String): font(family, 100)]))
        return CTLineGetTypographicBounds(line, nil, nil, nil) / 100
    }

    public static func hasHebrew(_ family: String) -> Bool {
        var letters: [UniChar] = [0x05D0, 0x05DC, 0x05EA], glyphs = [CGGlyph](repeating: 0, count: 3)
        return CTFontGetGlyphsForCharacters(font(family, 12), &letters, &glyphs, 3)
    }

    /// What the model has to know about the fonts it asked for; "" when all are as asked.
    static func news(_ asked: [String], text: String) -> String {
        let asked = asked.filter { !$0.isEmpty }.reduce(into: [String]()) { if !$0.contains($1) { $0.append($1) } }
        let missing = asked.filter { family($0) == nil && !regular.contains(names($0).first?.lowercased() ?? "") }
        let hebrew = text.unicodeScalars.contains { (0x05D0...0x05EA).contains($0.value) }
        let without = hebrew ? asked.compactMap { family($0) }.filter { !hasHebrew($0) } : []
        guard !missing.isEmpty || !without.isEmpty else { return "" }
        var out = ""
        if !missing.isEmpty { out += " Not installed here, so shown in the regular font: \(missing.joined(separator: "; "))." }
        if !without.isEmpty { out += " No Hebrew letters in: \(without.joined(separator: ", ")) (the Hebrew is shown in a substitute)." }
        // The regular font was named as good enough: no list to choose again from.
        if without.isEmpty, missing.allSatisfy({ names($0).contains { regular.contains($0.lowercased()) } }) { return out }
        return out + (hebrew ? " Installed with Hebrew letters: \(families.filter(hasHebrew).joined(separator: ", "))." : " Installed: \(families.joined(separator: ", ")).")
    }
}

extension Drawing {
    var fontNews: String {
        let words = elements.compactMap(\.words).filter { $0.font != nil }
        return Fonts.news(words.compactMap(\.font), text: words.map(\.text).joined(separator: " "))
    }
}
