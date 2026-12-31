// `Call`, `ToolTurn`, `EndTurn` and `Obj` are plain functions in every test file, as on the Mac.
global using static Kitte.Tests.Fakes;
using System.Net;

namespace Kitte.Tests;

public static class Fakes
{
    public static ToolCall Call(string name, JSONValue? input = null, string? id = null, string? toolset = "computer") =>
        new(id ?? Guid.NewGuid().ToString(), name, toolset, input ?? JSONValue.Object());

    public static ModelTurn ToolTurn(params ToolCall[] calls) => new(toolCalls: calls, stopReason: StopReason.ToolUse.It);

    public static ModelTurn EndTurn(string text) => new(text: [text], stopReason: StopReason.EndTurn.It);

    /// <summary>A JSON object, in few letters.</summary>
    internal static JSONValue Obj(params (string Key, JSONValue? Value)[] items) => JSONValue.Object(items);
    /// <summary>A computer action at a place in the screenshot.</summary>
    internal static ToolCall At(string name, double x, double y, string? id = null) => Call(name, Obj(("coordinate", [x, y])), id);
    internal static ToolCall Key(string keys, string? id = null) => Call("key", Obj(("text", keys)), id);
    internal static ToolCall Typing(string text, string? id = null) => Call("type", Obj(("text", text)), id);
    internal static ToolCall Tool(string name, JSONValue? input = null, string? id = null) => Call(name, input, id, toolset: null);
    internal static readonly AgentOptions Quick = new(settleDelay: 0, autoScreenshotAfterBatch: false);
    internal static readonly AgentOptions QuickWithLooks = new(settleDelay: 0, autoScreenshotAfterBatch: true);

    internal static string? TextOf(ToolResult r) => (r.Content.FirstOrDefault() as ResultContent.Text)?.Value;
    internal static bool HasImage(ToolResult r) => r.Content.Any(c => c is ResultContent.Image);
    /// <summary>One text and nothing else.</summary>
    internal static bool Is(ToolResult r, string text) => r.Content.Count == 1 && TextOf(r) == text;
}

public sealed class FakeSession(IReadOnlyList<ModelTurn> turns) : IModelSession
{
    public List<ModelTurn> Turns = [.. turns];
    public List<TurnInput> Inputs { get; } = [];
    public int ImageCount => 0;
    public Action<TurnInput>? OnSend;

    public Task<ModelTurn> Send(TurnInput input, CancellationToken cancel = default)
    {
        Inputs.Add(input);
        OnSend?.Invoke(input);
        if (Turns.Count == 0) return Task.FromResult(new ModelTurn(text: ["(no more turns)"], stopReason: StopReason.EndTurn.It));
        var next = Turns[0];
        Turns.RemoveAt(0);
        return Task.FromResult(next);
    }
}

public sealed class FakeScreen(IReadOnlyList<DisplayInfo>? displays = null, (int Width, int Height)? imageSize = null) : IScreenProvider
{
    public List<DisplayInfo> DisplayList = [.. displays ?? [Display]];
    public (int Width, int Height) ImageSize = imageSize ?? (500, 250);
    public int Captures { get; private set; }
    /// <summary>Screenshots after this many fail (the graphics driver is gone).</summary>
    public int FailCapturesAfter = int.MaxValue;
    /// <summary>Windows gives no picture for a while.</summary>
    public bool Failing;
    /// <summary>Runs before each screenshot (a display unplugged meanwhile).</summary>
    public Action<int>? OnCapture;
    public List<CGRect> Regions { get; } = [];
    public IReadOnlyList<Annotation> LastMarks { get; private set; } = [];
    /// <summary>What <c>WaitForScreen</c> reports (null: cannot tell).</summary>
    public bool? ScreenChanges;

    public Task<bool?> WaitForScreen(DateTime since, double minimum) => Task.FromResult(ScreenChanges);

