using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Kitte.Core;

/// <summary>The person's own ChatGPT plan, for Codex, through OpenAI's "Sign in with
/// ChatGPT" for open-source apps that run on the person's own computer:
/// https://developers.openai.com/siwc/token-sharing-open-source
///
/// They approve it in their browser, on OpenAI's page. What comes back is kept in
/// Windows Credential Manager and handed only to the Codex that Kitte starts; it is
/// never written to a file, a log or a prompt. Their password is never seen, and the
/// sign-in of a Codex of their own is neither read nor changed. Main actor.</summary>
public sealed class ChatGPTPlan
{
    private static ChatGPTPlan? shared;
    /// <summary>(Made when it is first asked for: <c>BrainKey.Use</c> says where secrets are.)</summary>
    public static ChatGPTPlan Shared => shared ??=
        #if KITTE_TEST_HOOKS
        // For drawing the screens, with nobody's account.
        Environment.GetEnvironmentVariable("KITTE_PLAN_SHOWN") is { Length: > 0 } shown ? Drawn(shown == "on") :
        #endif
        new(QuietWeb.Send, () => LongSecret.Read(BrainKey.Kept, Name), text => LongSecret.Write(BrainKey.Keep, BrainKey.Kept, text, Name));

    /// <summary>What OpenAI gave for one account. The registration (client, person) stays
    /// after signing out, for the next time; the tokens do not.</summary>
    internal sealed record Record
    {
        /// <summary>This PC, as OpenAI sees it: a random name that says nothing about anyone.</summary>
        public string Host { get; init; } = "urn:uuid:" + Guid.NewGuid().ToString("D");
        public string? Client { get; init; }
        public string? Subject { get; init; }
        public string? Email { get; init; }
        public string? IdToken { get; init; }
        public string? Access { get; init; }
        public string? Refresh { get; init; }
        public DateTime Ends { get; init; } = DateTime.UnixEpoch;
        /// <summary>They signed in without allowing their plan: ask for it again.</summary>
        public bool AskAgain { get; init; }
        /// <summary>The plan is what Codex works on. It stays so when the sign-in ends by
        /// itself: Kitte never goes over to a paid key without being told.</summary>
        public bool Wanted { get; init; }

        public string Text()
        {
            var o = new Dictionary<string, JSONValue>(StringComparer.Ordinal)
            {
                ["host"] = Host, ["client"] = Client, ["subject"] = Subject, ["email"] = Email, ["idToken"] = IdToken, ["access"] = Access, ["refresh"] = Refresh,
                ["ends"] = (Ends - DateTime.UnixEpoch).TotalSeconds, ["askAgain"] = AskAgain, ["wanted"] = Wanted,
            };
            return ((JSONValue)o).EncodedString();
        }

        public static Record? From(string? text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            JSONValue o;
            try { o = JSONValue.Parse(text); }
            catch (JsonException) { return null; }
            if (o["host"]?.StringValue is not { } host) return null;
            return new Record
            {
                Host = host, Client = o["client"]?.StringValue, Subject = o["subject"]?.StringValue, Email = o["email"]?.StringValue, IdToken = o["idToken"]?.StringValue,
                Access = o["access"]?.StringValue, Refresh = o["refresh"]?.StringValue, Ends = DateTime.UnixEpoch.AddSeconds(o["ends"]?.DoubleValue ?? 0),
                AskAgain = o["askAgain"]?.BoolValue == true, Wanted = o["wanted"]?.BoolValue == true,
            };
        }
    }

    internal const string Name = "chatgpt-plan";
    /// <summary>The name the person sees at OpenAI. Codex must say the same one.</summary>
    internal const string AppName = "Kitte";
    internal const string Issuer = "https://auth.openai.com";
    internal const string Api = "https://api.openai.com/v1";
    internal const string Permission = "chatgpt.tokens.use.direct";
    internal const string Scopes = "openid profile email offline_access resource.invoke " + Permission;
    internal const string CallbackPath = "/auth/callback";
    /// <summary>Where the person sees and limits what Kitte uses.</summary>
    public const string UsagePage = "https://chatgpt.com/settings/usage";

