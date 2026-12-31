import Foundation

/// Sends one stream-json line to Claude Code and returns the output events up
/// to and including the `result` event. Injected so tests run without the CLI.
@MainActor
public protocol ClaudeCodeRunner: AnyObject {
    func exchange(_ line: String) async throws -> [JSONValue]
    /// The same, telling each event as it comes (also the pieces of text).
    func exchange(_ line: String, onEvent: @escaping (JSONValue) -> Void) async throws -> [JSONValue]
    /// Where to read what was said so far, should the conversation have to go
    /// on in a process that does not know it.
    func carryOn(from soFar: @escaping () -> String?)
    /// The next answers come from this model; the conversation stays.
    func use(model: String, effort: String)
    /// A new conversation will be needed soon: have it ready.
    func getReadyToRenew()
    /// The next line begins a new conversation, told what was said so far.
    /// False when this brain takes care of a long conversation by itself.
    func renew() -> Bool
    /// Its conversation keeps every picture, and has to be renewed.
    var keepsPictures: Bool { get }
}

extension ClaudeCodeRunner {
    public func use(model: String, effort: String) {}

    public func getReadyToRenew() {}

    public func renew() -> Bool { false }

    public var keepsPictures: Bool { false }

    public func carryOn(from soFar: @escaping () -> String?) {}

    public func exchange(_ line: String, onEvent: @escaping (JSONValue) -> Void) async throws -> [JSONValue] {
        let events = try await exchange(line)
        events.forEach(onEvent)
        return events
    }
}

/// Runs the model through the locally installed Claude Code CLI (`claude -p`
/// in stream-json mode), so usage is billed
/// to the person's own API key (`BrainKey`).
///
/// Claude Code gets no tools of its own here (`--tools ""`, no MCP servers, no
/// settings), so it cannot run commands. Actions use a text protocol: the model
/// ends its reply with one ```json {"calls": [...]} block, which is translated
/// into the same `ToolCall`s the API providers produce. Claude Code keeps the
/// conversation (and compacts it), so each `send` writes only the new message.
@MainActor
public final class ClaudeCodeSession: EarlyModelSession {
    public let config: ProviderConfig
    public let customTools: [CustomToolSpec]
    private let runner: ClaudeCodeRunner
    /// Whose words these are, for messages about what went wrong.
    private let brand: String
    private var nextID = 0
    /// Tool name for each call id, to label results.
    private var names: [String: String] = [:]
    public private(set) var imageCount = 0

    public init(config: ProviderConfig, customTools: [CustomToolSpec], runner: ClaudeCodeRunner, brand: String = "Claude Code") {
        self.config = config
        self.customTools = customTools
        self.runner = runner
        self.brand = brand
        runner.carryOn { [weak self] in self?.soFar }
    }

    public func use(model: String, effort: String) { runner.use(model: model, effort: effort) }

    /// The words of the conversation (no pictures), in memory only.
    private var spoken: [String] = []
    private func remember(_ who: String, _ text: String) {
        guard !text.isEmpty else { return }
        spoken.append("\(who): \(text.prefix(4000))")
        // The task itself (the first words) always stays. What was done goes
        // before what the user said and the brain's own notes.
        while spoken.count > 2, spoken.reduce(0, { $0 + $1.count }) > 24_000 {
            let kept = spoken.dropFirst().dropLast()
            spoken.remove(at: kept.firstIndex { !$0.hasPrefix("User:") && !$0.hasPrefix(Self.noteMark) } ?? 1)
        }
    }
    var soFar: String? {
        spoken.isEmpty ? nil : "(The connection to you was restarted, so here is the conversation so far, without its pictures. What it says was done is done: do not do it again.)\n" + spoken.joined(separator: "\n")
    }

    // MARK: A long conversation

    // Claude Code keeps at most 100 pictures in a conversation. Past that it
    // takes out old ones, and each time the whole conversation (hundreds of
    // thousands of tokens) is read again: 10 to 12 seconds, about every 15
    // rounds. So Kitte goes on in a new one before that: the brain first
    // writes down, inside an ordinary reply, what it still needs.

    /// From this many pictures the brain is asked for its notes.
    static let notesFrom = 50
    /// From here a new conversation begins also without notes.
    static let renewFrom = 80
    /// Pictures in the conversation as it is now.
    private var held = 0
    private var hasNotes = false
    public private(set) var renewals = 0
    /// Told (with the number of pictures) when a new conversation begins.
    public static var onRenew: ((Int) -> Void)?

    private static let noteMark = "Your notes:"
    static let noteRequest = """
    [Kitte]: This conversation is getting long. Soon you go on without its earlier pictures and results, with only the words said and your notes. Make the first call of your next block {"tool": "\(KitteTools.notes)", "text": "..."}: what is already done (each item), what is left, and every name, number, text and place you read earlier and still need, with what you learned about how this app behaves. Never passwords, codes or card numbers. Then carry on with the work in the same block, as usual. If nothing is left to do, just reply as usual.
    """

    private func renewIfLong(_ input: TurnInput) {
        // The new conversation has to see the screen.
        let looks = !input.images.isEmpty || input.toolResults.contains { r in
            !["zoom", KitteTools.lookCamera].contains(names[r.toolUseID] ?? "") && r.content.showScreen
        }
        guard looks, hasNotes || held >= Self.renewFrom, runner.renew() else { return }
        Self.onRenew?(held)
        held = 0
        hasNotes = false
        renewals += 1
    }

    private func pictures(in input: TurnInput) -> Int {
        input.images.count + input.toolResults.reduce(0) { n, r in
            n + r.content.filter { if case .image = $0 { return true } else { return false } }.count
        }
    }

    /// The same message with the conversation so far in front of it.
    static func line(_ line: String, after soFar: String?) -> String {
        guard let soFar, let parts = (try? JSONValue.parse(line))?["message"]?["content"]?.arrayValue else { return line }
        return messageLine(.array([["type": "text", "text": .string(soFar)]] + parts))
    }

