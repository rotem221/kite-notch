using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Kitte.Core;

/// <summary>Web research when the brain's own search did not work: Kitte searches the
/// web, reads the top pages itself and gives the brain their text to answer from.</summary>
public static partial class WebResearch
{
    public sealed record Source(string Title, Uri Url, string Text);

    public static string System =>
        "You research on the web for a user of a PC assistant. Search, then open and read at least three good, " +
        "independent sources (official and expert sites first; check that facts agree and are current). Do not stop " +
        "at the first page of results or at one site. Answer in the user's language: first one line " +
        "that answers the question, then up to 7 short bullets with the key facts, numbers and practical points, then " +
        $"a line \"{Say("מקורות", "Sources")}:\" with the site names. Say plainly what you could not confirm. Under 180 words, no preamble.";

    internal static string ReaderSystem =>
        "You answer a research question from web pages that were read for you. Use only facts found in the pages " +
        $"(say \"{Say("לא מצאתי", "I found nothing about it")}\" for what they do not cover); prefer facts several pages agree on, and note disagreements. " +
        "Answer in the user's language: first one line that answers the question, then up to 7 short " +
        $"bullets with the key facts, numbers and practical points, then a line \"{Say("מקורות", "Sources")}:\" with the site names you used. " +
        "Under 180 words, no preamble.";

    /// <summary>Kitte says who it is; it does not pose as a browser.</summary>
    internal const string UserAgent = "Kitte/1 (Windows)";

    /// <summary>Searches, reads up to <paramref name="pages"/> results and asks the model to answer
    /// from them. null when nothing could be read or the model did not answer.</summary>
    public static async Task<string?> Run(string question, ProviderConfig config, IHTTPTransport? transport = null, int pages = 5, CancellationToken cancel = default)
    {
        var sources = await Read(question, pages, transport, cancel);
        if (sources.Count == 0) return null;
        var material = sources.Select((s, i) => $"[{(i + 1).Plain()}] {s.Title} — {s.Url.Host}\n{s.Text.First(5000)}").Joined("\n\n");
        var prompt = $"Question: {question}\n\nPages read ({sources.Count.Plain()}):\n\n{material}";
        return await TextModel.Complete(config, ReaderSystem, prompt, timeout: 150, cancel: cancel);
    }

    /// <summary>The readable text of the top results.</summary>
    public static async Task<IReadOnlyList<Source>> Read(string question, int pages = 5, IHTTPTransport? transport = null, CancellationToken cancel = default)
    {
        transport ??= new URLSessionTransport();
        var results = await Search(question, transport, cancel);
        // Read several pages at once; keep the search order. (Reading the text
        // out of a page takes a moment: not on the main thread.)
        var read = await Task.WhenAll(results.Take(pages + 3).Select(r => Task.Run(() => Fetch(r.Url, r.Title, transport, cancel), CancellationToken.None)));
        // One page per site, so the answer rests on independent sources.
        return read.OfType<Source>().DistinctBy(s => s.Url.Host, StringComparer.Ordinal).Take(pages).ToList();
    }

    // MARK: Search

