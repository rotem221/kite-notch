import Foundation
import Testing
@testable import KitteKit

/// How long until the first action, with the real brain on a made-up screen
/// (KITTE_SPEED=1). Nothing is clicked and nothing on the real screen is read.
@MainActor @Suite(.enabled(if: ProcessInfo.processInfo.environment["KITTE_SPEED"] == "1"), .serialized)
struct LiveSpeed {
    /// The words, and how many of them make the first clear part.
    static let said: [(String, Int)] = [
        ("תפתח את המחשבון ותחשב לי כמה זה מאה עשרים ושבע כפול שמונה", 3),
        ("תפתח את הפתקים ותכתוב פתק חדש עם רשימת קניות של חלב לחם וביצים", 3),
        ("תיכנס לתיקיית ההורדות ותמצא לי את הקובץ האחרון שירד ותפתח אותו", 3),
        ("תפתח את ספארי ותבדוק לי מה מזג האוויר מחר בחיפה", 3),
    ]
    static let wordsPerSecond = 2.9 // measured in Kitte's own log

    func config(_ model: String) -> ProviderConfig { var c = ProviderConfig(kind: .claudeCode); c.model = model; c.effort = "low"; return c }

    @Test func firstAction() async throws {
        let env = ProcessInfo.processInfo.environment
        let shot = ImagePayload(base64: try Data(contentsOf: URL(fileURLWithPath: env["KITTE_DESK"]!)).base64EncodedString(), mediaType: "image/jpeg", width: 1440, height: 935)
        let display = DisplayInfo(id: 1, name: "Main", frame: CGRect(x: 0, y: 0, width: 1440, height: 935), scaleFactor: 2, isMain: true)
        let system = SystemPrompt.build(contextNotes: [], displays: [display], activeIndex: 0)
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("kite-live-speed")
        let elements = "Screen elements (Finder, window \"Documents\"): [Downloads (270,313)] [Applications (270,211)] [Dock: Safari (547,892)] [Dock: Notes (711,892)] [Dock: Calculator (793,892)]"
        for model in (env["KITTE_MODELS"] ?? "claude-sonnet-5-5").split(separator: ",").map(String.init) {
            for (text, k) in Self.said {
                for early in [false, true] {
                    let words = text.split(separator: " "), part = words.prefix(k).joined(separator: " ")
                    let c = config(model)
                    SessionFactory.prewarm(config: c, system: system, tools: KitteTools.all, workingDirectory: dir)
                    try await Task.sleep(nanoseconds: 3_500_000_000)
                    let s = try #require(SessionFactory.make(config: c, system: system, tools: KitteTools.all, workingDirectory: dir) as? EarlyModelSession)
                    let t = Date(); var first: (Double, String)?
                    let ask = early ? SpeechIntent.earlyTask(part) : text + SpeechIntent.languageHint(text)
                    let turn = try await s.send(TurnInput(userText: [ask, elements], images: [shot])) { p in
                        if case .call(let call) = p, first == nil { first = (Date().timeIntervalSince(t), "\(call.name) \(call.input.encodedString().prefix(90))") }
                    }
                    let step = first?.0 ?? Date().timeIntervalSince(t)
                    let ahead = early ? Double(words.count - k) / Self.wordsPerSecond : 0
                    print(String(format: "SPEED %@ %@ first %.2f whole %.2f afterLastWord %.2f |", model, early ? "early" : "full ", step, Date().timeIntervalSince(t), step - ahead), first?.1 ?? "no action: \(turn.text.joined().prefix(60))")
                }
            }
        }
    }

    /// How many waits and escapes the brain puts in a block of known steps.
    @Test func waitsInABlock() async throws {
        let display = DisplayInfo(id: 1, name: "Main", frame: CGRect(x: 0, y: 0, width: 1440, height: 935), scaleFactor: 2, isMain: true)
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("kite-live-speed")
        let elements = "Screen elements (Google Chrome, Google Slides \"Garden plan\", 4 slides, slide 1 open, a text box is being edited): [slide 2 thumbnail (1320,340)] [slide 3 thumbnail (1320,440)] [slide 4 thumbnail (1320,540)] [empty place of the picture (420,560)] [Arrange menu (560,120)] (it opens: [Centre on page (600,300)], which opens [Vertically (780,320)]). Behind it Finder, window \"Garden\": [tomato.png (300,400)] [cucumber.png (420,400)] [carrot.png (540,400)]. The slides have the same layout, and the pictures are small."
        let done = ProcessInfo.processInfo.environment["KITTE_FIRST_DONE"] == "1" ? "\nSlide 2 is done: you copied tomato.png in Finder, clicked slide 2, clicked the empty place, pasted, and centred it through the Arrange menu. You have just looked: the picture is in its place and centred. Slides 3 and 4 are left." : ""
        let text = "תעתיק את שלוש התמונות מהתיקייה Garden ב־Finder לשקופיות 2, 3 ו־4 לפי הסדר, ותמרכז כל תמונה לגובה דרך תפריט Arrange"
        let c = config(ProcessInfo.processInfo.environment["KITTE_MODELS"] ?? "claude-opus-5-6")
        for round in 0..<3 {
            for sparse in round % 2 == 0 ? [false, true] : [true, false] {
                SystemPrompt.sparseWaits = sparse
                let system = SystemPrompt.build(contextNotes: [], displays: [display], activeIndex: 0)
                let s = try #require(SessionFactory.make(config: c, system: system, tools: KitteTools.all, workingDirectory: dir))
                let t = Date()
                let turn = try await s.send(TurnInput(userText: [text + SpeechIntent.languageHint(text), elements + done]))
                func n(_ f: (ToolCall) -> Bool) -> Int { turn.toolCalls.filter(f).count }
                print("BLOCK \(c.model) \(sparse ? "sparse" : "before") calls \(turn.toolCalls.count) waits \(n { $0.name == "wait" }) escapes \(n { $0.name == "key" && $0.input.encodedString().lowercased().contains("esc") }) typed \(n { $0.name == "type" }) looks \(n { $0.name == "screenshot" })", String(format: "%.1fs", Date().timeIntervalSince(t)))
            }
        }
    }

