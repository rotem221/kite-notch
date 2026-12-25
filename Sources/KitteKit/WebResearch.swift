import Foundation

/// Web research when the brain's own search did not work: Kitte searches the
/// web, reads the top pages itself and gives the brain their text to answer from.
public enum WebResearch {
    public struct Source: Sendable, Equatable {
        public var title: String
        public var url: URL
        public var text: String
    }

    public static var system: String { """
    You research on the web for a user of a Mac assistant. Search, then open and read at least three good, \
    independent sources (official and expert sites first; check that facts agree and are current). Do not stop \
    at the first page of results or at one site. Answer in the user's language: first one line \
    that answers the question, then up to 7 short bullets with the key facts, numbers and practical points, then \
    a line "\(say("מקורות", "Sources")):" with the site names. Say plainly what you could not confirm. Under 180 words, no preamble.
    """ }

    static var readerSystem: String { """
    You answer a research question from web pages that were read for you. Use only facts found in the pages \
    (say "\(say("לא מצאתי", "I found nothing about it"))" for what they do not cover); prefer facts several pages agree on, and note disagreements. \
    Answer in the user's language: first one line that answers the question, then up to 7 short \
    bullets with the key facts, numbers and practical points, then a line "\(say("מקורות", "Sources")):" with the site names you used. \
    Under 180 words, no preamble.
    """ }

    /// Kitte says who it is; it does not pose as a browser.
    static let userAgent = "Kitte/1 (macOS)"

    /// Searches, reads up to `pages` results and asks the model to answer
    /// from them. nil when nothing could be read or the model did not answer.
    @MainActor
    public static func run(
        _ question: String, config: ProviderConfig,
        transport: HTTPTransport = URLSessionTransport(), pages: Int = 5
    ) async -> String? {
        let sources = await read(question, pages: pages, transport: transport)
        guard !sources.isEmpty else { return nil }
        let material = sources.enumerated().map { i, s in
            "[\(i + 1)] \(s.title) — \(s.url.host() ?? s.url.absoluteString)\n\(s.text.prefix(5000))"
        }.joined(separator: "\n\n")
        let prompt = "Question: \(question)\n\nPages read (\(sources.count)):\n\n\(material)"
        return await TextModel.complete(config: config, system: readerSystem, prompt: prompt, timeout: 150)
    }

    /// The readable text of the top results.
    @MainActor
    public static func read(_ question: String, pages: Int = 5, transport: HTTPTransport = URLSessionTransport()) async -> [Source] {
        let results = await search(question, transport: transport)
        var sources: [Source] = []
        // Read several pages at once; keep the search order.
        await withTaskGroup(of: (Int, Source?).self) { group in
            for (i, r) in results.prefix(pages + 3).enumerated() {
                group.addTask { (i, await fetch(r.url, title: r.title, transport: transport)) }
            }
            var found: [(Int, Source)] = []
            for await (i, s) in group { if let s { found.append((i, s)) } }
            sources = found.sorted { $0.0 < $1.0 }.map(\.1)
        }
        // One page per site, so the answer rests on independent sources.
        var hosts = Set<String>()
        return Array(sources.filter { hosts.insert($0.url.host() ?? "").inserted }.prefix(pages))
    }

    // MARK: Search

    @MainActor
    static func search(_ query: String, transport: HTTPTransport) async -> [(title: String, url: URL)] {
        var c = URLComponents(string: "https://html.duckduckgo.com/html/")!
        c.queryItems = [URLQueryItem(name: "q", value: query)]
        guard let url = c.url else { return [] }
        var request = URLRequest(url: url, timeoutInterval: 12)
        request.setValue(userAgent, forHTTPHeaderField: "User-Agent")
        guard let (data, response) = try? await transport.send(request), response.statusCode == 200 else { return [] }
        return parseResults(String(decoding: data, as: UTF8.self))
    }

