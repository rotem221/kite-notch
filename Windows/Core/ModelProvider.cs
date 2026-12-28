using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kitte.Core;

/// <summary>A conversation with a model.</summary>
public interface IModelSession
{
    /// <summary>Cancelling ends the turn with an <see cref="OperationCanceledException"/>.</summary>
    Task<ModelTurn> Send(TurnInput input, CancellationToken cancel = default);
    /// <summary>Number of image blocks currently in the history.</summary>
    int ImageCount { get; }
    /// <summary>Goes on with the same conversation on another model and effort (the
    /// request turned out to be bigger than its first words).</summary>
    void Use(string model, string effort) { }
    /// <summary>How many times it began a new conversation, which knows only what was
    /// said and its notes.</summary>
    int Renewals => 0;
}

/// <summary>The brains Kitte works with: both on the person's own API key, through the
/// maker's own program on this PC, and both with everything Kitte can do.</summary>
public enum ProviderKind
{
    /// <summary>The locally installed Claude Code CLI (<c>claude -p</c>), with a key from Anthropic.</summary>
    ClaudeCode,
    /// <summary>The locally installed Codex, with a key from OpenAI.</summary>
    Codex,
}

[JsonConverter(typeof(ProviderConfigConverter))]
public sealed record ProviderConfig
{
    public ProviderConfig(ProviderKind kind = ProviderKind.ClaudeCode, string model = "claude-opus-5-6", string effort = "medium", bool showThinking = true)
    {
        Kind = kind;
        Model = model;
        Effort = effort;
        ShowThinking = showThinking;
    }

    public ProviderKind Kind { get; init; }
    /// <summary>"" for Codex: its own default.</summary>
    public string Model { get; init; }
    /// <summary>low / medium / high / xhigh / max.</summary>
    public string Effort { get; init; }
    /// <summary>Show summarized thinking in the panel.</summary>
    public bool ShowThinking { get; init; }

    /// <summary>Answers one short question ("was that for me?") while the user speaks:
    /// a fifth of a second sooner than the quick brain, and as right.</summary>
    [JsonIgnore]
    public string AskingModel => Kind == ProviderKind.Codex || !Pace.Quick ? QuickModel : "claude-sonnet-5-6";
    /// <summary>The model for short requests and side answers.</summary>
    [JsonIgnore]
    public string QuickModel => Kind == ProviderKind.Codex ? CodexServer.QuickModel : "claude-sonnet-5-5";

    public static readonly ProviderConfig ClaudeCodeDefault = new();
    public static readonly ProviderConfig CodexDefault = new(ProviderKind.Codex, "");
    public static ProviderConfig Defaults(ProviderKind @for) => @for == ProviderKind.Codex ? CodexDefault : ClaudeCodeDefault;
}

/// <summary>Settings saved by an older Kitte (with other fields) still load. A brain
/// Kitte does not know is an error: the settings then take the usual one.</summary>
public sealed class ProviderConfigConverter : LenientConverter<ProviderConfig>
{
    protected override ProviderConfig Start(JsonElement saved, JsonSerializerOptions options) =>
        ProviderConfig.Defaults(saved.TryGetProperty("kind", out var k) ? k.Deserialize<ProviderKind>(options) : throw new JsonException("No kind")) with { };
}

public abstract class ProviderError(string message) : Exception(message)
{
    /// <summary>Words for the person, as they are.</summary>
    public sealed class Plain(string message) : ProviderError(message);
    public sealed class BadResponse(string why) : ProviderError(Say($"תשובה לא תקינה מהמודל: {why}", $"The brain's answer could not be used: {why}"))
    {
        public string Why => why;
    }
    public sealed class Refused(string? category) : ProviderError(Because(category is null ? "" : $" ({category})"))
    {
        public string? Category => category;
        private static string Because(string why) => Say($"המודל סירב לבקשה{why}.", $"The brain declined this request{why}.");
    }
    /// <summary>No word from the model for this many minutes.</summary>
    public sealed class Silent(int minutes) : ProviderError(Say($"המוח לא ענה כבר {minutes} דקות, אולי החיבור נפל. אפשר לנסות שוב.", $"The brain has not answered for {minutes} minutes; the connection may have dropped. You can try again."))
    {
        public int Minutes => minutes;
    }

