using System.Text;

namespace Kitte.Tests;

/// <summary>Made-up keys only, kept in memory: the PC's own storage is not touched.</summary>
internal sealed class MemoryKeys : IKeyStore
{
    private readonly Lock guard = new();
    private readonly Dictionary<string, string> keys = [];
    public int Reads { get; private set; }
    public string? Read(string name) { lock (guard) { Reads++; return keys.GetValueOrDefault(name); } }
    public bool Write(string? key, string name)
    {
        lock (guard) { if (key is null) keys.Remove(name); else keys[name] = key; return true; }
    }
}

public sealed class BrainKeyTests : IDisposable
{
    private static readonly string Claude = "sk-ant-api03-" + new string('a', 40), OpenAI = "sk-proj-" + new string('b', 40);

    public void Dispose() => BrainKey.Use(new MemoryKeys());

    [Test] public void WhatIsPastedIsTidied()
    {
        Same(BrainKey.Tidy($"  \"{Claude}\"\r\n"), Claude);
        Same(BrainKey.Tidy(" \" "), "");
        Expect(BrainKey.Looks(Claude, ProviderKind.ClaudeCode) is null && BrainKey.Looks(OpenAI, ProviderKind.Codex) is null);
    }

    [Test] public void WrongThingsAreToldApart()
    {
        Same(BrainKey.Looks(OpenAI, ProviderKind.ClaudeCode), KeyCheck.OtherBrain);
        Same(BrainKey.Looks(Claude, ProviderKind.Codex), KeyCheck.OtherBrain);
        foreach (var wrong in new[] { "", "hello", "sk-short", Claude + " x", "https://platform.claude.com/settings/keys" })
            Same(BrainKey.Looks(wrong, ProviderKind.ClaudeCode), KeyCheck.NotAKey, wrong);
        // The sign-in of a claude.ai plan is not taken.
        Same(BrainKey.Looks("sk-ant-oat01-" + new string('c', 40), ProviderKind.ClaudeCode), KeyCheck.NotAKey);
    }

    [Test] public void TheAnswerOfTheMaker()
    {
        Same(new[] { 200, 403, 401, 503 }.Select(BrainKey.Meaning), [KeyCheck.Good, KeyCheck.Good, KeyCheck.Refused, KeyCheck.NoConnection]);
        Expect(BrainKey.Words(KeyCheck.Good, ProviderKind.Codex) is null && BrainKey.Words(KeyCheck.Refused, ProviderKind.Codex)?.Has("OpenAI") == true);
    }

    /// <summary>The key goes to its maker and to nobody else, and never in the address.</summary>
    [Test] public void EachKeyGoesOnlyToItsMaker()
    {
        static string? Header(HttpRequestMessage r, string name) => r.Headers.TryGetValues(name, out var v) ? v.Single() : null;
        using var a = BrainKey.Request(Claude, ProviderKind.ClaudeCode);
        using var o = BrainKey.Request(OpenAI, ProviderKind.Codex);
        Expect(a.RequestUri?.Host == "api.anthropic.com" && Header(a, "x-api-key") == Claude && Header(a, "Authorization") is null);
        Expect(o.RequestUri?.Host == "api.openai.com" && Header(o, "Authorization") == "Bearer " + OpenAI && Header(o, "x-api-key") is null);
        foreach (var r in new[] { a, o }) Expect(r.RequestUri?.Scheme == "https" && r.RequestUri.Query.Length == 0);
    }

    [Test] public void KeptReadOnceAndRemoved()
    {
        var store = new MemoryKeys();
        BrainKey.Use(store);
        Expect(BrainKey.Read(ProviderKind.ClaudeCode) is null);
        Expect(Throws<ProviderError>(() => ClaudeCodeProcess.Environment()));
        Expect(BrainKey.Save(Claude, ProviderKind.ClaudeCode));
        var reads = store.Reads;
        Expect(BrainKey.Read(ProviderKind.ClaudeCode) == Claude && BrainKey.Read(ProviderKind.ClaudeCode) == Claude && store.Reads == reads);
        Same(ClaudeCodeProcess.Environment()["ANTHROPIC_API_KEY"], Claude);
        Expect(BrainKey.Read(ProviderKind.Codex) is null);
        Expect(BrainKey.Save(null, ProviderKind.ClaudeCode));
        Expect(BrainKey.Read(ProviderKind.ClaudeCode) is null);
        Same(BrainKey.Hint(Claude), "••••aaaa");
    }

    [Test] public void TheSettingsFileHoldsNoKey()
    {
        BrainKey.Use(new MemoryKeys());
        BrainKey.Save(Claude, ProviderKind.ClaudeCode);
        Expect(!Encoding.UTF8.GetString(JSONFileStore.Encode(AppSettings.FirstRun)).Has("sk-ant"));
    }

    /// <summary>A key that is not kept says so, and a wrong one is not kept (no network is asked).</summary>
    [Test] public async Task WhatIsNotAKeyIsNotKept()
    {
        var store = new MemoryKeys();
        BrainKey.Use(store);
        Same(await BrainKey.Take(" hello ", ProviderKind.ClaudeCode), BrainKey.Words(KeyCheck.NotAKey, ProviderKind.ClaudeCode));
        Same(await BrainKey.Take(OpenAI, ProviderKind.ClaudeCode), BrainKey.Words(KeyCheck.OtherBrain, ProviderKind.ClaudeCode));
        Expect(BrainKey.Read(ProviderKind.ClaudeCode) is null);
    }
}
