import CoreGraphics
import Foundation
@testable import KitteKit

@MainActor
final class FakeSession: ModelSession {
    var turns: [ModelTurn]
    private(set) var inputs: [TurnInput] = []
    var imageCount: Int { 0 }
    var onSend: ((TurnInput) -> Void)?

    init(_ turns: [ModelTurn]) { self.turns = turns }

    func send(_ input: TurnInput) async throws -> ModelTurn {
        inputs.append(input)
        onSend?(input)
        guard !turns.isEmpty else { return ModelTurn(text: ["(no more turns)"], stopReason: .endTurn) }
        return turns.removeFirst()
    }
}

@MainActor
final class FakeScreen: ScreenProvider {
    var displayList: [DisplayInfo]
    var imageSize: (Int, Int)
    private(set) var captures = 0
    /// macOS refuses a picture for a while.
    var failing = false
    /// Screenshots after this many fail (permission taken away).
    var failCapturesAfter = Int.max
    /// Runs before each screenshot (a display unplugged meanwhile).
    var onCapture: ((Int) -> Void)?
    private(set) var regions: [CGRect] = []
    private(set) var lastMarks: [Annotation] = []
    /// What `waitForScreen` reports (nil: cannot tell).
    var screenChanges: Bool?

    func waitForScreen(since start: Date, minimum: Double) async -> Bool? { screenChanges }

    init(displays: [DisplayInfo] = [FakeScreen.display], imageSize: (Int, Int) = (500, 250)) {
        displayList = displays
        self.imageSize = imageSize
    }

    /// A 1000x500 pt display that starts at x = 100 (so mapping offsets show).
    nonisolated static let display = DisplayInfo(id: 1, name: "Test", frame: CGRect(x: 100, y: 0, width: 1000, height: 500), scaleFactor: 2, isMain: true)

    func displays() async throws -> [DisplayInfo] { displayList }

    func capture(display: DisplayInfo, limits: ImageLimits, marks: [Annotation]) async throws -> ImagePayload {
        captures += 1
        onCapture?(captures)
        if !displayList.contains(where: { $0.id == display.id }) { throw ProviderError.badResponse("display gone") }
        if captures > failCapturesAfter || failing { throw ProviderError.badResponse("no screen") }
        lastMarks = marks
        return ImagePayload(base64: "SU1H", mediaType: "image/jpeg", width: imageSize.0, height: imageSize.1)
    }

    func captureRegion(_ rect: CGRect, display: DisplayInfo, limits: ImageLimits) async throws -> ImagePayload {
        regions.append(rect)
        return ImagePayload(base64: "Wk9PTQ==", mediaType: "image/jpeg", width: 400, height: 300)
    }
}

@MainActor
final class FakeInput: InputDriver {
    private(set) var ops: [InputOperation] = []
    private(set) var releases = 0
    var cursor = CGPoint(x: 600, y: 250)
    var failNext = false
    var onPerform: ((InputOperation) -> Void)?
    /// How long each one takes.
    var takes = 0.0

    func perform(_ op: InputOperation) async throws {
        onPerform?(op)
        if takes > 0 { try await Task.sleep(nanoseconds: UInt64(takes * 1e9)) }
        if failNext {
            failNext = false
            throw ActionFailed(message: "boom")
        }
        ops.append(op)
        if case .move(let p) = op { cursor = p }
        if case .click(_, _, let p, _) = op { cursor = p }
    }

    func cursorLocation() -> CGPoint { cursor }
    func releaseAll() { releases += 1 }
}

@MainActor
final class FakeDelegate: AgentDelegate {
    var events: [AgentEvent] = []
    var guides: [Ability?] = []
    func showGuide(_ about: Ability?) { guides.append(about) }
    var decisions: [ConfirmationDecision] = []
    var confirmations: [ConfirmationRequest] = []
    var answer: String? = "blue"
    var context = RiskContext(frontmostBundleID: "com.apple.TextEdit", frontmostAppName: "TextEdit")
    var annotations: [Annotation] = []
    var marks: [Annotation] = []
    var performed: [(ComputerAction, CGPoint?)] = []
    var onWillPerform: ((Int) -> Void)?
    var addingWords = false
    var speaking = false
    func userIsSpeaking() -> Bool { speaking }
    var missed: Bool?
    var onConfirm: (() -> Void)?
    var owners: [WindowOwner] = []