    /// The same steps with and without a note before the action, in turns.
    @Test func withAndWithoutNotes() async throws {
        let env = ProcessInfo.processInfo.environment
        let shot = ImagePayload(base64: try Data(contentsOf: URL(fileURLWithPath: env["KITTE_DESK"]!)).base64EncodedString(), mediaType: "image/jpeg", width: 1440, height: 935)
        let display = DisplayInfo(id: 1, name: "Main", frame: CGRect(x: 0, y: 0, width: 1440, height: 935), scaleFactor: 2, isMain: true)
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("kite-live-speed")
        let elements = "Screen elements (Finder, window \"Documents\"): [Downloads (270,313)] [Applications (270,211)] [file Trip plan.docx (480,218)] [file Notes.txt (480,258)] [Dock: Safari (547,892)] [Dock: Notes (711,892)] [Dock: Calculator (793,892)]"
        let c = config(env["KITTE_MODELS"] ?? "claude-opus-5-6")
        for round in 0..<3 {
            for (text, _) in Self.said.prefix(3) {
                for notes in round % 2 == 0 ? [true, false] : [false, true] {
                    SystemPrompt.stepNotes = notes
                    let system = SystemPrompt.build(contextNotes: [], displays: [display], activeIndex: 0)
                    SessionFactory.prewarm(config: c, system: system, tools: KitteTools.all, workingDirectory: dir)
                    try await Task.sleep(nanoseconds: 2_000_000_000)
                    let s = try #require(SessionFactory.make(config: c, system: system, tools: KitteTools.all, workingDirectory: dir) as? EarlyModelSession)
                    var input = TurnInput(userText: [text + SpeechIntent.languageHint(text), elements], images: [shot])
                    for step in 1...2 {
                        let t = Date(); var first: Double?
                        let turn = try await s.send(input) { p in if case .call = p, first == nil { first = Date().timeIntervalSince(t) } }
                        print(String(format: "NOTES %@ %@ step%d first %.2f whole %.2f calls %d words %d", c.model, notes ? "with" : "none", step, first ?? -1, Date().timeIntervalSince(t), turn.toolCalls.count, SpeechIntent.words(turn.text.joined(separator: " ")).count), "|", turn.toolCalls.first.map { "\($0.name) \($0.input.encodedString().prefix(60))" } ?? "-", "|", turn.text.joined(separator: " ").prefix(70))
                        guard !turn.toolCalls.isEmpty else { break }
                        input = TurnInput(toolResults: turn.toolCalls.map { ToolResult(toolUseID: $0.id, toolset: $0.toolset, content: [.text("OK")]) }, userText: [elements], images: [shot])
                    }
                }
            }
        }
    }

    /// The thin layer: a tiny question with no picture, one word back.
    @Test func reflex() async throws {
        let system = "The user is speaking to their Mac; you get the words so far. If they already clearly ask to open or go to one app, folder or site, reply only with: OPEN <English name>. Otherwise reply only: WAIT."
        for model in (ProcessInfo.processInfo.environment["KITTE_REFLEX"] ?? "claude-haiku-5-5").split(separator: ",").map(String.init) {
            for (text, k) in Self.said + [("תשמע אני חושב שמחר כדאי", 5), ("תשלח לדנה הודעה שאני", 4)] {
                TextModel.prewarm(config: config(model), system: system)
                try await Task.sleep(nanoseconds: 3_000_000_000)
                let t = Date(), part = text.split(separator: " ").prefix(k).joined(separator: " ")
                let r = await TextModel.complete(config: config(model), system: system, prompt: part, timeout: 15)
                print(String(format: "REFLEX %@ %.2f |", model, Date().timeIntervalSince(t)), part, "→", r ?? "nothing")
            }
        }
    }
}