    private static async Task<(byte[] Data, HttpResponseMessage Response)?> Get(Uri url, double timeout, bool reading, IHTTPTransport transport, CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(timeout));
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        if (reading) request.Headers.TryAddWithoutValidation("Accept-Language", "he,en;q=0.8");
        try { return await transport.Send(request, limit.Token); }
        catch (Exception) { return null; } // the other pages are enough
    }

    internal static async Task<IReadOnlyList<(string Title, Uri Url)>> Search(string query, IHTTPTransport transport, CancellationToken cancel = default)
    {
        var url = new Uri("https://html.duckduckgo.com/html/?q=" + Uri.EscapeDataString(query));
        if (await Get(url, 12, reading: false, transport, cancel) is not { } got || got.Response.StatusCode != HttpStatusCode.OK) return [];
        return ParseResults(Encoding.UTF8.GetString(got.Data));
    }

    [GeneratedRegex("""<a[^>]*class="result__a"[^>]*href="([^"]+)"[^>]*>(.*?)</a>""", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex ResultLink();

    /// <summary>Result links from DuckDuckGo's HTML page (ads and video sites left out).</summary>
    public static IReadOnlyList<(string Title, Uri Url)> ParseResults(string html)
    {
        var found = new List<(string, Uri)>();
        foreach (Match m in ResultLink().Matches(html))
        {
            var href = DecodeEntities(m.Groups[1].Value);
            if (href.Starts("//")) href = "https:" + href;
            if (!Uri.TryCreate(href, UriKind.Absolute, out var url)) continue;
            // Redirect links carry the target in "uddg".
            if (url.Host.Has("duckduckgo.com"))
            {
                var target = url.Query.TrimStart('?').Split('&').FirstOrDefault(q => q.Starts("uddg="));
                if (target is null || !Uri.TryCreate(Uri.UnescapeDataString(target[5..]), UriKind.Absolute, out url)) continue;
            }
            var host = url.Host.Lower();
            // (Also no address that is not of the web.)
            if (host.Length == 0 || url.Scheme is not ("http" or "https") || SkippedHosts.Any(s => host == s || host.Ends("." + s))) continue;
            found.Add((PlainText(m.Groups[2].Value), url));
        }
        return found;
    }

    internal static readonly string[] SkippedHosts = ["youtube.com", "youtu.be", "tiktok.com", "instagram.com", "facebook.com", "duckduckgo.com", "x.com", "twitter.com"];

    // MARK: Reading

    internal static async Task<Source?> Fetch(Uri url, string title, IHTTPTransport transport, CancellationToken cancel = default)
    {
        if (await Get(url, 10, reading: true, transport, cancel) is not { } got || !got.Response.IsSuccessStatusCode) return null;
        var kind = got.Response.Content?.Headers.TryGetValues("Content-Type", out var kinds) == true ? kinds.FirstOrDefault() : null;
        if (!(kind ?? "text/html").Has("html")) return null;
        var text = ReadableText(Encoding.UTF8.GetString(got.Data.AsSpan(0, Math.Min(got.Data.Length, 1_500_000))));
        return text.CharCount() < 400 ? null : new Source(title, url, text.First(8000));
    }

    private static readonly Regex[] NotTheText = [.. new[] { "script", "style", "noscript", "svg", "nav", "header", "footer", "aside", "form", "iframe", "template" }.Select(Whole)];
    private static readonly Regex[] TheText = [Whole("article"), Whole("main")];
    private static Regex Whole(string tag) => new($@"<{tag}\b.*?</{tag}>", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Singleline);
    [GeneratedRegex(@"</(p|div|li|h[1-6]|tr|br)>|<br\s*/?>", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex BlockEnd();
    [GeneratedRegex("<[^>]+>", RegexOptions.CultureInvariant)]
    private static partial Regex Tag();
    [GeneratedRegex(@"[ \t\u00A0]+", RegexOptions.CultureInvariant)]
    private static partial Regex Spaces();
    [GeneratedRegex(@"\s*\n\s*", RegexOptions.CultureInvariant)]
    private static partial Regex LineEnd();
    [GeneratedRegex("&#(x?)([0-9a-fA-F]+);", RegexOptions.CultureInvariant)]
    private static partial Regex NumberedSign();

    /// <summary>The page's main text: the article or main part when there is one,
    /// without scripts, menus, headers and footers.</summary>
    public static string ReadableText(string html)
    {
        var h = html;
        foreach (var part in NotTheText) h = part.Replace(h, " ");
        foreach (var part in TheText)
            if (part.Match(h) is { Success: true } m && m.Value.CharCount() > 2000) { h = m.Value; break; }
        // Block ends become line breaks, so sentences do not run together.
        h = BlockEnd().Replace(h, "\n");
        return PlainText(h).Parts("\n").Select(l => l.Trim())
            .Where(l => l.CharCount() >= 25) // menu items and buttons are short
            .Joined("\n");
    }

    internal static string PlainText(string html) =>
        LineEnd().Replace(Spaces().Replace(DecodeEntities(Tag().Replace(html, " ")), " "), "\n").Trim();

    internal static string DecodeEntities(string s)
    {
        // (& itself last, so that nothing is decoded twice.)
        foreach (var (sign, plain) in new[] { ("&quot;", "\""), ("&#39;", "'"), ("&#x27;", "'"), ("&apos;", "'"), ("&lt;", "<"), ("&gt;", ">"), ("&nbsp;", " "), ("&#x2F;", "/") })
            s = s.With(sign, plain);
        s = NumberedSign().Replace(s, m =>
        {
            try { return char.ConvertFromUtf32(Convert.ToInt32(m.Groups[2].Value, m.Groups[1].Length > 0 ? 16 : 10)); }
            catch (Exception e) when (e is FormatException or OverflowException or ArgumentException) { return ""; }
        });
        return s.With("&amp;", "&");
    }
}
