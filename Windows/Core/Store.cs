using System.Globalization;
using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Kitte.Core;

// `TranscriptEntry.Kind` and `TaskRecord.Status` of the Mac: in C# a type
// cannot hold an inner type and a property with one name.
public enum TranscriptEntryKind { User, Assistant, Thinking, Action, Notice, Error }

public sealed record TranscriptEntry
{
    [JsonConstructor]
    public TranscriptEntry() { }

    public TranscriptEntry(TranscriptEntryKind kind, string text, string? symbol = null, bool? success = null, int? risk = null, DateTime? date = null, string? @ref = null, Guid? id = null)
    {
        Id = id ?? Guid.NewGuid();
        Kind = kind;
        Text = text;
        Symbol = symbol;
        Success = success;
        Risk = risk;
        Date = date ?? DateTime.UtcNow;
        Ref = @ref;
    }

    [JsonRequired] public Guid Id { get; set; }
    [JsonRequired] public TranscriptEntryKind Kind { get; set; }
    [JsonRequired] public string Text { get; set; } = "";
    public string? Symbol { get; set; }
    public bool? Success { get; set; }
    public int? Risk { get; set; }
    [JsonRequired] public DateTime Date { get; set; }
    /// <summary>Tool-use id for actions, so the result can update the row.</summary>
    public string? Ref { get; set; }
}

public enum TaskRecordStatus { Running, Completed, Stopped, Failed }

public sealed record TaskRecord
{
    [JsonConstructor]
    public TaskRecord() { }

    public TaskRecord(string title, DateTime? created = null, TaskRecordStatus status = TaskRecordStatus.Running, IReadOnlyList<TranscriptEntry>? transcript = null, IReadOnlyList<PlanStep>? plan = null, int inputTokens = 0, int outputTokens = 0, Guid? id = null)
    {
        Id = id ?? Guid.NewGuid();
        Title = title;
        Created = created ?? DateTime.UtcNow;
        Status = status;
        Transcript = transcript?.ToValueList() ?? [];
        Plan = plan?.ToValueList() ?? [];
        InputTokens = inputTokens;
        OutputTokens = outputTokens;
    }

    [JsonRequired] public Guid Id { get; set; }
    [JsonRequired] public string Title { get; set; } = "";
    [JsonRequired] public DateTime Created { get; set; }
    [JsonRequired] public TaskRecordStatus Status { get; set; }
    [JsonRequired] public ValueList<TranscriptEntry> Transcript { get; set; } = [];
    [JsonRequired] public ValueList<PlanStep> Plan { get; set; } = [];
    [JsonRequired] public int InputTokens { get; set; }
    [JsonRequired] public int OutputTokens { get; set; }
}

public sealed record ContextNote
{
    [JsonConstructor]
    public ContextNote() { }

    public ContextNote(string text, bool enabled = true, Guid? id = null)
    {
        Id = id ?? Guid.NewGuid();
        Text = text;
        Enabled = enabled;
    }

    [JsonRequired] public Guid Id { get; set; }
    [JsonRequired] public string Text { get; set; } = "";
    [JsonRequired] public bool Enabled { get; set; }
}

/// <summary>How replies are drawn on the screen.</summary>
public enum AnswerStyle
{
    /// <summary>White text on a black card.</summary>
    Dark,
    /// <summary>Black text on a white card.</summary>
    Light,
    /// <summary>Text only, no card, with a shadow so it reads on any background.</summary>
    Bare,
}

public static class AnswerStyles
{
    public static string Title(this AnswerStyle s) => s switch
    {
        AnswerStyle.Dark => Say("שחור", "Black"),
        AnswerStyle.Light => Say("לבן", "White"),
        _ => Say("בלי רקע", "No background"),
    };
}