    internal delegate Task<(int Status, JSONValue Said)> Web(HttpRequestMessage request);

    internal Record Now { get; private set; }
    private readonly Web web;
    private readonly Func<string, bool> save;
    private readonly Func<DateTime> clock;
    private Task<string>? renewing;

    internal ChatGPTPlan(Web web, Func<string?> load, Func<string, bool> save, Func<DateTime>? clock = null)
    {
        this.web = web;
        this.save = save;
        this.clock = clock ?? (() => DateTime.UtcNow);
        Now = Record.From(load()) ?? new Record();
    }

    /// <summary>For drawing the screens: signed in, or ended, with nobody's account.</summary>
    internal static ChatGPTPlan Drawn(bool on) =>
        new(_ => throw new HttpRequestException(), () => null, _ => true) { Now = new Record { Wanted = true, Refresh = on ? "none" : null, Email = "you@example.com" } };

    /// <summary>Codex works on the plan, and not on a key.</summary>
    public bool IsWanted => Now.Wanted;
    /// <summary>Signed in, with leave to use the plan.</summary>
    public bool IsOn => Now.Refresh is not null;
    /// <summary>Whose plan it is, as OpenAI told.</summary>
    public string? Email => IsOn ? Now.Email : null;

    private bool Keep(Record now)
    {
        Now = now;
        return save(now.Text());
    }

    // MARK: Signing in

    internal enum Problem { Declined, NotAllowed, NoConnection, NotTrusted, Again, TookTooLong, NotKept }

    internal sealed class SignInFailed(Problem problem) : Exception(problem.ToString()) { public Problem Problem { get; } = problem; }

    internal static string Words(Problem problem) => problem switch
    {
        Problem.Declined => Say("ההתחברות בוטלה. אפשר לנסות שוב, או להשתמש במפתח API.", "The sign-in was cancelled. You can try again, or use an API key."),
        Problem.NotAllowed => Say("לא ניתן אישור להשתמש במנוי ChatGPT. אפשר לנסות שוב, או להשתמש במפתח API.", "Kitte was not allowed to use your ChatGPT plan. You can try again, or use an API key."),
        Problem.NoConnection => Say("אין חיבור ל-OpenAI. כדאי לבדוק את האינטרנט ולנסות שוב.", "No connection to OpenAI. Check the internet and try again."),
        Problem.TookTooLong => Say("לא הגיעה תשובה מהדפדפן. אפשר לנסות שוב.", "No answer came from the browser. You can try again."),
        Problem.NotKept => Say("מנהל האישורים של Windows לא שמר את ההתחברות. אפשר לנסות שוב.", "Windows Credential Manager did not keep the sign-in. You can try again."),
        _ => Say("ההתחברות לא הושלמה. אפשר לנסות שוב.", "The sign-in did not finish. You can try again."),
    };

    /// <summary>One attempt: what must come back the same.</summary>
    internal sealed record Attempt
    {
        public string State { get; init; } = Random();
        public string Nonce { get; init; } = Random();
        public string Verifier { get; init; } = Random();
        public string Redirect { get; init; } = "";
        /// <summary>null: this account is registered now, for the first time.</summary>
        public string? Client { get; init; }
    }

