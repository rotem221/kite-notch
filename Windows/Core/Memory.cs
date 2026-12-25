using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Kitte.Core;

// Names here that could not follow the Swift ones (a C# type cannot hold an
// inner type and a member with one name): `MemoryItem.Kind` is
// `MemoryItemKind`, `ShortTermMemory.Entry.Outcome` is `ShortTermOutcome`.

[JsonConverter(typeof(JsonStringEnumConverter<MemoryItemKind>))]
public enum MemoryItemKind
{
    [JsonStringEnumMemberName("fact")] Fact,
    [JsonStringEnumMemberName("preference")] Preference,
    [JsonStringEnumMemberName("lesson")] Lesson,
}

public static class MemoryItemKinds
{
    public static string RawValue(this MemoryItemKind k) => k switch { MemoryItemKind.Fact => "fact", MemoryItemKind.Preference => "preference", _ => "lesson" };
    public static MemoryItemKind? From(string? raw) => raw switch { "fact" => MemoryItemKind.Fact, "preference" => MemoryItemKind.Preference, "lesson" => MemoryItemKind.Lesson, _ => null };
}

/// <summary>Kitte's long-term memory, kept on this PC only (memory.json):
/// - facts and preferences about the user (who they are, people, apps, how they like things done),
/// - lessons from its own mistakes and corrections,
/// - routines: requests it has done before, with the steps that worked and how long they took,
///   so a repeated request goes straight down the known path, faster each time.</summary>
public sealed record MemoryItem
{
    [JsonPropertyName("id")] public Guid Id { get; set; } = Guid.NewGuid();
    [JsonPropertyName("kind")] public MemoryItemKind Kind { get; set; }
    [JsonPropertyName("text")] public string Text { get; set; } = "";
    [JsonPropertyName("created")] public DateTime Created { get; set; } = DateTime.UtcNow;
    [JsonPropertyName("lastUsed")] public DateTime LastUsed { get; set; } = DateTime.UtcNow;
    [JsonPropertyName("uses")] public int Uses { get; set; }

    [JsonConstructor] private MemoryItem() { }
    public MemoryItem(MemoryItemKind kind, string text)
    {
        Kind = kind;
        Text = text;
    }
}