/// <summary>Everything the user can change in Settings. Stored as JSON. Made with
/// <c>new AppSettings { … }</c>. A copy is <c>settings with { }</c>; what is inside
/// (the policy, a note) is then still shared, so it is replaced and not
/// changed: <c>settings.Policy = settings.Policy with { … }</c>.</summary>
[JsonConverter(typeof(AppSettingsConverter))]
public sealed record AppSettings
{
    public ProviderConfig Provider { get; set; } = ProviderConfig.ClaudeCodeDefault;
    public SafetyPolicy Policy { get; set; } = new();
    public int MaxSteps { get; set; } = 300;
    public int MaxLongEdge { get; set; } = 1920;
    public double JpegQuality { get; set; } = 0.8;
    /// <summary>Seconds an action is shown on screen before it runs.</summary>
    public double PreviewDelay { get; set; } = 0.35;
    public bool PauseOnUserInput { get; set; } = true;
    /// <summary>Physical Escape key stops the agent.</summary>
    public bool EscapeStops { get; set; } = true;
    /// <summary>Show actions without performing them.</summary>
    public bool DryRun { get; set; }
    /// <summary>The language of Kitte's windows and messages.</summary>
    public AppLanguage Language { get; set; } = AppLanguage.Hebrew;
    public string VoiceLocale { get; set; } = "he-IL";
    public ValueList<ContextNote> ContextNotes { get; set; } = [];
    public double PanelOpacity { get; set; } = 1.0;
    /// <summary>Short sounds when Kitte opens, closes, finishes or fails.</summary>
    public bool SoundsEnabled { get; set; } = true;
    /// <summary>Kitte's own windows show up in screenshots, recordings and screen sharing.
    /// On Windows a window is hidden from every capture or from none, and Kitte's
    /// are always hidden (its own screenshots must not show them), so this only
    /// keeps the Mac's field.</summary>
    public bool ShowInScreenCapture { get; set; } = true;
    /// <summary>After a click, scroll or drag, put the mouse back where the user left it.</summary>
    public bool ReturnCursor { get; set; } = true;
    /// <summary>Draw Kitte's own cursor, which glides to each target before acting.</summary>
    public bool ShowAgentCursor { get; set; } = true;
    /// <summary>Hands-free conversation: keep listening after each utterance and reply.</summary>
    public bool HandsFree { get; set; }
    /// <summary>Open the full panel at launch (the capsule comes by itself).</summary>
    public bool ShowPanelOnLaunch { get; set; }
    /// <summary>Show replies on the screen next to the result.</summary>
    public bool ResultCallouts { get; set; } = true;
    /// <summary>Look of replies drawn on the screen.</summary>
    public AnswerStyle AnswerStyle { get; set; } = AnswerStyle.Dark;
    /// <summary>Start working on a spoken request before the sentence is over, and
    /// pass on what is said next as it comes.</summary>
    public bool ActWhileSpeaking { get; set; } = true;
    /// <summary>The microphone stays open; speech counts only when it is meant for Kitte.</summary>
    public bool AlwaysListen { get; set; } = true;
    /// <summary>Bubble colours the user asked for (#RRGGBB, or "none" for no background).</summary>
    public string? CardBackground { get; set; }
    public string? CardText { get; set; }
    /// <summary>Keep a live view of the screen and attach the newest frame to every
    /// message, so the model never waits for a screenshot.</summary>
    public bool LiveScreen { get; set; } = true;
    /// <summary>Pick the model and thinking by the request: a fast model for short
    /// single steps, the strongest with more thinking for big tasks.</summary>
    public bool SmartModel { get; set; } = true;
    /// <summary>The message of the capsule: "glass" or "black" (<c>notchLook</c> on the Mac).</summary>
    public string CapsuleLook { get; set; } = "glass";
    /// <summary>Where Kitte can be seen. (Only on Windows: on the Mac the notch is the place.)</summary>
    [JsonPropertyName("kiteHome")] public KitteHome KitteHome { get; set; }
    /// <summary>Where the floating capsule is, as a part of the display (<see cref="Seat.Named"/>).</summary>
    public CGPoint CapsuleSpot { get; set; } = Seat.Usual;
    /// <summary>The first-time setup was seen. Settings saved before it existed count as done.</summary>
    public bool SetupDone { get; set; }
    /// <summary>Turns listening on and off, from any app.</summary>
    public KeyShortcut ListenShortcut { get; set; } = ShortcutAction.Listen.Original();