    /// <summary>Opens OpenAI's page and waits for the person to come back from it.
    /// null when all is well, else what to tell them ("" when it was called off).</summary>
    public async Task<string?> SignIn(Action<string> open, double patience = 600, CancellationToken cancel = default)
    {
        try
        {
            using var door = new Loopback(CallbackPath);
            var attempt = new Attempt { Redirect = $"http://127.0.0.1:{door.Port.Plain()}{CallbackPath}", Client = Now.Client };
            open(Page(attempt, Now));
            var back = await door.Answer(q => q.GetValueOrDefault("state") == attempt.State, patience, cancel);
            await Finish(attempt, back ?? throw new SignInFailed(Problem.TookTooLong));
            return null;
        }
        catch (SignInFailed e) { return Words(e.Problem); }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { return ""; }
        catch (Exception e) when (e is HttpRequestException or SocketException or IOException or OperationCanceledException) { return Words(Problem.NoConnection); }
    }

    internal static string Page(Attempt a, Record record)
    {
        List<(string, string)> q =
        [
            ("client_id", a.Client ?? "dynamic_agent_client"), ("ext_agent_host_id", record.Host), ("response_type", "code"), ("redirect_uri", a.Redirect), ("scope", Scopes),
            ("resource", Api), ("state", a.State), ("nonce", a.Nonce), ("code_challenge_method", "S256"), ("code_challenge", Challenge(a.Verifier)),
        ];
        if (a.Client is null) q.Add(("agent_name_hint", AppName));
        else
        {
            if (record.IdToken is { } id) q.Add(("id_token_hint", id));
            if (record.Email is { } email) q.Add(("login_hint", email));
            if (record.AskAgain) q.Add(("prompt", "consent"));
        }
        return Issuer + "/api/accounts/authorize?" + Form(q);
    }

    /// <summary>The browser is back: the code becomes tokens, and they are checked before
    /// anything of theirs is kept.</summary>
    internal async Task Finish(Attempt attempt, IReadOnlyDictionary<string, string> back)
    {
        if (back.GetValueOrDefault("state") != attempt.State) throw new SignInFailed(Problem.NotTrusted);
        if (back.TryGetValue("iss", out var from) && from != Issuer) throw new SignInFailed(Problem.NotTrusted);
        if (back.TryGetValue("error", out var error))
        {
            if (error == "access_denied") throw new SignInFailed(Problem.Declined);
            ForgetRegistration();
            throw new SignInFailed(Problem.Again);
        }
        // A returning account keeps the client it has; a new one is given one.
        var given = back.GetValueOrDefault("client_id");
        if (!back.TryGetValue("code", out var code) || (attempt.Client ?? given) is not { } client || client == "dynamic_agent_client" || given is not null && given != client)
            throw new SignInFailed(Problem.NotTrusted);
        var (status, said) = await Post("/api/accounts/oauth/token",
            [("grant_type", "authorization_code"), ("client_id", client), ("code", code), ("code_verifier", attempt.Verifier), ("redirect_uri", attempt.Redirect), ("resource", Api)]);
        if (status != 200 || said["id_token"]?.StringValue is not { } id)
        {
            if (status >= 500) throw new SignInFailed(Problem.NoConnection);
            // (The registration is good even when its first code came too late.)
            if (Code(said) == "invalid_client") ForgetRegistration(); else if (Now.Client is null) Keep(Now with { Client = client });
            throw new SignInFailed(Problem.Again);
        }
        var (keysStatus, keys) = await web(new HttpRequestMessage(HttpMethod.Get, Issuer + "/.well-known/jwks.json"));
        if (keysStatus != 200) throw new SignInFailed(Problem.NoConnection);
        var (subject, email) = Person(id, client, attempt.Nonce, keys, clock());
        if (attempt.Client is not null && Now.Subject is { } known && known != subject)
        {
            // Another account came back: next time it is registered as itself.
            ForgetRegistration();
            throw new SignInFailed(Problem.Again);
        }
        var now = Now with { Client = client, Subject = subject, Email = email, IdToken = id };
        if (!Allowed(said) || said["access_token"]?.StringValue is not { } access || said["refresh_token"]?.StringValue is not { } refresh)
        {
            Keep(now with { Access = null, Refresh = null, AskAgain = true, Wanted = false });
            throw new SignInFailed(Problem.NotAllowed);
        }
        renewing = null;
        if (Keep(now with { Access = access, Refresh = refresh, AskAgain = false, Wanted = true, Ends = Until(said) })) return;
        ClearTokens(wanted: false);
        throw new SignInFailed(Problem.NotKept);
    }

