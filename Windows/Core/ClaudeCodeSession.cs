using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;

namespace Kitte.Core;

/// <summary>Sends one stream-json line to Claude Code and returns the output events up
/// to and including the <c>result</c> event. Injected so tests run without the CLI.</summary>
public interface IClaudeCodeRunner
{
    Task<IReadOnlyList<JSONValue>> Exchange(string line, CancellationToken cancel = default);
    /// <summary>The same, telling each event as it comes (also the pieces of text).</summary>
    async Task<IReadOnlyList<JSONValue>> Exchange(string line, Action<JSONValue> onEvent, CancellationToken cancel = default)
    {
        var events = await Exchange(line, cancel);
        foreach (var e in events) onEvent(e);
        return events;
    }
    /// <summary>Where to read what was said so far, should the conversation have to go
    /// on in a process that does not know it.</summary>
    void CarryOn(Func<string?> from) { }
    /// <summary>The next answers come from this model; the conversation stays.</summary>
    void Use(string model, string effort) { }
    /// <summary>A new conversation will be needed soon: have it ready.</summary>
    void GetReadyToRenew() { }
    /// <summary>The next line begins a new conversation, told what was said so far.
    /// False when this brain takes care of a long conversation by itself.</summary>
    bool Renew() => false;
    /// <summary>Its conversation keeps every picture, and has to be renewed.</summary>
    bool KeepsPictures => false;
    /// <summary>The conversation is over: nothing of it stays running. (On the Mac this
    /// happens when the object goes away; here somebody has to say so.)</summary>
    void Close() { }
}

/// <summary>Runs the model through the locally installed Claude Code CLI (<c>claude -p</c>
/// in stream-json mode), so usage is billed to the person's own API key
/// (<see cref="BrainKey"/>).
///
/// Claude Code gets no tools of its own here (<c>--tools ""</c>, no MCP servers, no
/// settings), so it cannot run commands. Actions use a text protocol: the model
/// ends its reply with one ```json {"calls": [...]} block, which is translated
/// into the same <c>ToolCall</c>s the API providers produce. Claude Code keeps the
/// conversation (and compacts it), so each <c>Send</c> writes only the new message.
///
/// Main actor. <see cref="Dispose"/> ends the process behind it.</summary>
public sealed partial class ClaudeCodeSession : IEarlyModelSession, IDisposable
{
    public ProviderConfig Config { get; }
    public IReadOnlyList<CustomToolSpec> CustomTools { get; }
    private readonly IClaudeCodeRunner runner;
    /// <summary>Whose words these are, for messages about what went wrong.</summary>
    private readonly string brand;
    private int nextID;
    /// <summary>Tool name for each call id, to label results.</summary>
    private readonly Dictionary<string, string> names = new(StringComparer.Ordinal);
    public int ImageCount { get; private set; }

    public ClaudeCodeSession(ProviderConfig config, IReadOnlyList<CustomToolSpec> customTools, IClaudeCodeRunner runner, string brand = "Claude Code")
    {
        Config = config;
        CustomTools = customTools;
        this.runner = runner;
        this.brand = brand;
        runner.CarryOn(() => SoFar);
    }

    public void Use(string model, string effort) => runner.Use(model, effort);

    public void Dispose() => runner.Close();

    /// <summary>The words of the conversation (no pictures), in memory only.</summary>
    private readonly List<string> spoken = [];
    private void Remember(string who, string text)
    {
        if (text.Length == 0) return;
        spoken.Add($"{who}: {text.First(4000)}");
        // The task itself (the first words) always stays. What was done goes
        // before what the user said and the brain's own notes.
        while (spoken.Count > 2 && spoken.Sum(s => s.CharCount()) > 24_000)
        {
            var at = spoken.FindIndex(1, spoken.Count - 2, s => !s.Starts("User:") && !s.Starts(NoteMark));
            spoken.RemoveAt(at < 0 ? 1 : at);
        }
    }
    internal string? SoFar =>
        spoken.Count == 0 ? null : "(The connection to you was restarted, so here is the conversation so far, without its pictures. What it says was done is done: do not do it again.)\n" + spoken.Joined("\n");

    // MARK: A long conversation

    // Claude Code keeps at most 100 pictures in a conversation. Past that it
    // takes out old ones, and each time the whole conversation (hundreds of
    // thousands of tokens) is read again: 10 to 12 seconds, about every 15
    // rounds. So Kitte goes on in a new one before that: the brain first
    // writes down, inside an ordinary reply, what it still needs.

    /// <summary>From this many pictures the brain is asked for its notes.</summary>
    internal const int NotesFrom = 50;
    /// <summary>From here a new conversation begins also without notes.</summary>
    internal const int RenewFrom = 80;
    /// <summary>Pictures in the conversation as it is now.</summary>
    private int held;
    private bool hasNotes;
    public int Renewals { get; private set; }
    /// <summary>Told (with the number of pictures) when a new conversation begins.</summary>
    public static Action<int>? OnRenew { get; set; }

    private const string NoteMark = "Your notes:";
    internal const string NoteRequest = "[Kitte]: This conversation is getting long. Soon you go on without its earlier pictures and results, with only the words said and your notes. Make the first call of your next block {\"tool\": \"" + KitteTools.Notes + "\", \"text\": \"...\"}: what is already done (each item), what is left, and every name, number, text and place you read earlier and still need, with what you learned about how this app behaves. Never passwords, codes or card numbers. Then carry on with the work in the same block, as usual. If nothing is left to do, just reply as usual.";

    private void RenewIfLong(TurnInput input)
    {
        // The new conversation has to see the screen.
        var looks = !input.Images.IsEmpty || input.ToolResults.Any(r =>
            names.GetValueOrDefault(r.ToolUseID) is not ("zoom" or KitteTools.LookCamera) && r.Content.Any(c => c is ResultContent.Image { OfDrawing: false }));
        if (!looks || !(hasNotes || held >= RenewFrom) || !runner.Renew()) return;
        OnRenew?.Invoke(held);
        held = 0;
        hasNotes = false;
        Renewals++;
    }

    private static int Pictures(TurnInput input) =>
        input.Images.Count + input.ToolResults.Sum(r => r.Content.Count(c => c is ResultContent.Image));

    private static JSONValue? TryParse(string text)
    {
        try { return JSONValue.Parse(text); }
        catch (JsonException) { return null; }
    }

    private static JSONValue TextPart(string text) => JSONValue.Object(("type", "text"), ("text", text));
    private static JSONValue ImagePart(ImagePayload img) => JSONValue.Object(
        ("type", "image"), ("source", JSONValue.Object(("type", "base64"), ("media_type", img.MediaType), ("data", img.Base64))));

