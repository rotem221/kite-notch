using System.Collections;
using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;

namespace Kitte.Core;

/// <summary>What may be written to the local voice log. By default no words the user
/// (or the room) said, and no text from the screen or the model: only lengths,
/// kinds and timings. With debugging turned on by hand the full text is kept.</summary>
public static class LogPrivacy
{
    /// <summary>"[4 words]" instead of the text.</summary>
    public static string Spoken(string text, bool debug) => debug ? text : Hidden(text);

    private static string Hidden(string text) => $"[{SpeechIntent.Words(text).Count()} words]";

    /// <summary>A value's description with every text in it replaced by its length:
    /// <c>complete("תפתח את המחשבון")</c> → <c>complete([3 words])</c>. (Built from the
    /// value's own fields: a C# record prints its texts without quotes, so they
    /// could not be found in what it prints.)</summary>
    public static string Described(object? value, bool debug) => Told(value, debug, 0);

    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> Fields = new();

    private static string Told(object? value, bool debug, int depth)
    {
        switch (value)
        {
            case null: return "nil";
            case string s: return debug ? "\"" + s + "\"" : Hidden(s);
            case bool b: return b ? "true" : "false";
            // A letter on its own is a text too.
            case char c: return debug ? "\"" + c + "\"" : "[1 letter]";
            case Enum or DateTime or DateTimeOffset or TimeSpan or Guid:
            case IFormattable when value.GetType().IsPrimitive || value is decimal:
                return ((IFormattable)value).ToString(null, CultureInfo.InvariantCulture);
            case byte[] data: return $"[{data.Length} bytes]";
            case JSONValue or Exception or Uri or Delegate: return debug ? value.ToString() ?? "" : value.GetType().Name + "[…]";
        }
        if (depth > 5) return "…";
        if (value is IDictionary map) return "[" + map.Keys.Cast<object>().Select(k => Told(k, debug, depth + 1) + ": " + Told(map[k], debug, depth + 1)).Joined(", ") + "]";
        if (value is IEnumerable list) return "[" + list.Cast<object?>().Select(i => Told(i, debug, depth + 1)).Joined(", ") + "]";
        var type = value.GetType();
        // What it holds, not what it works out (that has no field behind it).
        var fields = Fields.GetOrAdd(type, static t =>
        [
            .. t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.CanRead && p.GetIndexParameters().Length == 0
                    && p.DeclaringType?.GetField($"<{p.Name}>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance) is not null),
        ]);
        var name = type.IsGenericType && type.FullName?.Starts("System.ValueTuple") == true ? "" : Lowered(type.Name);
        if (name.Length == 0) return "(" + type.GetFields().Select(f => Told(f.GetValue(value), debug, depth + 1)).Joined(", ") + ")";
        if (fields.Length == 0) return name;
        return name + "(" + fields.Select(p => (p.Name == "Value" ? "" : Lowered(p.Name) + ": ") + Told(p.GetValue(value), debug, depth + 1)).Joined(", ") + ")";
    }

    /// <summary>As on the Mac, so that the logs of both read alike.</summary>
    private static string Lowered(string name) => char.ToLowerInvariant(name[0]) + name[1..];

    /// <summary>An action summary keeps its kind ("לחיצה (284, 1200)", "הקלדה") but
    /// not text typed or read: everything after a colon or a quote mark goes.</summary>
    public static string Action(string summary, bool debug)
    {
        if (debug) return summary;
        var cut = summary.AsSpan().IndexOfAny(":״\"“");
        return cut < 0 ? summary : summary[..cut].Trim(' ', '\t') + " [text hidden]";
    }
}