    /// <summary>A 1000x500 display that starts at x = 100 (so mapping offsets show).</summary>
    public static readonly DisplayInfo Display = new(1, "Test", new CGRect(100, 0, 1000, 500), scaleFactor: 1, isMain: true);

    public Task<IReadOnlyList<DisplayInfo>> Displays() => Task.FromResult<IReadOnlyList<DisplayInfo>>([.. DisplayList]);

    public async Task<ImagePayload> Capture(DisplayInfo display, ImageLimits limits, IReadOnlyList<Annotation> marks)
    {
        await Task.CompletedTask;
        Captures++;
        OnCapture?.Invoke(Captures);
        if (!DisplayList.Any(d => d.Id == display.Id)) throw new ProviderError.BadResponse("display gone");
        if (Captures > FailCapturesAfter || Failing) throw new ProviderError.BadResponse("no screen");
        LastMarks = marks;
        return new ImagePayload("SU1H", "image/jpeg", ImageSize.Width, ImageSize.Height);
    }

    public Task<ImagePayload> CaptureRegion(CGRect rect, DisplayInfo display, ImageLimits limits)
    {
        Regions.Add(rect);
        return Task.FromResult(new ImagePayload("Wk9PTQ==", "image/jpeg", 400, 300));
    }
}

public sealed class FakeInput : IInputDriver
{
    public List<InputOperation> Ops { get; } = [];
    public int Releases { get; private set; }
    public CGPoint Cursor = new(600, 250);
    public bool FailNext;
    public Action<InputOperation>? OnPerform;
    /// <summary>How long each one takes.</summary>
    public double Takes;

    public async Task Perform(InputOperation op)
    {
        OnPerform?.Invoke(op);
        if (Takes > 0) await MainActor.Sleep(Takes);
        if (FailNext)
        {
            FailNext = false;
            throw new ActionFailed("boom");
        }
        Ops.Add(op);
        if (op is InputOperation.Move(var p)) Cursor = p;
        if (op is InputOperation.Click { At: var at }) Cursor = at;
    }

    public CGPoint CursorLocation() => Cursor;
    public void ReleaseAll() => Releases++;
}

public sealed class FakeDelegate : IAgentDelegate
{
    public List<AgentEvent> Events = [];
    public List<Ability?> Guides = [];
    public void ShowGuide(Ability? about) => Guides.Add(about);
    public List<ConfirmationDecision> Decisions = [];
    public List<ConfirmationRequest> Confirmations = [];
    public string? Answer = "blue";
    public RiskContext Context = new("notepad.exe", "Notepad");
    public IReadOnlyList<Annotation> Annotations = [];
    public IReadOnlyList<Annotation> Marks = [];
    public List<(ComputerAction Action, CGPoint? At)> Performed = [];
    public Action<int>? OnWillPerform;
    public bool AddingWords, Speaking;
    public bool? Missed;
    public Action? OnConfirm;
    public IReadOnlyList<WindowOwner> Owners = [];

    /// <summary>The windows from the second reading on (something jumped in front).</summary>
    public IReadOnlyList<WindowOwner>? OwnersAfterLook;

    public IReadOnlyList<WindowOwner> WindowOwners()
    {
        var now = Owners;
        if (OwnersAfterLook is { } later) Owners = later;
        return now;
    }

    public Task<bool?> TypingMissed(string text) => Task.FromResult(Missed);

    public bool UserIsAddingWords() => AddingWords;
    public bool UserIsSpeaking() => Speaking;

    public void AgentEvent(AgentEvent @event) => Events.Add(@event);

    public Task<ConfirmationDecision> Confirm(ConfirmationRequest request)
    {
        Confirmations.Add(request);
        OnConfirm?.Invoke();
        return Task.FromResult(NextDecision(Decisions));
    }

    internal static ConfirmationDecision NextDecision(List<ConfirmationDecision> decisions)
    {
        if (decisions.Count == 0) return ConfirmationDecision.Approve.It;
        var next = decisions[0];
        decisions.RemoveAt(0);
        return next;
    }