    /// <summary>The same message with the conversation so far in front of it.</summary>
    internal static string Line(string line, string? after)
    {
        if (after is null || TryParse(line)?["message"]?["content"]?.ArrayValue is not { } parts) return line;
        return MessageLine([TextPart(after), .. parts]);
    }

    /// <summary>Extra system prompt text that explains the text protocol.</summary>
    public static string ProtocolPrompt(IReadOnlyList<CustomToolSpec> customTools)
    {
        var custom = customTools.Select(t => $"- {t.Name}: {t.Description}\n  input schema: {t.Schema.EncodedString()}").Joined("\n");
        return $$"""

        How to act (text protocol)
        You have no callable tools in this conversation. To act, end your reply with exactly one fenced block:
        ```json
        {"calls": [{"tool": "left_click", "coordinate": [640, 412]}, {"tool": "screenshot"}]}
        ```
        - Each call has "tool" plus that tool's parameters. Calls run in order, and the results come back in the next message (screenshots as images).
        - Computer tools: {{ComputerAction.MemberNames.Joined(", ")}}.
          Parameters: coordinate [x, y] (also on left_mouse_down / left_mouse_up: press or release at that point); start_coordinate [x, y] (left_click_drag); region [x0, y0, x1, y1] (zoom); text (type: the text; key: a combo like "ctrl+c" or "Return"; clicks: modifiers to hold); scroll_direction up/down/left/right and scroll_amount (scroll); duration in seconds (wait, hold_key).
          Coordinates are pixels in the latest full screenshot.
        - Kitte tools:
        {{custom}}
        - Words before the block {{(SystemPrompt.StepNotes ? "are shown to the user on the screen:" : "are only for answering what the user just said (nearly every reply has none, and starts with the block), shown in large type:")}} at most one short sentence in the user's language written in its own script (Hebrew in Hebrew letters, never transliterated into Latin letters, and never English for a Hebrew-speaking user, also in short status lines and after tool results), never coordinates, positions or notes to yourself. Each action is carried out as soon as you have written it, so write one block only, with the calls in their final order.
        - When the task is done, or you need nothing more, reply with no json block: that ends your turn.
        """;
    }

    public Task<ModelTurn> Send(TurnInput input, CancellationToken cancel = default) => SendAndRemember(input, null, cancel);

    public Task<ModelTurn> Send(TurnInput input, Action<EarlyPart> early, CancellationToken cancel = default) => SendAndRemember(input, early, cancel);

    private async Task<ModelTurn> SendAndRemember(TurnInput input, Action<EarlyPart>? tell, CancellationToken cancel)
    {
        // (The list of controls is about a screen that has changed since.)
        var asked = input.UserText.Where(t => !t.Starts(ElementText.Opening)).Joined("\n");
        var results = input.ToolResults.Select(r =>
            names.GetValueOrDefault(r.ToolUseID, "") + ": " + r.Content.OfType<ResultContent.Text>().Select(t => t.Value.First(300)).Joined(" ")).Joined("\n");
        RenewIfLong(input);
        var wantsNotes = held + Pictures(input) >= NotesFrom && !hasNotes && runner.KeepsPictures;
        if (wantsNotes)
        {
            runner.GetReadyToRenew();
            input = input with { UserText = input.UserText.Adding(NoteRequest) };
        }
        ModelTurn turn;
        try { turn = await Exchange(input, tell, cancel); }
        catch
        {
            // What was asked still counts when the answer did not come.
            Remember("Results", results);
            Remember("User", asked);
            throw;
        }
        Remember("Results", results);
        Remember("User", asked);
        if (wantsNotes)
            foreach (var note in turn.ToolCalls.Where(c => c.Name == KitteTools.Notes))
            {
                if (note.Input["text"]?.StringValue is not { Length: > 0 } text) continue;
                spoken.RemoveAll(s => s.Starts(NoteMark));
                Remember(NoteMark[..^1], text);
                hasNotes = true;
            }
        var calls = turn.ToolCalls.Where(c => c.Name != KitteTools.Notes).Select(c => $"{c.Name} {c.Input.EncodedString().First(200)}").Joined("; ");
        Remember("You", turn.Text.Joined("\n") + (calls.Length == 0 ? "" : $" [did: {calls}]"));
        return turn;
    }

