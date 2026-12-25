namespace Kitte.Tests;

/// <summary>Kitte works with the person's own API key, or their ChatGPT plan through
/// OpenAI's own sign-in. Claude works with a key and with nothing else.</summary>
public sealed class EditionTests : IDisposable
{
    public EditionTests() => BrainKey.Use(new MemoryKeys());
    public void Dispose() => BrainKey.Use(new MemoryKeys());

    private static List<string> Arguments() => [.. ClaudeCodeProcess.Arguments(ProviderConfig.ClaudeCodeDefault, "S")];

    [Test] public async Task WithoutAKeyNothingIsAsked()
    {
        var folder = FakeBrain.NewFolder();
        var (exe, first) = FakeBrain.Of("slow");
        var p = new ClaudeCodeProcess(exe, first, folder);
        var began = DateTime.UtcNow;
        Same((await Thrown.By(() => p.Exchange(ClaudeCodeSession.TextLine("x"))))?.Message, BrainKey.Missing(ProviderKind.ClaudeCode).Message);
        Expect((DateTime.UtcNow - began).TotalSeconds < 2);
        // Nor does anything start ahead of time.
        ClaudeCodeProcess.Prewarm(exe, first, folder);
        await Task.Delay(200);
        Expect(!File.Exists(Path.Combine(folder, "claude-stderr.log")));
        FakeBrain.Drop(folder);
    }

    [Test] public void OnlyTheKeyIsLookedAt()
    {
        Expect(Arguments().Contains("--bare"));
        Expect(ClaudeCodeProcess.Bare(["-p"]).Contains("--bare"));
    }
}