    /// Extra system prompt text that explains the text protocol.
    public static func protocolPrompt(customTools: [CustomToolSpec]) -> String {
        let custom = customTools.map { "- \($0.name): \($0.description)\n  input schema: \($0.schema.encodedString())" }.joined(separator: "\n")
        return """

        How to act (text protocol)
        You have no callable tools in this conversation. To act, end your reply with exactly one fenced block:
        ```json
        {"calls": [{"tool": "left_click", "coordinate": [640, 412]}, {"tool": "screenshot"}]}
        ```
        - Each call has "tool" plus that tool's parameters. Calls run in order, and the results come back in the next message (screenshots as images).
        - Computer tools: \(ComputerAction.memberNames.joined(separator: ", ")).
          Parameters: coordinate [x, y] (also on left_mouse_down / left_mouse_up: press or release at that point); start_coordinate [x, y] (left_click_drag); region [x0, y0, x1, y1] (zoom); text (type: the text; key: a combo like "cmd+c" or "Return"; clicks: modifiers to hold); scroll_direction up/down/left/right and scroll_amount (scroll); duration in seconds (wait, hold_key).
          Coordinates are pixels in the latest full screenshot.
        - Kitte tools:
        \(custom)
        - Words before the block \(SystemPrompt.stepNotes ? "are shown to the user on the screen:" : "are only for answering what the user just said (nearly every reply has none, and starts with the block), shown in large type:") at most one short sentence in the user's language written in its own script (Hebrew in Hebrew letters, never transliterated into Latin letters, and never English for a Hebrew-speaking user, also in short status lines and after tool results), never coordinates, positions or notes to yourself. Each action is carried out as soon as you have written it, so write one block only, with the calls in their final order.
        - When the task is done, or you need nothing more, reply with no json block: that ends your turn.
        """
    }

    public func send(_ input: TurnInput) async throws -> ModelTurn {
        try await send(input, tell: nil)
    }

    public func send(_ input: TurnInput, early: @escaping (EarlyPart) -> Void) async throws -> ModelTurn {
        try await send(input, tell: early)
    }

    private func send(_ input: TurnInput, tell: ((EarlyPart) -> Void)?) async throws -> ModelTurn {
        var input = input
        // (The list of controls is about a screen that has changed since.)
        let asked = input.userText.filter { !$0.hasPrefix(ElementText.opening) }.joined(separator: "\n")
        let results = input.toolResults.map { r in
            (names[r.toolUseID] ?? "") + ": " + r.content.compactMap { if case .text(let t) = $0 { return String(t.prefix(300)) } else { return nil } }.joined(separator: " ")
        }.joined(separator: "\n")
        renewIfLong(input)
        let wantsNotes = held + pictures(in: input) >= Self.notesFrom && !hasNotes && runner.keepsPictures
        if wantsNotes {
            runner.getReadyToRenew()
            input.userText.append(Self.noteRequest)
        }
        do {
            let turn = try await exchange(input, tell: tell)
            remember("Results", results)
            remember("User", asked)
            for note in turn.toolCalls where wantsNotes && note.name == KitteTools.notes {
                guard let text = note.input["text"]?.stringValue, !text.isEmpty else { continue }
                spoken.removeAll { $0.hasPrefix(Self.noteMark) }
                remember(String(Self.noteMark.dropLast()), text)
                hasNotes = true
            }
            let calls = turn.toolCalls.filter { $0.name != KitteTools.notes }.map { "\($0.name) \($0.input.encodedString().prefix(200))" }.joined(separator: "; ")
            remember("You", turn.text.joined(separator: "\n") + (calls.isEmpty ? "" : " [did: \(calls)]"))
            return turn
        } catch {
            // What was asked still counts when the answer did not come.
            remember("Results", results)
            remember("User", asked)
            throw error
        }
    }

    private func exchange(_ input: TurnInput, tell: ((EarlyPart) -> Void)?) async throws -> ModelTurn {
        var line = try userLine(input)
        imageCount += pictures(in: input)
        held += pictures(in: input)
        var usage = Usage()
        // Calls already passed on: they may have been carried out, so they
        // stay in the turn whatever happens to the rest of the reply.
        var told: [ToolCall] = []
        for attempt in 0..<3 {
            var raws: [JSONValue] = []
            let events: [JSONValue]
            if let tell {
                var stream = CallStream()
                var messages = 0, blocks = 0, troubled = false
                events = try await runner.exchange(line) { [weak self] event in
                    if let trouble = BrainTrouble.read(event) { troubled = true; tell(.trouble(trouble)); return }
                    guard let self, event["type"]?.stringValue == "stream_event", let e = event["event"] else { return }
                    switch e["type"]?.stringValue {
                    case "message_start":
                        // Written again from the start (a retry inside Claude
                        // Code): nothing of it may run a second time.
                        messages += 1
                        if troubled { troubled = false; tell(.trouble(nil)) }
                        if messages > 1 { stream.stop() }
                    case "content_block_start" where e["content_block"]?["type"]?.stringValue == "text":
                        blocks += 1
                        if blocks > 1 { _ = stream.feed("\n") }
                    case "content_block_delta":
                        guard let piece = e["delta"]?["text"]?.stringValue else { return }
                        for raw in stream.feed(piece) {
                            if told.isEmpty, let words = stream.words.map(Self.stripMarkup), !words.isEmpty { tell(.words(words)) }
                            let call = self.makeCall(raw)
                            raws.append(raw)
                            told.append(call)
                            tell(.call(call))
                        }
                        // A drawing is drawn while it is written, stroke by stroke.
                        if piece.contains(">"), messages <= 1, let raw = stream.unfinished(KitteTools.draw) {
                            tell(.drawing(self.makeCall(raw, unfinished: true)))
                        }
                    default: break
                    }
                }
            } else {
                events = try await runner.exchange(line)
            }
            let before = told.dropLast(raws.count)
            var turn = try Self.parseEvents(events)
            if let u = turn.usage {
                usage.inputTokens += u.inputTokens
                usage.outputTokens += u.outputTokens
                usage.cacheReadTokens += u.cacheReadTokens
            }
            let text = turn.text.joined(separator: "\n")
            switch Self.extractCalls(text, tools: customTools) {
            case .none(let visible):
                turn.text = visible.isEmpty ? [] : [visible]
                turn.toolCalls = told
                turn.stopReason = told.isEmpty ? .endTurn : .toolUse
            case .calls(let visible, let raw):
                turn.text = visible.isEmpty ? [] : [visible]
                // The rest of the same list; a different list (a second
                // block, a reply written again) is left out: the model sees
                // in the results what was done and goes on from there.
                let same = raw.count >= raws.count && Array(raw.prefix(raws.count)) == raws
                turn.toolCalls = Array(before) + told.suffix(raws.count) + (same ? raw.dropFirst(raws.count).map { makeCall($0) } : [])
                turn.stopReason = .toolUse
            case .invalid(let message) where attempt < 2:
                let done = told.isEmpty ? "" : " The first \(told.count) action\(told.count == 1 ? " was" : "s were") already carried out: do not send \(told.count == 1 ? "it" : "them") again, only what comes after."
                line = try Self.textLine("Your json block could not be read (\(message)).\(done) Reply again with one valid ```json {\"calls\": [...]} block, or with no block if you are done.")
                continue
            case .invalid(let message) where message.hasPrefix(Self.noTool) && !Self.stripMarkup(text).isEmpty:
                // Said again and again: an example in the answer, not a call.
                turn.text = [Self.stripMarkup(text)]
                turn.toolCalls = told
                turn.stopReason = told.isEmpty ? .endTurn : .toolUse
            case .invalid(let message):
                throw ProviderError.badResponse("\(brand) returned an unreadable action block: \(message)")
            }
            turn.usage = usage
            return turn
        }
        throw ProviderError.badResponse("\(brand) did not return actions")
    }

