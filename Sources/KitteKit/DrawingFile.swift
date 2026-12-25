import Foundation

/// Where a drawing the user wants to keep is saved: a picture file, never
/// over another file, in the user's own folders.
public enum DrawingFile {
    public struct SaveError: Error, Equatable, Sendable {
        public let message: String
        public init(_ message: String) { self.message = message }
    }

    /// The folder for `name`: nothing (Pictures › Kitte), a usual folder
    /// ("desktop"), or a path. Only visible folders in the user's home.
    public static func folder(_ name: String?, home: URL) throws(SaveError) -> URL {
        let asked = (name ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        switch asked.lowercased() {
        case "", "pictures", "kite", "kitte": return home.appending(path: "Pictures/Kitte", directoryHint: .isDirectory)
        case "desktop": return home.appending(path: "Desktop", directoryHint: .isDirectory)
        case "downloads": return home.appending(path: "Downloads", directoryHint: .isDirectory)
        case "documents": return home.appending(path: "Documents", directoryHint: .isDirectory)
        default: break
        }
        let path = asked.hasPrefix("~/") ? home.path + asked.dropFirst() : asked.hasPrefix("/") ? asked : home.path + "/" + asked
        let url = URL(filePath: path, directoryHint: .isDirectory).standardizedFileURL.resolvingSymlinksInPath()
        let base = home.standardizedFileURL.resolvingSymlinksInPath().pathComponents, parts = url.pathComponents
        guard parts.starts(with: base) else { throw SaveError("Drawings are saved only in the user's own folders: desktop, downloads, documents, pictures, or a path in the home folder.") }
        let inside = parts.dropFirst(base.count)
        guard inside.first != "Library", !inside.contains(where: { $0.hasPrefix(".") }) else { throw SaveError("Not a folder for drawings. Use desktop, downloads, documents or pictures.") }
        return url
    }

    /// A file name out of a few words, or out of the time when there are none.
    public static func name(_ words: String?, at date: Date = Date(), timeZone: TimeZone = .current) -> String {
        var s = (words ?? "").replacing("**", with: "")
        if s.lowercased().hasSuffix(".png") { s.removeLast(4) }
        s = String(s.map { $0.isNewline || "/\\:*?\"<>|".contains($0) ? " " : $0 }.filter { !$0.unicodeScalars.contains { CharacterSet.controlCharacters.contains($0) } })
        s = s.split(separator: " ").joined(separator: " ")
        while s.hasPrefix(".") { s.removeFirst() }
        s = String(s.prefix(60)).trimmingCharacters(in: .whitespaces)
        if !s.isEmpty { return s }
        let f = DateFormatter()
        f.locale = Locale(identifier: "en_US_POSIX")
        f.timeZone = timeZone
        f.dateFormat = "yyyy-MM-dd HH.mm.ss"
        return say("ציור", "Drawing") + " " + f.string(from: date)
    }

    /// The first free place: "חתול.png", then "חתול 2.png".
    public static func free(_ name: String, in folder: URL, taken: (URL) -> Bool) -> URL {
        var url = folder.appending(path: name + ".png", directoryHint: .notDirectory), n = 2
        while taken(url) {
            url = folder.appending(path: "\(name) \(n).png", directoryHint: .notDirectory)
            n += 1
        }
        return url
    }

    /// The path as the user knows it: "~/Pictures/Kitte/חתול.png".
    public static func shown(_ url: URL, home: URL) -> String {
        url.path.hasPrefix(home.path + "/") ? "~" + url.path.dropFirst(home.path.count) : url.path
    }

    /// How many pixels a point of the drawing gets, for a picture that can be printed.
    public static func scale(for size: CGSize, longSide: Double = 2400) -> Double {
        let long = max(size.width, size.height)
        return long > 0 ? longSide / long : 1
    }
}