    public override bool Equals(object? obj) => obj is ProviderError e && e.GetType() == GetType() && e.Message == Message;
    public override int GetHashCode() => HashCode.Combine(GetType(), Message);
}

/// <summary>Sends HTTP requests. Injected so tests run without a network.</summary>
public interface IHTTPTransport
{
    Task<(byte[] Data, HttpResponseMessage Response)> Send(HttpRequestMessage request, CancellationToken cancel = default);
}

/// <summary>The real one. (Named as on the Mac; here it is <see cref="HttpClient"/>.)</summary>
public sealed class URLSessionTransport : IHTTPTransport
{
    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        AutomaticDecompression = DecompressionMethods.All,
        // Another network (home, work, a phone) is noticed.
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    }) { Timeout = TimeSpan.FromSeconds(60) };

    public async Task<(byte[] Data, HttpResponseMessage Response)> Send(HttpRequestMessage request, CancellationToken cancel = default)
    {
        var response = await Client.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancel);
        return (await response.Content.ReadAsByteArrayAsync(cancel), response);
    }
}

/// <summary>A custom (client) tool the app implements in addition to the computer toolset.</summary>
public sealed record CustomToolSpec
{
    public CustomToolSpec(string name, string description, JSONValue schema)
    {
        Name = name;
        Description = description;
        Schema = schema;
    }

    public string Name { get; init; }
    public string Description { get; init; }
    public JSONValue Schema { get; init; }
}

public static class SessionFactory
{
    private static string WholeSystem(string system, IReadOnlyList<CustomToolSpec> tools) => system + "\n" + ClaudeCodeSession.ProtocolPrompt(tools);
    private static string Folder(string? workingDirectory) => workingDirectory ?? Path.Combine(JSONFileStore.ApplicationSupport().Directory, "claude-code");

    /// <summary>Starts what a session with this config and system prompt would use,
    /// ahead of time.</summary>
    public static void Prewarm(ProviderConfig config, string system, IReadOnlyList<CustomToolSpec> tools, string? workingDirectory = null)
    {
        var fullSystem = WholeSystem(system, tools);
        if (config.Kind == ProviderKind.Codex) CodexServer.Shared.Prewarm(new CodexServer.Role(fullSystem, config.Model));
        if (config.Kind != ProviderKind.ClaudeCode || ClaudeCodeProcess.FindExecutable() is not { } exe) return;
        ClaudeCodeProcess.Prewarm(exe, ClaudeCodeProcess.Arguments(config, fullSystem), Folder(workingDirectory));
    }

    /// <summary>Drops what waits, for another brain or key, or at quitting.</summary>
    public static void DropWarm(bool quitting = false, bool newKey = false)
    {
        ClaudeCodeProcess.DropWarm();
        if (quitting || newKey) CodexServer.Shared.Stop();
        else CodexServer.Shared.DropWarm();
    }

    public static IModelSession Make(ProviderConfig config, string system, IReadOnlyList<CustomToolSpec> tools, string? workingDirectory = null)
    {
        var fullSystem = WholeSystem(system, tools);
        if (config.Kind == ProviderKind.Codex) return new ClaudeCodeSession(config, tools, new CodexRunner(config, fullSystem), brand: "Codex");
        IClaudeCodeRunner runner = ClaudeCodeProcess.FindExecutable() is { } exe
            ? new ClaudeCodeProcess(exe, ClaudeCodeProcess.Arguments(config, fullSystem), Folder(workingDirectory))
            : new MissingClaudeRunner();
        return new ClaudeCodeSession(config, tools, runner);
    }
}

internal sealed class MissingClaudeRunner : IClaudeCodeRunner
{
    public Task<IReadOnlyList<JSONValue>> Exchange(string line, CancellationToken cancel = default) =>
        throw new ProviderError.Plain(Say("Claude Code לא נמצא במחשב. מתקינים אותו, או בוחרים מוח אחר, בהגדרות › מוח.", "Claude Code is not on this PC. Install it, or choose another brain, in Settings › Brain."));
}