    private static bool Allowed(JSONValue said) => (said["scope"]?.StringValue ?? "").Split(' ').Contains(Permission);
    private DateTime Until(JSONValue said) => clock().AddSeconds(said["expires_in"]?.IntValue ?? 3600);
    private void ForgetRegistration() => Keep(new Record { Host = Now.Host });
    private void ClearTokens(bool? wanted = null) => Keep(Now with { Access = null, Refresh = null, IdToken = null, Ends = DateTime.UnixEpoch, Wanted = wanted ?? Now.Wanted });

    /// <summary>Ends it here at once. false: OpenAI did not confirm that it ended there
    /// too, and the person can end it in ChatGPT's settings.</summary>
    public async Task<bool> SignOut()
    {
        string? refresh = Now.Refresh, client = Now.Client;
        renewing = null;
        ClearTokens(wanted: false);
        if (refresh is null || client is null) return true;
        foreach (var wait in new[] { 0, 1, 3 })
        {
            if (wait > 0) await Task.Delay(TimeSpan.FromSeconds(wait));
            try
            {
                var (status, _) = await Post("/api/accounts/oauth/revoke", [("token", refresh), ("token_type_hint", "refresh_token"), ("client_id", client)]);
                if (status < 500) return status == 200;
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException) { }
        }
        return false;
    }

    // MARK: Using it

    internal static ProviderError SignInAgain => new ProviderError.Plain(Say("ההתחברות ל-ChatGPT הסתיימה. מתחברים שוב בהגדרות › מתקדם › מוח.", "The ChatGPT sign-in has ended. Sign in again in Settings › Advanced › Brain."));
    internal static ProviderError NotAccepted => new ProviderError.Plain(Say("OpenAI לא קיבלה את ההתחברות ל-ChatGPT. מתנתקים ומתחברים שוב בהגדרות › מתקדם › מוח.", "OpenAI did not accept the ChatGPT sign-in. Sign out and in again in Settings › Advanced › Brain."));
    internal static ProviderError LimitReached => new ProviderError.Plain(Say("הגעת למגבלת השימוש במנוי ChatGPT, או למגבלה שנקבעה בו ל-Kitte. רואים ומשנים אותה ב-chatgpt.com/settings/usage.", "You reached the limit of your ChatGPT plan, or the one set there for Kitte. See and change it at chatgpt.com/settings/usage."));
    /// <summary>These words are about the limit, so the page that shows it is offered.</summary>
    public static bool IsLimit(string text) => text.Has("chatgpt.com/settings/usage");
    internal static ProviderError NotEligible => new ProviderError.Plain(Say("אי אפשר להשתמש ב-Kitte במנוי ChatGPT של החשבון הזה. אפשר להשתמש במפתח API, בהגדרות › מתקדם › מוח.", "Kitte cannot use the ChatGPT plan of this account. You can use an API key, in Settings › Advanced › Brain."));
    internal static ProviderError Busy => new ProviderError.Plain(Say("ChatGPT לא זמין כרגע. אפשר לנסות שוב עוד רגע.", "ChatGPT is not available right now. Try again in a moment."));

    /// <summary>How long the token still lasts, in seconds.</summary>
    internal double Left => Math.Max(0, (Now.Ends - clock()).TotalSeconds);
    internal bool EndsWithin(double margin) => Left < margin;
    /// <summary>OpenAI refused this token before its time.</summary>
    internal void Expire(string token) { if (Now.Access == token) Now = Now with { Ends = DateTime.UnixEpoch }; }

