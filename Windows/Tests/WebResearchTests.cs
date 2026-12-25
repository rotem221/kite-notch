using System.Net;
using System.Text;

namespace Kitte.Tests;

/// <summary>Searching and reading as a whole, against made-up pages. (The parts: <see cref="AnyBrainTests"/>.)</summary>
public sealed class WebResearchTests
{
    /// <summary>Answers by address; several are asked at once.</summary>
    private sealed class Pages(Dictionary<string, string> pages) : IHTTPTransport
    {
        public System.Collections.Concurrent.ConcurrentBag<HttpRequestMessage> Asked { get; } = [];
        public Task<(byte[] Data, HttpResponseMessage Response)> Send(HttpRequestMessage request, CancellationToken cancel = default)
        {
            Asked.Add(request);
            var found = pages.TryGetValue(request.RequestUri!.Host + request.RequestUri.AbsolutePath, out var page);
            if (page == "down") throw new HttpRequestException("no connection");
            var kind = page?.Starts("%PDF") == true ? "application/pdf" : "text/html";
            var response = new HttpResponseMessage(found ? HttpStatusCode.OK : HttpStatusCode.NotFound) { Content = new StringContent(page ?? "", Encoding.UTF8, kind) };
            return Task.FromResult((Encoding.UTF8.GetBytes(page ?? ""), response));
        }
    }

    private static string Link(string url, string title) => $"<a rel=\"nofollow\" class=\"result__a\" href=\"{url}\">{title}</a>";
    private static string Page(string about) => "<html><nav>menu</nav><p>" + string.Join(' ', Enumerable.Repeat($"{about} needs sun &amp; water every day.", 20)) + "</p></html>";

    [Test] public async Task TheTopPagesAreReadOnePerSite()
    {
        var web = new Pages(new()
        {
            ["html.duckduckgo.com/html/"] = Link("https://a.example/1", "A <b>one</b>") + Link("https://a.example/2", "A two") + Link("https://youtube.com/x", "Video")
                + Link("https://b.example/down", "Down") + Link("https://c.example/file", "File") + Link("https://d.example/gone", "Gone") + Link("https://e.example/", "E"),
            ["a.example/1"] = Page("Basil"), ["a.example/2"] = Page("Mint"), ["b.example/down"] = "down", ["c.example/file"] = "%PDF" + Page("x"), ["e.example/"] = Page("עגבנייה"),
        });
        var read = await WebResearch.Read("עגבניות שרי & more", transport: web);
        Same(read.Select(s => s.Title), ["A one", "E"]);
        Expect(read[0].Text.Starts("Basil needs sun & water") && read[1].Text.Has("עגבנייה"));
        var asked = Require(web.Asked.FirstOrDefault(r => r.RequestUri!.Host == "html.duckduckgo.com"));
        Expect(Uri.UnescapeDataString(asked.RequestUri!.Query) == "?q=עגבניות שרי & more" && !asked.RequestUri.Query.Has("&"));
        // Kitte says who it is.
        Expect(web.Asked.All(r => r.Headers.GetValues("User-Agent").Joined(" ").Starts("Kitte/")));
    }

    [Test] public async Task NothingFoundIsNothing()
    {
        Same((await WebResearch.Read("x", transport: new Pages([]))).Count, 0);
        Expect(await WebResearch.Run("x", ProviderConfig.ClaudeCodeDefault, new Pages([])) is null);
    }
}