    /// <summary>What a new person starts with: Claude Code, in the language of the installer or of their PC.</summary>
    public static AppSettings FirstRun => new() { Language = Languages.First, VoiceLocale = Languages.First.VoiceLocale(), CapsuleLook = "black" };

    public ImageLimits ImageLimits => ImageLimits.Standard with { MaxLongEdge = Math.Max(640, Math.Min(MaxLongEdge, 2576)) };

    public KeyShortcut Shortcut(ShortcutAction action) => action == ShortcutAction.Listen ? ListenShortcut : action.Original();
}

/// <summary>Reads settings leniently: a field that is missing (added in a later
/// version) or cannot be read takes its default, and the rest is kept.</summary>
public sealed class AppSettingsConverter : LenientConverter<AppSettings>
{
    protected override AppSettings Start(JsonElement saved, JsonSerializerOptions options)
    {
        var start = new AppSettings { SetupDone = true };
        try
        {
            if (saved.TryGetProperty("capsuleSpot", out var spot) && spot.Deserialize<CGPoint>(options) is var at && Seat.IsSpot(at)) start.KitteHome = KitteHomes.After(at);
        }
        catch (JsonException) { }
        return start;
    }
    protected override bool Keeps(string property, object value) =>
        property switch
        {
            nameof(AppSettings.ListenShortcut) => value is KeyShortcut s && s.Problem() is null,
            nameof(AppSettings.CapsuleSpot) => value is CGPoint p && Seat.IsSpot(p),
            _ => true,
        };
}

/// <summary>Reads a record field by field onto its defaults, so that one bad field does
/// not take the others down with it (Swift's <c>(try? decode) ?? default</c>).</summary>
public class LenientConverter<T> : JsonConverter<T> where T : class
{
    private static readonly (PropertyInfo Property, string Name)[] Fields =
    [
        .. typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p is { CanRead: true, CanWrite: true } && p.GetIndexParameters().Length == 0 && p.GetCustomAttribute<JsonIgnoreAttribute>() is null)
            .Select(p => (Property: p, Name: p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? JsonNamingPolicy.CamelCase.ConvertName(p.Name)))
            .OrderBy(f => f.Name, StringComparer.Ordinal),
    ];

    /// <summary>What the fields that are there are put on. May throw when nothing can be made of it.</summary>
    protected virtual T Start(JsonElement saved, JsonSerializerOptions options) => Activator.CreateInstance<T>();
    /// <summary>False: this value could be read, but the default is better.</summary>
    protected virtual bool Keeps(string property, object value) => true;

    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var saved = document.RootElement;
        if (saved.ValueKind != JsonValueKind.Object) throw new JsonException($"{typeof(T).Name} is not an object");
        var result = Start(saved, JSONFileStore.Options);
        foreach (var (property, name) in Fields)
        {
            if (!saved.TryGetProperty(name, out var field) || field.ValueKind == JsonValueKind.Null) continue;
            try
            {
                if (field.Deserialize(property.PropertyType, JSONFileStore.Options) is { } value && Keeps(property.Name, value)) property.SetValue(result, value);
            }
            catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException or FormatException) { }
        }
        return result;
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        foreach (var (property, name) in Fields)
        {
            if (property.GetValue(value) is not { } field) continue;
            writer.WritePropertyName(name);
            JsonSerializer.Serialize(writer, field, property.PropertyType, JSONFileStore.Options);
        }
        writer.WriteEndObject();
    }
}

/// <summary>JSON files in the user's application data folder.</summary>
public sealed class JSONFileStore(string directory)
{
    public string Directory => directory;