    public Task<string?> Ask(string question) => Task.FromResult(Answer);

    public void ShowAnnotations(IReadOnlyList<Annotation> annotations, bool clearPrevious, double seconds)
    {
        Annotations = annotations;
        ShownFor.Add(seconds);
    }
    public List<double> ShownFor { get; } = [];

    public Task WillPerform(ComputerAction action, CGPoint? at, DisplayInfo display)
    {
        Performed.Add((action, at));
        OnWillPerform?.Invoke(Performed.Count);
        return Task.CompletedTask;
    }

    /// <summary>Where the cursor set out for, and after how many steps.</summary>
    public List<(CGPoint To, int After)> Heads = [];
    public void HeadOn(CGPoint to) => Heads.Add((to, Performed.Count));
    /// <summary>What the pictures of the screen show.</summary>
    public PictureDots? Screenful;
    public Task<PictureDots?> Dots(ImagePayload picture) => Task.FromResult(Screenful);
    public string Commands = "Commands of Notepad:";
    public Task<string> AppCommands(string? find) => Task.FromResult(Commands + find);

    public RiskContext RiskContext() => Context;
    public IReadOnlyList<Annotation> UserMarks() => Marks;

    public List<(string? Id, string? Name, string? Folder)> Saves = [];
    public Outcome<string, DrawingFile.SaveError> Saved = Outcome<string, DrawingFile.SaveError>.Success(@"Pictures\Kitte\cat.png");
    public Outcome<string, DrawingFile.SaveError> SaveDrawing(string? id, string? name, string? folder)
    {
        Saves.Add((id, name, folder));
        return Saved;
    }

    public List<ScreenCard> Cards = [];
    public void ShowCard(ScreenCard card) => Cards.Add(card);
    public ScreenCard? DrawnCard(string? id) => Cards.LastOrDefault(c => c.Picture?.Complete == true && (id is null || c.Id == id));
    public ImagePayload? LookAt(ScreenCard drawing) => new("TE9PSw==", "image/png", 720, 720);
    public List<ScreenCardInfo> OnScreen = [];
    public List<(string Id, CardPlacement To)> Moves = [];
    public IReadOnlyList<ScreenCardInfo> ScreenCards() => OnScreen;
    public bool MoveCard(string id, CardPlacement to)
    {
        if (!OnScreen.Any(c => c.Id == id)) return false;
        Moves.Add((id, to));
        return true;
    }
}

/// <summary>Records requests and replays canned responses.</summary>
public sealed class FakeTransport(IReadOnlyList<(int Status, string Body)> responses) : IHTTPTransport
{
    private readonly Lock gate = new();
    private readonly List<(int Status, string Body)> responses = [.. responses];
    private readonly List<byte[]?> bodies = [];
    public List<HttpRequestMessage> Requests { get; } = [];

    public async Task<(byte[] Data, HttpResponseMessage Response)> Send(HttpRequestMessage request, CancellationToken cancel = default)
    {
        var sent = request.Content is { } content ? await content.ReadAsByteArrayAsync(cancel) : null;
        var (status, body) = (500, "{}");
        lock (gate)
        {
            Requests.Add(request);
            bodies.Add(sent);
            if (responses.Count > 0)
            {
                (status, body) = responses[0];
                responses.RemoveAt(0);
            }
        }
        return (System.Text.Encoding.UTF8.GetBytes(body), new HttpResponseMessage((HttpStatusCode)status) { RequestMessage = request });
    }

    public JSONValue? LastBody { get { lock (gate) return bodies.Count == 0 ? null : Read(bodies[^1]); } }

    public JSONValue? Body(int i) { lock (gate) return Read(bodies[i]); }

    private static JSONValue? Read(byte[]? data)
    {
        if (data is null) return null;
        try { return JSONValue.Decode(data); }
        catch (Exception) { return null; }
    }
}