    /// <summary>The token to work with: the one there is, or a new one when it ends
    /// soon. Whoever asks meanwhile gets the same new one.</summary>
    internal async Task<string> Token(double margin = 600)
    {
        if (!IsOn || Now.Access is not { } access) throw SignInAgain;
        var left = Left;
        if (left >= margin) return access;
        var task = renewing ??= Renew();
        try { return await task; }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or SignInFailed)
        {
            // No connection for a moment: what there is still works.
            if (left > 30 && IsOn) return access;
            throw new ProviderError.Plain(Words(Problem.NoConnection));
        }
        finally { if (renewing == task) renewing = null; }
    }

    private static readonly string[] Ended = ["invalid_grant", "invalid_refresh_token", "token_expired", "refresh_token_expired", "refresh_token_invalidated", "refresh_token_reused", "invalid_client"];

    private async Task<string> Renew()
    {
        if (Now.Refresh is not { } old || Now.Client is not { } client) throw SignInAgain;
        var (status, said) = await Post("/api/accounts/oauth/token", [("grant_type", "refresh_token"), ("client_id", client), ("refresh_token", old), ("resource", Api)]);
        // (Signed out, or in again, while this was on its way.)
        if (Now.Refresh != old) throw SignInAgain;
        if (status != 200 || said["access_token"]?.StringValue is not { } access)
        {
            if (status >= 500 || !Ended.Contains(Code(said))) throw new SignInFailed(Problem.NoConnection);
            ClearTokens();
            throw SignInAgain;
        }
        if (said["scope"]?.StringValue is not null && !Allowed(said)) { ClearTokens(); throw SignInAgain; }
        Keep(Now with { Access = access, Refresh = said["refresh_token"]?.StringValue ?? old, IdToken = said["id_token"]?.StringValue ?? Now.IdToken, Ends = Until(said) });
        return access;
    }

    /// <summary>The models of this account, for the list in Settings.</summary>
    internal async Task<IReadOnlyList<CodexServer.Model>?> Models()
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Get, (BrainKey.StandIn is { } standIn ? standIn + "/v1" : Api) + "/models");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await Token());
            var (status, list) = await web(request);
            return status == 200 ? Models(list) : null;
        }
        catch (Exception e) when (e is ProviderError or HttpRequestException or OperationCanceledException or IOException) { return null; }
    }

    internal static List<CodexServer.Model> Models(JSONValue list) =>
    [
        .. from m in list["models"]?.ArrayValue ?? []
           where m["slug"]?.StringValue is not null && (m["visibility"]?.StringValue ?? "list") == "list" && m["input_modalities"]?.ArrayValue?.Any(t => t.StringValue == "image") != false
           select new CodexServer.Model(m["slug"]!.StringValue!, m["display_name"]?.StringValue ?? m["slug"]!.StringValue!, false),
    ];

    // MARK: Small parts

    private Task<(int Status, JSONValue Said)> Post(string path, List<(string, string)> fields) =>
        web(new HttpRequestMessage(HttpMethod.Post, Issuer + path) { Content = new StringContent(Form(fields), Encoding.ASCII, "application/x-www-form-urlencoded") });

    /// <summary>"error" is a word, or an object with a code.</summary>
    private static string? Code(JSONValue said) => said["error"]?.StringValue ?? said["error"]?["code"]?.StringValue ?? said["code"]?.StringValue;

    /// <summary>(Only what is plain in every reading of an address: a "+" in an email is not.)</summary>
    private static string Form(List<(string Key, string Value)> fields) => string.Join("&", fields.Select(f => f.Key + "=" + Uri.EscapeDataString(f.Value)));

    internal static string Base64Url(ReadOnlySpan<byte> bytes) => System.Buffers.Text.Base64Url.EncodeToString(bytes);
    internal static string Random() => Base64Url(RandomNumberGenerator.GetBytes(32));
    internal static string Challenge(string verifier) => Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    /// <summary>Who signed in, by an ID token that OpenAI signed for this attempt.</summary>
    internal static (string Subject, string? Email) Person(string token, string client, string nonce, JSONValue keys, DateTime now)
    {
        try
        {
            var parts = token.Split('.');
            if (parts.Length != 3) throw new SignInFailed(Problem.NotTrusted);
            static byte[] Bytes(string s) => System.Buffers.Text.Base64Url.DecodeFromChars(s);
            JSONValue head = JSONValue.Decode(Bytes(parts[0])), body = JSONValue.Decode(Bytes(parts[1]));
            var key = keys["keys"]?.ArrayValue?.FirstOrDefault(k => k["kid"]?.StringValue is { } kid && kid == head["kid"]?.StringValue && k["kty"]?.StringValue == "RSA");
            if (head["alg"]?.StringValue != "RS256" || key?["n"]?.StringValue is not { } n || key["e"]?.StringValue is not { } e) throw new SignInFailed(Problem.NotTrusted);
            using var rsa = RSA.Create(new RSAParameters { Modulus = Bytes(n), Exponent = Bytes(e) });
            var signed = rsa.VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), Bytes(parts[2]), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var audience = body["aud"]?.ArrayValue?.Any(a => a.StringValue == client) ?? body["aud"]?.StringValue == client;
            if (!signed || !audience || body["iss"]?.StringValue != Issuer || body["nonce"]?.StringValue != nonce || body["exp"]?.DoubleValue is not { } ends
                || (now - DateTime.UnixEpoch).TotalSeconds >= ends + 60 || body["sub"]?.StringValue is not { Length: > 0 } subject) throw new SignInFailed(Problem.NotTrusted);
            return (subject, body["email"]?.StringValue);
        }
        catch (Exception e) when (e is FormatException or JsonException or CryptographicException) { throw new SignInFailed(Problem.NotTrusted); }
    }
}