    private func makeCall(_ raw: JSONValue, unfinished: Bool = false) -> ToolCall {
        if !unfinished { nextID += 1 }
        let id = "cc_\(nextID)"
        var rest = raw.objectValue ?? [:]
        let name = rest["tool"]?.stringValue ?? rest["action"]?.stringValue ?? ""
        rest["tool"] = nil
        let isComputer = ComputerAction.memberNames.contains(name)
        if isComputer { rest["action"] = nil }
        if !unfinished { names[id] = name }
        return ToolCall(id: id, name: name, toolset: isComputer ? "computer" : nil, input: .object(rest))
    }

    // MARK: Wire format

    func userLine(_ input: TurnInput) throws -> String {
        var parts: [JSONValue] = []
        var lines: [String] = []
        var images: [ImagePayload] = []
        for r in input.toolResults {
            var texts: [String] = []
            for c in r.content {
                switch c {
                case .text(let t): texts.append(t)
                case .image(let img):
                    images.append(img)
                    let what = img.ofDrawing ? "the drawing alone, not the screen," : "screenshot"
                    texts.append("[\(what) \(img.width)x\(img.height) px, image #\(images.count) below]")
                }
            }
            let label = names[r.toolUseID] ?? r.toolUseID
            lines.append("- \(label)\(r.isError ? " ERROR" : ""): \(texts.joined(separator: " "))")
            names[r.toolUseID] = nil
        }
        if !lines.isEmpty { parts.append(["type": "text", "text": .string("Results:\n" + lines.joined(separator: "\n"))]) }
        for t in input.userText { parts.append(["type": "text", "text": .string(t)]) }
        images += input.images
        for img in images {
            parts.append(["type": "image", "source": ["type": "base64", "media_type": .string(img.mediaType), "data": .string(img.base64)]])
        }
        if parts.isEmpty { parts.append(["type": "text", "text": "Continue."]) }
        return Self.messageLine(.array(parts))
    }

    static func textLine(_ text: String) throws -> String {
        messageLine([["type": "text", "text": .string(text)]])
    }

    static func line(_ text: String, images: [ImagePayload]) -> String {
        messageLine(.array([["type": "text", "text": .string(text)]] + images.map { ["type": "image", "source": ["type": "base64", "media_type": .string($0.mediaType), "data": .string($0.base64)]] }))
    }

    static func messageLine(_ content: JSONValue) -> String {
        let message: JSONValue = ["type": "user", "message": ["role": "user", "content": content]]
        return message.encodedString()
    }

    /// Reads the assistant text, thinking and usage from Claude Code's
    /// stream-json events; throws on an error result.
    static func parseEvents(_ events: [JSONValue]) throws -> ModelTurn {
        var turn = ModelTurn()
        var result: JSONValue?
        for e in events {
            switch e["type"]?.stringValue {
            case "assistant":
                if turn.model == nil { turn.model = e["message"]?["model"]?.stringValue }
                for block in e["message"]?["content"]?.arrayValue ?? [] {
                    switch block["type"]?.stringValue {
                    case "text":
                        if let t = block["text"]?.stringValue, !t.isEmpty { turn.text.append(t) }
                    case "thinking":
                        if let t = block["thinking"]?.stringValue, !t.isEmpty { turn.thinking.append(t) }
                    default: break
                    }
                }
            case "result":
                result = e
            default: break
            }
        }
        guard let result else { throw ProviderError.badResponse("Claude Code ended without a result") }
        if result["is_error"]?.boolValue == true || (result["subtype"]?.stringValue ?? "success") != "success" {
            let message = result["result"]?.stringValue ?? result["subtype"]?.stringValue ?? "unknown error"
            throw Self.problem(message)
        }
        if turn.text.isEmpty, let t = result["result"]?.stringValue, !t.isEmpty { turn.text.append(t) }
        if let u = result["usage"] {
            turn.usage = Usage(
                inputTokens: (u["input_tokens"]?.intValue ?? 0) + (u["cache_creation_input_tokens"]?.intValue ?? 0),
                outputTokens: u["output_tokens"]?.intValue ?? 0,
                cacheReadTokens: u["cache_read_input_tokens"]?.intValue ?? 0
            )
        }
        return turn
    }

