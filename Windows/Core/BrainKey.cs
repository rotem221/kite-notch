namespace Kitte.Core;

/// <summary>Where the keys are kept. (Tests have a place of their own.)</summary>
public interface IKeyStore
{
    string? Read(string name);
    /// <summary>null removes it.</summary>
    bool Write(string? key, string name);
}

/// <summary>What is known of a key. (The Mac's <c>BrainKey.Check</c>: here that name is the method.)</summary>
public enum KeyCheck
{
    Good,
    /// <summary>Not a key at all.</summary>
    NotAKey,
    /// <summary>One for the other brain.</summary>
    OtherBrain,
    /// <summary>The maker does not know it (or no longer).</summary>
    Refused,
    NoConnection,
}

/// <summary>The person's own API key for each brain: made at the maker's site, billed
/// there, kept in Windows Credential Manager and handed only to the brain's process
/// that Kitte starts. It is never written to a file, a log or a prompt, and the
/// person's own sign-in to Claude Code or Codex is neither read nor changed.
/// Used from any thread.</summary>
public static class BrainKey
{
    private static readonly Lock Guard = new();
    private static IKeyStore? store;
    private static readonly Dictionary<ProviderKind, string?> Known = [];

    /// <summary>(For tests: a program on this PC that answers instead of the makers.)</summary>
    internal static string? StandIn { get; set; }

    /// <summary>Where the keys are from now on. The app gives Windows Credential Manager,
    /// once, at its start. Outside the app nothing of the PC's storage is
    /// touched: a developer gives a key of theirs in the environment.</summary>
    public static void Use(IKeyStore keys)
    {
        lock (Guard)
        {
            store = keys;
            Known.Clear();
        }
    }

    private static IKeyStore Store => store ??= JSONFileStore.IsApp
        ? throw new InvalidOperationException("BrainKey.Use was not called") : new DeveloperKeys();

    public static string? Read(ProviderKind kind)
    {
        lock (Guard)
        {
            if (Known.TryGetValue(kind, out var known)) return known;
            return Known[kind] = Store.Read(kind.RawValue());
        }
    }

    public static bool Save(string? key, ProviderKind @for)
    {
        lock (Guard)
        {
            if (!Store.Write(key, @for.RawValue())) return false;
            Known[@for] = key;
            return true;
        }
    }

    /// <summary>Another secret in the same place (the sign-in with ChatGPT).</summary>
    internal static string? Kept(string name) { lock (Guard) return Store.Read(name); }
    internal static bool Keep(string? secret, string name) { lock (Guard) return Store.Write(secret, name); }

    /// <summary>Enough to tell two keys apart, and no more.</summary>
    public static string Hint(string key) => "••••" + key.Last(4);

    /// <summary>The page where the person makes one.</summary>
    public static Uri Page(ProviderKind kind) =>
        new(kind == ProviderKind.Codex ? "https://platform.openai.com/api-keys" : "https://platform.claude.com/settings/keys");

    // MARK: Checking

    /// <summary>What was pasted, without what often comes along: spaces, line breaks, quotes.</summary>
    public static string Tidy(string pasted)
    {
        static bool Extra(char c) => char.IsWhiteSpace(c) || "\"'`“”״".Contains(c, StringComparison.Ordinal);
        int from = 0, to = pasted.Length;
        while (from < to && Extra(pasted[from])) from++;
        while (to > from && Extra(pasted[to - 1])) to--;
        return pasted[from..to];
    }

    /// <summary>Seen without asking anyone: null when it looks right.</summary>
    public static KeyCheck? Looks(string key, ProviderKind @for)
    {
        if (key.Length < 20 || !key.Starts("sk-") || !key.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) return KeyCheck.NotAKey;
        // A claude.ai sign-in token is not a key.
        if (key.Starts("sk-ant-oat") || key.Starts("sk-ant-ort")) return KeyCheck.NotAKey;
        return key.Starts("sk-ant-") == (@for == ProviderKind.ClaudeCode) ? null : KeyCheck.OtherBrain;
    }