    private async Task<ModelTurn> Exchange(TurnInput input, Action<EarlyPart>? tell, CancellationToken cancel)
    {
        var line = UserLine(input);
        ImageCount += Pictures(input);
        held += Pictures(input);
        var usage = new Usage();
        // Calls already passed on: they may have been carried out, so they
        // stay in the turn whatever happens to the rest of the reply.
        var told = new List<ToolCall>();
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var raws = new List<JSONValue>();
            IReadOnlyList<JSONValue> events;
            if (tell is not null)
            {
                var stream = new CallStream();
                int messages = 0, blocks = 0;
                var troubled = false;
                events = await runner.Exchange(line, e =>
                {
                    if (BrainTroubles.Read(e) is { } trouble) { troubled = true; tell(new EarlyPart.Trouble(trouble)); return; }
                    if (e["type"]?.StringValue != "stream_event" || e["event"] is not { } inner) return;
                    switch (inner["type"]?.StringValue)
                    {
                        case "message_start":
                            // Written again from the start (a retry inside Claude
                            // Code): nothing of it may run a second time.
                            messages++;
                            if (troubled) { troubled = false; tell(new EarlyPart.Trouble(null)); }
                            if (messages > 1) stream.Stop();
                            break;
                        case "content_block_start" when (inner["content_block"]?["type"]?.StringValue == "text"):
                            blocks++;
                            if (blocks > 1) _ = stream.Feed("\n");
                            break;
                        case "content_block_delta":
                            if (inner["delta"]?["text"]?.StringValue is not { } piece) return;
                            foreach (var raw in stream.Feed(piece))
                            {
                                if (told.Count == 0 && stream.Words is { } before && StripMarkup(before) is { Length: > 0 } words) tell(new EarlyPart.Words(words));
                                var call = MakeCall(raw);
                                raws.Add(raw);
                                told.Add(call);
                                tell(new EarlyPart.Call(call));
                            }
                            // A drawing is drawn while it is written, stroke by stroke.
                            if (piece.Has(">") && messages <= 1 && stream.Unfinished(KitteTools.Draw) is { } drawing)
                                tell(new EarlyPart.Drawing(MakeCall(drawing, unfinished: true)));
                            break;
                    }
                }, cancel);
            }
            else events = await runner.Exchange(line, cancel);

            var turn = ParseEvents(events);
            if (turn.Usage is { } u)
                usage = new Usage(usage.InputTokens + u.InputTokens, usage.OutputTokens + u.OutputTokens, usage.CacheReadTokens + u.CacheReadTokens);
            switch (ExtractCalls(turn.Text.Joined("\n"), CustomTools))
            {
                case Extracted.None(var visible):
                    return turn with
                    {
                        Text = visible.Length == 0 ? [] : [visible],
                        ToolCalls = told,
                        StopReason = told.Count == 0 ? StopReason.EndTurn.It : StopReason.ToolUse.It,
                        Usage = usage,
                    };
                case Extracted.Calls(var visible, var raw):
                    // The rest of the same list; a different list (a second
                    // block, a reply written again) is left out: the model sees
                    // in the results what was done and goes on from there.
                    var calls = told.ToList();
                    if (raw.Count >= raws.Count && raw.Take(raws.Count).SequenceEqual(raws))
                        foreach (var r in raw.Skip(raws.Count)) calls.Add(MakeCall(r));
                    return turn with
                    {
                        Text = visible.Length == 0 ? [] : [visible],
                        ToolCalls = calls,
                        StopReason = StopReason.ToolUse.It,
                        Usage = usage,
                    };
                case Extracted.Invalid(var message) when attempt < 2:
                    var one = told.Count == 1;
                    var done = told.Count == 0 ? "" : $" The first {told.Count.Plain()} action{(one ? " was" : "s were")} already carried out: do not send {(one ? "it" : "them")} again, only what comes after.";
                    line = TextLine($"Your json block could not be read ({message}).{done} Reply again with one valid ```json {{\"calls\": [...]}} block, or with no block if you are done.");
                    break;
                case Extracted.Invalid(var message) when message.StartsWith(NoTool, StringComparison.Ordinal) && StripMarkup(turn.Text.Joined("\n")) is { Length: > 0 } words:
                    // Said again and again: an example in the answer, not a call.
                    return turn with
                    {
                        Text = [words],
                        ToolCalls = told,
                        StopReason = told.Count == 0 ? StopReason.EndTurn.It : StopReason.ToolUse.It,
                        Usage = usage,
                    };
                case Extracted.Invalid(var message):
                    throw new ProviderError.BadResponse($"{brand} returned an unreadable action block: {message}");
            }
        }
        throw new ProviderError.BadResponse($"{brand} did not return actions");
    }

    private ToolCall MakeCall(JSONValue raw, bool unfinished = false)
    {
        if (!unfinished) nextID++;
        var id = "cc_" + nextID.Plain();
        var rest = new Dictionary<string, JSONValue>(raw.ObjectValue ?? new Dictionary<string, JSONValue>(), StringComparer.Ordinal);
        var name = raw["tool"]?.StringValue ?? raw["action"]?.StringValue ?? "";
        rest.Remove("tool");
        var isComputer = ComputerAction.MemberNames.Contains(name, StringComparer.Ordinal);
        if (isComputer) rest.Remove("action");
        if (!unfinished) names[id] = name;
        return new ToolCall(id, name, isComputer ? "computer" : null, rest);
    }

    // MARK: Wire format

    internal string UserLine(TurnInput input)
    {
        var parts = new List<JSONValue>();
        var lines = new List<string>();
        var images = new List<ImagePayload>();
        foreach (var r in input.ToolResults)
        {
            var texts = new List<string>();
            foreach (var c in r.Content)
                switch (c)
                {
                    case ResultContent.Text(var t): texts.Add(t); break;
                    case ResultContent.Image(var img) picture:
                        images.Add(img);
                        texts.Add($"[{(picture.OfDrawing ? "the drawing alone, not the screen," : "screenshot")} {img.Width.Plain()}x{img.Height.Plain()} px, image #{images.Count.Plain()} below]");
                        break;
                }
            var label = names.GetValueOrDefault(r.ToolUseID, r.ToolUseID);
            lines.Add($"- {label}{(r.IsError ? " ERROR" : "")}: {texts.Joined(" ")}");
            names.Remove(r.ToolUseID);
        }
        if (lines.Count > 0) parts.Add(TextPart("Results:\n" + lines.Joined("\n")));
        foreach (var t in input.UserText) parts.Add(TextPart(t));
        images.AddRange(input.Images);
        parts.AddRange(images.Select(ImagePart));
        if (parts.Count == 0) parts.Add(TextPart("Continue."));
        return MessageLine(parts);
    }

    internal static string TextLine(string text) => MessageLine([TextPart(text)]);

    internal static string Line(string text, IReadOnlyList<ImagePayload> images) => MessageLine([TextPart(text), .. images.Select(ImagePart)]);

    internal static string MessageLine(List<JSONValue> content) =>
        JSONValue.Object(("type", "user"), ("message", JSONValue.Object(("role", "user"), ("content", content)))).EncodedString();

    /// <summary>Reads the assistant text, thinking and usage from Claude Code's
    /// stream-json events; throws on an error result.</summary>
    internal static ModelTurn ParseEvents(IReadOnlyList<JSONValue> events)
    {
        List<string> text = [], thinking = [];
        string? model = null;
        JSONValue? result = null;
        foreach (var e in events)
            switch (e["type"]?.StringValue)
            {
                case "assistant":
                    model ??= e["message"]?["model"]?.StringValue;
                    foreach (var block in e["message"]?["content"]?.ArrayValue ?? [])
                        switch (block["type"]?.StringValue)
                        {
                            case "text": if (block["text"]?.StringValue is { Length: > 0 } t) text.Add(t); break;
                            case "thinking": if (block["thinking"]?.StringValue is { Length: > 0 } k) thinking.Add(k); break;
                        }
                    break;
                case "result": result = e; break;
            }
        if (result is null) throw new ProviderError.BadResponse("Claude Code ended without a result");
        if (result["is_error"]?.BoolValue == true || (result["subtype"]?.StringValue ?? "success") != "success")
            throw Problem(result["result"]?.StringValue ?? result["subtype"]?.StringValue ?? "unknown error");
        if (text.Count == 0 && result["result"]?.StringValue is { Length: > 0 } whole) text.Add(whole);
        var usage = result["usage"] is { } u
            ? new Usage((u["input_tokens"]?.IntValue ?? 0) + (u["cache_creation_input_tokens"]?.IntValue ?? 0), u["output_tokens"]?.IntValue ?? 0, u["cache_read_input_tokens"]?.IntValue ?? 0)
            : null;
        return new ModelTurn(text, thinking, usage: usage, model: model);
    }

    [GeneratedRegex(@"resets [^·|\n]{1,40}", RegexOptions.CultureInvariant)]
    private static partial Regex ResetsAt();

    /// <summary>What went wrong, in words the person can act on. (Matched loosely: the
    /// wording is Claude Code's and changes between versions.)</summary>
    internal static ProviderError Problem(string message)
    {
        var m = message.Lower();
        bool Has(params string[] any) => any.Any(a => m.Has(a));
        if (Has("/login", "invalid api key", "invalid x-api-key", "authentication_error"))
            return BrainKey.Refused(ProviderKind.ClaudeCode);
        if (Has("unknown option"))
            return new ProviderError.Plain(Say("צריך גרסה חדשה יותר של Claude Code. בחלון PowerShell: claude update", "Kitte needs a newer Claude Code. In a PowerShell window: claude update"));
        if (Has("credit balance")) return BrainKey.Empty(ProviderKind.ClaudeCode);
        if (Has("selected model", "model_not_found"))
            return new ProviderError.Plain(Say("המודל הזה לא זמין בחשבון. בוחרים אחר בהגדרות › מוח.", "This model is not available in your account. Choose another in Settings › Brain."));
        if (Has("context")) return new ProviderError.BadResponse(Explained(message));
        if (Has("limit") && Has("hit your", "reached", "usage limit", "resets"))
        {
            var when = ResetsAt().Match(message) is { Success: true } r ? r.Value[7..].Trim() : null;
            return new ProviderError.Plain(Say($"נגמר השימוש ב-Claude לעת עתה{(when is null ? "" : $" (מתחדש: {when})")}. אפשר לחכות או לבחור מוח אחר בהגדרות.", $"Claude usage has run out for now{(when is null ? "" : $" (resets {when})")}. Wait for it to reset, or choose another brain in Settings."));
        }
        if (Has("overloaded", " 529", " 503", "rate_limit", " 429"))
            return new ProviderError.Plain(Say("Claude עמוס כרגע. אפשר לנסות שוב עוד רגע.", "Claude is busy right now. Try again in a moment."));
        if (Has("connection error", "unable to connect", "fetch failed", "enotfound", "econnrefused", "econnreset", "etimedout", "timed out", "network"))
            return new ProviderError.Plain(Say("אין חיבור ל-Claude. כדאי לבדוק את האינטרנט ולנסות שוב.", "No connection to Claude. Check the internet and try again."));
        return new ProviderError.BadResponse(Explained(message));
    }

    /// <summary>Anything else, in Claude Code's own words.</summary>
    internal static string Explained(string message) => $"Claude Code: {message}";

    internal abstract record Extracted
    {
        public sealed record None(string Visible) : Extracted;
        public sealed record Calls(string Visible, ValueList<JSONValue> List) : Extracted;
        public sealed record Invalid(string Why) : Extracted;
    }

    /// <summary>Finds the last fenced json block and reads its <c>calls</c>; the words
    /// left for the screen lose any tool-call markup a model wrote by habit.</summary>
    internal static Extracted ExtractCalls(string text, IReadOnlyList<CustomToolSpec>? tools = null) => ExtractCallsRaw(text) switch
    {
        Extracted.Calls c => c with { Visible = StripMarkup(c.Visible) },
        Extracted.None n => MarkedCalls(text, tools ?? []) ?? new Extracted.None(StripMarkup(n.Visible)),
        var other => other,
    };

    [GeneratedRegex("""<(?:antml:)?invoke name="(\w+)">(.*?)</(?:antml:)?invoke>""", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex Invoke();
    [GeneratedRegex("""<(?:antml:)?parameter name="(\w+)">(.*?)</(?:antml:)?parameter>""", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex Parameter();
    [GeneratedRegex(@"^\s*(`{3,}\w*\s*)?(<(antml:)?function_calls>\s*)?<(antml:)?invoke name=""", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex FirstInvoke();
    [GeneratedRegex(@"(\A|\n)\s*(`{3,}\w*\s*)?(<(antml:)?function_calls>\s*)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex BeforeFirst();
    private const string NoTool = "there is no tool";
    [GeneratedRegex(@"\A(\s|`|</?(antml:)?\w+>)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex OnlyMarks();
    private static readonly HashSet<string> numbers = ["coordinate", "start_coordinate", "region", "duration", "scroll_amount", "repeat"];

    /// <summary>A fast model sometimes ends its reply with its calls written as invoke and
    /// parameter tags instead of the json block: they are the same calls. Only at the very
    /// end of the reply, and only tools there are; anything else like it is asked for again.</summary>
    internal static Extracted? MarkedCalls(string text, IReadOnlyList<CustomToolSpec> tools)
    {
        var found = Invoke().Matches(text);
        if (found.Count == 0) return FirstInvoke().IsMatch(text) ? new Extracted.Invalid("the calls were not written as json") : null;
        // Back from the end, as long as nothing is said between them. What
        // is told about in the middle of an answer is only words.
        var run = new List<Match>();
        var end = text.Length;
        foreach (var m in found.Cast<Match>().Reverse())
        {
            if (!OnlyMarks().IsMatch(text[(m.Index + m.Length)..end])) break;
            run.Insert(0, m);
            end = m.Index;
        }
        if (run.Count == 0 || BeforeFirst().Match(text[..end]) is not { Success: true } start) return null;
        var calls = new List<JSONValue>();
        foreach (var m in run)
        {
            var name = m.Groups[1].Value;
            var spec = tools.FirstOrDefault(t => t.Name == name);
            if (spec is null && !ComputerAction.MemberNames.Contains(name, StringComparer.Ordinal)) return new Extracted.Invalid($"{NoTool} {name}");
            var call = new Dictionary<string, JSONValue>(StringComparer.Ordinal) { ["tool"] = name };
            foreach (var p in Parameter().Matches(m.Groups[2].Value).Cast<Match>())
            {
                string key = p.Groups[1].Value, value = p.Groups[2].Value;
                var isText = spec is null ? !numbers.Contains(key) : spec.Schema["properties"]?[key]?["type"]?.StringValue == "string";
                call[key] = isText ? value : TryParse(value.Trim()) ?? value;
            }
            calls.Add(call);
        }
        return new Extracted.Calls(StripMarkup(text[..start.Index]).Trim(), calls);
    }

    [GeneratedRegex(@"\A(?>\s*`{3,}\w*)+\s*\z", RegexOptions.CultureInvariant)]
    private static partial Regex LoneFence();
    [GeneratedRegex(@"</?(antml:)?(invoke|parameter|function_calls|tool_use|tool_call)\w*\b[^>]*>", RegexOptions.CultureInvariant)]
    private static partial Regex Markup();

    /// <summary>Removes lines of XML-like tool-call markup (invoke, parameter and
    /// function_calls tags) from text meant for the user.</summary>
    internal static string StripMarkup(string text)
    {
        text = FixLatinInitials(text);
        // A fence left alone beside the calls is not something to say.
        if (LoneFence().IsMatch(text)) return "";
        if (!text.Has("<")) return text;
        var words = text.Parts("\n").Where(line => !Markup().IsMatch(line)).Joined("\n").Trim();
        return LoneFence().IsMatch(words) ? "" : words;
    }

    private static readonly Dictionary<char, string> HebrewOfLatin = new()
    {
        ['k'] = "כ", ['l'] = "ל", ['g'] = "ג", ['m'] = "מ", ['b'] = "ב",
        ['s'] = "ס", ['t'] = "ת", ['r'] = "ר", ['n'] = "נ", ['d'] = "ד",
        ['p'] = "פ", ['h'] = "ה", ['z'] = "ז", ['y'] = "י", ['v'] = "ו",
        ['a'] = "א", ['e'] = "א", ['o'] = "או", ['f'] = "פ", ['c'] = "צ",
    };

    /// <summary>A fast model sometimes starts a Hebrew word with the Latin letter of
    /// its sound ("Kותב", "Lחוץ"): put the Hebrew letter back.</summary>
    internal static string FixLatinInitials(string text)
    {
        var mended = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (char.IsAsciiLetter(ch) && !(i > 0 && char.IsAsciiLetter(text[i - 1]))
                && i + 1 < text.Length && text[i + 1] is >= '\u05D0' and <= '\u05EA'
                && HebrewOfLatin.TryGetValue(char.ToLowerInvariant(ch), out var hebrew)) mended.Append(hebrew);
            else mended.Append(ch);
        }
        return mended.ToString();
    }

    private static Extracted ExtractCallsRaw(string text)
    {
        var open = text.LastIndexOf("```json", StringComparison.Ordinal);
        var end = open + 7;
        if (open < 0)
        {
            if (LastFenceHolding("\"calls\"", text) is not { } fence)
                // Some models drop the fence and end with the bare object.
                return (Extracted?)BareCalls(text) ?? new Extracted.None(text.Trim());
            (open, end) = fence;
        }
        var close = text.IndexOf("```", end, StringComparison.Ordinal);
        var body = close < 0 ? text[end..] : text[end..close];
        var visible = (text[..open] + (close < 0 ? "" : text[(close + 3)..])).Trim();
        if (TryParse(body) is not { } json) return new Extracted.Invalid("not valid JSON");
        if (json["calls"]?.ArrayValue is { } calls) return new Extracted.Calls(visible, calls);
        if (json.ArrayValue is { } list) return new Extracted.Calls(visible, list);
        if (json["tool"] is not null) return new Extracted.Calls(visible, [json]);
        return new Extracted.Invalid("no \"calls\" array");
    }

    [GeneratedRegex("""\{\s*"calls"\s*:""", RegexOptions.CultureInvariant)]
    private static partial Regex BareStart();

    /// <summary>A reply that ends with <c>{"calls": [...]}</c> without the fence.</summary>
    private static Extracted.Calls? BareCalls(string text)
    {
        if (BareStart().Matches(text).LastOrDefault() is not { } start) return null;
        // (A stray closing fence may follow the object.)
        var body = text[start.Index..];
        body = body[..(body.AsSpan().LastIndexOf('}') + 1)] is { Length: > 0 } whole && body[whole.Length..].All(c => c == '`' || char.IsWhiteSpace(c)) ? whole : body;
        if (TryParse(body)?["calls"]?.ArrayValue is not { } calls) return null;
        return new Extracted.Calls(text[..start.Index].Trim(), calls);
    }

    private static (int Open, int End)? LastFenceHolding(string marker, string text)
    {
        var fence = text.LastIndexOf("```", StringComparison.Ordinal);
        if (fence < 0) return null;
        var open = text[..fence].LastIndexOf("```", StringComparison.Ordinal);
        if (open < 0 || !text[(open + 3)..fence].Has(marker)) return null;
        // Skip a language word after the opening fence.
        var line = text.IndexOf('\n', open + 3);
        return (open, line < 0 ? text.Length : line);
    }
}

// MARK: - The CLI process

/// <summary>No word from claude for <c>Limit</c> seconds.</summary>
internal sealed class BrainStuck(double limit) : Exception("No word from the brain")
{
    public double Limit => limit;
    public static int Minutes(double limit) => Math.Max(1, (int)Math.Ceiling(limit / 60));
}

/// <summary>Splits bytes from a pipe into lines (called on one thread at a time).</summary>
internal sealed class LineBuffer
{
    private readonly List<byte> data = [];
    private readonly Lock guard = new();

    public List<string> Append(ReadOnlySpan<byte> chunk)
    {
        lock (guard)
        {
            var lines = new List<string>();
            int end;
            while ((end = chunk.IndexOf((byte)'\n')) >= 0)
            {
                data.AddRange(chunk[..end]);
                lines.Add(Encoding.UTF8.GetString([.. data]));
                data.Clear();
                chunk = chunk[(end + 1)..];
            }
            data.AddRange(chunk);
            return lines;
        }
    }

    public string? Flush()
    {
        lock (guard)
        {
            if (data.Count == 0) return null;
            var rest = Encoding.UTF8.GetString([.. data]);
            data.Clear();
            return rest;
        }
    }
}

/// <summary>Owns a brain's process. Used from any thread.</summary>
internal sealed class ClaudeProcessBox
{
    private readonly System.Diagnostics.Process process;
    private readonly Stream stdin;
    private readonly Lock guard = new();
    private Task writing = Task.CompletedTask;
    private volatile bool ended;
    /// <summary>Done when all it wrote to its error output is in the log.</summary>
    public Task Logged { get; }

    public ClaudeProcessBox(System.Diagnostics.Process process, Task logged)
    {
        this.process = process;
        stdin = process.StandardInput.BaseStream;
        Logged = logged;
    }

    public bool IsRunning
    {
        get
        {
            if (ended) return false;
            try { return !process.HasExited; }
            catch (Exception) { return false; }
        }
    }

    /// <summary>Hands a line over without waiting. (A message with a picture is larger
    /// than the pipe, and a brain that is starting reads only seconds later.)
    /// One that cannot be written ends the process, and with it the answer.</summary>
    public void Send(string line)
    {
        var bytes = Encoding.UTF8.GetBytes(line + "\n");
        lock (guard)
            writing = writing.ContinueWith(_ =>
            {
                try { stdin.Write(bytes); stdin.Flush(); }
                catch (Exception) { Terminate(); }
            }, CancellationToken.None, TaskContinuationOptions.LongRunning, TaskScheduler.Default);
    }

    public void Terminate()
    {
        if (!IsRunning) return;
        ended = true;
        ChildProcesses.End(process);
    }
}

/// <summary>Runs <c>claude -p --input-format stream-json --output-format stream-json</c> and
/// keeps it alive for the whole task. After a stop (the process is killed) the
/// next exchange starts it again with <c>--resume</c>, so the conversation goes on.
/// Main actor; only the starting of the program itself runs elsewhere, because
/// Windows may take a while over it (it looks into the file first).</summary>
public sealed partial class ClaudeCodeProcess : IClaudeCodeRunner
{
    public string Executable { get; }
    /// <summary>(The Mac's <c>arguments</c>: here that name is the method that makes them.)</summary>
    public IReadOnlyList<string> CommandLine { get; private set; }
    public string WorkingDirectory { get; }
    public string SessionID { get; private set; } = NewID();
    private readonly Func<string?> key;
    private ClaudeProcessBox? box;
    private ChannelReader<string>? lines;
    /// <summary>Counts starts and stops: a program that was still starting when it was stopped is not used.</summary>
    private int starts;
    /// <summary>A result came back, so the session exists on disk and can be resumed.</summary>
    private bool resumable;
    private const string LogName = "claude-stderr.log";
    /// <summary>A turn with no word from claude for this long is stuck (a dropped
    /// connection): the process is stopped and the task fails with a reason.</summary>
    public double SilenceLimit { get; set; } = 300;
    private Func<string?> soFar = () => null;
    public void CarryOn(Func<string?> from) => soFar = from;

    private static string NewID() => Guid.NewGuid().ToString();

    public ClaudeCodeProcess(string executable, IReadOnlyList<string> arguments, string workingDirectory, Func<string?>? key = null)
    {
        this.key = key ?? (() => BrainKey.Read(ProviderKind.ClaudeCode));
        Executable = executable;
        CommandLine = arguments;
        WorkingDirectory = workingDirectory;
    }

    /// <summary>For one that nobody closed.</summary>
    ~ClaudeCodeProcess() => box?.Terminate();

    public void Close() => Stop();

    /// <summary>Between turns only. A process that is running is told; one that starts
    /// (or starts again) later gets it with its flags.</summary>
    public void Use(string model, string effort)
    {
        CommandLine = Switched(CommandLine, model, effort);
        if (box is not { IsRunning: true } running) return;
        foreach (var request in new[]
        {
            JSONValue.Object(("subtype", "set_model"), ("model", model)),
            JSONValue.Object(("subtype", "apply_flag_settings"), ("settings", JSONValue.Object(("effortLevel", effort)))),
        })
            running.Send(JSONValue.Object(("type", "control_request"), ("request_id", NewID()), ("request", request)).EncodedString());
    }

    public bool KeepsPictures => true;

    public void GetReadyToRenew() => Prewarm(Executable, CommandLine, WorkingDirectory);

    public bool Renew()
    {
        Stop();
        resumable = false;
        renewed = true;
        SessionID = NewID();
        return true;
    }
    /// <summary>A new conversation that did not answer yet.</summary>
    private bool renewed;

    internal static List<string> Switched(IReadOnlyList<string> arguments, string model, string effort)
    {
        var changed = arguments.ToList();
        foreach (var (flag, value) in new[] { ("--model", model), ("--effort", effort) })
        {
            if (value.Length == 0) continue;
            var i = changed.IndexOf(flag);
            if (i >= 0 && i + 1 < changed.Count) changed[i + 1] = value;
            else changed.AddRange([flag, value]);
        }
        return changed;
    }

    /// <summary>Command-line flags for a session with no tools, MCP servers, settings,
    /// skills or hooks: Claude Code only talks. In its bare mode it takes only
    /// the key it is given, and never looks at the person's own sign-in.</summary>
    public static IReadOnlyList<string> Arguments(ProviderConfig config, string system)
    {
        var args = Bare([
            "-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose", "--include-partial-messages",
            "--tools", "", "--strict-mcp-config", "--setting-sources", "", "--disable-slash-commands",
            "--system-prompt", system,
        ]);
        if (config.Model.Length > 0) args.AddRange(["--model", config.Model]);
        if (config.Effort.Length > 0) args.AddRange(["--effort", config.Effort]);
        return args;
    }

    /// <summary>These flags, in the bare mode.</summary>
    internal static List<string> Bare(IEnumerable<string> flags) => ["--bare", .. flags];

    /// <summary>Where <c>claude</c> is installed; null when it is not. (It may be npm's
    /// <c>.cmd</c>: <see cref="BrainProgram"/> knows what that one starts.)</summary>
    public static string? FindExecutable() => BrainProgram.Find("claude");

    public void Stop()
    {
        starts++;
        box?.Terminate();
        box = null;
        lines = null;
    }

    public Task<IReadOnlyList<JSONValue>> Exchange(string line, CancellationToken cancel = default) => Exchange(line, _ => { }, cancel);

    public async Task<IReadOnlyList<JSONValue>> Exchange(string line, Action<JSONValue> onEvent, CancellationToken cancel = default)
    {
        var answering = false;
        // A session that starts now knows nothing of what was said before
        // (a first answer that never came, or was stopped).
        var first = resumable || box?.IsRunning == true ? line : ClaudeCodeSession.Line(line, soFar());
        // A process that was already running and died can be resumed; one that
        // was just resumed and failed cannot.
        var resumed = box?.IsRunning != true;
        while (true)
        {
            try
            {
                var events = await ExchangeOnce(first, e =>
                {
                    if (e["type"]?.StringValue == "stream_event") answering = true;
                    onEvent(e);
                }, cancel);
                renewed = false;
                return events;
            }
            catch (OperationCanceledException) { throw; }
            catch (BrainStuck e)
            {
                // Not a session that failed to start: a fresh one here would go
                // on without the conversation, so say what happened instead.
                throw new ProviderError.Silent(BrainStuck.Minutes(e.Limit));
            }
            catch (Exception) when (resumable && box is null && !answering && !resumed) { resumed = true; }
            catch (Exception) when (renewed && box is null && !answering)
            {
                // The new conversation did not start: once more, in another.
                renewed = false;
                SessionID = NewID();
            }
            catch (Exception) when (resumable && box is null && !answering)
            {
                // The resumed session could not start: a fresh one, told what
                // was said so far. (Not once it was answering: its actions may
                // already have been done.)
                resumable = false;
                SessionID = NewID();
                return await ExchangeOnce(ClaudeCodeSession.Line(line, soFar()), onEvent, cancel);
            }
        }
    }

    private async Task<IReadOnlyList<JSONValue>> ExchangeOnce(string line, Action<JSONValue> onEvent, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        if (box is not { IsRunning: true }) await Launch();
        if (cancel.IsCancellationRequested) { Stop(); cancel.ThrowIfCancellationRequested(); }
        if (box is not { } mine || lines is not { } said) throw new ProviderError.BadResponse("claude did not start");
        mine.Send(line);
        var limit = SilenceLimit;
        var collected = new List<JSONValue>();
        var answered = false;
        // (Set again with each line: so many seconds without a word.)
        using var quiet = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        try
        {
            quiet.CancelAfter(TimeSpan.FromSeconds(limit));
            while (!answered && await said.WaitToReadAsync(quiet.Token))
                while (!answered && said.TryRead(out var text))
                {
                    quiet.CancelAfter(TimeSpan.FromSeconds(limit));
                    JSONValue e;
                    try { e = JSONValue.Parse(text); }
                    catch (JsonException) { continue; }
                    onEvent(e);
                    if (cancel.IsCancellationRequested) throw new OperationCanceledException(cancel);
                    var type = e["type"]?.StringValue;
                    // The pieces are told, not kept: the whole message follows.
                    if (type == "stream_event") continue;
                    collected.Add(e);
                    answered = type == "result";
                }
        }
        catch (OperationCanceledException)
        {
            mine.Terminate();
            Stop();
            if (cancel.IsCancellationRequested) throw new OperationCanceledException(cancel);
            throw new BrainStuck(limit);
        }
        if (!answered)
        {
            mine.Terminate();
            Stop();
            // What it said last, on its way out.
            await Task.WhenAny(mine.Logged, Task.Delay(1000, CancellationToken.None));
            var tail = StderrTail();
            if (tail.Has("unknown option")) throw ClaudeCodeSession.Problem(tail);
            throw new ProviderError.BadResponse($"claude exited: {tail}");
        }
        resumable = true;
        return collected;
    }

    private async Task Launch()
    {
        Stop();
        var mine = starts;
        void Accept((ClaudeProcessBox Box, ChannelReader<string> Lines) made)
        {
            if (mine != starts) { made.Box.Terminate(); throw new ProviderError.BadResponse("claude did not start"); }
            (box, lines) = made;
        }
        // A process started ahead of time with the same flags: about two
        // seconds sooner to the first answer than starting one now.
        if (!resumable && await TakeWarm(CommandLine) is { } ready)
        {
            Accept(ready.Made);
            SessionID = ready.SessionID;
            OnLaunch?.Invoke(true);
            return;
        }
        OnLaunch?.Invoke(false);
        var environment = Environment(key());
        IReadOnlyList<string> flags = [.. CommandLine, resumable ? "--resume" : "--session-id", SessionID];
        Accept(await Task.Run(() => Spawn(Executable, flags, WorkingDirectory, environment)));
    }

    // MARK: Processes started ahead of time

    private sealed record Warm(Task<(ClaudeProcessBox Box, ChannelReader<string> Lines)> Starting, string SessionID, DateTime Born)
    {
        /// <summary>Still starting or waiting, and not too old.</summary>
        public bool IsFresh => (!Starting.IsCompleted || (Starting.IsCompletedSuccessfully && Starting.Result.Box.IsRunning)) && (DateTime.UtcNow - Born).TotalSeconds < WarmLifetime;
        public void Terminate() => Starting.ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully) t.Result.Box.Terminate();
            else _ = t.Exception; // it did not start: nothing to end
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private static readonly Dictionary<ValueList<string>, Warm> Waiting = [];
    /// <summary>Told whether each start used a waiting process (for the app's log).</summary>
    public static Action<bool>? OnLaunch { get; set; }
    /// <summary>A waiting process older than this is replaced (the key and settings stay fresh).</summary>
    internal const double WarmLifetime = 15 * 60;

    private static async Task<((ClaudeProcessBox Box, ChannelReader<string> Lines) Made, string SessionID)?> TakeWarm(IReadOnlyList<string> arguments)
    {
        if (!Waiting.Remove(arguments.ToValueList(), out var w)) return null;
        if (!w.IsFresh) { w.Terminate(); return null; }
        try
        {
            var made = await w.Starting;
            return made.Box.IsRunning ? (made, w.SessionID) : null;
        }
        catch (Exception) { return null; } // it did not start: one starts now, and says why
    }

    /// <summary>Starts <c>claude</c> with these flags now, so the next task with the same
    /// flags finds it ready. It waits for input and uses no tokens until then.</summary>
    public static void Prewarm(string executable, IReadOnlyList<string> arguments, string workingDirectory)
    {
        var flags = arguments.ToValueList();
        if (Waiting.TryGetValue(flags, out var same))
        {
            if (same.IsFresh) return;
            same.Terminate();
            Waiting.Remove(flags);
        }
        // A process for the same role with an older prompt (memory or the
        // date changed), or one past its lifetime, would never be used.
        var slot = SlotKey(flags);
        foreach (var (waits, w) in Waiting.ToList())
            if (SlotKey(waits) == slot || !w.IsFresh)
            {
                w.Terminate();
                Waiting.Remove(waits);
            }
        // At most a few waiting processes: drop the oldest.
        while (Waiting.Count >= 5)
        {
            var oldest = Waiting.MinBy(w => w.Value.Born);
            oldest.Value.Terminate();
            Waiting.Remove(oldest.Key);
        }
        Dictionary<string, string> environment;
        try { environment = Environment(); }
        catch (ProviderError) { return; } // no key: the next task says so
        var id = NewID();
        IReadOnlyList<string> whole = [.. flags, "--session-id", id];
        Waiting[flags] = new Warm(Task.Run(() => Spawn(executable, whole, workingDirectory, environment)), id, DateTime.UtcNow);
    }

    /// <summary>Claude Code keeps every session (with its screenshots) under
    /// projects/(working folder) in its folder (<see cref="Home"/>). Kitte's own sessions only matter
    /// while a task can still be resumed, so older ones are removed. Only
    /// files from <paramref name="since"/> on are touched (older ones wait for the user).</summary>
    public static int RemoveOldSessions(string workingDirectory, DateTime since, double olderThan = 24 * 3600, DateTime? now = null)
    {
        var folder = Path.Combine(Home, "projects", ProjectFolderName(workingDirectory));
        FileSystemInfo[] items;
        try { items = new DirectoryInfo(folder).GetFileSystemInfos(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
        var removed = 0;
        foreach (var item in items)
        {
            var date = item.LastWriteTimeUtc;
            if (date < since || ((now ?? DateTime.UtcNow) - date).TotalSeconds <= olderThan) continue;
            // A session's file and its folder of attachments share the id.
            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(item.Name), "D", out _)) continue;
            try
            {
                if (item is DirectoryInfo attachments) attachments.Delete(recursive: true);
                else item.Delete();
                removed++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return removed;
    }

    /// <summary>How Claude Code names a working folder under its projects: every
    /// character that is not an English letter or a digit becomes a hyphen
    /// (<c>C:\Users\me</c> is <c>C--Users-me</c>).</summary>
    public static string ProjectFolderName(string @for)
    {
        var windows = @for.Length > 2 && char.IsAsciiLetter(@for[0]) && @for[1] == ':';
        // (A path of the other system, in a test, is taken as it is.)
        var path = windows && !OperatingSystem.IsWindows() ? @for : Path.GetFullPath(@for);
        if (path.Length > 3) path = path.TrimEnd('/', '\\');
        return string.Concat(path.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-'));
    }

    /// <summary>The flags with only the start of the system prompt: one waiting
    /// process per role (the rest of the prompt holds memory and the date).</summary>
    internal static ValueList<string> SlotKey(IReadOnlyList<string> arguments)
    {
        var slot = new List<string>();
        var prompt = false;
        foreach (var a in arguments)
        {
            slot.Add(prompt ? a.First(80) : a);
            prompt = a is "--system-prompt" or "--append-system-prompt";
        }
        return slot;
    }

    public static void DropWarm()
    {
        foreach (var w in Waiting.Values) w.Terminate();
        Waiting.Clear();
    }

    /// <summary>Claude Code's folder for Kitte's sessions: apart from the person's own.</summary>
    internal static string Home => Path.Combine(JSONFileStore.ApplicationSupport().Directory, "claude-home");

    /// <summary>What the brain's process gets from Kitte's own environment: the key, and
    /// nothing else of Claude's. Kitte may have been started from a Claude Code
    /// session, whose variables would make this one act as part of it (a
    /// second model call after every reply, 1.5-2 s) or on another account.
    /// (On Windows a variable set for the whole account reaches every program,
    /// Kitte too: a key of somebody else's among them would be billed.)</summary>
    internal static Dictionary<string, string> ChildEnvironment(IReadOnlyDictionary<string, string>? from, string key, string? folder = null, bool? onWindows = null)
    {
        var windows = onWindows ?? OperatingSystem.IsWindows();
        // The names are the same in any case there ("Path").
        var compare = windows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var env = new Dictionary<string, string>(windows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var (name, value) in from ?? BrainProgram.OwnEnvironment())
            // Where bash is stays: without it Claude Code does not start for a
            // person whose Git for Windows is in a place of its own.
            if (!(name.StartsWith("CLAUDE", compare) || name.StartsWith("ANTHROPIC_", compare)) || (windows && name.Equals("CLAUDE_CODE_GIT_BASH_PATH", compare))) env[name] = value;
        env["ANTHROPIC_API_KEY"] = key;
        env["CLAUDE_CONFIG_DIR"] = folder ?? Home;
        if (BrainKey.StandIn is { } standIn) env["ANTHROPIC_BASE_URL"] = standIn;
        return WithPath(env, onWindows: windows);
    }

    internal static Dictionary<string, string> Environment() => Environment(BrainKey.Read(ProviderKind.ClaudeCode));

    /// <summary>Fails with words for the person when there is no key.</summary>
    internal static Dictionary<string, string> Environment(string? key) =>
        ChildEnvironment(null, key ?? throw BrainKey.Missing(ProviderKind.ClaudeCode));

    /// <summary>The same, with the folders where programs usually are.</summary>
    internal static Dictionary<string, string> WithPath(IReadOnlyDictionary<string, string> own, string? home = null, bool? onWindows = null)
    {
        var windows = onWindows ?? OperatingSystem.IsWindows();
        home ??= BrainProgram.Home;
        var env = new Dictionary<string, string>(own, windows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        List<string?> path = [env.GetValueOrDefault("PATH")];
        if (windows)
        {
            path.Add(home + @"\.local\bin");
            if (env.TryGetValue("APPDATA", out var roaming)) path.Add(roaming + @"\npm");
            if (env.TryGetValue("ProgramFiles", out var programs)) path.Add(programs + @"\nodejs");
            if (env.TryGetValue("SystemRoot", out var system)) path.Add(system + @"\System32");
        }
        else path.AddRange([home + "/.local/bin", "/opt/homebrew/bin", "/usr/local/bin", "/usr/bin", "/bin"]);
        env["PATH"] = string.Join(windows ? ';' : ':', path.Where(p => !string.IsNullOrEmpty(p)));
        return env;
    }

    private static readonly Lock LogGuard = new();

    /// <summary>Starts a brain's program: its lines come in the channel, which ends when it does.</summary>
    internal static (ClaudeProcessBox Box, ChannelReader<string> Lines) Spawn(string executable, IReadOnlyList<string> arguments, string workingDirectory, IReadOnlyDictionary<string, string>? environment = null, string log = LogName)
    {
        environment ??= Environment();
        Directory.CreateDirectory(workingDirectory);
        var logPath = Path.Combine(workingDirectory, log);
        // Several processes write here (appending); start over past 512 KB.
        lock (LogGuard)
            try { if (!File.Exists(logPath) || new FileInfo(logPath).Length > 512 * 1024) File.WriteAllBytes(logPath, []); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        var (flags, told) = PrivatePrompt.Hidden(arguments, workingDirectory);
        System.Diagnostics.Process process;
        try { process = ChildProcesses.Start(BrainProgram.StartInfo(executable, flags, environment, workingDirectory)); }
        catch { PrivatePrompt.Drop(told); throw; }

        var channel = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleWriter = true });
        var logged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // Each pipe gets its own reader: reading one waits, and a waiting process
        // that says nothing must not hold up the answers of all the others.
        OnThread(() =>
        {
            try
            {
            var pending = new LineBuffer();
            var unread = new Once();
            // It speaks, or is gone: it has read it.
            void HasRead() { if (told is not null && unread.Take()) PrivatePrompt.Drop(told); }
            Copy(process.StandardOutput.BaseStream, chunk =>
            {
                HasRead();
                foreach (var line in pending.Append(chunk)) channel.Writer.TryWrite(line);
            });
            HasRead();
            if (pending.Flush() is { } rest) channel.Writer.TryWrite(rest);
            }
            // Whoever waits for its answer is told in any case.
            finally { channel.Writer.TryComplete(); }
        });
        OnThread(() =>
        {
            Copy(process.StandardError.BaseStream, chunk =>
            {
                lock (LogGuard)
                {
                    // A log that cannot be written must not stop the program that writes it.
                    try
                    {
                        using var file = new FileStream(logPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                        file.Write(chunk);
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                }
            });
            logged.TrySetResult();
        });
        return (new ClaudeProcessBox(process, logged.Task), channel.Reader);
    }

    private delegate void Chunk(ReadOnlySpan<byte> bytes);

    /// <summary>All that comes from a pipe, until it closes.</summary>
    private static void Copy(Stream from, Chunk each)
    {
        var buffer = new byte[64 * 1024];
        while (true)
        {
            int n;
            try { n = from.Read(buffer); }
            catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException) { return; }
            if (n <= 0) return;
            each(buffer.AsSpan(0, n));
        }
    }

    private static void OnThread(Action work) => new Thread(() => { try { work(); } catch (Exception e) { MainActor.Report(e); } }, 512 * 1024) { IsBackground = true, Name = "Kitte brain" }.Start();

    private string StderrTail()
    {
        var text = "";
        try
        {
            using var file = new FileStream(Path.Combine(WorkingDirectory, LogName), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(file, Encoding.UTF8);
            text = reader.ReadToEnd();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        var tail = text.Trim().Last(400);
        return tail.Length == 0 ? "no output" : tail;
    }
}
