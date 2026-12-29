using System.Reflection;
using System.Text.Json;
using System.Threading.Channels;

namespace Kitte.Core;

/// <summary>Lines to and from one running <c>codex app-server</c>. Injected so tests run
/// without Codex.</summary>
public interface ICodexWire
{
    bool IsRunning { get; }
    /// <summary>What Codex writes, one JSON message a line; ends when it exits.</summary>
    ChannelReader<string> Lines { get; }
    void Write(string line);
    void Stop();
}

/// <summary>Codex, installed on this PC, working on the person's own ChatGPT plan
/// (<see cref="ChatGPTPlan"/>) or API key from OpenAI (<see cref="BrainKey"/>), in a folder
/// of its own: their own Codex and its sign-in stay as they are. One process serves every conversation (Codex
/// calls them threads).
///
/// Codex gets none of its own tools here: no commands, files, web, plugins or
/// connected servers, a read-only sandbox, and every request to be allowed
/// something is refused. It only talks; Kitte acts, behind its own approvals.
/// Threads are not saved to disk, so no screenshot stays behind. Main actor.</summary>
public sealed class CodexServer
{
    public static readonly CodexServer Shared = new(token => new CodexProcess(token: token), () => BrainKey.Read(ProviderKind.Codex), () => ChatGPTPlan.Shared);

    /// <summary>Stands for the quicker of the account's models, wherever a model name goes.</summary>
    public const string QuickModel = "quick";

    public sealed record Model(string Id, string Name, bool IsDefault);

    /// <summary>The abilities of its own that Codex starts without. (A name that a
    /// version does not know is ignored.)</summary>
    internal static readonly string[] TurnedOff =
    [
        "shell_tool", "unified_exec", "code_mode_host", "view_image", "image_generation", "apps", "plugins", "remote_plugin",
        "hooks", "goals", "memories", "sleep_tool", "multi_agent", "multi_agent_v2", "tool_suggest", "skill_search",
        "browser_use", "browser_use_external", "in_app_browser", "computer_use", "workspace_dependencies", "shell_snapshot", "tool_search",
    ];
    /// <summary>(Its web search runs in the "code mode" host, so research gets that one.)</summary>
    internal static List<string> Arguments(bool web = false, bool plan = false) =>
        // The key stays in memory: Codex writes it to no file.
        ["app-server", "-c", "cli_auth_credentials_store=\"ephemeral\"", .. TurnedOff.Where(f => !(web && f == "code_mode_host")).SelectMany(f => new[] { "-c", $"features.{f}=false" }),
            .. plan ? PlanProvider(BrainKey.StandIn is { } standIn ? standIn + "/v1" : ChatGPTPlan.Api, web) : []];

    /// <summary>As OpenAI asks for: the token comes in the environment of this process only.
    /// (Of a provider it does not know, Codex has to be told that it can search.)</summary>
    private static List<string> PlanProvider(string address, bool web)
    {
        const string name = "openai_chatgpt_plan";
        (string, string)[] says =
        [
            ("name", "\"ChatGPT plan\""), ("base_url", $"\"{address}\""), ("env_key", "\"ACCESS_TOKEN\""), ("wire_api", "\"responses\""), ("requires_openai_auth", "false"),
            ("supports_websockets", "false"), ("supports_standalone_web_search", web ? "true" : "false"), ("request_max_retries", "2"),
        ];
        return ["-c", $"model_provider=\"{name}\"", .. says.SelectMany(s => new[] { "-c", $"model_providers.{name}.{s.Item1}={s.Item2}" })];
    }

    /// <summary>A process of its own for one piece of web research: it reads pages
    /// and answers, and never gets near the conversation that acts.</summary>
    internal static CodexServer ForWeb() => new(token => new CodexProcess(web: true, token), () => BrainKey.Read(ProviderKind.Codex), () => ChatGPTPlan.Shared);

    /// <summary>(Given the token of the plan, when it works on one.)</summary>
    private readonly Func<string?, ICodexWire> spawn;
    private readonly Func<string?> key;
    private readonly Func<ChatGPTPlan?> plan;
    /// <summary>The token the running process has.</summary>
    private string? token;
    private ICodexWire? wire;
    /// <summary>The program is being started, away from the main thread.</summary>
    private bool starting;
    private Task? ready;
    private int nextID;
    private Dictionary<int, TaskCompletionSource<JSONValue>> waiting = [];
    private Dictionary<string, Action<JSONValue>> listeners = new(StringComparer.Ordinal);
    /// <summary>Servers connected to Codex on this PC: turned off in Kitte's threads.</summary>
    private List<string> connected = [];
    /// <summary>Counts starts: a thread lives only as long as the process it began in.</summary>
    internal int Generation { get; private set; }