/// <summary>Nothing of it is kept: no cache, no cookies; and a secret goes to its own
/// address only, never on to another.</summary>
internal static class QuietWeb
{
    public static async Task<(int Status, JSONValue Said)> Send(HttpRequestMessage request)
    {
        using var client = new HttpClient(new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 4 << 20 };
        using (request)
        using (var response = await client.SendAsync(request))
        {
            JSONValue said;
            try { said = JSONValue.Decode(await response.Content.ReadAsByteArrayAsync()); }
            catch (JsonException) { said = JSONValue.Null.It; }
            return ((int)response.StatusCode, said);
        }
    }
}

/// <summary>Windows Credential Manager takes 2,560 bytes under one name, and a sign-in is
/// longer. It is kept in pieces, and the short text under the name itself says which
/// ones: it is written last, so a write that was cut off leaves the one before whole.</summary>
internal static class LongSecret
{
    internal const int Piece = 2000;

    public static string? Read(Func<string, string?> read, string name)
    {
        if (read(name)?.Split(':') is not [var side, var count] || !int.TryParse(count, out var n)) return null;
        var pieces = Enumerable.Range(0, n).Select(i => read($"{name}.{side}{i.Plain()}")).ToList();
        if (pieces.Contains(null)) return null;
        try { return Encoding.UTF8.GetString(Convert.FromBase64String(string.Concat(pieces))); }
        catch (FormatException) { return null; }
    }

    public static bool Write(Func<string?, string, bool> write, Func<string, string?> read, string text, string name)
    {
        var old = read(name)?.Split(':');
        var side = old?[0] == "a" ? "b" : "a";
        var pieces = Convert.ToBase64String(Encoding.UTF8.GetBytes(text)).Chunk(Piece).Select(c => new string(c)).ToList();
        for (var i = 0; i < pieces.Count; i++) if (!write(pieces[i], $"{name}.{side}{i.Plain()}")) return false;
        if (!write($"{side}:{pieces.Count.Plain()}", name)) return false;
        if (old is [var before, var count] && int.TryParse(count, out var n)) for (var i = 0; i < n; i++) write(null, $"{name}.{before}{i.Plain()}");
        return true;
    }
}