    /// What went wrong, in words the person can act on. (Matched loosely: the
    /// wording is Claude Code's and changes between versions.)
    nonisolated static func problem(_ message: String) -> ProviderError {
        let m = message.lowercased()
        func has(_ any: String...) -> Bool { any.contains(where: m.contains) }
        if has("/login", "invalid api key", "invalid x-api-key", "authentication_error") { return BrainKey.refused(.claudeCode) }
        if has("unknown option") {
            return .plain(say("צריך גרסה חדשה יותר של Claude Code. בטרמינל: claude update", "Kitte needs a newer Claude Code. In Terminal: claude update"))
        }
        if has("credit balance") { return BrainKey.empty(.claudeCode) }
        if has("selected model", "model_not_found") {
            return .plain(say("המודל הזה לא זמין בחשבון. בוחרים אחר בהגדרות › מוח.", "This model is not available in your account. Choose another in Settings › Brain."))
        }
        if m.contains("context") { return .badResponse(explained(message)) }
        if has("limit") && has("hit your", "reached", "usage limit", "resets") {
            let when = message.range(of: #"resets [^·|\n]{1,40}"#, options: .regularExpression).map { String(message[$0].dropFirst(7)).trimmingCharacters(in: .whitespaces) }
            return .plain(say("נגמר השימוש ב-Claude לעת עתה\(when.map { " (מתחדש: \($0))" } ?? ""). אפשר לחכות או לבחור מוח אחר בהגדרות.",
                              "Claude usage has run out for now\(when.map { " (resets \($0))" } ?? ""). Wait for it to reset, or choose another brain in Settings."))
        }
        if has("overloaded", " 529", " 503", "rate_limit", " 429") {
            return .plain(say("Claude עמוס כרגע. אפשר לנסות שוב עוד רגע.", "Claude is busy right now. Try again in a moment."))
        }
        if has("connection error", "unable to connect", "fetch failed", "enotfound", "econnrefused", "econnreset", "etimedout", "timed out", "network") {
            return .plain(say("אין חיבור ל-Claude. כדאי לבדוק את האינטרנט ולנסות שוב.", "No connection to Claude. Check the internet and try again."))
        }
        return .badResponse(explained(message))
    }

    /// Anything else, in Claude Code's own words.
    nonisolated static func explained(_ message: String) -> String {
        "Claude Code: \(message)"
    }

    enum Extracted: Equatable {
        case none(visible: String)
        case calls(visible: String, [JSONValue])
        case invalid(String)
    }

    /// Finds the last fenced json block and reads its `calls`; the words
    /// left for the screen lose any tool-call markup a model wrote by habit.
    static func extractCalls(_ text: String, tools: [CustomToolSpec] = []) -> Extracted {
        switch extractCallsRaw(text) {
        case .calls(let visible, let calls): return .calls(visible: stripMarkup(visible), calls)
        case .none(let visible): return markedCalls(in: text, tools: tools) ?? .none(visible: stripMarkup(visible))
        case let other: return other
        }
    }

    private static let noTool = "there is no tool"

    /// A fast model sometimes ends its reply with its calls written as
    /// `<invoke name="…"><parameter name="…">` instead of the json block: they
    /// are the same calls. Only at the very end of the reply, and only tools
    /// there are; anything else like it is asked for again.
    static func markedCalls(in text: String, tools: [CustomToolSpec]) -> Extracted? {
        func all(_ pattern: String, _ s: String) -> [NSTextCheckingResult] {
            (try? NSRegularExpression(pattern: pattern, options: .dotMatchesLineSeparators))?.matches(in: s, range: NSRange(s.startIndex..., in: s)) ?? []
        }
        func part(_ m: NSTextCheckingResult, _ i: Int, _ s: String) -> String { Range(m.range(at: i), in: s).map { String(s[$0]) } ?? "" }
        let found = all(#"<(?:antml:)?invoke name="(\w+)">(.*?)</(?:antml:)?invoke>"#, text)
        let first = #"\s*(`{3,}\w*\s*)?(<(antml:)?function_calls>\s*)?"#
        guard !found.isEmpty else {
            return text.range(of: "(?m)^" + first + #"<(antml:)?invoke name=""#, options: .regularExpression) == nil ? nil : .invalid("the calls were not written as json")
        }
        // Back from the end, as long as nothing is said between them. What
        // is told about in the middle of an answer is only words.
        var run: [NSTextCheckingResult] = [], end = text.endIndex
        for m in found.reversed() {
            guard let r = Range(m.range, in: text), text[r.upperBound..<end].range(of: #"^(\s|`|</?(antml:)?\w+>)*$"#, options: .regularExpression) != nil else { break }
            run.insert(m, at: 0)
            end = r.lowerBound
        }
        guard !run.isEmpty, case let head = String(text[..<end]), let start = head.range(of: #"(\A|\n)"# + first + #"\z"#, options: .regularExpression) else { return nil }
        let numbers: Set = ["coordinate", "start_coordinate", "region", "duration", "scroll_amount", "repeat"]
        var calls: [JSONValue] = []
        for m in run {
            let name = part(m, 1, text), body = part(m, 2, text)
            let spec = tools.first { $0.name == name }
            guard spec != nil || ComputerAction.memberNames.contains(name) else { return .invalid("\(noTool) \(name)") }
            var call: [String: JSONValue] = ["tool": .string(name)]
            for p in all(#"<(?:antml:)?parameter name="(\w+)">(.*?)</(?:antml:)?parameter>"#, body) {
                let key = part(p, 1, body), value = part(p, 2, body)
                let isText = spec.map { $0.schema["properties"]?[key]?["type"]?.stringValue == "string" } ?? !numbers.contains(key)
                call[key] = isText ? .string(value) : (try? JSONValue.parse(value.trimmingCharacters(in: .whitespacesAndNewlines))) ?? .string(value)
            }
            calls.append(.object(call))
        }
        return .calls(visible: stripMarkup(String(head[..<start.lowerBound])).trimmingCharacters(in: .whitespacesAndNewlines), calls)
    }

    /// Removes lines of XML-like tool-call markup (<invoke …>, </invoke>,
    /// <parameter …>, function_calls) from text meant for the user.
    static func stripMarkup(_ text: String) -> String {
        let text = fixLatinInitials(text)
        // A fence left alone beside the calls is not something to say.
        func bare(_ s: String) -> Bool { s.range(of: #"^(?>\s*`{3,}+\w*+)++\s*$"#, options: .regularExpression) != nil }
        if bare(text) { return "" }
        guard text.contains("<") else { return text }
        let pattern = #"</?(antml:)?(invoke|parameter|function_calls|tool_use|tool_call)\w*\b[^>]*>"#
        let kept = text.split(separator: "\n", omittingEmptySubsequences: false).filter { line in
            line.range(of: pattern, options: .regularExpression) == nil
        }
        let words = kept.joined(separator: "\n").trimmingCharacters(in: .whitespacesAndNewlines)
        return bare(words) ? "" : words
    }

    /// A fast model sometimes starts a Hebrew word with the Latin letter of
    /// its sound ("Kותב", "Lחוץ"): put the Hebrew letter back.
    static func fixLatinInitials(_ text: String) -> String {
        let map: [Character: String] = [
            "K": "כ", "k": "כ", "L": "ל", "l": "ל", "G": "ג", "g": "ג", "M": "מ", "m": "מ", "B": "ב", "b": "ב",
            "S": "ס", "s": "ס", "T": "ת", "t": "ת", "R": "ר", "r": "ר", "N": "נ", "n": "נ", "D": "ד", "d": "ד",
            "P": "פ", "p": "פ", "H": "ה", "h": "ה", "Z": "ז", "z": "ז", "Y": "י", "y": "י", "V": "ו", "v": "ו",
            "A": "א", "a": "א", "E": "א", "e": "א", "O": "או", "o": "או", "F": "פ", "f": "פ", "C": "צ", "c": "צ",
        ]
        guard text.range(of: #"(?<![A-Za-z])[A-Za-z](?=[\u05D0-\u05EA])"#, options: .regularExpression) != nil else { return text }
        var out = ""
        let chars = Array(text)
        for (i, ch) in chars.enumerated() {
            let prevLatin = i > 0 && chars[i - 1].isASCII && chars[i - 1].isLetter
            let nextHebrew = i + 1 < chars.count && ("\u{05D0}"..."\u{05EA}").contains(String(chars[i + 1]))
            if !prevLatin, nextHebrew, let h = map[ch] { out += h } else { out.append(ch) }
        }
        return out
    }

    private static func extractCallsRaw(_ text: String) -> Extracted {
        guard let open = text.range(of: "```json", options: .backwards)
            ?? lastFenceHolding("\"calls\"", in: text) else {
            // Some models drop the fence and end with the bare object.
            if let bare = bareCalls(in: text) { return bare }
            return .none(visible: text.trimmingCharacters(in: .whitespacesAndNewlines))
        }
        let after = text[open.upperBound...]
        let close = after.range(of: "```")
        let body = String(after[..<(close?.lowerBound ?? after.endIndex)])
        let visible = (String(text[..<open.lowerBound]) + (close.map { String(after[$0.upperBound...]) } ?? ""))
            .trimmingCharacters(in: .whitespacesAndNewlines)
        let json: JSONValue
        do { json = try JSONValue.parse(body) } catch { return .invalid("not valid JSON") }
        if let calls = json["calls"]?.arrayValue { return .calls(visible: visible, calls) }
        if let calls = json.arrayValue { return .calls(visible: visible, calls) }
        if json["tool"] != nil { return .calls(visible: visible, [json]) }
        return .invalid("no \"calls\" array")
    }

    /// A reply that ends with `{"calls": [...]}` without the fence.
    private static func bareCalls(in text: String) -> Extracted? {
        guard let start = text.range(of: #"\{\s*"calls"\s*:"#, options: [.regularExpression, .backwards]) else { return nil }
        // (A stray closing fence may follow the object.)
        let body = String(text[start.lowerBound...]).trimmingCharacters(in: CharacterSet.whitespacesAndNewlines.union(CharacterSet(charactersIn: "`")))
        guard let json = try? JSONValue.parse(body), let calls = json["calls"]?.arrayValue else { return nil }
        let visible = String(text[..<start.lowerBound]).trimmingCharacters(in: .whitespacesAndNewlines)
        return .calls(visible: visible, calls)
    }

    private static func lastFenceHolding(_ marker: String, in text: String) -> Range<String.Index>? {
        guard let fence = text.range(of: "```", options: .backwards),
              let open = text[..<fence.lowerBound].range(of: "```", options: .backwards),
              text[open.upperBound..<fence.lowerBound].contains(marker) else { return nil }
        // Skip a language word after the opening fence.
        let line = text[open.upperBound...].prefix { $0 != "\n" }
        return open.lowerBound..<line.endIndex
    }
}

// MARK: - The CLI process

/// Owns the `claude` process. Shared with the cancellation handler and deinit,
/// which run off the main actor.
/// No word from claude for `limit` seconds.
struct BrainStuck: Error { let limit: TimeInterval }

/// When the last line came from claude (for the silence watchdog).
@MainActor final class Heard {
    var last = Date()
    var stuck = false
}

/// Splits bytes from a pipe into lines (called on one handler queue at a time).
final class LineBuffer: @unchecked Sendable {
    private var data = Data()
    private let lock = NSLock()

    func append(_ chunk: Data) -> [String] {
        lock.lock(); defer { lock.unlock() }
        data.append(chunk)
        var lines: [String] = []
        while let nl = data.firstIndex(of: 0x0A) {
            lines.append(String(decoding: data[data.startIndex..<nl], as: UTF8.self))
            data.removeSubrange(data.startIndex...nl)
        }
        return lines
    }

    func flush() -> String? {
        lock.lock(); defer { lock.unlock() }
        guard !data.isEmpty else { return nil }
        defer { data = Data() }
        return String(decoding: data, as: UTF8.self)
    }
}

final class ClaudeProcessBox: @unchecked Sendable {
    let process: Process
    private let stdin: FileHandle
    private let writing = DispatchQueue(label: "app.kitenotch.brain-input")
    init(process: Process, stdin: FileHandle) {
        self.process = process
        self.stdin = stdin
        // A brain that exits while Kitte writes to it is an error to report;
        // without this the system would end Kitte itself.
        _ = fcntl(stdin.fileDescriptor, F_SETNOSIGPIPE, 1)
    }

    /// Hands a line over without waiting. (A message with a picture is larger
    /// than the pipe, and a brain that is starting reads only seconds later.)
    /// One that cannot be written ends the process, and with it the answer.
    func send(_ line: String) {
        writing.async {
            do { try self.stdin.write(contentsOf: Data((line + "\n").utf8)) } catch { self.terminate() }
        }
    }

    func terminate() {
        if process.isRunning { process.terminate() }
    }
}

/// Runs `claude -p --input-format stream-json --output-format stream-json` and
/// keeps it alive for the whole task. After a stop (the process is killed) the
/// next exchange starts it again with `--resume`, so the conversation goes on.
@MainActor
public final class ClaudeCodeProcess: ClaudeCodeRunner {
    public let executable: URL
    public private(set) var arguments: [String]
    public let workingDirectory: URL
    public private(set) var sessionID = UUID().uuidString.lowercased()
    private var box: ClaudeProcessBox?
    private var lines: AsyncStream<String>?
    /// A result came back, so the session exists on disk and can be resumed.
    private var resumable = false
    private var stderrURL: URL { workingDirectory.appendingPathComponent("claude-stderr.log") }
    /// A turn with no word from claude for this long is stuck (a dropped
    /// connection): the process is stopped and the task fails with a reason.
    public var silenceLimit: TimeInterval = 300
    private var soFar: () -> String? = { nil }
    public func carryOn(from soFar: @escaping () -> String?) { self.soFar = soFar }

    private let key: () -> String?

    public init(executable: URL, arguments: [String], workingDirectory: URL, key: @escaping () -> String? = { BrainKey.read(.claudeCode) }) {
        self.key = key
        self.executable = executable
        self.arguments = arguments
        self.workingDirectory = workingDirectory
    }

    deinit { MainActor.assumeIsolated { box?.terminate() } }

    /// Between turns only. A process that is running is told; one that starts
    /// (or starts again) later gets it with its flags.
    public func use(model: String, effort: String) {
        arguments = Self.switched(arguments, model: model, effort: effort)
        guard let box, box.process.isRunning else { return }
        for request: JSONValue in [
            ["subtype": "set_model", "model": .string(model)],
            ["subtype": "apply_flag_settings", "settings": ["effortLevel": .string(effort)]],
        ] {
            let line: JSONValue = ["type": "control_request", "request_id": .string(UUID().uuidString), "request": request]
            box.send(line.encodedString())
        }
    }

    public var keepsPictures: Bool { true }

    public func getReadyToRenew() {
        Self.prewarm(executable: executable, arguments: arguments, workingDirectory: workingDirectory)
    }

    public func renew() -> Bool {
        stop()
        resumable = false
        renewed = true
        sessionID = UUID().uuidString.lowercased()
        return true
    }
    /// A new conversation that did not answer yet.
    private var renewed = false

    static func switched(_ arguments: [String], model: String, effort: String) -> [String] {
        var out = arguments
        for (flag, value) in [("--model", model), ("--effort", effort)] where !value.isEmpty {
            if let i = out.firstIndex(of: flag), i + 1 < out.count { out[i + 1] = value } else { out += [flag, value] }
        }
        return out
    }

    /// Command-line flags for a session with no tools, MCP servers, settings,
    /// skills or hooks: Claude Code only talks. In its bare mode it takes only
    /// the key it is given, and never looks at the person's own sign-in.
    public static func arguments(config: ProviderConfig, system: String) -> [String] {
        var args = [
            "--bare", "-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose", "--include-partial-messages",
            "--tools", "", "--strict-mcp-config", "--setting-sources", "", "--disable-slash-commands",
            "--system-prompt", system,
        ]
        if !config.model.isEmpty { args += ["--model", config.model] }
        if !config.effort.isEmpty { args += ["--effort", config.effort] }
        return args
    }

    /// Where `claude` is installed. Apps opened from the Finder do not get the
    /// shell's PATH, so the usual install folders are checked directly.
    public static func findExecutable() -> URL? {
        let home = FileManager.default.homeDirectoryForCurrentUser.path
        let candidates = [
            "\(home)/.local/bin/claude", "\(home)/.claude/local/claude", "/opt/homebrew/bin/claude",
            "/usr/local/bin/claude", "\(home)/.npm-global/bin/claude", "\(home)/.bun/bin/claude",
        ]
        if let path = candidates.first(where: { FileManager.default.isExecutableFile(atPath: $0) }) {
            return URL(fileURLWithPath: path)
        }
        for dir in (ProcessInfo.processInfo.environment["PATH"] ?? "").split(separator: ":") {
            let path = "\(dir)/claude"
            if FileManager.default.isExecutableFile(atPath: path) { return URL(fileURLWithPath: path) }
        }
        return nil
    }

    public func stop() {
        box?.terminate()
        box = nil
        lines = nil
    }

    public func exchange(_ line: String) async throws -> [JSONValue] {
        try await exchange(line) { _ in }
    }

    public func exchange(_ line: String, onEvent: @escaping (JSONValue) -> Void) async throws -> [JSONValue] {
        var answering = false
        // A session that starts now knows nothing of what was said before
        // (a first answer that never came, or was stopped).
        let first = resumable || box?.process.isRunning == true ? line : ClaudeCodeSession.line(line, after: soFar())
        // A process that was already running and died can be resumed; one that
        // was just resumed and failed cannot.
        var resumed = box?.process.isRunning != true
        while true {
            do {
                let events = try await exchangeOnce(first) { event in
                    if event["type"]?.stringValue == "stream_event" { answering = true }
                    onEvent(event)
                }
                renewed = false
                return events
            } catch is CancellationError {
                throw CancellationError()
            } catch let e as BrainStuck {
                // Not a session that failed to start: a fresh one here would go
                // on without the conversation, so say what happened instead.
                throw ProviderError.silent(minutes: max(1, Int((e.limit / 60).rounded(.up))))
            } catch where resumable && box == nil && !answering && !resumed {
                resumed = true
            } catch where renewed && box == nil && !answering {
                // The new conversation did not start: once more, in another.
                renewed = false
                sessionID = UUID().uuidString.lowercased()
            } catch where resumable && box == nil && !answering {
                // The resumed session could not start: a fresh one, told what
                // was said so far. (Not once it was answering: its actions may
                // already have been done.)
                resumable = false
                sessionID = UUID().uuidString.lowercased()
                return try await exchangeOnce(ClaudeCodeSession.line(line, after: soFar()), onEvent: onEvent)
            }
        }
    }

    private func exchangeOnce(_ line: String, onEvent: @escaping (JSONValue) -> Void) async throws -> [JSONValue] {
        try Task.checkCancellation()
        if box == nil || box?.process.isRunning != true { try launch() }
        guard let box, let lines else { throw ProviderError.badResponse("claude did not start") }
        box.send(line)
        let heard = Heard()
        let limit = silenceLimit
        let watchdog = Task { @MainActor in
            while !Task.isCancelled {
                try? await Task.sleep(nanoseconds: 1_000_000_000)
                if Date().timeIntervalSince(heard.last) > limit {
                    heard.stuck = true
                    box.terminate()
                    return
                }
            }
        }
        defer { watchdog.cancel() }
        let events: [JSONValue] = await withTaskCancellationHandler {
            var collected: [JSONValue] = []
            var iterator = lines.makeAsyncIterator()
            while let text = await iterator.next() {
                heard.last = Date()
                guard let event = try? JSONValue.parse(text) else { continue }
                onEvent(event)
                // The pieces are told, not kept: the whole message follows.
                if event["type"]?.stringValue == "stream_event" { continue }
                collected.append(event)
                if event["type"]?.stringValue == "result" { break }
            }
            return collected
        } onCancel: {
            box.terminate()
        }
        if Task.isCancelled {
            stop()
            throw CancellationError()
        }
        if heard.stuck {
            stop()
            throw BrainStuck(limit: limit)
        }
        guard events.last?["type"]?.stringValue == "result" else {
            stop()
            let tail = stderrTail()
            if tail.contains("unknown option") { throw ClaudeCodeSession.problem(tail) }
            throw ProviderError.badResponse("claude exited: \(tail)")
        }
        resumable = true
        return events
    }

    private func launch() throws {
        stop()
        // A process started ahead of time with the same flags: about two
        // seconds sooner to the first answer than starting one now.
        if !resumable, let warm = Self.takeWarm(arguments) {
            box = warm.box
            lines = warm.lines
            sessionID = warm.sessionID
            Self.onLaunch?(true)
            return
        }
        Self.onLaunch?(false)
        let (newBox, stream) = try Self.spawn(executable: executable, arguments: arguments + (resumable ? ["--resume", sessionID] : ["--session-id", sessionID]), workingDirectory: workingDirectory, environment: Self.environment(key: key()))
        box = newBox
        lines = stream
    }

    // MARK: Processes started ahead of time

    private struct Warm {
        let box: ClaudeProcessBox
        let lines: AsyncStream<String>
        let sessionID: String
        let born: Date
    }

    private static var warm: [[String]: Warm] = [:]
    /// Told whether each start used a waiting process (for the app's log).
    public static var onLaunch: ((_ warm: Bool) -> Void)?
    /// A waiting process older than this is replaced (the key and settings stay fresh).
    static let warmLifetime: TimeInterval = 15 * 60

    private static func takeWarm(_ arguments: [String]) -> Warm? {
        guard let w = warm.removeValue(forKey: arguments) else { return nil }
        guard w.box.process.isRunning, Date().timeIntervalSince(w.born) < warmLifetime else {
            w.box.terminate()
            return nil
        }
        return w
    }

    /// Starts `claude` with these flags now, so the next task with the same
    /// flags finds it ready. It waits for input and uses no tokens until then.
    public static func prewarm(executable: URL, arguments: [String], workingDirectory: URL) {
        if let w = warm[arguments] {
            if w.box.process.isRunning, Date().timeIntervalSince(w.born) < warmLifetime { return }
            w.box.terminate()
            warm[arguments] = nil
        }
        // A process for the same role with an older prompt (memory or the
        // date changed), or one past its lifetime, would never be used.
        let slot = slotKey(arguments)
        for (key, w) in warm where slotKey(key) == slot || !w.box.process.isRunning || Date().timeIntervalSince(w.born) >= warmLifetime {
            w.box.terminate()
            warm[key] = nil
        }
        // At most a few waiting processes: drop the oldest.
        while warm.count >= 5, let oldest = warm.min(by: { $0.value.born < $1.value.born }) {
            oldest.value.box.terminate()
            warm[oldest.key] = nil
        }
        let id = UUID().uuidString.lowercased()
        guard let (box, stream) = try? spawn(executable: executable, arguments: arguments + ["--session-id", id], workingDirectory: workingDirectory) else { return }
        warm[arguments] = Warm(box: box, lines: stream, sessionID: id, born: Date())
    }

    /// Claude Code keeps every session (with its screenshots) under
    /// projects/<working folder> in its folder (`home`). Kitte's own sessions only matter
    /// while a task can still be resumed, so older ones are removed. Only
    /// files from `since` on are touched (older ones wait for the user).
    @discardableResult
    public static func removeOldSessions(workingDirectory: URL, olderThan age: TimeInterval = 24 * 3600, since: Date, now: Date = Date()) -> Int {
        let fm = FileManager.default
        let folder = home.appendingPathComponent("projects/" + projectFolderName(for: workingDirectory), isDirectory: true)
        guard let items = try? fm.contentsOfDirectory(at: folder, includingPropertiesForKeys: [.contentModificationDateKey], options: [.skipsHiddenFiles]) else { return 0 }
        var removed = 0
        for item in items {
            guard let date = (try? item.resourceValues(forKeys: [.contentModificationDateKey]))?.contentModificationDate,
                  date >= since, now.timeIntervalSince(date) > age else { continue }
            // A session's file and its folder of attachments share the id.
            let name = item.deletingPathExtension().lastPathComponent
            guard UUID(uuidString: name) != nil else { continue }
            if (try? fm.removeItem(at: item)) != nil { removed += 1 }
        }
        return removed
    }

    /// How Claude Code names a working folder under its projects.
    public static func projectFolderName(for directory: URL) -> String {
        String(directory.standardizedFileURL.path.map { $0.isASCII && ($0.isLetter || $0.isNumber) ? $0 : "-" })
    }

    /// The flags with only the start of the system prompt: one waiting
    /// process per role (the rest of the prompt holds memory and the date).
    static func slotKey(_ arguments: [String]) -> [String] {
        var out: [String] = []
        var prompt = false
        for a in arguments {
            out.append(prompt ? String(a.prefix(80)) : a)
            prompt = a == "--system-prompt" || a == "--append-system-prompt"
        }
        return out
    }

    public static func dropWarm() {
        for w in warm.values { w.box.terminate() }
        warm = [:]
    }

    /// Claude Code's folder for Kitte's sessions: apart from the person's own.
    static var home: URL { JSONFileStore.applicationSupport().directory.appendingPathComponent("claude-home", isDirectory: true) }

    /// What the brain's process gets from Kitte's own environment: the key, and
    /// nothing else of Claude's. Kitte may have been started from a Claude Code
    /// session, whose variables would make this one act as part of it (a
    /// second model call after every reply, 1.5-2 s) or on another account.
    static func childEnvironment(from own: [String: String] = ProcessInfo.processInfo.environment, key: String, folder: URL = home) -> [String: String] {
        var env = own.filter { !$0.key.hasPrefix("CLAUDE") && !$0.key.hasPrefix("ANTHROPIC_") }
        env["ANTHROPIC_API_KEY"] = key
        env["CLAUDE_CONFIG_DIR"] = folder.path
        if let standIn = BrainKey.standIn { env["ANTHROPIC_BASE_URL"] = standIn }
        return withPath(env)
    }

    /// Fails with words for the person when there is no key.
    static func environment(key: String? = BrainKey.read(.claudeCode)) throws -> [String: String] {
        guard let key else { throw BrainKey.missing(.claudeCode) }
        return childEnvironment(key: key)
    }

    static func withPath(_ own: [String: String], home: String = NSHomeDirectory()) -> [String: String] {
        var env = own
        env["PATH"] = [env["PATH"], "\(home)/.local/bin", "/opt/homebrew/bin", "/usr/local/bin", "/usr/bin", "/bin"]
            .compactMap { $0 }.joined(separator: ":")
        return env
    }

    static func spawn(executable: URL, arguments: [String], workingDirectory: URL, environment: [String: String]? = nil, log: String = "claude-stderr.log") throws -> (ClaudeProcessBox, AsyncStream<String>) {
        let env = try environment ?? Self.environment()
        try FileManager.default.createDirectory(at: workingDirectory, withIntermediateDirectories: true)
        let stderrURL = workingDirectory.appendingPathComponent(log)
        // Several processes write here (appending); start over past 512 KB.
        let size = (try? FileManager.default.attributesOfItem(atPath: stderrURL.path)[.size] as? Int) ?? nil
        if size == nil || size! > 512 * 1024 { FileManager.default.createFile(atPath: stderrURL.path, contents: nil) }
        let process = Process()
        process.executableURL = executable
        let (flags, told) = PrivatePrompt.hidden(arguments, in: workingDirectory)
        process.arguments = flags
        process.currentDirectoryURL = workingDirectory
        process.environment = env
        let stdinPipe = Pipe()
        let stdoutPipe = Pipe()
        process.standardInput = stdinPipe
        process.standardOutput = stdoutPipe
        let err = FileHandle(forWritingAtPath: stderrURL.path)
        err?.seekToEndOfFile()
        process.standardError = err ?? FileHandle.nullDevice
        let (stream, continuation) = AsyncStream<String>.makeStream()
        // Each pipe gets its own reader. (`FileHandle.bytes` reads every pipe
        // on one shared serial queue with blocking reads: a waiting process
        // that says nothing would hold up the answers of all the others.)
        let reader = stdoutPipe.fileHandleForReading
        let pending = LineBuffer()
        let unread = Once()
        reader.readabilityHandler = { handle in
            let chunk = handle.availableData
            if told != nil, unread.take() { PrivatePrompt.drop(told) }   // it speaks, or is gone: it has read it
            if chunk.isEmpty {
                handle.readabilityHandler = nil
                if let rest = pending.flush() { continuation.yield(rest) }
                continuation.finish()
                return
            }
            for line in pending.append(chunk) { continuation.yield(line) }
        }
        do { try process.run() } catch { PrivatePrompt.drop(told); throw error }
        return (ClaudeProcessBox(process: process, stdin: stdinPipe.fileHandleForWriting), stream)
    }

    private func stderrTail() -> String {
        let text = (try? String(contentsOf: stderrURL, encoding: .utf8)) ?? ""
        let tail = text.trimmingCharacters(in: .whitespacesAndNewlines).suffix(400)
        return tail.isEmpty ? "no output" : String(tail)
    }
}
