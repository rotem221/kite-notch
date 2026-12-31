using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kitte.Core;

/// <summary>A JSON value that round-trips exactly what a provider sent.
///
/// Provider responses (assistant content, thinking blocks with signatures)
/// must be sent back unchanged, so the core keeps them as <c>JSONValue</c>
/// instead of decoding into lossy types.
///
/// Written in code: <c>JSONValue.Object(("a", 512), ("b", [1, 2]), ("c", "text"))</c>.
/// The case of an object is called <see cref="Map"/>, because a C# type
/// cannot have a method and a case with one name.</summary>
[JsonConverter(typeof(JSONValueConverter))]
[CollectionBuilder(typeof(JSONValue), nameof(FromItems))]
public abstract record JSONValue
{
    private JSONValue() { }

    public sealed record Null : JSONValue { public static readonly Null It = new(); }
    public sealed record Bool(bool Value) : JSONValue
    {
        public static readonly Bool True = new(true), False = new(false);
    }
    public sealed record Number(double Value) : JSONValue;
    public sealed record String(string Value) : JSONValue;
    public sealed record Array(ValueList<JSONValue> Items) : JSONValue;
    public sealed record Map(IReadOnlyDictionary<string, JSONValue> Items) : JSONValue
    {
        public bool Equals(Map? other)
        {
            if (other is null || other.Items.Count != Items.Count) return false;
            foreach (var (key, value) in Items) if (!other.Items.TryGetValue(key, out var theirs) || !value.Equals(theirs)) return false;
            return true;
        }
        public override int GetHashCode()
        {
            // The order of the keys does not count.
            var h = Items.Count;
            foreach (var (key, value) in Items) h ^= HashCode.Combine(key, value);
            return h;
        }
    }

#nullable disable annotations // (values with and without a null are both welcome)
    public static JSONValue Object(params (string Key, JSONValue Value)[] items)
#nullable restore annotations
    {
        var d = new Dictionary<string, JSONValue>(items.Length, StringComparer.Ordinal);
        foreach (var (key, value) in items) d[key] = value ?? Null.It;
        return new Map(d);
    }
    public static JSONValue Object(IEnumerable<KeyValuePair<string, JSONValue>> items)
    {
        var d = new Dictionary<string, JSONValue>(StringComparer.Ordinal);
        foreach (var (key, value) in items) d[key] = value ?? Null.It;
        return new Map(d);
    }
    /// <summary>A list written in code: <c>JSONValue v = [1, "two"]</c>.</summary>
    public static JSONValue FromItems(ReadOnlySpan<JSONValue> items) => new Array(Whole(items));
    private static ValueList<JSONValue> Whole(ReadOnlySpan<JSONValue> items)
    {
        var a = items.ToArray();
        for (var i = 0; i < a.Length; i++) a[i] ??= Null.It;
        return a;
    }

    public static implicit operator JSONValue(string? s) => s is null ? Null.It : new String(s);
    public static implicit operator JSONValue(double n) => new Number(n);
    public static implicit operator JSONValue(int n) => new Number(n);
    public static implicit operator JSONValue(bool b) => b ? Bool.True : Bool.False;
    public static implicit operator JSONValue(JSONValue[] items) => new Array(Whole(items));
    public static implicit operator JSONValue(List<JSONValue> items) => new Array(Whole(items.ToArray()));
    public static implicit operator JSONValue(ValueList<JSONValue> items) => new Array(items);
    public static implicit operator JSONValue(Dictionary<string, JSONValue> items) => Object(items);

    /// <summary>The items of a list; nothing for anything else.</summary>
    public IEnumerator<JSONValue> GetEnumerator() => (ArrayValue ?? []).GetEnumerator();

    public JSONValue? this[string key] => this is Map m && m.Items.TryGetValue(key, out var v) ? v : null;
    public JSONValue? this[int index] => this is Array a && index >= 0 && index < a.Items.Count ? a.Items[index] : null;

    public string? StringValue => (this as String)?.Value;
    /// <summary>Any number there is, also a moment in time.</summary>
    public double? AnyNumber => this switch
    {
        Number n => n.Value,
        String s => s.Value.Number(),
        _ => null,
    };
    /// <summary>A place, a size or a time in a tool's input. What is none ("nan", 1e300) counts
    /// as missing: made a wait or a window, it would end the program.</summary>
    public double? DoubleValue => AnyNumber is { } d && Math.Abs(d) < 1e9 ? d : null;
    public int? IntValue
    {
        get
        {
            if (AnyNumber is not { } d || !double.IsFinite(d) || Math.Abs(d) >= 1e15) return null;
            // An int is smaller here than on the Mac: too large a number stays the largest.
            return (int)Math.Clamp(Math.Round(d, MidpointRounding.AwayFromZero), int.MinValue, int.MaxValue);
        }
    }
    public bool? BoolValue => (this as Bool)?.Value;
    public ValueList<JSONValue>? ArrayValue => (this as Array)?.Items;
    public IReadOnlyDictionary<string, JSONValue>? ObjectValue => (this as Map)?.Items;