/// <summary>The browser comes back to an address on this PC, which only this PC can reach.
/// It is open while somebody is signing in, and hears one answer.</summary>
internal sealed class Loopback : IDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly string path;
    public int Port { get; }

    public Loopback(string path)
    {
        this.path = path;
        listener.Start();
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    public void Dispose() => listener.Stop();

    /// <summary>What the browser brought, once it is what was waited for; null when it took too long.</summary>
    public async Task<IReadOnlyDictionary<string, string>?> Answer(Func<IReadOnlyDictionary<string, string>, bool> wanted, double patience, CancellationToken cancel)
    {
        using var end = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        end.CancelAfter(TimeSpan.FromSeconds(patience));
        var found = new TaskCompletionSource<IReadOnlyDictionary<string, string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = Listen();
        try { return await found.Task.WaitAsync(end.Token); }
        catch (OperationCanceledException) { cancel.ThrowIfCancellationRequested(); return null; }

        // (A browser opens more than one connection, and one of them may say nothing.)
        async Task Listen()
        {
            try { while (true) _ = Hear(await listener.AcceptTcpClientAsync(end.Token)); }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or SocketException or InvalidOperationException) { }
        }

        async Task Hear(TcpClient client)
        {
            using (client)
                try
                {
                    var stream = client.GetStream();
                    var bytes = new byte[65_536];
                    var got = 0;
                    while (got < bytes.Length && bytes.AsSpan(0, got).IndexOf("\r\n"u8) < 0)
                    {
                        var more = await stream.ReadAsync(bytes.AsMemory(got), end.Token);
                        if (more == 0) return;
                        got += more;
                    }
                    var line = bytes.AsSpan(0, got).IndexOf("\r\n"u8);
                    var query = line < 0 ? null : Query(Encoding.ASCII.GetString(bytes, 0, line), path);
                    var good = query is not null && wanted(query);
                    await stream.WriteAsync(Page(good));
                    client.Client.Shutdown(SocketShutdown.Send);
                    if (good) found.TrySetResult(query!);
                }
                catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
        }
    }

    /// <summary>"GET /auth/callback?code=…&amp;state=… HTTP/1.1"</summary>
    internal static Dictionary<string, string>? Query(string line, string path)
    {
        if (line.Split(' ') is not ["GET", var address, _]) return null;
        var at = address.IndexOf('?', StringComparison.Ordinal);
        if ((at < 0 ? address : address[..at]) != path) return null;
        var all = new Dictionary<string, string>(StringComparer.Ordinal);
        // (A form's space is a "+".)
        static string Plain(string s) => Uri.UnescapeDataString(s.Replace('+', ' '));
        foreach (var pair in at < 0 ? [] : address[(at + 1)..].Split('&'))
            if (pair.Split('=', 2) is [var key, var value]) all.TryAdd(Plain(key), Plain(value));
        return all;
    }

    private static byte[] Page(bool good)
    {
        var hebrew = Languages.Current == AppLanguage.Hebrew;
        var words = good ? Say("אפשר לחזור ל-Kitte", "You can go back to Kitte") : Say("הדף הזה לא בשימוש", "This page is not in use");
        var html = Encoding.UTF8.GetBytes($"<!doctype html><html lang=\"{(hebrew ? "he" : "en")}\" dir=\"{(hebrew ? "rtl" : "ltr")}\"><meta charset=\"utf-8\"><title>Kitte</title><body style=\"font:600 28px system-ui;display:grid;place-items:center;height:90vh;margin:0;color:#101c35;background:#f3f6fb\">{words}</body></html>");
        var head = Encoding.ASCII.GetBytes($"HTTP/1.1 {(good ? "200 OK" : "404 Not Found")}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {html.Length.Plain()}\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n");
        return [.. head, .. html];
    }
}
