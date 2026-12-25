import Foundation

/// A part of the model's reply that can be acted on before the rest is written.
public enum EarlyPart: Sendable, Equatable {
    /// The words before the actions, for the screen.
    case words(String)
    case call(ToolCall)
    /// A drawing still being written: what there is of it so far.
    case drawing(ToolCall)
    /// The brain cannot be reached and tries again by itself (for minutes);
    /// nil: it answers again.
    case trouble(BrainTrouble?)
}

public enum BrainTrouble: Sendable, Equatable {
    case offline, busy

    /// What Claude Code tells before it tries again. The first time is left
    /// out: most of them are over in a second.
    static func read(_ event: JSONValue) -> BrainTrouble? {
        guard event["type"]?.stringValue == "system", event["subtype"]?.stringValue == "api_retry", (event["attempt"]?.intValue ?? 0) >= 2 else { return nil }
        return event["error_status"]?.intValue == nil ? .offline : .busy
    }
}

/// A model whose actions can start while it is still writing the reply.
/// The turn it returns holds every call, the early ones first (same ids).
@MainActor
public protocol EarlyModelSession: ModelSession {
    func send(_ input: TurnInput, early: @escaping (EarlyPart) -> Void) async throws -> ModelTurn
}

/// Reads the calls out of a reply as it is written: each one as soon as its
/// JSON object is complete. Anything unexpected stops it, and the whole
/// reply is read at the end as before.
struct CallStream {
    private var text: [Unicode.Scalar] = []
    private var scan = 0          // next scalar to look at inside the list
    private var objectStart: Int?
    private var depth = 0
    private var inString = false, escaped = false
    private enum Place { case words, header, list, closed }
    private var place = Place.words
    private var bodyStart = 0
    /// The words before the block, once the first call is complete.
    private(set) var words: String?

    private static let fence = Array("```json".unicodeScalars)

    mutating func stop() { place = .closed }

    /// The call being written now, closed where it stands, when it is one of `tool`.
    func unfinished(_ tool: String) -> JSONValue? {
        guard place == .list, let start = objectStart, inString, !escaped, depth == 1 else { return nil }
        let raw = String(String.UnicodeScalarView(text[start..<min(scan, text.count)]))
        guard raw.contains("\"\(tool)\""), let v = try? JSONValue.parse(raw + "\"}"), v["tool"]?.stringValue == tool else { return nil }
        return v
    }

    mutating func feed(_ piece: String) -> [JSONValue] {
        guard place != .closed else { return [] }
        let before = text.count
        text.append(contentsOf: piece.unicodeScalars)
        if place == .words {
            let from = max(0, before - Self.fence.count)
            guard let at = Self.find(Self.fence, in: text, from: from) else { return [] }
            words = String(String.UnicodeScalarView(text[..<at])).trimmingCharacters(in: .whitespacesAndNewlines)
            bodyStart = at + Self.fence.count
            place = .header
        }
        if place == .header {
            // Only the documented shape: {"calls": [
            var expected = Array(#"{"calls":["#.unicodeScalars)[...]
            var i = bodyStart
            while let want = expected.first {
                guard i < text.count else { return [] }
                if text[i].properties.isWhitespace { i += 1; continue }
                guard text[i] == want else { place = .closed; return [] }
                expected.removeFirst(); i += 1
            }
            scan = i
            place = .list
        }
        var out: [JSONValue] = []
        while scan < text.count {
            let c = text[scan]
            defer { scan += 1 }
            if inString {
                if escaped { escaped = false } else if c == "\\" { escaped = true } else if c == "\"" { inString = false }
                continue
            }
            switch c {
            case "\"":
                guard objectStart != nil else { place = .closed; return out }
                inString = true
            case "{", "[":
                if objectStart == nil {
                    guard c == "{" else { place = .closed; return out }
                    objectStart = scan
                }
                depth += 1
            case "}", "]":
                guard let start = objectStart else { place = .closed; return out } // the list ended
                depth -= 1
                guard depth == 0 else { continue }
                objectStart = nil
                guard let call = try? JSONValue.parse(String(String.UnicodeScalarView(text[start...scan]))), call.objectValue != nil else {
                    place = .closed
                    return out
                }
                out.append(call)
            default: break
            }
        }
        return out
    }

    private static func find(_ needle: [Unicode.Scalar], in hay: [Unicode.Scalar], from: Int) -> Int? {
        guard hay.count >= needle.count else { return nil }
        for i in stride(from: from, through: hay.count - needle.count, by: 1) where hay[i] == needle[0] {
            if hay[i..<(i + needle.count)].elementsEqual(needle) { return i }
        }
        return nil
    }
}