    /// <param name="spawn">Starts Codex; called away from the main thread.</param>
    /// <param name="key">The person's key, read at each start.</param>
    public CodexServer(Func<ICodexWire> spawn, Func<string?> key) : this(_ => spawn(), key, () => null) { }

    internal CodexServer(Func<string?, ICodexWire> spawn, Func<string?> key, Func<ChatGPTPlan?> plan)
    {
        this.spawn = spawn;
        this.key = key;
        this.plan = plan;
    }

    /// <summary>The plan, when that is what it works on.</summary>
    private ChatGPTPlan? Used => plan() is { IsWanted: true } p ? p : null;
    internal bool OnPlan => Used is not null;

    // MARK: The process

    private async Task Start(CancellationToken cancel)
    {
        if (ready is { } same && (starting || wire?.IsRunning == true)) { await same.WaitAsync(cancel); return; }
        Closed();
        var used = Used;
        var secret = used is null ? key() ?? throw BrainKey.Missing(ProviderKind.Codex) : null;
        Generation++;
        starting = true;
        var hello = Hello(Generation, secret, used);
        ready = hello;
        // (Whoever stops waiting leaves nobody to hear that it failed.)
        _ = hello.ContinueWith(t => t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        await hello.WaitAsync(cancel);
    }

    private async Task Hello(int mine, string? secret, ChatGPTPlan? used)
    {
        try
        {
            var pass = used is null ? null : await used.Token();
            if (Generation != mine) throw Stopped;
            var made = await Task.Run(() => spawn(pass));
            if (Generation != mine) { made.Stop(); throw Stopped; }
            starting = false;
            wire = made;
            token = pass;
            _ = MainActor.Start(async () =>
            {
                await foreach (var line in made.Lines.ReadAllAsync())
                {
                    if (Generation != mine) return;
                    Heard(line);
                }
                if (Generation == mine) Closed();
            });
            var version = Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "1";
            await Ask("initialize", JSONValue.Object(
                ("clientInfo", JSONValue.Object(("name", used is null ? "kitte" : ChatGPTPlan.AppName), ("title", "Kitte"), ("version", version))),
                ("capabilities", JSONValue.Object(("experimentalApi", true)))));
            Tell(JSONValue.Object(("method", "initialized"), ("params", JSONValue.Object())));
            if (secret is not null) await Ask("account/login/start", JSONValue.Object(("type", "apiKey"), ("apiKey", secret)));
            var config = await Ask("config/read", JSONValue.Object(("includeLayers", false)));
            connected = [.. (config["config"]?["mcp_servers"]?.ObjectValue?.Keys ?? []).Order(StringComparer.Ordinal)];
            if (used is not null) _ = MainActor.Start(() => KeepFresh(mine));
        }
        catch
        {
            // One failed start is not forever: the next request starts again.
            if (Generation == mine) Closed();
            throw;
        }
    }

    // MARK: The token of the plan, which lasts an hour

    private bool IsIdle => listeners.Count == 0 && waiting.Count == 0 && !starting;

    /// <summary>Codex takes a token only when it starts: with a new one it starts again,
    /// between answers and never in the middle of one.</summary>
    internal async Task Freshen(double margin = 600)
    {
        if (Used is not { } used || wire?.IsRunning != true || !IsIdle || !used.EndsWithin(margin)) return;
        var mine = Generation;
        var now = await used.Token(margin);
        if (now != token && Generation == mine && IsIdle) Closed();
    }

    /// <summary>Ahead of time, while nothing runs, so that nobody waits for it.</summary>
    private async Task KeepFresh(int mine)
    {
        while (Generation == mine && Used is { } used)
        {
            await Task.Delay(TimeSpan.FromSeconds(Math.Max(60, used.Left - 900)));
            if (Generation != mine || !IsIdle) continue;
            var roles = warm.Keys.ToList();
            try { await Freshen(margin: 900); }
            catch (ProviderError) { } // the next task says it
            if (Generation == mine) continue;
            roles.ForEach(Prewarm);
            return;
        }
    }

    /// <summary>OpenAI refused the token: the next start gets another.</summary>
    internal void TokenRefused()
    {
        if (token is not null) plan()?.Expire(token);
        Closed();
    }

    /// <summary>Codex exited or was stopped: whoever waits hears about it.</summary>
    private void Closed()
    {
        // The threads it had are gone with it.
        if (wire is not null || starting) Generation++;
        wire?.Stop();
        wire = null;
        token = null;
        starting = false;
        ready = null;
        warm.Clear();
        var asked = waiting;
        var heard = listeners;
        waiting = [];
        listeners = new(StringComparer.Ordinal);
        foreach (var c in asked.Values) c.TrySetException(Stopped);
        foreach (var l in heard.Values) l(JSONValue.Object(("method", "closed")));
    }

    internal static ProviderError Stopped => new ProviderError.Plain(Say("Codex נעצר באמצע. אפשר לבקש שוב.", "Codex stopped in the middle. You can ask again."));

    public void Stop() => Closed();

    private void Tell(JSONValue message)
    {
        if (wire is not { IsRunning: true } open) throw Stopped;
        try { open.Write(message.EncodedString()); }
        catch (Exception) { throw Stopped; }
    }

    private async Task<JSONValue> Ask(string method, JSONValue @params, double patience = 40, CancellationToken cancel = default)
    {
        cancel.ThrowIfCancellationRequested();
        var id = ++nextID;
        var answer = new TaskCompletionSource<JSONValue>(TaskCreationOptions.RunContinuationsAsynchronously);
        var mine = waiting;
        mine[id] = answer;
        try
        {
            Tell(JSONValue.Object(("id", id), ("method", method), ("params", @params)));
            // Stop does not wait for Codex's answer.
            return await answer.Task.WaitAsync(TimeSpan.FromSeconds(patience), cancel);
        }
        catch (TimeoutException) { throw new ProviderError.Plain(Say("Codex לא ענה. אפשר לנסות שוב.", "Codex did not answer. You can try again.")); }
        finally { mine.Remove(id); }
    }

    internal async Task<JSONValue> Request(string method, JSONValue @params, CancellationToken cancel = default)
    {
        await Start(cancel);
        return await Ask(method, @params, cancel: cancel);
    }

    private void Heard(string line)
    {
        JSONValue message;
        try { message = JSONValue.Parse(line); }
        catch (JsonException) { return; }
        if (message["id"] is { } id)
        {
            if (message["method"] is not null)
            {
                // Codex asks to be allowed something, or for a tool: never.
                try { Tell(JSONValue.Object(("id", id), ("error", JSONValue.Object(("code", -32601), ("message", "Not available in Kitte. Use only the text protocol."))))); }
                catch (ProviderError) { }
            }
            else if (id.IntValue is { } n && waiting.Remove(n, out var asked))
            {
                if (message["error"] is { } error) asked.TrySetException(new ProviderError.BadResponse($"Codex: {error["message"]?.StringValue ?? Say("שגיאה", "error")}"));
                else asked.TrySetResult(message["result"] ?? JSONValue.Null.It);
            }
            return;
        }
        if (message["params"]?["threadId"]?.StringValue is { } thread && listeners.TryGetValue(thread, out var listener)) listener(message);
    }

    internal void Listen(string to, Action<JSONValue>? listener)
    {
        if (listener is null) listeners.Remove(to);
        else listeners[to] = listener;
    }

    // MARK: The account

    /// <summary>Where <c>codex</c> is installed; null when it is not. (It may be npm's
    /// <c>.cmd</c>: <see cref="BrainProgram"/> knows what that one starts.)</summary>
    public static string? FindExecutable() => BrainProgram.Find("codex");

    /// <summary>Is Codex here, with a plan or a key? (Whether it works, the first question tells.)</summary>
    public async Task<BrainStatus> Status()
    {
        if (Used is { } used ? !used.IsOn : key() is null) return BrainStatus.NoKey;
        try
        {
            await Request("account/read", JSONValue.Object());
            return BrainStatus.Ready;
        }
        catch (Exception) { return BrainStatus.Unknown; }
    }

    private (int Generation, IReadOnlyList<Model> Models)? known;

    /// <summary>The models this account can use, as Codex lists them.</summary>
    public async Task<IReadOnlyList<Model>> Models()
    {
        if (known is { } k && k.Generation == Generation && k.Models.Count > 0) return k.Models;
        JSONValue list;
        try { list = await Request("model/list", JSONValue.Object()); }
        catch (Exception) { return []; }
        var models = new List<Model>();
        foreach (var m in list["data"]?.ArrayValue ?? [])
        {
            if (m["id"]?.StringValue is not { } id || m["hidden"]?.BoolValue == true) continue;
            if (m["inputModalities"]?.ArrayValue is { } takes && !takes.Any(t => t.StringValue == "image")) continue;
            models.Add(new Model(id, m["displayName"]?.StringValue ?? id, m["isDefault"]?.BoolValue == true));
        }
        // Codex lists what it knows how to talk to; OpenAI, what this plan has.
        if (Used is { } used && await used.Models() is { Count: > 0 } own)
        {
            var both = own.Where(o => models.Any(m => m.Id == o.Id)).ToList();
            if (both.Count == 0) both = [.. own];
            var usual = models.FirstOrDefault(m => m.IsDefault)?.Id;
            var at = Math.Max(0, both.FindIndex(m => m.Id == usual));
            both[at] = both[at] with { IsDefault = true };
            models = both;
        }
        known = (Generation, models);
        return models;
    }

    /// <summary>The name to send: null means the default of Codex.</summary>
    internal async Task<string?> Resolve(string model)
    {
        if (model.Length == 0) return OnPlan ? (await Models()).FirstOrDefault(m => m.IsDefault)?.Id : null;
        if (model != QuickModel) return model;
        // Measured: half the wait of the default model, and it still acts when asked to.
        return (await Models()).FirstOrDefault(m => m.Id.Has("terra"))?.Id;
    }

    /// <summary>Who answers when <paramref name="model"/> does not: the quick one, or for it the default.</summary>
    internal async Task<string?> Another(string? model)
    {
        var all = await Models();
        string?[] both = [await Resolve(QuickModel), all.FirstOrDefault(m => m.IsDefault)?.Id];
        return both.FirstOrDefault(m => m is not null && m != model);
    }

    // MARK: Threads

    internal sealed record Role(string System, string Model, bool Web = false)
    {
        /// <summary>The same work with an older prompt (memory or the date changed).</summary>
        public string Slot => $"{Model}|{Web}|{System.First(80)}";
    }

    internal sealed record Thread(string Id, string? Model, int Generation)
    {
        public DateTime Born { get; } = DateTime.UtcNow;
        public bool IsOld => (DateTime.UtcNow - Born).TotalSeconds >= WarmLifetime;
    }

    private readonly Dictionary<Role, Thread> warm = [];
    internal const double WarmLifetime = 15 * 60;

    /// <summary>A thread that waits for its first message costs nothing.</summary>
    internal void Prewarm(Role role)
    {
        if (warm.TryGetValue(role, out var w) && w.Generation == Generation && !w.IsOld) return;
        _ = MainActor.Start(async () =>
        {
            Thread thread;
            try { thread = await Begin(role, default); }
            catch (Exception) { return; } // the next task says what is wrong
            foreach (var (other, old) in warm.ToList())
                if (other.Slot == role.Slot || old.IsOld) { Drop(old); warm.Remove(other); }
            while (warm.Count >= 6)
            {
                var oldest = warm.MinBy(o => o.Value.Born);
                Drop(oldest.Value);
                warm.Remove(oldest.Key);
            }
            warm[role] = thread;
        });
    }

    internal void DropWarm()
    {
        foreach (var thread in warm.Values) Drop(thread);
        warm.Clear();
    }

    /// <summary>(The Mac's <c>thread(_:)</c>: here that name is the type.)</summary>
    internal async Task<Thread> TakeThread(Role role, CancellationToken cancel = default)
    {
        if (warm.Remove(role, out var w) && w.Generation == Generation && wire?.IsRunning == true) return w;
        return await Begin(role, cancel);
    }

    private async Task<Thread> Begin(Role role, CancellationToken cancel)
    {
        await Start(cancel);
        var config = new Dictionary<string, JSONValue>(StringComparer.Ordinal) { ["web_search"] = role.Web ? "live" : "disabled" };
        if (connected.Count > 0) config["mcp_servers"] = JSONValue.Object(connected.Select(name => KeyValuePair.Create(name, JSONValue.Object(("enabled", false)))));
        var folder = Path.Combine(JSONFileStore.ApplicationSupport().Directory, "codex");
        try { Directory.CreateDirectory(folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        var start = new Dictionary<string, JSONValue>(StringComparer.Ordinal)
        {
            ["cwd"] = folder, ["baseInstructions"] = role.System, ["approvalPolicy"] = "never", ["sandbox"] = "read-only",
            ["ephemeral"] = true, ["environments"] = [], ["dynamicTools"] = [], ["config"] = config,
        };
        if (await Resolve(role.Model) is { } model) start["model"] = model;
        var answer = await Ask("thread/start", start, cancel: cancel);
        if (answer["thread"]?["id"]?.StringValue is not { } id) throw new ProviderError.Plain(Say("Codex לא פתח שיחה.", "Codex did not start a conversation."));
        return new Thread(id, answer["model"]?.StringValue, Generation);
    }

    /// <summary>Codex lets go of the thread and its pictures.</summary>
    internal void Drop(Thread thread)
    {
        if (thread.Generation != Generation || wire?.IsRunning != true) return;
        listeners.Remove(thread.Id);
        _ = LetGo();
        async Task LetGo()
        {
            try { await Ask("thread/unsubscribe", JSONValue.Object(("threadId", thread.Id))); }
            catch (Exception) { }
        }
    }
}

/// <summary>One conversation with Codex, told in the events <see cref="ClaudeCodeSession"/> reads,
/// so both brains share the text protocol, the early actions and their tests. Main actor.</summary>
public sealed class CodexRunner : IClaudeCodeRunner
{
    private readonly CodexServer server;
    private readonly CodexServer.Role role;
    private string effort;
    /// <summary>Another model than the thread began with.</summary>
    private string? switched;
    private CodexServer.Thread? thread;
    /// <summary>A stopped turn that Codex is still ending.</summary>
    private Task? ending;
    public double SilenceLimit { get; set; } = 300;
    /// <summary>Every few minutes an answer of Codex does not begin for 20 to 50
    /// seconds, while another model answers at once: after this long without a
    /// sign (thinking is one), the question goes to another, in the same
    /// conversation. Nothing was written yet, so nothing is done twice.</summary>
    public double StuckAfter { get; set; } = 7;
    /// <summary>The model that did not answer, and when it is asked again.</summary>
    private (string Model, DateTime Until)? resting;
    private Func<string?> soFar = () => null;
    public void CarryOn(Func<string?> from) => soFar = from;

    public CodexRunner(ProviderConfig config, string system, bool web = false, CodexServer? server = null)
    {
        this.server = server ?? CodexServer.Shared;
        role = new CodexServer.Role(system, config.Model, web);
        effort = config.Effort;
    }

    public void Use(string model, string effort)
    {
        this.effort = effort;
        switched = model;
        resting = null;
    }

    /// <summary>For one that nobody closed. (This runs on a thread of its own.)</summary>
    ~CodexRunner()
    {
        if (thread is not { } left) return;
        var from = server;
        try { MainActor.Post(() => from.Drop(left)); }
        catch (Exception) { } // Kitte is closing
    }

    public void Close()
    {
        if (thread is not null) server.Drop(thread);
        thread = null;
    }

    public Task<IReadOnlyList<JSONValue>> Exchange(string line, CancellationToken cancel = default) => Exchange(line, _ => { }, cancel);

    public async Task<IReadOnlyList<JSONValue>> Exchange(string line, Action<JSONValue> onEvent, CancellationToken cancel = default)
    {
        try { return await Attempt(line, onEvent, cancel); }
        catch (TokenRefused)
        {
            // Before its time, and before a word was said: once more, with a new one.
            server.TokenRefused();
            try { return await Attempt(line, onEvent, cancel); }
            catch (TokenRefused) { throw ChatGPTPlan.NotAccepted; }
        }
    }

    private sealed class TokenRefused : Exception;

    private async Task<IReadOnlyList<JSONValue>> Attempt(string line, Action<JSONValue> onEvent, CancellationToken cancel)
    {
        if (ending is not null) await ending;
        ending = null;
        cancel.ThrowIfCancellationRequested();
        await server.Freshen();
        if (this.thread?.Generation != server.Generation) this.thread = null;
        CodexServer.Thread thread;
        if (this.thread is { } mine) thread = mine;
        else
        {
            thread = await server.TakeThread(role, cancel);
            // Codex keeps nothing of these conversations: a new thread is told.
            line = ClaudeCodeSession.Line(line, soFar());
        }
        this.thread = thread;

        var events = Channel.CreateUnbounded<JSONValue>();
        var feed = events.Writer;
        server.Listen(thread.Id, e => feed.TryWrite(e));
        try
        {
            var start = new Dictionary<string, JSONValue>(StringComparer.Ordinal) { ["threadId"] = thread.Id, ["input"] = Input(line) };
            if (effort.Length > 0) start["effort"] = effort;
            if (resting is { } rested && DateTime.UtcNow > rested.Until) { switched = rested.Model; resting = null; }
            if (switched is not null)
            {
                // "" is the default of Codex, by its name here.
                var name = await server.Resolve(switched) ?? (await server.Models()).FirstOrDefault(m => m.IsDefault)?.Id;
                if (name is not null) start["model"] = name;
            }
            var begun = Ask();
            Task<JSONValue> Ask()
            {
                var asked = server.Request("turn/start", new Dictionary<string, JSONValue>(start, StringComparer.Ordinal));
                // (An answer that says no is the end; one that says yes is told by events.)
                _ = Refusal(asked);
                return asked;
            }
            async Task Refusal(Task<JSONValue> asked)
            {
                try { await asked; }
                catch (Exception e) { feed.TryWrite(JSONValue.Object(("method", "refused"), ("message", e.Message))); }
            }
            using var sign = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            _ = Task.Delay(TimeSpan.FromSeconds(StuckAfter), sign.Token).ContinueWith(
                t => { if (!t.IsCanceled) feed.TryWrite(JSONValue.Object(("method", "slow"))); }, TaskScheduler.Default);
            // The turn left for another model.
            string? left = null;
            // It has begun: "slow" may still be waiting in line behind the first sign.
            var begins = false;

            var told = new List<JSONValue>();
            var usage = JSONValue.Object();
            ProviderError? failure = null;
            bool done = false, stuck = false, refused = false;
            var onPlan = server.OnPlan;
            var retries = 0;
            void Piece(JSONValue e) => onEvent(JSONValue.Object(("type", "stream_event"), ("event", e)));
            var fromTheStart = JSONValue.Object(("type", "message_start"));
            Piece(fromTheStart);
            // (Set again with each event: so many seconds without a word.)
            using var quiet = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            try
            {
                while (!done && failure is null)
                {
                    quiet.CancelAfter(TimeSpan.FromSeconds(SilenceLimit));
                    var e = await events.Reader.ReadAsync(quiet.Token);
                    JSONValue? p = e["params"], item = p?["item"];
                    if (left is not null && (p?["turnId"] ?? p?["turn"]?["id"])?.StringValue == left) continue;
                    if (item?["type"]?.StringValue is { } kind && kind != "userMessage") { begins = true; await sign.CancelAsync(); }
                    switch (e["method"]?.StringValue)
                    {
                        case "slow" when begins: break;
                        case "slow":
                            var asked = start.GetValueOrDefault("model")?.StringValue ?? thread.Model;
                            string? turn = null;
                            try { turn = (await begun.WaitAsync(cancel))["turn"]?["id"]?.StringValue; } catch (Exception) { } // told by "refused"
                            if (turn is null || await server.Another(asked) is not { } other) break;
                            // (Stopped meanwhile: the turn there is, is the one to interrupt.)
                            if (cancel.IsCancellationRequested) break;
                            left = turn;
                            try { await server.Request("turn/interrupt", JSONValue.Object(("threadId", thread.Id), ("turnId", turn))); } catch (Exception) { }
                            if (cancel.IsCancellationRequested) break;
                            if (asked is not null) resting ??= (asked, DateTime.UtcNow.AddSeconds(60));
                            switched = other;
                            start["model"] = other;
                            begun = Ask();
                            break;
                        case "item/started":
                            if (retries > 1) Piece(fromTheStart);
                            retries = 0;
                            switch (item?["type"]?.StringValue)
                            {
                                case "agentMessage": Piece(JSONValue.Object(("type", "content_block_start"), ("content_block", JSONValue.Object(("type", "text"))))); break;
                                case "commandExecution" or "fileChange" or "mcpToolCall" or "collabAgentToolCall" or "imageGeneration":
                                    failure = new ProviderError.Plain(Say("Codex ניסה לפעול בכלי משלו, ו-Kitte עצר אותו. אפשר לבקש שוב.", "Codex tried to use a tool of its own, and Kitte stopped it. You can ask again."));
                                    break;
                            }
                            break;
                        case "item/agentMessage/delta":
                            Piece(JSONValue.Object(("type", "content_block_delta"), ("delta", JSONValue.Object(("text", p?["delta"] ?? "")))));
                            break;
                        case "item/completed" when (item?["type"]?.StringValue == "agentMessage"):
                            told.Add(JSONValue.Object(("type", "text"), ("text", item["text"] ?? "")));
                            break;
                        case "thread/tokenUsage/updated":
                            var u = p?["tokenUsage"]?["last"];
                            var cached = u?["cachedInputTokens"]?.IntValue ?? 0;
                            usage = JSONValue.Object(("input_tokens", Math.Max(0, (u?["inputTokens"]?.IntValue ?? 0) - cached)),
                                ("output_tokens", u?["outputTokens"] ?? 0), ("cache_read_input_tokens", cached));
                            break;
                        case "error" when BadKey(p?["error"]):
                            // Codex would try the same key for most of a minute.
                            failure = Explained(p?["error"], onPlan);
                            refused = onPlan;
                            break;
                        case "error" when (onPlan && PlanProblem(p?["error"]) is { } trouble && (trouble != ChatGPTPlan.Busy || retries > 2)):
                            // None of it gets better by asking again and again.
                            failure = trouble;
                            break;
                        case "error" when (p?["willRetry"]?.BoolValue == true):
                            begins = true;
                            await sign.CancelAsync();
                            // The answer is written again from its start: what was
                            // already carried out must not run a second time.
                            Piece(fromTheStart);
                            retries++;
                            onEvent(JSONValue.Object(("type", "system"), ("subtype", "api_retry"), ("attempt", retries)));
                            break;
                        case "turn/completed":
                            done = true;
                            if (p?["turn"]?["status"]?.StringValue == "failed")
                            {
                                failure = Explained(p["turn"]?["error"], onPlan);
                                refused = onPlan && BadKey(p["turn"]?["error"]);
                            }
                            break;
                        case "refused": failure = new ProviderError.BadResponse(e["message"]?.StringValue ?? "Codex"); break;
                        case "closed":
                            failure = CodexServer.Stopped;
                            done = true;
                            break;
                    }
                    if (cancel.IsCancellationRequested) break;
                }
            }
            catch (OperationCanceledException) { stuck = !cancel.IsCancellationRequested; }

            if (!done) ending = Interrupt();
            async Task Interrupt()
            {
                try
                {
                    if ((await begun)["turn"]?["id"]?.StringValue is not { } id) return;
                    await server.Request("turn/interrupt", JSONValue.Object(("threadId", thread.Id), ("turnId", id)));
                }
                catch (Exception) { }
            }
            cancel.ThrowIfCancellationRequested();
            if (stuck) throw new ProviderError.Silent(BrainStuck.Minutes(SilenceLimit));
            if (refused && told.Count == 0) throw new TokenRefused();
            if (failure is not null) throw failure;
            var message = new Dictionary<string, JSONValue>(StringComparer.Ordinal) { ["content"] = told };
            if ((start.GetValueOrDefault("model")?.StringValue ?? thread.Model) is { } model) message["model"] = model;
            return [JSONValue.Object(("type", "assistant"), ("message", message)), JSONValue.Object(("type", "result"), ("subtype", "success"), ("usage", usage))];
        }
        finally { server.Listen(thread.Id, null); }
    }

    /// <summary>The same message, in Codex's words. Pictures go in full size: the
    /// coordinates that come back are pixels in them.</summary>
    internal static List<JSONValue> Input(string line)
    {
        var parts = new List<JSONValue>();
        foreach (var part in JSONValue.Parse(line)["message"]?["content"]?.ArrayValue ?? [])
        {
            if (part["text"]?.StringValue is { } text) parts.Add(JSONValue.Object(("type", "text"), ("text", text), ("text_elements", new List<JSONValue>())));
            else if (part["source"] is { } source && source["data"]?.StringValue is { } data)
                parts.Add(JSONValue.Object(("type", "image"), ("detail", "original"), ("url", $"data:{source["media_type"]?.StringValue ?? "image/png"};base64,{data}")));
        }
        return parts;
    }

    /// <summary>The key was refused (401), wherever Codex says so.</summary>
    internal static bool BadKey(JSONValue? error)
    {
        var info = error?["codexErrorInfo"];
        if (info?.StringValue == "unauthorized") return true;
        return info?.ObjectValue?.Values.Any(v => v["httpStatusCode"]?.IntValue == 401) == true;
    }

    /// <summary>What OpenAI says about using a plan. (Codex passes on the number of the
    /// answer and its words, not the name of the trouble.)</summary>
    internal static ProviderError? PlanProblem(JSONValue? error)
    {
        var info = error?["codexErrorInfo"];
        var all = $"{error?["message"]?.StringValue} {error?["additionalDetails"]?.StringValue}".Lower();
        if (all.Has("usage limit") || all.Has("usage_limit") || info?.StringValue is "usageLimitExceeded" or "sessionBudgetExceeded") return ChatGPTPlan.LimitReached;
        return info?.ObjectValue?.Values.Select(v => v["httpStatusCode"]?.IntValue).FirstOrDefault(n => n is not null) switch
        {
            429 => ChatGPTPlan.LimitReached,
            403 => ChatGPTPlan.NotEligible,
            503 => ChatGPTPlan.Busy,
            _ => null,
        };
    }

    /// <summary>What went wrong, for the person.</summary>
    internal static ProviderError Explained(JSONValue? error, bool onPlan = false)
    {
        var message = error?["message"]?.StringValue ?? Say("שגיאה", "error");
        if (onPlan && PlanProblem(error) is { } problem) return problem;
        if (BadKey(error)) return onPlan ? ChatGPTPlan.NotAccepted : BrainKey.Refused(ProviderKind.Codex);
        if (message.Has("exceeded your current quota") || message.Has("insufficient_quota")) return BrainKey.Empty(ProviderKind.Codex);
        return error?["codexErrorInfo"]?.StringValue switch
        {
            "usageLimitExceeded" or "sessionBudgetExceeded" => BrainKey.Empty(ProviderKind.Codex),
            "modelNotFound" => new ProviderError.Plain(Say("המודל הזה לא זמין בחשבון. בוחרים אחר בהגדרות › מוח.", "This model is not available in your account. Choose another in Settings › Brain.")),
            "rateLimitExceeded" or "serverOverloaded" => new ProviderError.Plain(Say("Codex עמוס כרגע. אפשר לנסות שוב עוד רגע.", "Codex is busy right now. Try again in a moment.")),
            _ => new ProviderError.BadResponse($"Codex: {message}"),
        };
    }
}

/// <summary>The real process.</summary>
internal sealed class CodexProcess : ICodexWire
{
    private readonly ClaudeProcessBox box;
    public ChannelReader<string> Lines { get; }

    public CodexProcess(bool web = false, string? token = null)
    {
        if (CodexServer.FindExecutable() is not { } executable)
            throw new ProviderError.Plain(Say("Codex לא נמצא במחשב. מתקינים אותו, או בוחרים מוח אחר, בהגדרות › מוח.", "Codex is not on this PC. Install it, or choose another brain, in Settings › Brain."));
        var data = JSONFileStore.ApplicationSupport().Directory;
        List<string> flags = CodexServer.Arguments(web, plan: token is not null);
        if (BrainKey.StandIn is { } standIn) flags.AddRange(["-c", $"openai_base_url=\"{standIn}/v1\""]);
        var environment = ChildEnvironment(BrainProgram.OwnEnvironment(), Path.Combine(data, "codex-home"));
        if (token is not null) environment["ACCESS_TOKEN"] = token;
        (box, Lines) = ClaudeCodeProcess.Spawn(executable, flags, Path.Combine(data, "codex"), environment, "codex-stderr.log");
    }

    /// <summary>Nothing of the person's own Codex, or of a Claude Code session Kitte was started from.</summary>
    internal static Dictionary<string, string> ChildEnvironment(IReadOnlyDictionary<string, string> from, string home, bool? onWindows = null)
    {
        var windows = onWindows ?? OperatingSystem.IsWindows();
        var compare = windows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        string[] others = ["CODEX_", "OPENAI_", "CLAUDE", "ANTHROPIC_", "ACCESS_TOKEN"];
        var own = from.Where(v => !others.Any(o => v.Key.StartsWith(o, compare))).ToDictionary(StringComparer.Ordinal);
        // (Codex does not start in a folder that is not there.)
        Directory.CreateDirectory(home);
        own["CODEX_HOME"] = home;
        return ClaudeCodeProcess.WithPath(own, onWindows: windows);
    }

    public bool IsRunning => box.IsRunning;
    public void Write(string line) => box.Send(line);
    public void Stop() => box.Terminate();
}
