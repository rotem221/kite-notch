import CoreGraphics
import Foundation

/// A tool call the model made: a computer-toolset member or a custom tool.
public struct ToolCall: Sendable, Equatable {
    public var id: String
    public var name: String
    /// "computer" for toolset members, nil for custom tools.
    public var toolset: String?
    public var input: JSONValue

    public init(id: String, name: String, toolset: String?, input: JSONValue) {
        self.id = id
        self.name = name
        self.toolset = toolset
        self.input = input
    }

    public var isComputerAction: Bool { toolset == "computer" }
}

public struct ImagePayload: Sendable, Equatable {
    public var base64: String
    public var mediaType: String
    public var width: Int
    public var height: Int
    /// A drawing of Kitte's own, alone: not a look at the screen.
    public var ofDrawing = false

    public init(base64: String, mediaType: String, width: Int, height: Int) {
        self.base64 = base64
        self.mediaType = mediaType
        self.width = width
        self.height = height
    }
}

extension [ResultContent] {
    /// A picture of the screen (or of a part of it) is among them.
    var showScreen: Bool { contains { if case .image(let i) = $0 { !i.ofDrawing } else { false } } }
}

public enum ResultContent: Sendable, Equatable {
    case text(String)
    case image(ImagePayload)
}

public struct ToolResult: Sendable, Equatable {
    public var toolUseID: String
    public var toolset: String?
    public var content: [ResultContent]
    public var isError: Bool

    public init(toolUseID: String, toolset: String?, content: [ResultContent], isError: Bool = false) {
        self.toolUseID = toolUseID
        self.toolset = toolset
        self.content = content
        self.isError = isError
    }

    public static func text(_ call: ToolCall, _ text: String, isError: Bool = false) -> ToolResult {
        ToolResult(toolUseID: call.id, toolset: call.toolset, content: [.text(text)], isError: isError)
    }
}

/// What the app sends to the model in one request.
public struct TurnInput: Sendable, Equatable {
    public var toolResults: [ToolResult]
    public var userText: [String]
    public var images: [ImagePayload]

    public init(toolResults: [ToolResult] = [], userText: [String] = [], images: [ImagePayload] = []) {
        self.toolResults = toolResults
        self.userText = userText
        self.images = images
    }

    public var isEmpty: Bool { toolResults.isEmpty && userText.isEmpty && images.isEmpty }
}

public enum StopReason: Sendable, Equatable {
    case endTurn
    case toolUse
    case maxTokens
    case pauseTurn
    case refusal(category: String?)
    case other(String)

    public init(raw: String?, refusalCategory: String? = nil) {
        switch raw {
        case "end_turn", "stop", "stop_sequence": self = .endTurn
        case "tool_use", "tool_calls": self = .toolUse
        case "max_tokens", "length": self = .maxTokens
        case "pause_turn": self = .pauseTurn
        case "refusal", "content_filter": self = .refusal(category: refusalCategory)
        default: self = .other(raw ?? "unknown")
        }
    }
}

public struct Usage: Sendable, Equatable {
    public var inputTokens: Int
    public var outputTokens: Int
    public var cacheReadTokens: Int

    public init(inputTokens: Int = 0, outputTokens: Int = 0, cacheReadTokens: Int = 0) {
        self.inputTokens = inputTokens
        self.outputTokens = outputTokens
        self.cacheReadTokens = cacheReadTokens
    }
}

/// One model response, normalized across providers.
public struct ModelTurn: Sendable, Equatable {
    public var text: [String]
    public var thinking: [String]
    public var toolCalls: [ToolCall]
    public var stopReason: StopReason
    public var usage: Usage?
    public var model: String?

    public init(text: [String] = [], thinking: [String] = [], toolCalls: [ToolCall] = [], stopReason: StopReason = .endTurn, usage: Usage? = nil, model: String? = nil) {
        self.text = text
        self.thinking = thinking
        self.toolCalls = toolCalls
        self.stopReason = stopReason
        self.usage = usage
        self.model = model
    }
}

public struct PlanStep: Sendable, Equatable, Codable, Identifiable {
    public enum Status: String, Sendable, Codable { case pending, inProgress = "in_progress", done, skipped }
    public var id: Int
    public var title: String
    public var status: Status

    public init(id: Int, title: String, status: Status) {
        self.id = id
        self.title = title
        self.status = status
    }
}

/// A shape drawn on the screen overlay, in global points.
public struct Annotation: Sendable, Equatable, Codable, Identifiable {
    public enum Kind: String, Sendable, Codable { case rect, circle, arrow, text, highlight, freehand }
    public var id: UUID
    public var kind: Kind
    public var points: [CGPoint]
    public var text: String?
    public var colorHex: String
    /// true when the user drew it (it is composited into screenshots so the model sees it).
    public var byUser: Bool
    /// Inside colour for a circle, rectangle or closed path (nil: outline only).
    public var fillHex: String?
    /// Stroke width in points (nil: the default).
    public var lineWidth: Double?
    /// A freehand path that joins its last point to its first.
    public var closed: Bool?

    public init(id: UUID = UUID(), kind: Kind, points: [CGPoint], text: String? = nil, colorHex: String = "#FF2D55", byUser: Bool = false) {
        self.id = id
        self.kind = kind
        self.points = points
        self.text = text
        self.colorHex = colorHex
        self.byUser = byUser
    }

    public var bounds: CGRect {
        guard let first = points.first else { return .null }
        return points.dropFirst().reduce(CGRect(origin: first, size: .zero)) { $0.union(CGRect(origin: $1, size: .zero)) }
    }
}

public struct ConfirmationRequest: Sendable, Equatable, Identifiable {
    public enum Source: Sendable, Equatable { case policy, model }
    public var id: UUID
    public var title: String
    public var detail: String
    public var reasons: [String]
    public var risk: RiskLevel
    public var source: Source
    /// Global point the action targets, for the overlay.
    public var target: CGPoint?

    public init(id: UUID = UUID(), title: String, detail: String, reasons: [String], risk: RiskLevel, source: Source, target: CGPoint? = nil) {
        self.id = id
        self.title = title
        self.detail = detail
        self.reasons = reasons
        self.risk = risk
        self.source = source
        self.target = target
    }
}

public enum ConfirmationDecision: Sendable, Equatable {
    case approve
    case deny(reason: String?)
}

public enum AgentPhase: Sendable, Equatable {
    case idle
    case thinking
    case acting
    case paused
    case awaitingConfirmation
    case awaitingAnswer
}

public enum AgentOutcome: Sendable, Equatable {
    case completed(String)
    case stopped
    case failed(String)
    case stepLimit
}

public enum AgentEvent: Sendable, Equatable {
    case phase(AgentPhase)
    case assistantText(String)
    case thinking(String)
    case actionStarted(id: String, summary: String, symbol: String, risk: RiskLevel)
    case actionFinished(id: String, success: Bool, message: String?)
    case plan([PlanStep])
    case screenshot(display: String, width: Int, height: Int)
    case displaySwitched(DisplayInfo)
    case usage(Usage)
    case notice(String)
    /// The model zoomed into this region (global points): usually where the
    /// answer or result is, so the app can show its reply next to it.
    case focusRegion(CGRect)
    /// The brain is out of reach and keeps trying; nil: it answers again.
    case brainTrouble(BrainTrouble?)
    /// Works along with what the user says to others, or no longer.
    case following(Bool)
}
