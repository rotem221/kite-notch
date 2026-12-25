import Foundation

/// A version such as 1.2.0, compared number by number.
public struct AppVersion: Comparable, Sendable, CustomStringConvertible {
    public let parts: [Int]

    public init?(_ text: String) {
        let clean = text.hasPrefix("v") ? String(text.dropFirst()) : text
        let numbers = clean.split(separator: ".", omittingEmptySubsequences: false).map { Int($0) }
        guard (1...4).contains(numbers.count), !numbers.contains(where: { $0 == nil || $0! < 0 }) else { return nil }
        parts = numbers.compactMap { $0 }
    }

    public var description: String { parts.map(String.init).joined(separator: ".") }

    public static func < (a: AppVersion, b: AppVersion) -> Bool {
        for i in 0..<max(a.parts.count, b.parts.count) {
            let x = i < a.parts.count ? a.parts[i] : 0, y = i < b.parts.count ? b.parts[i] : 0
            if x != y { return x < y }
        }
        return false
    }
    public static func == (a: AppVersion, b: AppVersion) -> Bool { !(a < b) && !(b < a) }
}

/// One published version on GitHub.
public struct AppRelease: Equatable, Sendable {
    public let version: AppVersion
    public let notes: String
    /// The API address of the update file, its size, and its SHA-256.
    public let file: URL
    public let size: Int
    public let sha256: String

    /// Reads GitHub's answer. Nil when it is not a version Kitte can install:
    /// a draft, no update file, or a file without a checksum.
    public init?(json data: Data) {
        struct Answer: Decodable {
            struct Asset: Decodable { let name: String; let url: URL; let size: Int; let digest: String? }
            let tag_name: String
            let body: String?
            let draft: Bool
            let prerelease: Bool
            let assets: [Asset]
        }
        guard let a = try? JSONDecoder().decode(Answer.self, from: data), !a.draft, !a.prerelease,
              let version = AppVersion(a.tag_name),
              let asset = a.assets.first(where: { $0.name == "Kitte-\(version)-update.zip" }),
              asset.url.scheme == "https", asset.url.host() == "api.github.com",
              let digest = asset.digest, digest.hasPrefix("sha256:"), digest.count == 71 else { return nil }
        self.version = version
        notes = a.body ?? ""
        file = asset.url
        size = asset.size
        sha256 = String(digest.dropFirst(7)).lowercased()
    }

    /// The first thing that is new, in the language of the app and without
    /// Markdown marks. The notes have a part in Hebrew and a part in English
    /// (tools/new-version.sh); with one language only, that one is shown.
    public static func headline(_ notes: String, in language: AppLanguage = .current) -> String {
        let lines = notes.split(whereSeparator: \.isNewline)
            .filter { !$0.hasPrefix("#") }
            .map { $0.trimmingCharacters(in: CharacterSet(charactersIn: "* -\t")) }
            .filter { !$0.isEmpty }
        let hebrew = { (s: String) in s.unicodeScalars.contains { (0x05D0...0x05EA).contains($0.value) } }
        return lines.first { hebrew($0) == (language == .hebrew) } ?? lines.first ?? ""
    }
}
