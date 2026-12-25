using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Kitte.App;

/// <summary>Small things Kitte keeps between runs that are not settings (which
/// step the first run stopped at, that the greeting was shown): the Mac's
/// <c>UserDefaults</c>. One file, <c>%APPDATA%\Kite\preferences.json</c>, that
/// can also be opened and changed by hand (<c>"VoiceDebug": true</c>).
/// From any thread.</summary>
public static class Preferences
{
    private static readonly Lock gate = new();
    /// <summary>One write at a time, outside of <see cref="gate"/>: a slow disk holds nobody up.</summary>
    private static readonly Lock writing = new();
    private static JsonObject? values;
    private static bool changed;
    private static Timer? timer;

    private static string FilePath => Path.Combine(JSONFileStore.ApplicationSupport().Directory, "preferences.json");

    // Reading. What is missing, or of another kind, is false, 0 or nothing.

    public static bool Has(string key) { lock (gate) return All[key] is not null; }
    public static bool Bool(string key) => Value(key) is { } v && v.TryGetValue<bool>(out var b) && b;
    public static string? String(string key) => Value(key) is { } v && v.TryGetValue<string>(out var s) ? s : null;
    public static double Double(string key) => Value(key) is not { } v ? 0 : v.TryGetValue<double>(out var n) ? n : v.TryGetValue<int>(out var i) ? i : 0;
    public static int Int(string key) => Value(key) is { } v && v.TryGetValue<int>(out var n) ? n : (int)Math.Clamp(Double(key), int.MinValue, int.MaxValue);

    // Writing.

    public static void Set(string key, bool value) => Put(key, JsonValue.Create(value));
    public static void Set(string key, string? value) => Put(key, value is null ? null : JsonValue.Create(value));
    public static void Set(string key, double value) => Put(key, double.IsFinite(value) ? JsonValue.Create(value) : null);
    public static void Set(string key, int value) => Put(key, JsonValue.Create(value));
    public static void Remove(string key) => Put(key, null);

    /// <summary>Writes what has changed now, and not in a moment: at quitting.</summary>
    public static void Save()
    {
        lock (writing)
        {
            string text;
            lock (gate)
            {
                if (!changed) return;
                changed = false;
                text = All.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            }
            try { Write(text); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { lock (gate) changed = true; }
        }
    }

    private static JsonValue? Value(string key) { lock (gate) return All[key] as JsonValue; }

    private static void Put(string key, JsonValue? value)
    {
        lock (gate)
        {
            if (value is null) { if (!All.Remove(key)) return; }
            else if (JsonNode.DeepEquals(All[key], value)) return;
            else All[key] = value;
            changed = true;
            // Several changes in a row are written once.
            timer ??= new Timer(_ => { try { Save(); } catch (Exception e) { MainActor.Report(e); } });
            timer.Change(500, Timeout.Infinite);
        }
    }

    /// <summary>(Under the lock.) Read once, when first asked for.</summary>
    private static JsonObject All => values ??= Read(FilePath) ?? Read(FilePath + ".old") ?? [];

    private static JsonObject? Read(string path)
    {
        try { return JsonNode.Parse(File.ReadAllText(path)) as JsonObject; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    /// <summary>Into a new file, which takes the place of the old one only when
    /// it is whole on the disk; the one before it is kept beside it.</summary>
    private static void Write(string text)
    {
        var path = FilePath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var fresh = path + ".new";
        using (var file = new FileStream(fresh, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            file.Write(System.Text.Encoding.UTF8.GetBytes(text));
            file.Flush(flushToDisk: true);
        }
        if (File.Exists(path)) File.Replace(fresh, path, path + ".old", ignoreMetadataErrors: true);
        else File.Move(fresh, path);
    }
}
