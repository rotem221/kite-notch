using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kitte.Core;

// Names here that could not follow the Swift ones, because in C# a type cannot
// hold an inner type and a member with one name: `PlanStep.Status` is
// `PlanStepStatus`, `Annotation.Kind` is `AnnotationKind`,
// `ConfirmationRequest.Source` is `ConfirmationRequestSource`. A case that
// carries one thing without a name calls it `Value`.

/// <summary>A tool call the model made: a computer-toolset member or a custom tool.</summary>
public sealed record ToolCall
{
    public ToolCall(string id, string name, string? toolset, JSONValue input)
    {
        Id = id;
        Name = name;
        Toolset = toolset;
        Input = input;
    }

    public string Id { get; init; }
    public string Name { get; init; }
    /// <summary>"computer" for toolset members, null for custom tools.</summary>
    public string? Toolset { get; init; }
    public JSONValue Input { get; init; }

    public bool IsComputerAction => Toolset == "computer";
}

public sealed record ImagePayload
{
    public ImagePayload(string base64, string mediaType, int width, int height)
    {
        Base64 = base64;
        MediaType = mediaType;
        Width = width;
        Height = height;
    }

    public string Base64 { get; init; }
    public string MediaType { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
}

public abstract record ResultContent
{
    public sealed record Text(string Value) : ResultContent;
    public sealed record Image(ImagePayload Value) : ResultContent
    {
        /// <summary>A drawing alone, not the screen: nobody has looked at the screen with it.</summary>
        public bool OfDrawing { get; init; }
    }
}

public sealed record ToolResult
{
    public ToolResult(string toolUseID, string? toolset, IReadOnlyList<ResultContent> content, bool isError = false)
    {
        ToolUseID = toolUseID;
        Toolset = toolset;
        Content = content.ToValueList();
        IsError = isError;
    }

    public string ToolUseID { get; init; }
    public string? Toolset { get; init; }
    public ValueList<ResultContent> Content { get; init; }
    public bool IsError { get; init; }

    public static ToolResult Text(ToolCall call, string text, bool isError = false) =>
        new(call.Id, call.Toolset, [new ResultContent.Text(text)], isError);
}

/// <summary>What the app sends to the model in one request.</summary>
public sealed record TurnInput
{
    public TurnInput(IReadOnlyList<ToolResult>? toolResults = null, IReadOnlyList<string>? userText = null, IReadOnlyList<ImagePayload>? images = null)
    {
        ToolResults = toolResults?.ToValueList() ?? [];
        UserText = userText?.ToValueList() ?? [];
        Images = images?.ToValueList() ?? [];
    }

    public ValueList<ToolResult> ToolResults { get; init; }
    public ValueList<string> UserText { get; init; }
    public ValueList<ImagePayload> Images { get; init; }

    public bool IsEmpty => ToolResults.IsEmpty && UserText.IsEmpty && Images.IsEmpty;
}

public abstract record StopReason
{
    public sealed record EndTurn : StopReason { public static readonly EndTurn It = new(); }
    public sealed record ToolUse : StopReason { public static readonly ToolUse It = new(); }
    public sealed record MaxTokens : StopReason { public static readonly MaxTokens It = new(); }
    public sealed record PauseTurn : StopReason { public static readonly PauseTurn It = new(); }
    public sealed record Refusal(string? Category) : StopReason;
    public sealed record Other(string Value) : StopReason;

    public static StopReason From(string? raw, string? refusalCategory = null) => raw switch
    {
        "end_turn" or "stop" or "stop_sequence" => EndTurn.It,
        "tool_use" or "tool_calls" => ToolUse.It,
        "max_tokens" or "length" => MaxTokens.It,
        "pause_turn" => PauseTurn.It,
        "refusal" or "content_filter" => new Refusal(refusalCategory),
        _ => new Other(raw ?? "unknown"),
    };
}

public sealed record Usage
{
    public Usage(int inputTokens = 0, int outputTokens = 0, int cacheReadTokens = 0)
    {
        InputTokens = inputTokens;
        OutputTokens = outputTokens;
        CacheReadTokens = cacheReadTokens;
    }

    public int InputTokens { get; init; }
    public int OutputTokens { get; init; }
    public int CacheReadTokens { get; init; }
}

/// <summary>One model response, normalized across providers.</summary>
public sealed record ModelTurn
{
    public ModelTurn(IReadOnlyList<string>? text = null, IReadOnlyList<string>? thinking = null, IReadOnlyList<ToolCall>? toolCalls = null, StopReason? stopReason = null, Usage? usage = null, string? model = null)
    {
        Text = text?.ToValueList() ?? [];
        Thinking = thinking?.ToValueList() ?? [];
        ToolCalls = toolCalls?.ToValueList() ?? [];
        StopReason = stopReason ?? StopReason.EndTurn.It;
        Usage = usage;
        Model = model;
    }

    public ValueList<string> Text { get; init; }
    public ValueList<string> Thinking { get; init; }
    public ValueList<ToolCall> ToolCalls { get; init; }
    public StopReason StopReason { get; init; }
    public Usage? Usage { get; init; }
    public string? Model { get; init; }
}

public enum PlanStepStatus
{
    Pending,
    [JsonStringEnumMemberName("in_progress")] InProgress,
    Done,
    Skipped,
}

public sealed record PlanStep
{
    [JsonConstructor]
    public PlanStep(int id, string title, PlanStepStatus status)
    {
        Id = id;
        Title = title;
        Status = status;
    }