    internal static HttpRequestMessage Request(string key, ProviderKind @for)
    {
        var r = new HttpRequestMessage(HttpMethod.Get, @for == ProviderKind.Codex ? "https://api.openai.com/v1/models" : "https://api.anthropic.com/v1/models");
        if (@for == ProviderKind.Codex) r.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
        else
        {
            r.Headers.TryAddWithoutValidation("x-api-key", key);
            r.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
        }
        return r;
    }

    /// <summary>(403: a real key that may not list the models. The first question tells.)</summary>
    internal static KeyCheck Meaning(int status) => status == 401 ? KeyCheck.Refused : status >= 500 ? KeyCheck.NoConnection : KeyCheck.Good;

    /// <summary>Asks the maker for its list of models with this key: free, and at once.</summary>
    public static async Task<KeyCheck> Check(string key, ProviderKind @for)
    {
        if (Looks(key, @for) is { } wrong) return wrong;
        // Nothing of it is kept, and the key goes to this address only, never on to another.
        using var client = new HttpClient(new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(15) };
        try
        {
            using var request = Request(key, @for);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
            return Meaning((int)response.StatusCode);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException) { return KeyCheck.NoConnection; }
    }

    private static string Maker(ProviderKind kind) => kind == ProviderKind.Codex ? "OpenAI" : "Anthropic";

    /// <summary>What to tell the person; null for a good key.</summary>
    public static string? Words(KeyCheck check, ProviderKind @for)
    {
        string maker = Maker(@for), start = @for == ProviderKind.Codex ? "sk-" : "sk-ant-";
        return check switch
        {
            KeyCheck.NotAKey => Say($"זה לא נראה כמו מפתח API. הוא מתחיל ב-{start}.", $"This does not look like an API key. It starts with {start}."),
            KeyCheck.OtherBrain => Say($"המפתח הזה שייך למוח השני. כאן צריך מפתח של {maker}.", $"This key belongs to the other brain. Here goes a key from {maker}."),
            KeyCheck.Refused => Say($"{maker} לא מכירה את המפתח הזה. אולי הוא נמחק, או לא הועתק עד הסוף.", $"{maker} does not know this key. It may have been deleted, or not copied whole."),
            KeyCheck.NoConnection => Say($"אין חיבור ל-{maker}. כדאי לבדוק את האינטרנט ולנסות שוב.", $"No connection to {maker}. Check the internet and try again."),
            _ => null,
        };
    }

    internal static ProviderError Missing(ProviderKind kind) =>
        new ProviderError.Plain(Say("חסר מפתח API. מוסיפים אותו בהגדרות › מתקדם › מוח.", "The API key is missing. Add it in Settings › Advanced › Brain."));
    internal static ProviderError Refused(ProviderKind kind) =>
        new ProviderError.Plain(Say("מפתח ה-API לא מתקבל. מחליפים אותו בהגדרות › מתקדם › מוח.", "The API key is not accepted. Replace it in Settings › Advanced › Brain."));
    internal static ProviderError Empty(ProviderKind kind) =>
        new ProviderError.Plain(Say($"נגמר הקרדיט בחשבון ה-API של {Maker(kind)}. מוסיפים קרדיט באתר שלהם, או בוחרים מוח אחר בהגדרות.", $"The {Maker(kind)} API account has run out of credit. Add some on their site, or choose another brain in Settings."));

    /// <summary>Checks what was pasted and keeps it when it works. What went wrong, or
    /// null when all is well.</summary>
    public static async Task<string?> Take(string pasted, ProviderKind @for)
    {
        var key = Tidy(pasted);
        if (Words(await Check(key, @for), @for) is { } problem) return problem;
        return Save(key, @for) ? null : Say("מנהל האישורים של Windows לא שמר את המפתח. אפשר לנסות שוב.", "Windows Credential Manager did not keep the key. You can try again.");
    }
}

/// <summary>Outside the app (the tests) the PC's own storage is left alone, and a
/// developer gives a key of theirs in the environment.</summary>
internal sealed class DeveloperKeys : IKeyStore
{
    public string? Read(string name) =>
        (name == ProviderKind.Codex.RawValue() ? "OPENAI_API_KEY" : name == ProviderKind.ClaudeCode.RawValue() ? "ANTHROPIC_API_KEY" : null) is { } variable
        && Environment.GetEnvironmentVariable(variable) is { Length: > 0 } key ? key : null;
    public bool Write(string? key, string name) => false;
}
