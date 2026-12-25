namespace Kite.Tests;

/// <summary>The real Claude Code and Codex on this PC, with a made-up key, against
/// <c>fake_api.py</c> (it says how to run this). No account, no cost.</summary>
[Live("KITE_FAKE_API")]
public sealed class FakeAPITests
{
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "kite-fake-api");
    private const string Picture = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";
    private static string Address => Environment.GetEnvironmentVariable("KITE_FAKE_API") is { Length: > 0 } a ? a : throw new RequirementFailed("asked for with KITE_FAKE_API only: not run");

    private static async Task With(ProviderKind kind, string key, Func<ProviderConfig, Task> body)
    {
        BrainKey.Use(new MemoryKeys());
        BrainKey.Save(key, kind);
        BrainKey.StandIn = Address;
        try { await body(ProviderConfig.Defaults(kind)); }
        finally
        {
            BrainKey.Use(new MemoryKeys());
            BrainKey.StandIn = null;
            SessionFactory.DropWarm(newKey: true);
        }
    }

    /// <summary>The person's own sign-in to Claude Code or Codex never comes along.</summary>
    private static async Task OnlyTheKeyWasUsed()
    {
        using var client = new HttpClient();
        var text = await client.GetStringAsync(Address + "/log");
        Expect(text.Has("POST") && !text.Has("ANOTHER"));
    }

    // (On the Mac: theKeychainIsLeftAlone.)
    [Test] public void TheKeychainIsLeftAlone() => Expect(!JSONFileStore.IsApp);

    [Test] public async Task AConversationWithTheKey()
    {
        foreach (var (kind, key) in new[] { (ProviderKind.ClaudeCode, "sk-ant-api03-made-up-for-tests-000000"), (ProviderKind.Codex, "sk-proj-made-up-for-tests-000000") })
            await With(kind, key, async config =>
            {
                Same(await BrainStatus.Check(kind), BrainStatus.Ready);
                var session = SessionFactory.Make(config, "KITE-SYSTEM", [], Folder);
                var start = DateTime.UtcNow;
                var first = (await session.Send(new TurnInput(userText: ["Hello"], images: [new ImagePayload(Picture, "image/png", 1, 1)]))).Text.Joined();
                Console.WriteLine($"FAKE {kind} {(DateTime.UtcNow - start).TotalSeconds.Plain("0.0")}s {first}");
                Expect(first.Has("pictures=1") && first.Has("system=True") && !first.Lower().Has("search"), first);
                session.Use(kind == ProviderKind.Codex ? CodexServer.QuickModel : "claude-sonnet-5-5", "low");
                var second = (await session.Send(new TurnInput(userText: ["More"]))).Text.Joined();
                Console.WriteLine($"FAKE {kind} {second}");
                Expect(second.Has(kind == ProviderKind.Codex ? "terra" : "sonnet") && second.Has("pictures=1"), second);
                // A quick question, and one that may read the web.
                Expect((await TextModel.Complete(config, "KITE-SYSTEM", "Q", timeout: 20))?.Has("system=True") == true);
                var web = await TextModel.Complete(config, "KITE-SYSTEM", "Q", webTools: true, timeout: 20) ?? "nothing";
                Console.WriteLine($"FAKE {kind} web {web}");
                Expect(web.Lower().Has("search"), web);
                await OnlyTheKeyWasUsed();
                (session as IDisposable)?.Dispose();
            });
    }

    [Test] public async Task AWrongKeyIsToldAtOnce()
    {
        foreach (var (kind, key) in new[] { (ProviderKind.ClaudeCode, "sk-ant-api03-wrong-0000000000000"), (ProviderKind.Codex, "sk-proj-wrong-0000000000000") })
            await With(kind, key, async config =>
            {
                var session = SessionFactory.Make(config, "S", [], Folder);
                var start = DateTime.UtcNow;
                Same((await Thrown.By(() => session.Send(new TurnInput(userText: ["Hello"]))))?.Message, BrainKey.Refused(kind).Message);
                Expect((DateTime.UtcNow - start).TotalSeconds < 12);
                Expect(await TextModel.Complete(config, "S", "Q", webTools: true, timeout: 12) is null);
                await OnlyTheKeyWasUsed();
                (session as IDisposable)?.Dispose();
            });
    }
}