    /// The windows from the second reading on (something jumped in front).
    var ownersAfterLook: [WindowOwner]?

    func windowOwners() -> [WindowOwner] {
        defer { if let later = ownersAfterLook { owners = later } }
        return owners
    }

    func typingMissed(_ text: String) async -> Bool? { missed }

    func userIsAddingWords() -> Bool { addingWords }

    func agentEvent(_ event: AgentEvent) { events.append(event) }

    func confirm(_ request: ConfirmationRequest) async -> ConfirmationDecision {
        confirmations.append(request)
        onConfirm?()
        return decisions.isEmpty ? .approve : decisions.removeFirst()
    }

    func ask(_ question: String) async -> String? { answer }

    func showAnnotations(_ annotations: [Annotation], clearPrevious: Bool, seconds: Double) {
        self.annotations = annotations
        shownFor.append(seconds)
    }
    var shownFor: [Double] = []

    /// Where the cursor set out for, and how many steps were begun by then.
    var heads: [(to: CGPoint, after: Int)] = []
    func headOn(to global: CGPoint) { heads.append((global, performed.count)) }

    func willPerform(_ action: ComputerAction, at global: CGPoint?, display: DisplayInfo) async {
        performed.append((action, global))
        onWillPerform?(performed.count)
    }

    func riskContext() -> RiskContext { context }
    func userMarks() -> [Annotation] { marks }

    var saves: [(id: String?, name: String?, folder: String?)] = []
    var saved: Result<String, DrawingFile.SaveError> = .success("~/Pictures/Kitte/cat.png")
    func saveDrawing(id: String?, name: String?, folder: String?) -> Result<String, DrawingFile.SaveError> {
        saves.append((id, name, folder))
        return saved
    }

    var cards: [ScreenCard] = []
    func showCard(_ card: ScreenCard) { cards.append(card) }
    func drawnCard(id: String?) -> ScreenCard? { cards.last { $0.picture?.complete == true && (id == nil || $0.id == id) } }
    func look(at drawing: ScreenCard) -> ImagePayload? { ImagePayload(base64: "TE9PSw==", mediaType: "image/png", width: 720, height: 720) }
    var onScreen: [ScreenCardInfo] = []
    var moves: [(String, ScreenCard.Placement)] = []
    func screenCards() -> [ScreenCardInfo] { onScreen }
    func moveCard(id: String, to placement: ScreenCard.Placement) -> Bool {
        guard onScreen.contains(where: { $0.id == id }) else { return false }
        moves.append((id, placement))
        return true
    }
}

/// Records requests and replays canned responses.
final class FakeTransport: HTTPTransport, @unchecked Sendable {
    private let lock = NSLock()
    private var responses: [(Int, String)]
    private(set) var requests: [URLRequest] = []

    init(_ responses: [(Int, String)]) { self.responses = responses }

    func send(_ request: URLRequest) async throws -> (Data, HTTPURLResponse) {
        let (status, body) = lock.withLock { () -> (Int, String) in
            requests.append(request)
            return responses.isEmpty ? (500, "{}") : responses.removeFirst()
        }
        let response = HTTPURLResponse(url: request.url!, statusCode: status, httpVersion: nil, headerFields: nil)!
        return (Data(body.utf8), response)
    }

    var lastBody: JSONValue? {
        lock.withLock { requests.last?.httpBody.flatMap { try? JSONValue.decode($0) } }
    }

    func body(_ i: Int) -> JSONValue? {
        lock.withLock { requests[i].httpBody.flatMap { try? JSONValue.decode($0) } }
    }
}

func call(_ name: String, _ input: JSONValue = [:], id: String = UUID().uuidString, toolset: String? = "computer") -> ToolCall {
    ToolCall(id: id, name: name, toolset: toolset, input: input)
}

func toolTurn(_ calls: ToolCall...) -> ModelTurn {
    ModelTurn(toolCalls: calls, stopReason: .toolUse)
}

func endTurn(_ text: String) -> ModelTurn {
    ModelTurn(text: [text], stopReason: .endTurn)
}
