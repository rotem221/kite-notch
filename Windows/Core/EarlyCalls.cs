using System.Runtime.InteropServices;

namespace Kitte.Core;

/// <summary>A part of the model's reply that can be acted on before the rest is written.</summary>
public abstract record EarlyPart
{
    private EarlyPart() { }
    /// <summary>The words before the actions, for the screen.</summary>
    public sealed record Words(string Text) : EarlyPart;
    public sealed record Call(ToolCall Value) : EarlyPart;
    /// <summary>A drawing still being written: what there is of it so far.</summary>
    public sealed record Drawing(ToolCall Value) : EarlyPart;
    /// <summary>The brain cannot be reached and tries again by itself (for
    /// minutes); null: it answers again.</summary>
    public sealed record Trouble(BrainTrouble? Value) : EarlyPart;
}

public enum BrainTrouble { Offline, Busy }

public static class BrainTroubles
{
    /// <summary>What Claude Code tells before it tries again. The first time is
    /// left out: most of them are over in a second. (Swift's
    /// <c>BrainTrouble.read</c>: a C# enum holds no methods.)</summary>
    internal static BrainTrouble? Read(JSONValue e)
    {
        if (e["type"]?.StringValue != "system" || e["subtype"]?.StringValue != "api_retry" || (e["attempt"]?.IntValue ?? 0) < 2) return null;
        return e["error_status"]?.IntValue is null ? BrainTrouble.Offline : BrainTrouble.Busy;
    }
}

/// <summary>A model whose actions can start while it is still writing the reply.
/// The turn it returns holds every call, the early ones first (same ids).</summary>
public interface IEarlyModelSession : IModelSession
{
    /// <summary><paramref name="cancel"/> is what a cancelled Swift task is:
    /// the exchange ends with an <see cref="OperationCanceledException"/>.</summary>
    Task<ModelTurn> Send(TurnInput input, Action<EarlyPart> early, CancellationToken cancel = default);
}

/// <summary>Reads the calls out of a reply as it is written: each one as soon as
/// its JSON object is complete. Anything unexpected stops it, and the whole
/// reply is read at the end as before.</summary>
internal sealed class CallStream
{
    // (Everything it looks for is one plain letter, so UTF-16 units do for scalars.)
    private readonly List<char> text = [];
    private int scan;          // next letter to look at inside the list
    private int? objectStart;
    private int depth;
    private bool inString, escaped;
    private enum Place { Words, Header, List, Closed }
    private Place place = Place.Words;
    private int bodyStart;
    /// <summary>The words before the block, once the first call is complete.</summary>
    public string? Words { get; private set; }

    private const string Fence = "```json";

    public void Stop() => place = Place.Closed;

    private string Cut(int from, int to) => new(CollectionsMarshal.AsSpan(text)[from..to]);

    private static JSONValue? TryParse(string raw)
    {
        try { return JSONValue.Parse(raw); }
        catch (Exception) { return null; }
    }

    /// <summary>The call being written now, closed where it stands, when it is one of <paramref name="tool"/>.</summary>
    public JSONValue? Unfinished(string tool)
    {
        if (place != Place.List || objectStart is not { } start || !inString || escaped || depth != 1) return null;
        var raw = Cut(start, Math.Min(scan, text.Count));
        if (!raw.Has("\"" + tool + "\"") || TryParse(raw + "\"}") is not { } v || v["tool"]?.StringValue != tool) return null;
        return v;
    }

    public List<JSONValue> Feed(string piece)
    {
        if (place == Place.Closed) return [];
        var before = text.Count;
        text.AddRange(piece.AsSpan());
        if (place == Place.Words)
        {
            var from = Math.Max(0, before - Fence.Length);
            if (Find(Fence, from) is not { } at) return [];
            Words = Cut(0, at).Trim();
            bodyStart = at + Fence.Length;
            place = Place.Header;
        }
        if (place == Place.Header)
        {
            // Only the documented shape: {"calls": [
            const string expected = "{\"calls\":[";
            var i = bodyStart;
            for (var want = 0; want < expected.Length;)
            {
                if (i >= text.Count) return [];
                if (char.IsWhiteSpace(text[i])) { i++; continue; }
                if (text[i] != expected[want]) { place = Place.Closed; return []; }
                want++; i++;
            }
            scan = i;
            place = Place.List;
        }
        List<JSONValue> found = [];
        for (; scan < text.Count; scan++)
        {
            var c = text[scan];
            if (inString)
            {
                if (escaped) escaped = false; else if (c == '\\') escaped = true; else if (c == '"') inString = false;
                continue;
            }
            switch (c)
            {
                case '"':
                    if (objectStart is null) { place = Place.Closed; return found; }
                    inString = true;
                    break;
                case '{' or '[':
                    if (objectStart is null)
                    {
                        if (c != '{') { place = Place.Closed; return found; }
                        objectStart = scan;
                    }
                    depth++;
                    break;
                case '}' or ']':
                    if (objectStart is not { } start) { place = Place.Closed; return found; } // the list ended
                    depth--;
                    if (depth != 0) continue;
                    objectStart = null;
                    if (TryParse(Cut(start, scan + 1)) is not { ObjectValue: not null } call) { place = Place.Closed; return found; }
                    found.Add(call);
                    break;
            }
        }
        return found;
    }

    private int? Find(string needle, int from)
    {
        var at = CollectionsMarshal.AsSpan(text)[from..].IndexOf(needle.AsSpan());
        return at < 0 ? null : from + at;
    }
}