public sealed record Routine
{
    [JsonPropertyName("id")] public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>The request as the user put it last time.</summary>
    [JsonPropertyName("request")] public string Request { get; set; } = "";
    /// <summary>What Kitte did, as its own short step notes ("פותח את המחשבון", "Opening the calculator").</summary>
    [JsonPropertyName("steps"), JsonConverter(typeof(StringListJson))] public ValueList<string> Steps { get; set; } = [];
    /// <summary>The fastest successful run, in seconds.</summary>
    [JsonPropertyName("seconds")] public double Seconds { get; set; }
    [JsonPropertyName("runs")] public int Runs { get; set; } = 1;
    [JsonPropertyName("failures")] public int Failures { get; set; }
    [JsonPropertyName("lastRun")] public DateTime LastRun { get; set; } = DateTime.UtcNow;
    /// <summary>The user showed Kitte this way themselves: its steps are kept as they are.</summary>
    [JsonPropertyName("taught"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? Taught { get; set; }
    /// <summary>Other words the user may ask for it with.</summary>
    [JsonPropertyName("also"), JsonConverter(typeof(StringListJson)), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public ValueList<string>? Also { get; set; }

    [JsonIgnore] public bool IsTaught => Taught == true;

    [JsonConstructor] private Routine() { }
    public Routine(string request, IReadOnlyList<string> steps, double seconds)
    {
        Request = request;
        Steps = steps.ToValueList();
        Seconds = seconds;
    }
}

/// <summary>A list of texts in a saved file.</summary>
internal sealed class StringListJson : JsonConverter<ValueList<string>>
{
    public override ValueList<string>? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
        JsonSerializer.Deserialize<List<string?>>(ref reader, options)?.OfType<string>().ToValueList();

    public override void Write(Utf8JsonWriter writer, ValueList<string> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var s in value) writer.WriteStringValue(s);
        writer.WriteEndArray();
    }
}

public sealed class MemoryState
{
    [JsonPropertyName("items")] public List<MemoryItem> Items { get; set; } = [];
    [JsonPropertyName("routines")] public List<Routine> Routines { get; set; } = [];
}

public static partial class Memory
{
    public const string FileName = "memory.json";
    internal const int MaxItems = 300;
    internal const int MaxRoutines = 200;

    // Words

    private static readonly HashSet<string> StopWords =
    [
        "את", "של", "על", "עם", "זה", "זאת", "לי", "לו", "לה", "אני", "אתה", "הוא", "היא", "גם", "רק", "כל", "אם", "או", "אבל", "כי", "יש", "אין",
        "בבקשה", "עכשיו", "פה", "שם", "עוד", "מה", "אז", "כמו", "קצת", "הזה", "הזאת",
        "the", "a", "an", "to", "of", "in", "on", "and", "or", "for", "me", "my", "it", "this", "that", "please", "now", "is", "with",
    ];

    /// <summary>Content words, lower-cased, Hebrew one-letter prefixes (ו ה ב ל מ ש כ) taken off longer words.</summary>
    public static HashSet<string> Keywords(string text)
    {
        HashSet<string> found = [];
        foreach (var raw in SpeechIntent.LettersOnly(SpeechIntent.Normalized(text).Lower()).Words())
        {
            var w = raw;
            if (w.Length > 3 && "והבלמשכ".Has(w[..1]) && w.All(Text.IsHebrew)) w = w[1..];
            // Imperatives and future forms: "תפתח" / "פתח" / "פותח" share a root closely enough after the ת.
            if (w.Length > 3 && w.StartsWith('ת') && w.All(Text.IsHebrew)) w = w[1..];
            if (w.CharCount() > 1 && !StopWords.Contains(w)) found.Add(w);
        }
        return found;
    }

    private static double Shared(HashSet<string> x, HashSet<string> y)
    {
        if (x.Count == 0 || y.Count == 0) return 0;
        var both = x.Count(y.Contains);
        return (double)both / (x.Count + y.Count - both);
    }

    /// <summary>0...1: how much two texts are about the same thing (Jaccard on keywords).</summary>
    public static double Similarity(string a, string b) => Shared(Keywords(a), Keywords(b));

    /// <summary>Like <see cref="Similarity"/>, for matching requests to routines: numbers are the
    /// request's details ("48 כפול 19" and "56 כפול 17" are the same routine).</summary>
    public static double RequestSimilarity(string a, string b)
    {
        static HashSet<string> Kw(string t) => [.. Keywords(t).Where(w => !w.All(char.IsNumber))];
        return Shared(Kw(a), Kw(b));
    }

    // Facts, preferences, lessons

    private static readonly string[] SecretWords = ["סיסמ", "password", "passcode", "קוד אימות", "pin", "cvv", "כרטיס אשראי", "credit card", "iban", "חשבון בנק"];

    /// <summary>Never kept: passwords, codes, card or account numbers.</summary>
    public static bool IsSensitive(string text)
    {
        var t = text.Lower();
        return SecretWords.Any(t.Has) || HasLongNumber(t);
    }

    [GeneratedRegex(@"\d[\d\s-]{8,}\d", RegexOptions.CultureInvariant)] private static partial Regex LongNumber();

    /// <summary>A long run of digits (card, account, ID numbers).</summary>
    public static bool HasLongNumber(string t) => LongNumber().IsMatch(t);

    /// <summary>Digits that may be an ID, a phone or an account: eight and more in a
    /// row, also with spaces or dashes between them. A date is not one.</summary>
    [GeneratedRegex(@"(?<!\d)(?!\d{4}-\d\d-\d\d(?!\d)|\d\d?[ -]\d\d?[ -]\d{4}(?!\d))\d(?:[ -]?\d){7,}", RegexOptions.CultureInvariant)] private static partial Regex PersonalNumber();
    [GeneratedRegex(@"(?<!\d)(\d{4}-\d\d?-\d\d?|\d\d?-\d\d?-\d{4})(?!\d)", RegexOptions.CultureInvariant)] private static partial Regex ADate();

    public static bool HasPersonalNumber(string t)
    {
        var bare = ADate().Replace(t, "");
        return HasLongNumber(bare) || PersonalNumber().IsMatch(bare);
    }

    public static string WithoutNumbers(string t) => PersonalNumber().Replace(t, "<number>");

    /// <summary>Adds or refreshes a memory. A near-duplicate of the same kind is
    /// replaced by the newer wording. Returns false when it was refused.</summary>
    public static bool Remember(MemoryState state, MemoryItemKind kind, string text)
    {
        var t = text.Trim();
        if (t.CharCount() is < 3 or > 300 || IsSensitive(t)) return false;
        if (state.Items.FirstOrDefault(x => x.Kind == kind && Similarity(x.Text, t) >= 0.6) is { } known)
        {
            known.Text = t;
            known.LastUsed = DateTime.UtcNow;
            known.Uses++;
        }
        else state.Items.Add(new MemoryItem(kind, t));
        // Drop the least used, oldest ones first.
        if (state.Items.Count > MaxItems) state.Items = [.. MostUsed(state.Items).Take(MaxItems)];
        return true;
    }

    private static IEnumerable<MemoryItem> MostUsed(IEnumerable<MemoryItem> items) => items.OrderByDescending(x => x.Uses).ThenByDescending(x => x.LastUsed);

    /// <summary>Removes memories that match <paramref name="matching"/>. Returns how many.</summary>
    public static int Forget(MemoryState state, string matching)
    {
        var before = state.Items.Count + state.Routines.Count;
        // (An empty text is in every text for C#, and in none for Swift: it must not empty the memory.)
        state.Items.RemoveAll(x => Similarity(x.Text, matching) >= 0.4 || matching.Length > 0 && x.Text.Contains(matching, StringComparison.OrdinalIgnoreCase));
        state.Routines.RemoveAll(r => Similarity(r.Request, matching) >= 0.5);
        return before - state.Items.Count - state.Routines.Count;
    }

    // Routines

    /// <summary>The routine for a request like this one, if Kitte has done it before.</summary>
    public static Routine? Routine(string request, MemoryState state) =>
        state.Routines
            .Select(r => (Routine: r, Likeness: Likeness(r, request)))
            .Where(x => x.Likeness >= 0.5 && (x.Routine.IsTaught || x.Routine.Runs > x.Routine.Failures))
            // What the user showed goes before what Kitte found by itself.
            .OrderByDescending(x => x.Routine.IsTaught).ThenByDescending(x => x.Likeness)
            .FirstOrDefault().Routine;

    internal static double Likeness(Routine r, string request) =>
        new[] { r.Request }.Concat(r.Also ?? []).Max(name => Math.Max(RequestSimilarity(name, request), r.IsTaught && Holds(name, request) ? 0.75 : 0));

    /// <summary>Every word of the name of a taught way is in the request, in any form:
    /// "להוציא דוח השקיה" in "תוציא לי את הדוח השבועי של ההשקיה".</summary>
    internal static bool Holds(string name, string request)
    {
        HashSet<string> words = Keywords(name), said = Keywords(request);
        return words.Count >= 2 && words.All(w => said.Any(x => SameWord(w, x)));
    }

    /// <summary>The same Hebrew word with other letters before it (ה, ל, ב, ת…).</summary>
    internal static bool SameWord(string a, string b)
    {
        if (a == b) return true;
        var end = 0;
        while (end < a.Length && end < b.Length && a[^(end + 1)] == b[^(end + 1)]) end++;
        return end >= 3 && Front(a[..^end]) && Front(b[..^end]);

        static bool Front(string s) => s.Length <= 3 && s.All("הלבשומכתנ".ToCharArray().Contains);
    }

    // Ways the user showed

    internal const int MaxTaughtSteps = 40;

    /// <summary>Keeps a way the user showed. The same one shown again takes its place.
    /// Returns null when it is kept, else why not.</summary>
    public static string? Teach(MemoryState state, string name, IReadOnlyList<string> also, IReadOnlyList<string> steps)
    {
        name = name.Trim();
        steps = [.. steps.Select(s => s.Trim()).Where(s => s.Length > 0)];
        if (name.CharCount() is < 2 or > 100) return "Give it a short name.";
        if (steps.Count == 0) return "Give the steps.";
        if (steps.Count > MaxTaughtSteps || steps.Any(s => s.CharCount() > 400)) return $"Too long: at most {MaxTaughtSteps} steps of 400 characters.";
        if (HasPersonalNumber(name) || also.Any(HasPersonalNumber) || steps.Any(HasPersonalNumber)) return "Not kept: it holds a long number (a card, an account, an ID). Write <what it is> instead.";
        var r = new Routine(name, steps, 0)
        {
            Taught = true,
            Runs = 0,
            Also = also.Select(s => s.Trim()).Where(s => s.Length > 0 && s.CharCount() <= 100).Take(6).ToValueList(),
        };
        state.Routines.RemoveAll(x => x.IsTaught && (x.Request == name || RequestSimilarity(x.Request, name) >= 0.8));
        state.Routines.Add(r);
        return null;
    }

    public static Routine? Taught(string name, MemoryState state)
    {
        var all = state.Routines.Where(r => r.IsTaught).ToList();
        return all.FirstOrDefault(r => r.Request == name)
            ?? all.Select(r => (Routine: r, Likeness: Likeness(r, name))).Where(x => x.Likeness > 0).OrderByDescending(x => x.Likeness).FirstOrDefault().Routine;
    }

    /// <summary>Only the names, for the system prompt; the steps come when needed.</summary>
    public static string? TaughtNames(MemoryState state)
    {
        var names = state.Routines.Where(r => r.IsTaught).OrderByDescending(r => r.LastRun).Take(40).Select(r => $"\"{r.Request}\"").ToList();
        return names.Count == 0 ? null
            : $"The user showed you how they do these; when a request is one of them, follow their way (its steps come with the request, or read them with {KitteTools.RecallWay}): " + names.Joined(", ");
    }

    internal static string Numbered(IReadOnlyList<string> steps) => steps.Select((s, i) => $"{i + 1}. {s}").Joined("\n");

    public static string Way(Routine r) =>
        $"The user showed you how they do this (\"{r.Request}\"). Their way:\n{Numbered(r.Steps)}\nDo it their way, in this order, in as few blocks as you can, with this request's own details in place of <...>; look at the screen as always, and adapt if it differs. What needs approval still needs it.";

    private static readonly string[] ContextCues =
    [
        " תמשיך", " המשך ", " תמשיכי", " שוב ", " את זה ", " בזה ", " לזה ", " מזה ", " עם זה ", " אותו ", " אותה ", " אותם ",
        " הזאת ", " הזה ", " ההוא ", " ההיא ", " continue ", " again ", " that ", " it ", " this one ", " them ",
    ];

    /// <summary>A request that only makes sense after the one before it ("תמשיך",
    /// "תחלק את זה ב-4") is not a path to learn on its own.</summary>
    public static bool IsContextual(string request)
    {
        var b = new StringBuilder(" ");
        foreach (var c in request.Lower().With("\u200F", "")) b.Append(char.IsLetterOrDigit(c) || char.IsNumber(c) || SpeechIntent.IsMark(c) ? c : ' ');
        var t = b.Append(' ').ToString();
        return ContextCues.Any(t.Has);
    }

    /// <summary>Learns from a finished request: success keeps the fastest working path;
    /// a failure counts against it.</summary>
    public static void RecordRun(MemoryState state, string request, IReadOnlyList<string> steps, double seconds, bool success)
    {
        if (IsContextual(request)) return;
        List<string> cleaned = [];
        foreach (var s in steps.Select(s => s.Trim()))
            if (s.Length > 0 && s.CharCount() <= 80 && !IsSensitive(s) && (cleaned.Count == 0 || cleaned[^1] != s)) cleaned.Add(s);
        cleaned = [.. cleaned.Take(14)];
        // The way the user showed stays theirs: only the count changes.
        if (state.Routines.FirstOrDefault(r => r.IsTaught && Likeness(r, request) >= 0.5) is { } theirs)
        {
            theirs.LastRun = DateTime.UtcNow;
            if (success) { theirs.Runs++; theirs.Seconds = seconds; } else theirs.Failures++;
            return;
        }
        if (state.Routines.FirstOrDefault(r => RequestSimilarity(r.Request, request) >= 0.5) is { } known)
        {
            known.LastRun = DateTime.UtcNow;
            if (success)
            {
                known.Runs++;
                known.Request = request;
                if ((seconds < known.Seconds || known.Steps.IsEmpty) && cleaned.Count > 0)
                {
                    known.Seconds = seconds;
                    known.Steps = cleaned;
                }
            }
            else known.Failures++;
        }
        else if (success && cleaned.Count > 0)
        {
            state.Routines.Add(new Routine(request, cleaned, seconds));
            if (state.Routines.Count > MaxRoutines)
                state.Routines = [.. state.Routines.OrderByDescending(r => r.IsTaught).ThenByDescending(r => r.LastRun).Take(MaxRoutines)];
        }
    }

    // What the model gets

    /// <summary>Everything durable about the user, for the system prompt of a new conversation.</summary>
    public static string? Profile(MemoryState state, int limit = 40)
    {
        var known = MostUsed(state.Items.Where(x => x.Kind != MemoryItemKind.Lesson)).Take(limit).ToList();
        return known.Count == 0 ? null
            : "What you know about the user from earlier sessions (your memory):\n" + known.Select(x => "- " + x.Text).Joined("\n");
    }

    /// <summary>Lessons and a known routine that fit this request, added to it.</summary>
    public static string? Briefing(string request, MemoryState state)
    {
        List<string> parts = [];
        var all = state.Items.Where(x => x.Kind == MemoryItemKind.Lesson).ToList();
        // The lessons about this kind of request; with only a few, all of them.
        var lessons = all.Select(x => (Item: x, Score: Similarity(x.Text, request)))
            .OrderByDescending(x => x.Score).ThenByDescending(x => x.Item.LastUsed)
            .Take(6).Where(x => x.Score > 0 || all.Count <= 6).Select(x => "- " + x.Item.Text).ToList();
        if (lessons.Count > 0) parts.Add("Lessons from your earlier mistakes (apply them):\n" + lessons.Joined("\n"));
        if (Routine(request, state) is { } r)
        {
            if (r.IsTaught) parts.Add(Way(r));
            else
            {
                var steps = Numbered(r.Steps);
                parts.Add($"You have done a request like this {r.Runs} time(s) (\"{r.Request}\"), fastest in {Math.Round(r.Seconds, MidpointRounding.AwayFromZero).Plain()} s. The path that worked:\n{steps}\nGo straight down this path (batch the steps, skip exploring), still checking the screen; use this request's own details (names, numbers, text), and adapt if the screen differs.");
            }
        }
        return parts.Count == 0 ? null : "[Kitte memory]\n" + parts.Joined("\n\n");
    }
}

[JsonConverter(typeof(JsonStringEnumConverter<ShortTermOutcome>))]
public enum ShortTermOutcome
{
    [JsonStringEnumMemberName("running")] Running,
    [JsonStringEnumMemberName("done")] Done,
    [JsonStringEnumMemberName("stopped")] Stopped,
    [JsonStringEnumMemberName("failed")] Failed,
}

/// <summary>Short-term memory: what was asked and how it went in the last half hour,
/// kept across a pause in listening, a stopped task, or a restart of Kitte
/// (short-term.json), so "תמשיך" ("continue") or "now send it to him" still makes sense.</summary>
public sealed class ShortTermMemory
{
    public const string FileName = "short-term.json";
    /// <summary>In seconds.</summary>
    public const double Window = 30 * 60;

    public sealed record Entry
    {
        [JsonPropertyName("request")] public string Request { get; set; } = "";
        [JsonPropertyName("outcome")] public ShortTermOutcome Outcome { get; set; }
        /// <summary>The last step Kitte was on (its own note).</summary>
        [JsonPropertyName("lastStep"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? LastStep { get; set; }
        /// <summary>The first line of its answer, if it gave one.</summary>
        [JsonPropertyName("reply"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Reply { get; set; }
        [JsonPropertyName("at")] public DateTime At { get; set; }
    }

    [JsonInclude, JsonPropertyName("entries")] public List<Entry> Entries { get; private set; } = [];

    private Entry? RunningOne => Entries.LastOrDefault(e => e.Outcome == ShortTermOutcome.Running);

    public void Begin(string request, DateTime? at = null)
    {
        var now = at ?? DateTime.UtcNow;
        Entries.Add(new Entry { Request = request.First(Longest), Outcome = ShortTermOutcome.Running, At = now });
        Prune(now);
    }
    internal const int Longest = 800;

    /// <summary>The user went on talking: the whole request, not only its first words.</summary>
    public void Said(string request)
    {
        if (RunningOne is { } e) e.Request = request.First(Longest);
    }

    public void End(ShortTermOutcome outcome, string? lastStep, string? reply, DateTime? at = null)
    {
        if (RunningOne is not { } e) return;
        var now = at ?? DateTime.UtcNow;
        e.Outcome = outcome;
        e.LastStep = lastStep?.First(80);
        e.Reply = reply?.First(120);
        e.At = now;
        Prune(now);
    }

    /// <summary>The step the running task is on, kept as it goes.</summary>
    public void Step(string note)
    {
        if (RunningOne is { } e) e.LastStep = note.First(80);
    }

    /// <summary>Kitte closed in the middle of a task: keep it as interrupted, so the
    /// next conversation knows where it was.</summary>
    public void MarkInterrupted()
    {
        foreach (var e in Entries.Where(e => e.Outcome == ShortTermOutcome.Running))
        {
            e.Outcome = ShortTermOutcome.Stopped;
            e.LastStep = e.LastStep is { } s ? s + " (Kitte was closed mid-task)" : "Kitte was closed mid-task";
        }
    }

    internal void Prune(DateTime now)
    {
        Entries.RemoveAll(e => (now - e.At).TotalSeconds > Window);
        if (Entries.Count > 12) Entries.RemoveRange(0, Entries.Count - 12);
    }

    /// <summary>The recent conversation for a fresh model conversation, oldest first.</summary>
    public string? Recap(DateTime? now = null)
    {
        var t = now ?? DateTime.UtcNow;
        var recent = Entries.Where(e => (t - e.At).TotalSeconds <= Window && e.Outcome != ShortTermOutcome.Running).ToList();
        if (recent.Count == 0) return null;
        var lines = recent.TakeLast(6).Select(e =>
        {
            var mins = Math.Max(0, (int)((t - e.At).TotalSeconds / 60));
            return $"- {(mins == 0 ? "just now" : $"{mins} min ago")}: \"{e.Request}\" → " + e.Outcome switch
            {
                ShortTermOutcome.Done => "done" + (e.Reply is { } r ? ": " + r : ""),
                ShortTermOutcome.Stopped => "stopped by the user" + (e.LastStep is { } s ? " while: " + s : ""),
                ShortTermOutcome.Failed => "failed" + (e.LastStep is { } s ? " at: " + s : ""),
                _ => "in progress",
            };
        });
        return "[Short-term memory: the conversation so far, oldest first. Use it for context (\"continue\", \"him\", \"it\", \"the same\"); a stopped task can be continued from where it stopped if the user asks.]\n" + lines.Joined("\n");
    }
}