    /// Result links from DuckDuckGo's HTML page (ads and video sites left out).
    nonisolated public static func parseResults(_ html: String) -> [(title: String, url: URL)] {
        let pattern = #"<a[^>]*class="result__a"[^>]*href="([^"]+)"[^>]*>(.*?)</a>"#
        guard let re = try? NSRegularExpression(pattern: pattern, options: [.dotMatchesLineSeparators]) else { return [] }
        let ns = html as NSString
        var out: [(String, URL)] = []
        for m in re.matches(in: html, range: NSRange(location: 0, length: ns.length)) {
            var href = decodeEntities(ns.substring(with: m.range(at: 1)))
            if href.hasPrefix("//") { href = "https:" + href }
            // Redirect links carry the target in "uddg".
            if let comps = URLComponents(string: href), comps.host?.contains("duckduckgo.com") == true {
                guard let target = comps.queryItems?.first(where: { $0.name == "uddg" })?.value else { continue }
                href = target
            }
            guard let url = URL(string: href), let host = url.host()?.lowercased(),
                  !skippedHosts.contains(where: { host == $0 || host.hasSuffix("." + $0) }) else { continue }
            out.append((plainText(ns.substring(with: m.range(at: 2))), url))
        }
        return out
    }

    nonisolated static let skippedHosts = ["youtube.com", "youtu.be", "tiktok.com", "instagram.com", "facebook.com", "duckduckgo.com", "x.com", "twitter.com"]

    // MARK: Reading

    nonisolated static func fetch(_ url: URL, title: String, transport: HTTPTransport) async -> Source? {
        var request = URLRequest(url: url, timeoutInterval: 10)
        request.setValue(userAgent, forHTTPHeaderField: "User-Agent")
        request.setValue("he,en;q=0.8", forHTTPHeaderField: "Accept-Language")
        guard let (data, response) = try? await transport.send(request), (200..<300).contains(response.statusCode),
              (response.value(forHTTPHeaderField: "Content-Type") ?? "text/html").contains("html") else { return nil }
        let html = String(decoding: data.prefix(1_500_000), as: UTF8.self)
        let text = readableText(html)
        guard text.count >= 400 else { return nil }
        return Source(title: title, url: url, text: String(text.prefix(8000)))
    }

    /// The page's main text: the article or main part when there is one,
    /// without scripts, menus, headers and footers.
    nonisolated public static func readableText(_ html: String) -> String {
        var h = html
        for tag in ["script", "style", "noscript", "svg", "nav", "header", "footer", "aside", "form", "iframe", "template"] {
            h = h.replacingOccurrences(of: "(?is)<\(tag)\\b.*?</\(tag)>", with: " ", options: .regularExpression)
        }
        for tag in ["article", "main"] {
            if let r = h.range(of: "(?is)<\(tag)\\b.*?</\(tag)>", options: .regularExpression), h[r].count > 2000 {
                h = String(h[r]); break
            }
        }
        // Block ends become line breaks, so sentences do not run together.
        h = h.replacingOccurrences(of: "(?i)</(p|div|li|h[1-6]|tr|br)>|<br\\s*/?>", with: "\n", options: .regularExpression)
        return plainText(h)
            .components(separatedBy: "\n")
            .map { $0.trimmingCharacters(in: .whitespaces) }
            .filter { $0.count >= 25 } // menu items and buttons are short
            .joined(separator: "\n")
    }

    nonisolated static func plainText(_ html: String) -> String {
        let noTags = html.replacingOccurrences(of: "<[^>]+>", with: " ", options: .regularExpression)
        return decodeEntities(noTags)
            .replacingOccurrences(of: "[ \\t\\u00A0]+", with: " ", options: .regularExpression)
            .replacingOccurrences(of: "\\s*\\n\\s*", with: "\n", options: .regularExpression)
            .trimmingCharacters(in: .whitespacesAndNewlines)
    }

    nonisolated static func decodeEntities(_ s: String) -> String {
        var t = s
        for (k, v) in ["&amp;": "&", "&quot;": "\"", "&#39;": "'", "&#x27;": "'", "&apos;": "'", "&lt;": "<", "&gt;": ">", "&nbsp;": " ", "&#x2F;": "/"] {
            t = t.replacingOccurrences(of: k, with: v)
        }
        guard let re = try? NSRegularExpression(pattern: "&#(x?)([0-9a-fA-F]+);") else { return t }
        let ns = t as NSString
        var out = ""
        var last = 0
        for m in re.matches(in: t, range: NSRange(location: 0, length: ns.length)) {
            out += ns.substring(with: NSRange(location: last, length: m.range.location - last))
            let hex = ns.substring(with: m.range(at: 1)) == "x"
            if let n = UInt32(ns.substring(with: m.range(at: 2)), radix: hex ? 16 : 10), let u = Unicode.Scalar(n) {
                out.unicodeScalars.append(u)
            }
            last = m.range.location + m.range.length
        }
        return out + ns.substring(from: last)
    }
}