    /// <summary>How every saved file is written: the Mac's field names (<c>maxSteps</c>)
    /// and words for the cases of an enum, sorted, and dates like
    /// <c>2026-12-25T08:30:00Z</c>.</summary>
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        WriteIndented = true,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new LanguageConverter(), new EnumWords(), new ListConverter(), new DateConverter(), new PointConverter(), new SizeConverter(), new RectConverter() },
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { SortFields } },
    };

    /// <summary>Throws <see cref="JsonException"/> when it cannot be read.</summary>
    public static T Decode<T>(ReadOnlySpan<byte> data)
    {
        // (Notepad may have put a mark before the text.)
        if (data.StartsWith("\uFEFF"u8)) data = data[3..];
        try { return JsonSerializer.Deserialize<T>(data, Options) ?? throw new JsonException("null"); }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException or FormatException) { throw new JsonException(e.Message, e); }
    }
    public static T Decode<T>(string text) => Decode<T>(System.Text.Encoding.UTF8.GetBytes(text));
    public static byte[] Encode<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, Options);

    /// <summary>Kitte itself, not a test. The app sets it once, at its start.</summary>
    public static bool IsApp { get; set; }

    public static JSONFileStore ApplicationSupport(string appName = KeptNames.Folder)
    {
        // Checks use a folder of their own.
#if KITTE_TEST_HOOKS
        const bool movable = true;
#else
        var movable = !IsApp;
#endif
        if (movable && Environment.GetEnvironmentVariable("KITTE_DATA") is { Length: > 0 } path) return new(path);
        // The tests also run on a Mac, where this would be the folder of the Mac's own Kitte.
        if (!OperatingSystem.IsWindows()) return new(Path.Combine(Path.GetTempPath(), appName + " for Windows"));
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (roaming.Length == 0) roaming = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "Roaming");
        return new(Path.Combine(roaming, appName));
    }

    public T? Load<T>(string from) where T : class
    {
        var file = Path.Combine(directory, from);
        byte[] data;
        try { data = Patiently(() => File.ReadAllBytes(file)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        try { return Decode<T>(data); }
        catch (JsonException)
        {
            // The app starts empty now and will save over this file: keep
            // what was in it (what Kitte learned) next to it first.
            KeepDamaged(file);
            return null;
        }
    }

    private static void KeepDamaged(string file)
    {
        try { File.Copy(file, file + ".damaged-" + DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Copies kept of files that could not be read.</summary>
    public ValueList<string> DamagedFiles()
    {
        try { return System.IO.Directory.EnumerateFileSystemEntries(directory).Select(f => Path.GetFileName(f)).Where(n => n.Has(".damaged-")).Order(StringComparer.Ordinal).ToValueList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    public void Save<T>(T value, string to)
    {
        System.IO.Directory.CreateDirectory(directory);
        var data = Encode(value);
        var file = Path.Combine(directory, to);
        // Whole or not at all: written beside it first, then put in its place.
        var beside = $"{file}.{Guid.NewGuid():N}.new";
        try
        {
            using (var f = new FileStream(beside, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                f.Write(data);
                f.Flush(flushToDisk: true);
            }
            Patiently(() => { File.Move(beside, file, overwrite: true); return true; });
        }
        catch
        {
            try { File.Delete(beside); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    /// <summary>On Windows a virus scanner or a backup may hold a file for a moment,
    /// and then nobody else may touch it: a few tries, a fifth of a second at most.</summary>
    private static TResult Patiently<TResult>(Func<TResult> work)
    {
        for (var tries = 1; ; tries++)
        {
            try { return work(); }
            catch (Exception e) when (tries < 5 && OperatingSystem.IsWindows() && e is (IOException or UnauthorizedAccessException) and not (FileNotFoundException or DirectoryNotFoundException)) { }
            Thread.Sleep(20 * tries);
        }
    }

    private static void SortFields(JsonTypeInfo info)
    {
        if (info.Kind != JsonTypeInfoKind.Object) return;
        var order = 0;
        foreach (var p in info.Properties.OrderBy(p => p.Name, StringComparer.Ordinal).ToList()) p.Order = order++;
    }

    private sealed class LanguageConverter : JsonConverter<AppLanguage>
    {
        public override AppLanguage Read(ref Utf8JsonReader reader, Type t, JsonSerializerOptions o) =>
            (reader.TokenType == JsonTokenType.String ? Languages.From(reader.GetString()) : null) ?? throw new JsonException("Unknown language");
        public override void Write(Utf8JsonWriter writer, AppLanguage value, JsonSerializerOptions o) => writer.WriteStringValue(value.Code());
    }

    /// <summary>Enums as words. Sets of flags stay numbers, and an enum with a converter
    /// of its own keeps it.</summary>
    private sealed class EnumWords : JsonConverterFactory
    {
        private static readonly JsonStringEnumConverter Words = new(JsonNamingPolicy.CamelCase, allowIntegerValues: false);
        public override bool CanConvert(Type t) => t.IsEnum && !t.IsDefined(typeof(FlagsAttribute), false) && !t.IsDefined(typeof(JsonConverterAttribute), false);
        public override JsonConverter? CreateConverter(Type t, JsonSerializerOptions o) => Words.CreateConverter(t, o);
    }

    private sealed class ListConverter : JsonConverterFactory
    {
        public override bool CanConvert(Type t) => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(ValueList<>);
        public override JsonConverter CreateConverter(Type t, JsonSerializerOptions o) => (JsonConverter)Activator.CreateInstance(typeof(Of<>).MakeGenericType(t.GetGenericArguments()))!;
        private sealed class Of<T> : JsonConverter<ValueList<T>>
        {
            public override ValueList<T> Read(ref Utf8JsonReader reader, Type t, JsonSerializerOptions o)
            {
                if (JsonSerializer.Deserialize<List<T>>(ref reader, o) is not { } items) throw new JsonException("null");
                // A null inside a list of things that cannot be null.
                if (default(T) is null && items.Exists(i => i is null)) throw new JsonException("null in a list");
                return items;
            }
            public override void Write(Utf8JsonWriter writer, ValueList<T> value, JsonSerializerOptions o)
            {
                writer.WriteStartArray();
                foreach (var i in value) JsonSerializer.Serialize(writer, i, o);
                writer.WriteEndArray();
            }
        }
    }

    private sealed class DateConverter : JsonConverter<DateTime>
    {
        public override DateTime Read(ref Utf8JsonReader reader, Type t, JsonSerializerOptions o) =>
            reader.TokenType == JsonTokenType.String && DateTimeOffset.TryParse(reader.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d)
                ? d.UtcDateTime : throw new JsonException("Not a date");
        public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions o) =>
            writer.WriteStringValue((value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : value).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
    }

    // Points, sizes and rectangles as Swift writes them: [x, y] and [[x, y], [w, h]].
    private static void Pair(Utf8JsonWriter writer, double a, double b)
    {
        writer.WriteStartArray();
        writer.WriteNumberValue(a);
        writer.WriteNumberValue(b);
        writer.WriteEndArray();
    }
    private static (double, double) Pair(ref Utf8JsonReader reader) =>
        JsonSerializer.Deserialize<double[]>(ref reader) is [var a, var b] ? (a, b) : throw new JsonException("Not two numbers");

    private sealed class PointConverter : JsonConverter<CGPoint>
    {
        public override CGPoint Read(ref Utf8JsonReader reader, Type t, JsonSerializerOptions o) { var (x, y) = Pair(ref reader); return new(x, y); }
        public override void Write(Utf8JsonWriter writer, CGPoint v, JsonSerializerOptions o) => Pair(writer, v.X, v.Y);
    }
    private sealed class SizeConverter : JsonConverter<CGSize>
    {
        public override CGSize Read(ref Utf8JsonReader reader, Type t, JsonSerializerOptions o) { var (w, h) = Pair(ref reader); return new(w, h); }
        public override void Write(Utf8JsonWriter writer, CGSize v, JsonSerializerOptions o) => Pair(writer, v.Width, v.Height);
    }
    private sealed class RectConverter : JsonConverter<CGRect>
    {
        public override CGRect Read(ref Utf8JsonReader reader, Type t, JsonSerializerOptions o) =>
            JsonSerializer.Deserialize<double[][]>(ref reader) is [[var x, var y], [var w, var h]] ? new(x, y, w, h) : throw new JsonException("Not a rectangle");
        public override void Write(Utf8JsonWriter writer, CGRect v, JsonSerializerOptions o)
        {
            writer.WriteStartArray();
            Pair(writer, v.X, v.Y);
            Pair(writer, v.Width, v.Height);
            writer.WriteEndArray();
        }
    }
}