    /// <summary>Reads a <c>[x, y]</c> pair.</summary>
    public (double X, double Y)? PointValue =>
        ArrayValue is { Count: 2 } a && a[0].DoubleValue is { } x && a[1].DoubleValue is { } y ? (x, y) : null;

    /// <summary>Serializes with sorted keys so identical requests produce identical
    /// bytes (keeps prompt caching stable).</summary>
    public byte[] Encoded()
    {
        var b = new StringBuilder();
        Write(b, this);
        return Encoding.UTF8.GetBytes(b.ToString());
    }

    public string EncodedString()
    {
        var b = new StringBuilder();
        try { Write(b, this); return b.ToString(); }
        catch (JsonException) { return "null"; }
    }

    // Written here and not by System.Text.Json: that one turns emoji and some
    // signs into \u codes, which cost the brain several times the tokens.
    private static void Write(StringBuilder b, JSONValue v)
    {
        switch (v)
        {
            case Null: b.Append("null"); break;
            case Bool x: b.Append(x.Value ? "true" : "false"); break;
            case Number { Value: var n }:
                if (!double.IsFinite(n)) throw new JsonException("JSON has no such number");
                // Whole numbers go out as integers ("512", not "512.0").
                b.Append(n == Math.Round(n) && Math.Abs(n) < 9.007e15 ? ((long)n).ToString(System.Globalization.CultureInfo.InvariantCulture) : n.Plain("R"));
                break;
            case String x: WriteText(b, x.Value); break;
            case Array x:
                b.Append('[');
                for (var i = 0; i < x.Items.Count; i++) { if (i > 0) b.Append(','); Write(b, x.Items[i]); }
                b.Append(']');
                break;
            case Map x:
                b.Append('{');
                var first = true;
                foreach (var key in x.Items.Keys.Order(StringComparer.Ordinal))
                {
                    if (!first) b.Append(',');
                    first = false;
                    WriteText(b, key);
                    b.Append(':');
                    Write(b, x.Items[key]);
                }
                b.Append('}');
                break;
        }
    }

    private static void WriteText(StringBuilder b, string s)
    {
        b.Append('"');
        foreach (var c in s)
            switch (c)
            {
                case '"': b.Append("\\\""); break;
                case '\\': b.Append("\\\\"); break;
                case '\n': b.Append("\\n"); break;
                case '\r': b.Append("\\r"); break;
                case '\t': b.Append("\\t"); break;
                case '\b': b.Append("\\b"); break;
                case '\f': b.Append("\\f"); break;
                case < ' ': b.Append("\\u").Append(((int)c).ToString("x4", System.Globalization.CultureInfo.InvariantCulture)); break;
                default: b.Append(c); break;
            }
        b.Append('"');
    }

    /// <summary>Throws <see cref="JsonException"/> when it is not JSON.</summary>
    public static JSONValue Decode(byte[] data)
    {
        ReadOnlySpan<byte> bytes = data;
        if (bytes.StartsWith("\uFEFF"u8)) bytes = bytes[3..];
        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { MaxDepth = 512 });
        if (!reader.Read()) throw new JsonException("Empty JSON");
        var v = Read(ref reader);
        if (reader.Read()) throw new JsonException("More than one JSON value");
        return v;
    }

    public static JSONValue Parse(string text) => Decode(Encoding.UTF8.GetBytes(text));

    internal static JSONValue Read(ref Utf8JsonReader reader)
    {
        try
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.Null: return Null.It;
                case JsonTokenType.True: return Bool.True;
                case JsonTokenType.False: return Bool.False;
                case JsonTokenType.Number: return new Number(reader.GetDouble());
                case JsonTokenType.String: return new String(reader.GetString()!);
                case JsonTokenType.StartArray:
                    var items = new List<JSONValue>();
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndArray) items.Add(Read(ref reader));
                    return new Array(items);
                case JsonTokenType.StartObject:
                    var d = new Dictionary<string, JSONValue>(StringComparer.Ordinal);
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                    {
                        var key = reader.GetString()!;
                        reader.Read();
                        d[key] = Read(ref reader);
                    }
                    return new Map(d);
                default: throw new JsonException("Unsupported JSON value");
            }
        }
        // Half an emoji, or bytes that are no text.
        catch (InvalidOperationException e) { throw new JsonException("Unsupported JSON text", e); }
    }

    public sealed override string ToString() => EncodedString();
}

/// <summary>Lets a <see cref="JSONValue"/> stand inside a saved file.</summary>
public sealed class JSONValueConverter : JsonConverter<JSONValue>
{
    public override bool HandleNull => true;
    public override JSONValue Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => JSONValue.Read(ref reader);
    public override void Write(Utf8JsonWriter writer, JSONValue value, JsonSerializerOptions options) => writer.WriteRawValue(value.Encoded());
}
