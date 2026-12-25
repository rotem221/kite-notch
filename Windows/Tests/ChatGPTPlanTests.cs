using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace Kitte.Tests;

/// <summary>Plays OpenAI's sign-in, with a key pair made for the test. Nothing leaves this
/// PC, and no real account is near it.</summary>
internal sealed class FakeOpenAI
{
    private static readonly RSA Secret = RSA.Create(2048);
    public const string Client = "oaiapp_made_up";
    public List<(string Path, Dictionary<string, string> Fields)> Calls { get; } = [];
    public string Scope = ChatGPTPlan.Scopes, Nonce = "", Subject = "person-1", Issuer = ChatGPTPlan.Issuer;
    public int Status = 200;
    public string? Error;
    public bool Offline;
    /// <summary>How long an answer takes, in seconds.</summary>
    public double Slow;
    private int count;

    public List<Dictionary<string, string>> Asked(string grant) => [.. Calls.Select(c => c.Fields).Where(f => f.GetValueOrDefault("grant_type") == grant)];

    public static JSONValue Keys
    {
        get
        {
            var p = Secret.ExportParameters(false);
            return JSONValue.Object(("keys", new List<JSONValue>
            {
                JSONValue.Object(("kid", "other"), ("kty", "RSA"), ("n", "AQAB"), ("e", "AQAB")),
                JSONValue.Object(("kid", "k1"), ("kty", "RSA"), ("alg", "RS256"), ("n", ChatGPTPlan.Base64Url(p.Modulus)), ("e", ChatGPTPlan.Base64Url(p.Exponent))),
            }));
        }
    }