    public int Id { get; init; }
    public string Title { get; init; }
    public PlanStepStatus Status { get; init; }
}

public enum AnnotationKind { Rect, Circle, Arrow, Text, Highlight, Freehand }

/// <summary>A shape drawn on the screen overlay, in global points.</summary>
public sealed record Annotation
{
    public Annotation(AnnotationKind kind, IReadOnlyList<CGPoint> points, string? text = null, string colorHex = "#FF2D55", bool byUser = false, Guid? id = null)
    {
        Id = id ?? Guid.NewGuid();
        Kind = kind;
        Points = points.ToValueList();
        Text = text;
        ColorHex = colorHex;
        ByUser = byUser;
    }

    public Guid Id { get; set; }
    public AnnotationKind Kind { get; set; }
    public ValueList<CGPoint> Points { get; set; }
    public string? Text { get; set; }
    public string ColorHex { get; set; }
    /// <summary>True when the user drew it (it is composited into screenshots so the model sees it).</summary>
    public bool ByUser { get; set; }
    /// <summary>Inside colour for a circle, rectangle or closed path (null: outline only).</summary>
    public string? FillHex { get; set; }
    /// <summary>Stroke width in points (null: the default).</summary>
    public double? LineWidth { get; set; }
    /// <summary>A freehand path that joins its last point to its first.</summary>
    public bool? Closed { get; set; }

    public CGRect Bounds
    {
        get
        {
            if (Points.IsEmpty) return CGRect.Null;
            var r = new CGRect(Points[0], CGSize.Zero);
            foreach (var p in Points) r = r.Union(new CGRect(p, CGSize.Zero));
            return r;
        }
    }
}

public enum ConfirmationRequestSource { Policy, Model }

public sealed record ConfirmationRequest
{
    public ConfirmationRequest(string title, string detail, IReadOnlyList<string> reasons, RiskLevel risk, ConfirmationRequestSource source, CGPoint? target = null, Guid? id = null)
    {
        Id = id ?? Guid.NewGuid();
        Title = title;
        Detail = detail;
        Reasons = reasons.ToValueList();
        Risk = risk;
        Source = source;
        Target = target;
    }

    public Guid Id { get; init; }
    public string Title { get; init; }
    public string Detail { get; init; }
    public ValueList<string> Reasons { get; init; }
    public RiskLevel Risk { get; init; }
    public ConfirmationRequestSource Source { get; init; }
    /// <summary>Global point the action targets, for the overlay.</summary>
    public CGPoint? Target { get; init; }
}

public abstract record ConfirmationDecision
{
    public sealed record Approve : ConfirmationDecision { public static readonly Approve It = new(); }
    public sealed record Deny(string? Reason) : ConfirmationDecision;
}

public enum AgentPhase { Idle, Thinking, Acting, Paused, AwaitingConfirmation, AwaitingAnswer }

public abstract record AgentOutcome
{
    public sealed record Completed(string Value) : AgentOutcome;
    public sealed record Stopped : AgentOutcome { public static readonly Stopped It = new(); }
    public sealed record Failed(string Value) : AgentOutcome;
    public sealed record StepLimit : AgentOutcome { public static readonly StepLimit It = new(); }
}

public abstract record AgentEvent
{
    public sealed record Phase(AgentPhase Value) : AgentEvent;
    public sealed record AssistantText(string Value) : AgentEvent;
    public sealed record Thinking(string Value) : AgentEvent;
    public sealed record ActionStarted(string Id, string Summary, string Symbol, RiskLevel Risk) : AgentEvent;
    public sealed record ActionFinished(string Id, bool Success, string? Message) : AgentEvent;
    public sealed record Plan(ValueList<PlanStep> Value) : AgentEvent;
    public sealed record Screenshot(string Display, int Width, int Height) : AgentEvent;
    public sealed record DisplaySwitched(DisplayInfo Value) : AgentEvent;
    public sealed record Usage(Kitte.Core.Usage Value) : AgentEvent;
    public sealed record Notice(string Value) : AgentEvent;
    /// <summary>The model zoomed into this region (global points): usually where the
    /// answer or result is, so the app can show its reply next to it.</summary>
    public sealed record FocusRegion(CGRect Value) : AgentEvent;
    /// <summary>The brain is out of reach and keeps trying; null: it answers again.</summary>
    public sealed record BrainTrouble(Kitte.Core.BrainTrouble? Value) : AgentEvent;
    /// <summary>Works along with what the user says to others, or no longer.</summary>
    public sealed record Following(bool Value) : AgentEvent;
}

/// <summary>Swift's <c>rawValue</c> of an enum whose values are words: the name
/// with a small first letter, or the one in <c>JsonStringEnumMemberName</c>.</summary>
public static class RawValues
{
    public static string RawValue<T>(this T value) where T : struct, Enum => Names<T>.Of.TryGetValue(value, out var s) ? s : value.ToString();
    /// <summary>The value with this raw name, letter by letter; null when there is none.</summary>
    public static T? From<T>(string? raw) where T : struct, Enum
    {
        if (raw is not null) foreach (var (value, name) in Names<T>.Of) if (name == raw) return value;
        return null;
    }

    private static class Names<T> where T : struct, Enum
    {
        internal static readonly Dictionary<T, string> Of = Build();
        private static Dictionary<T, string> Build()
        {
            var d = new Dictionary<T, string>();
            foreach (var f in typeof(T).GetFields(BindingFlags.Public | BindingFlags.Static))
                d.TryAdd((T)f.GetValue(null)!, f.GetCustomAttribute<JsonStringEnumMemberNameAttribute>()?.Name ?? JsonNamingPolicy.CamelCase.ConvertName(f.Name));
            return d;
        }
    }
}
