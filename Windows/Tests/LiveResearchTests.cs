namespace Kitte.Tests;

/// <summary>Real network and a real model; runs only with KITTE_LIVE=1.</summary>
[Live]
public sealed class LiveResearchTests
{
    [Test] public async Task PagesReadByKitte()
    {
        var q = "איך מגדלים עגבניות שרי במרפסת בישראל, מה צריך ומתי לשתול";
        var start = DateTime.UtcNow;
        var pages = await WebResearch.Read(q);
        Console.WriteLine($"LIVE pages: {pages.Count.Plain()} {pages.Select(p => $"{p.Url.Host} {p.Text.CharCount().Plain()}").Joined(", ")}");
        var answer = await WebResearch.Run(q, ProviderConfig.ClaudeCodeDefault with { Model = "claude-sonnet-5-5", Effort = "low" });
        Console.WriteLine($"LIVE seconds: {(DateTime.UtcNow - start).TotalSeconds.Plain("0")}");
        Console.WriteLine("LIVE answer: " + (answer ?? "nil"));
        Expect(pages.Count >= 3);
        Expect(answer is not null);
    }
}