    public string IdToken(double? exp = null, string alg = "RS256")
    {
        var head = JSONValue.Object(("alg", alg), ("kid", "k1"));
        var body = JSONValue.Object(("iss", Issuer), ("aud", new List<JSONValue> { Client }), ("sub", Subject), ("nonce", Nonce),
            ("exp", exp ?? (DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds + 3600), ("email", "someone+test@example.com"));
        var text = string.Join(".", new[] { head, body }.Select(p => ChatGPTPlan.Base64Url(Encoding.UTF8.GetBytes(p.EncodedString()))));
        return text + "." + ChatGPTPlan.Base64Url(Secret.SignData(Encoding.ASCII.GetBytes(text), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
    }

    public async Task<(int, JSONValue)> Send(HttpRequestMessage request)
    {
        if (Slow > 0) await Task.Delay(TimeSpan.FromSeconds(Slow));
        if (Offline) throw new HttpRequestException("offline");
        var url = request.RequestUri!;
        Expect(url.Scheme == "https" && url.Host is "auth.openai.com" or "api.openai.com");
        Expect(url.Query.Length == 0); // nothing secret in an address
        var said = request.Content is null ? "" : await request.Content.ReadAsStringAsync();
        Calls.Add((url.AbsolutePath, Loopback.Query($"GET /x?{said} HTTP/1.1", "/x") ?? []));
        var answer = JSONValue.Object();
        switch (url.AbsolutePath)
        {
            case "/.well-known/jwks.json": return (200, Keys);
            case "/v1/models": answer = JSONValue.Parse("""{"models":[{"slug":"big","display_name":"A","visibility":"list"},{"slug":"b","visibility":"hide"}]}"""); break;
            case "/api/accounts/oauth/token":
                if (Status == 200) count++;
                answer = Error is not null ? JSONValue.Object(("error", Error))
                    : JSONValue.Object(("access_token", "access-" + count.Plain()), ("refresh_token", "refresh-" + count.Plain()), ("id_token", IdToken()), ("expires_in", 3600), ("scope", Scope), ("token_type", "Bearer"));
                break;
        }
        return (Status, answer);
    }
}

public sealed class ChatGPTPlanTests
{
    private readonly FakeOpenAI web = new();
    private string? kept;
    private bool full;
    private DateTime? at;

    private ChatGPTPlan Plan() => new(web.Send, () => kept, text => { if (full) return false; kept = text; return true; }, () => at ?? DateTime.UtcNow);

    /// <summary>The way back from the browser, without the browser.</summary>
    private Dictionary<string, string> Back(ChatGPTPlan.Attempt a, params (string Key, string Value)[] more)
    {
        web.Nonce = a.Nonce;
        var all = new Dictionary<string, string>(StringComparer.Ordinal) { ["code"] = "one-time", ["state"] = a.State, ["client_id"] = FakeOpenAI.Client };
        foreach (var (key, value) in more) all[key] = value;
        return all;
    }

    private async Task<ChatGPTPlan> SignedIn()
    {
        var (p, a) = (Plan(), new ChatGPTPlan.Attempt { Redirect = "http://127.0.0.1:1/auth/callback" });
        await p.Finish(a, Back(a));
        return p;
    }

    private static async Task<ChatGPTPlan.Problem?> Trouble(Func<Task> body)
    {
        try { await body(); return null; }
        catch (ChatGPTPlan.SignInFailed e) { return e.Problem; }
    }

    private static Dictionary<string, string> Asked(string page) => Loopback.Query($"GET {page[ChatGPTPlan.Issuer.Length..]} HTTP/1.1", "/api/accounts/authorize")!;

    // MARK: Signing in

    [Test] public void TheFirstTimeItRegistersByName()
    {
        var a = new ChatGPTPlan.Attempt { State = "s", Nonce = "n", Verifier = "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk", Redirect = "http://127.0.0.1:1455/auth/callback" };
        var page = ChatGPTPlan.Page(a, new ChatGPTPlan.Record { Host = "urn:uuid:1" });
        Expect(page.Starts("https://auth.openai.com/api/accounts/authorize?"));
        var wanted = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["client_id"] = "dynamic_agent_client", ["agent_name_hint"] = "Kitte", ["ext_agent_host_id"] = "urn:uuid:1", ["response_type"] = "code", ["redirect_uri"] = "http://127.0.0.1:1455/auth/callback",
            ["scope"] = "openid profile email offline_access resource.invoke chatgpt.tokens.use.direct", ["resource"] = "https://api.openai.com/v1", ["state"] = "s", ["nonce"] = "n",
            // (The example of RFC 7636.)
            ["code_challenge_method"] = "S256", ["code_challenge"] = "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM",
        };
        Same(Asked(page).OrderBy(x => x.Key, StringComparer.Ordinal), wanted.OrderBy(x => x.Key, StringComparer.Ordinal));
    }

    [Test] public void LaterItReturnsAsTheSameOne()
    {
        var a = new ChatGPTPlan.Attempt { Redirect = "http://127.0.0.1:1/auth/callback", Client = "oaiapp_1" };
        var page = ChatGPTPlan.Page(a, new ChatGPTPlan.Record { Host = "h", Client = "oaiapp_1", Email = "a+b@example.com", IdToken = "id", AskAgain = true });
        Expect(page.Has("client_id=oaiapp_1") && page.Has("id_token_hint=id") && page.Has("login_hint=a%2Bb%40example.com") && page.Has("prompt=consent"));
        Expect(!page.Has("agent_name_hint") && !page.Has("dynamic_agent_client"));
    }

    [Test] public void EveryAttemptIsNew()
    {
        ChatGPTPlan.Attempt a = new(), b = new();
        Expect(new HashSet<string> { a.State, a.Nonce, a.Verifier, b.State, b.Nonce, b.Verifier }.Count == 6 && a.Verifier.Length == 43);
    }

    [Test] public async Task TheCodeBecomesASignInThatIsKept()
    {
        var p = Plan();
        Expect(!p.IsOn && !p.IsWanted);
        var a = new ChatGPTPlan.Attempt { Redirect = "http://127.0.0.1:1/auth/callback" };
        await p.Finish(a, Back(a, ("scope", "x")));
        Expect(p.IsOn && p.IsWanted && p.Email == "someone+test@example.com");
        var asked = web.Asked("authorization_code");
        Expect(asked.Count == 1 && asked[0]["client_id"] == FakeOpenAI.Client && asked[0]["code"] == "one-time" && asked[0]["code_verifier"] == a.Verifier
            && asked[0]["redirect_uri"] == a.Redirect && asked[0]["resource"] == "https://api.openai.com/v1" && asked[0].Count == 6);
        Same(await p.Token(), "access-1");
        // Kitte is opened again: it is still there, and the same PC.
        var again = Plan();
        Expect(again.IsOn && again.Now == p.Now with { Ends = again.Now.Ends } && Math.Abs((again.Now.Ends - p.Now.Ends).TotalSeconds) < 1);
        Expect(again.Now.Host.Starts("urn:uuid:") && Guid.TryParse(again.Now.Host[9..], out _));
    }

    [Test] public async Task WhatDoesNotFitIsNotTaken()
    {
        var (a, p) = (new ChatGPTPlan.Attempt { Redirect = "r" }, Plan());
        foreach (var forged in new[] { ("state", "another"), ("iss", "https://example.com"), ("client_id", "dynamic_agent_client") })
            Same(await Trouble(() => p.Finish(a, Back(a, forged))), ChatGPTPlan.Problem.NotTrusted, forged.Item1);
        Same(await Trouble(() => p.Finish(a, new Dictionary<string, string> { ["code"] = "c", ["state"] = a.State })), ChatGPTPlan.Problem.NotTrusted);
        Same(web.Calls.Count, 0); // the code was not used
        Same(await Trouble(() => p.Finish(a, Back(a, ("error", "access_denied")))), ChatGPTPlan.Problem.Declined);
        Expect(!p.IsOn && !p.IsWanted);
    }

    [Test] public void TheSignatureAndWhatItSaysAreChecked()
    {
        web.Nonce = "n";
        var now = DateTime.UtcNow;
        void Refused(string token, string client = FakeOpenAI.Client, string nonce = "n", JSONValue? keys = null, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0) =>
            Expect(Throws<ChatGPTPlan.SignInFailed>(() => ChatGPTPlan.Person(token, client, nonce, keys ?? FakeOpenAI.Keys, now)), "line " + line.Plain());
        var good = web.IdToken();
        Same(ChatGPTPlan.Person(good, FakeOpenAI.Client, "n", FakeOpenAI.Keys, now), ("person-1", "someone+test@example.com"));
        Refused(good, client: "oaiapp_other");
        Refused(good, nonce: "other");
        Refused(good, keys: JSONValue.Object(("keys", new List<JSONValue>())));
        Refused(web.IdToken(exp: (now - DateTime.UnixEpoch).TotalSeconds - 120));
        Refused(web.IdToken(alg: "none"));
        var parts = good.Split('.');
        web.Subject = "someone-else";
        Refused(parts[0] + "." + web.IdToken().Split('.')[1] + "." + parts[2]); // another person, the same signature
        Refused("a.b");
        Refused("ש.!.c");
        web.Issuer = "https://example.com";
        Refused(web.IdToken());
    }

    [Test] public async Task WithoutLeaveForThePlanItIsNotUsed()
    {
        web.Scope = "openid profile email";
        var (a, p) = (new ChatGPTPlan.Attempt { Redirect = "r" }, Plan());
        Same(await Trouble(() => p.Finish(a, Back(a))), ChatGPTPlan.Problem.NotAllowed);
        Expect(!p.IsOn && !p.IsWanted && p.Now.Client == FakeOpenAI.Client && p.Now.AskAgain);
    }

    [Test] public async Task AnotherAccountIsNotMixedIn()
    {
        var p = await SignedIn();
        await p.SignOut();
        web.Subject = "person-2";
        var (host, a) = (p.Now.Host, new ChatGPTPlan.Attempt { Redirect = "r", Client = p.Now.Client });
        Same(await Trouble(() => p.Finish(a, Back(a))), ChatGPTPlan.Problem.Again);
        Expect(!p.IsOn && p.Now.Client is null && p.Now.Subject is null && p.Now.Host == host);
    }

    // (On the Mac: aFullKeychainIsTold.)
    [Test] public async Task AFullKeychainIsTold()
    {
        full = true;
        var (a, p) = (new ChatGPTPlan.Attempt { Redirect = "r" }, Plan());
        Same(await Trouble(() => p.Finish(a, Back(a))), ChatGPTPlan.Problem.NotKept);
        Expect(!p.IsOn);
    }

    /// <summary>Windows' own: Credential Manager takes 2,560 bytes under one name.</summary>
    [Test] public void ALongSignInIsKeptInPieces()
    {
        var shelf = new Dictionary<string, string>(StringComparer.Ordinal);
        var room = int.MaxValue;
        bool Write(string? s, string name)
        {
            if (s is null) return shelf.Remove(name) || true;
            if (Encoding.UTF8.GetByteCount(s) > 2560 || room-- <= 0) return false;
            shelf[name] = s;
            return true;
        }
        string? Read(string name) => shelf.GetValueOrDefault(name);
        string first = new string('א', 3000) + "1", second = new string('b', 9000) + "2";
        Expect(LongSecret.Read(Read, "x") is null);
        Expect(LongSecret.Write(Write, Read, first, "x") && LongSecret.Read(Read, "x") == first);
        Expect(LongSecret.Write(Write, Read, second, "x") && LongSecret.Read(Read, "x") == second);
        Expect(LongSecret.Write(Write, Read, "short", "x") && LongSecret.Read(Read, "x") == "short");
        // Nothing of the long ones stays behind.
        Same(shelf.Count, 2);
        // Cut off in the middle: the one before is still whole.
        LongSecret.Write(Write, Read, first, "x");
        foreach (var some in new[] { 0, 1, 3 })
        {
            room = some;
            Expect(!LongSecret.Write(Write, Read, second, "x") && LongSecret.Read(Read, "x") == first, some.Plain());
        }
        shelf.Remove("x.b0");
        shelf.Remove("x.a0");
        Expect(LongSecret.Read(Read, "x") is null);
    }

    // MARK: The way back from the browser

    /// <summary>All of it, with the address on this PC: the "browser" is the test.</summary>
    [Test] public async Task TheBrowserComesBack()
    {
        var p = Plan();
        var answers = new List<int>();
        Task? browser = null;
        TcpClient? silent = null;
        var told = await p.SignIn(page =>
        {
            var q = Asked(page);
            web.Nonce = q["nonce"];
            var home = q["redirect_uri"];
            Expect(home.Starts("http://127.0.0.1:") && home.EndsWith("/auth/callback", StringComparison.Ordinal));
            // (A connection that says nothing holds nobody up.)
            silent = new TcpClient("127.0.0.1", new Uri(home).Port);
            browser = MainActor.Start(async () =>
            {
                using var client = new HttpClient();
                foreach (var address in new[] { home.Replace("/auth/callback", "/favicon.ico", StringComparison.Ordinal), home + "?code=c&state=forged&client_id=x", home + $"?code=c&scope=a+b&state={q["state"]}&client_id={FakeOpenAI.Client}" })
                    answers.Add((int)(await client.GetAsync(new Uri(address))).StatusCode);
            });
        }, patience: 10);
        Expect(told is null && p.IsOn, told);
        await browser!;
        silent?.Dispose();
        Same(answers, [404, 404, 200]);
    }

    [Test] public async Task NobodyComesBack()
    {
        Same(await Plan().SignIn(_ => { }, patience: 0.2), ChatGPTPlan.Words(ChatGPTPlan.Problem.TookTooLong));
        using var stop = new CancellationTokenSource();
        var waits = Plan().SignIn(_ => { }, patience: 30, stop.Token);
        await Task.Delay(100);
        await stop.CancelAsync();
        var began = DateTime.UtcNow;
        Same(await waits, "");
        Expect((DateTime.UtcNow - began).TotalSeconds < 2);
    }

    // MARK: The token

    [Test] public async Task ANewTokenComesBeforeTheOldOneEnds()
    {
        at = DateTime.UtcNow;
        var p = await SignedIn();
        Same(await p.Token(), "access-1");
        at += TimeSpan.FromSeconds(3001);
        // Several ask at once: one new token, and the old "refresh" is never used twice.
        web.Slow = 0.05;
        Same(await Task.WhenAll(p.Token(), p.Token(), p.Token()), ["access-2", "access-2", "access-2"]);
        var asked = web.Asked("refresh_token");
        Expect(asked.Count == 1 && asked[0]["refresh_token"] == "refresh-1" && asked[0]["client_id"] == FakeOpenAI.Client && asked[0]["resource"] == "https://api.openai.com/v1");
        Same(Plan().Now.Refresh, "refresh-2");
    }

    [Test] public async Task AMomentWithoutInternetLosesNothing()
    {
        at = DateTime.UtcNow;
        var p = await SignedIn();
        web.Offline = true;
        at += TimeSpan.FromSeconds(3100);
        Same(await p.Token(), "access-1"); // it still works for a while
        at += TimeSpan.FromSeconds(1000);
        Expect(await Thrown.By(() => p.Token()) is ProviderError && p.IsOn);
        web.Offline = false;
        web.Status = 503;
        Expect(await Thrown.By(() => p.Token()) is ProviderError);
        web.Status = 200;
        Expect(await p.Token() == "access-2" && p.IsOn);
    }

    /// <summary>Disconnected in ChatGPT: it says so, and does not go over to a paid key.</summary>
    [Test] public async Task AnEndedSignInIsTold()
    {
        foreach (var code in new[] { "invalid_grant", "refresh_token_expired", "refresh_token_reused" })
        {
            (at, kept, web.Status, web.Error) = (DateTime.UtcNow, null, 200, null);
            var p = await SignedIn();
            at += TimeSpan.FromSeconds(4000);
            (web.Status, web.Error) = (400, code);
            Same((await Thrown.By(() => p.Token()))?.Message, ChatGPTPlan.SignInAgain.Message);
            Expect(!p.IsOn && p.IsWanted && p.Now.Client == FakeOpenAI.Client);
            var server = new CodexServer(_ => { Fail("Codex was started"); return new FakeCodex(); }, () => "sk-test", () => p);
            Same(await server.Status(), BrainStatus.NoKey);
            Same((await Thrown.By(() => server.Request("model/list", JSONValue.Object())))?.Message, ChatGPTPlan.SignInAgain.Message);
        }
    }

    [Test] public async Task SigningOutEndsItOnBothSides()
    {
        var p = await SignedIn();
        Expect(await p.SignOut());
        Expect(!p.IsOn && !p.IsWanted && p.Email is null && p.Now.Client == FakeOpenAI.Client);
        Expect(web.Calls[^1].Path == "/api/accounts/oauth/revoke" && web.Calls[^1].Fields["token"] == "refresh-1" && web.Calls[^1].Fields["client_id"] == FakeOpenAI.Client);
        Expect(!kept!.Has("refresh-1") && !kept!.Has("access-1"));
    }

    [Test] public async Task SigningOutWhileANewTokenIsOnItsWay()
    {
        at = DateTime.UtcNow;
        var p = await SignedIn();
        at += TimeSpan.FromSeconds(4000);
        web.Slow = 0.2;
        var late = p.Token();
        await p.SignOut();
        await Thrown.By(() => late);
        Expect(!p.IsOn && p.Now.Access is null);
    }

    [Test] public async Task TheModelsOfThePlan() => Same((await (await SignedIn()).Models())!, [new CodexServer.Model("big", "A", false)]);

    // MARK: Codex on the plan

    private readonly List<(string? Token, FakeCodex Codex)> made = [];

    private CodexServer Server(ChatGPTPlan p, params JSONValue[][] turns) => new(token =>
    {
        var c = FakeCodex.With(turns);
        lock (made) made.Add((token, c));
        return c;
    }, () => "sk-test", () => p);

    private static ClaudeCodeSession Session(CodexServer s) => new(ProviderConfig.CodexDefault, [], new CodexRunner(ProviderConfig.CodexDefault, "S", server: s), brand: "Codex");
    private static readonly JSONValue[] Answer = FakeCodex.Whole("one");

    [Test] public async Task CodexGetsTheTokenAndNoKey()
    {
        var s = Server(await SignedIn(), Answer);
        Same(await s.Status(), BrainStatus.Ready);
        Same((await Session(s).Send(new TurnInput(userText: ["hi"]))).Text, ["one"]);
        Expect(made.Count == 1 && made[0].Token == "access-1");
        var codex = made[0].Codex;
        Same(codex.Asked("account/login/start").Count, 0);
        Same(codex.Asked("initialize")[0]["clientInfo"]?["name"]?.StringValue, "Kitte");
        // A model of the plan, not one that only Codex knows of.
        Same(codex.Asked("thread/start")[^1]["model"]?.StringValue, "big");
        Same((await s.Models()).Select(m => m.Id), ["big"]);
        var a = CodexServer.Arguments(plan: true);
        foreach (var wanted in new[] { "model_provider=\"openai_chatgpt_plan\"", "model_providers.openai_chatgpt_plan.env_key=\"ACCESS_TOKEN\"", "model_providers.openai_chatgpt_plan.requires_openai_auth=false",
            "model_providers.openai_chatgpt_plan.supports_websockets=false", "model_providers.openai_chatgpt_plan.base_url=\"https://api.openai.com/v1\"", "features.tool_search=false" }) Expect(a.Contains(wanted), wanted);
        Expect(!string.Concat(CodexServer.Arguments()).Has("chatgpt_plan"));
    }

    /// <summary>An hour passed: the next request begins with a new token, and the
    /// conversation goes on from where it was.</summary>
    [Test] public async Task AfterAnHourTheConversationGoesOn()
    {
        at = DateTime.UtcNow;
        var s = Server(await SignedIn(), Answer, Answer);
        var talk = Session(s);
        await talk.Send(new TurnInput(userText: ["open the made-up report"]));
        at += TimeSpan.FromSeconds(3300);
        Same((await talk.Send(new TurnInput(userText: ["go on"]))).Text, ["one"]);
        Same(made.Select(m => m.Token), ["access-1", "access-2"]);
        Expect(!made[0].Codex.IsRunning && string.Concat(made[1].Codex.Asked("turn/start").Select(t => t.EncodedString())).Has("open the made-up report"));
    }

    [Test] public async Task ARefusedTokenIsReplacedOnce()
    {
        JSONValue[] refused = [FakeCodex.Event("error", """{"willRetry":true,"error":{"message":"unauthorized","codexErrorInfo":{"responseStreamDisconnected":{"httpStatusCode":401}}}}""")];
        var p = await SignedIn();
        var s = new CodexServer(token =>
        {
            lock (made)
            {
                var c = FakeCodex.With(made.Count == 0 ? refused : Answer);
                made.Add((token, c));
                return c;
            }
        }, () => null, () => p);
        Same((await Session(s).Send(new TurnInput(userText: ["hi"]))).Text, ["one"]);
        Same(made.Select(m => m.Token), ["access-1", "access-2"]);
        // Refused again and again: told, and not asked forever.
        made.Clear();
        Same((await Thrown.By(() => Session(Server(p, refused, refused)).Send(new TurnInput(userText: ["hi"]))))?.Message, ChatGPTPlan.NotAccepted.Message);
        Same(made.Count, 2);
    }

    [Test] public void TheLimitIsToldAsItIs()
    {
        // As the real Codex 0.172 passes them on.
        static JSONValue Told(int? status, string details = "") => JSONValue.Object(("message", "Reconnecting... 1/5"),
            ("codexErrorInfo", JSONValue.Object(("responseStreamDisconnected", JSONValue.Object(("httpStatusCode", status is { } n ? n : JSONValue.Null.It))))), ("additionalDetails", details));
        foreach (var (error, words) in new[] { (Told(429), ChatGPTPlan.LimitReached), (Told(403), ChatGPTPlan.NotEligible), (Told(503), ChatGPTPlan.Busy), (Told(401), ChatGPTPlan.NotAccepted),
            (Told(null, "stream disconnected before completion: Usage limit reached."), ChatGPTPlan.LimitReached) })
            Same(CodexRunner.Explained(error, onPlan: true).Message, words.Message);
        Expect(CodexRunner.PlanProblem(Told(null, "error sending request")) is null && CodexRunner.PlanProblem(Told(500)) is null);
        var over = JSONValue.Object(("message", ""), ("codexErrorInfo", "usageLimitExceeded"));
        Same(CodexRunner.Explained(over, onPlan: true).Message, ChatGPTPlan.LimitReached.Message);
        Same(CodexRunner.Explained(over).Message, BrainKey.Empty(ProviderKind.Codex).Message);
        Expect(ChatGPTPlan.IsLimit(ChatGPTPlan.LimitReached.Message) && !ChatGPTPlan.IsLimit(ChatGPTPlan.Busy.Message));
    }
}
