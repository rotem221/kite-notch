namespace Kitte.Tests;

/// <summary>A small made-up app that answers clicks and keys, so that a whole task can
/// run with the real brain without touching the real screen.</summary>
internal sealed class PretendApp(PretendApp.Kind kind) : IScreenProvider, IInputDriver, IElementProvider, IAgentDelegate
{
    public enum Kind { Amounts, Pictures }

    public static readonly string[] Names = ["tomato", "cucumber", "carrot", "pepper", "onion", "potato"];
    public string?[] Saved = new string?[6];
    public int? Editing;
    public string Field = "0";
    public bool Focused, Selected, Warning, Warned;
    public int Slide, Menu;
    public bool Picked;
    public HashSet<int> Centred = [];
    /// <summary>The row that shows a warning first (what the brain cannot foresee).</summary>
    public int? Surprise = 3;
    public int Captures, Clicks;
    public List<string> Errors = [];

    public static readonly DisplayInfo Display = new(1, "Main", new CGRect(0, 0, 1440, 935), scaleFactor: 2, isMain: true);
    public bool Done => kind == Kind.Amounts ? Saved.All(s => s == "12") : Centred.Count == 6;

    private static UIElement E(string role, string label, double x, double y, double w = 90, string? value = null, bool focused = false) =>
        new(role, label, new CGRect(x, y, w, 28), value: value, focused: focused);

    /// <summary>Later ones lie over earlier ones.</summary>
    public List<UIElement> All
    {
        get
        {
            List<UIElement> all = [];
            switch (kind)
            {
                case Kind.Amounts:
                    all.Add(E("text", "Garden plan", 60, 40, 200));
                    for (var i = 0; i < Names.Length; i++)
                    {
                        var y = 110 + i * 70;
                        all.AddRange([E("text", Names[i], 80, y, 160), E("text", Saved[i] is { } s ? $"Amount {s}, saved" : "Amount 0", 300, y, 200), E("button", "Edit", 620, y)]);
                    }
                    if (Editing is { } row)
                    {
                        double x = 860, y = 140 + row * 45;
                        all.AddRange([E("text", $"Amount of {Names[row]}", x, y, 260), E("text field", "New amount", x, y + 50, 200, value: Field, focused: Focused), E("button", "Cancel", x, y + 110), E("button", "Save", x + 120, y + 110)]);
                        if (Warning) all.AddRange([E("text", "This row is locked. Unlock it to save.", x, y + 180, 320), E("button", "Unlock and save", x, y + 230, 160)]);
                    }
                    break;
                case Kind.Pictures:
                    for (var i = 0; i < 6; i++) all.Add(E("row", $"Slide {i + 1}", 60, 110 + i * 70, 160));
                    all.AddRange([E("text", $"Slide {Slide + 1} of 6", 420, 60, 200), E("image", $"Picture of {Names[Slide]}", 520, Centred.Contains(Slide) ? 430 : 700, 200), E("menu button", "Arrange", 760, 20)]);
                    if (Centred.Contains(Slide)) all.Add(E("text", "Picture is centred", 900, 60, 200));
                    if (Menu >= 1) all.AddRange([E("menu item", "Order", 760, 60, 180), E("menu item", "Centre on page", 760, 92, 180), E("menu item", "Rotate", 760, 124, 180)]);
                    if (Menu >= 2) all.AddRange([E("menu item", "Horizontally", 950, 92, 150), E("menu item", "Vertically", 950, 124, 150)]);
                    break;
            }
            return all;
        }
    }

    public void Click(CGPoint p, int count)
    {
        Clicks++;
        if (All.LastOrDefault(e => e.Frame.Contains(p)) is not { } hit) { Menu = 0; Focused = false; return; }
        switch (kind, hit.Label)
        {
            case (Kind.Amounts, "Edit") when Editing is null: Editing = (int)((p.Y - 105) / 70); Field = "0"; Focused = false; Selected = false; Warning = false; break;
            case (Kind.Amounts, "New amount"): Focused = true; Selected = count >= 2; break;
            case (Kind.Amounts, "Cancel"): Editing = null; break;
            case (Kind.Amounts, "Save"):
                if (Editing == Surprise && !Warned) { Warning = true; Warned = true; }
                else if (!Warning) { Saved[Editing!.Value] = Field; Editing = null; }
                break;
            case (Kind.Amounts, "Unlock and save"): Saved[Editing!.Value] = Field; Editing = null; Warning = false; break;
            case (Kind.Pictures, var l) when l.Starts("Slide ") && hit.Role == "row": Slide = l[6..].Whole()!.Value - 1; Picked = false; Menu = 0; break;
            case (Kind.Pictures, var l) when l.Starts("Picture of"): Picked = true; Menu = 0; break;
            case (Kind.Pictures, "Arrange"): Menu = Menu > 0 ? 0 : 1; break;
            case (Kind.Pictures, "Centre on page"): Menu = 2; break;
            case (Kind.Pictures, "Vertically"): if (Picked) Centred.Add(Slide); else Errors.Add("centred nothing"); Menu = 0; break;
            case (Kind.Pictures, "Order" or "Rotate" or "Horizontally"): Errors.Add("wrong item"); Menu = 0; break;
        }
    }

    // The screen and the hands

    public Task<IReadOnlyList<DisplayInfo>> Displays() => Task.FromResult<IReadOnlyList<DisplayInfo>>([Display]);
    public Task<ImagePayload> Capture(DisplayInfo display, ImageLimits limits, IReadOnlyList<Annotation> marks) { Captures++; return Task.FromResult(Draw(new CGRect(0, 0, 1440, 935))); }
    public Task<ImagePayload> CaptureRegion(CGRect rect, DisplayInfo display, ImageLimits limits) => Task.FromResult(Draw(rect));
    public async Task<bool?> WaitForScreen(DateTime since, double minimum) { await MainActor.Sleep(0.25); return true; }
    public async Task<bool> WaitUntilQuiet(double maximum) { await MainActor.Sleep(Math.Min(maximum, 0.5)); return true; }
    public Task<UISnapshot?> Snapshot() => Task.FromResult<UISnapshot?>(new UISnapshot("Garden", "Garden plan", elements: All));

    private ImagePayload Draw(CGRect r)
    {
        var k = 1440 / r.Width;
        var on = new Canvas(1440, (int)(1440 * r.Height / r.Width));
        foreach (var x in All)
        {
            var f = new CGRect((x.Frame.MinX - r.MinX) * k, (x.Frame.MinY - r.MinY) * k, x.Frame.Width * k, x.Frame.Height * k);
            on.Fill(f, x.Role == "text" ? 0xFFFFFF : 0xEBEBEB);
            if (x.Role != "text") on.Box(f, 1, 0x808080);
            on.Text(x.Value is { } v ? x.Label + ": " + v : x.Label, f.MinX + 4, f.MinY + 7 * k, 15 * k);
        }
        return on.Image();
    }

    public CGPoint Cursor = new(700, 800);
    public CGPoint CursorLocation() => Cursor;
    public void ReleaseAll() { }
    public Task Perform(InputOperation op)
    {
        switch (op)
        {
            case InputOperation.Move(var p): Cursor = p; break;
            case InputOperation.Click(_, var n, var p, _): Cursor = p; Click(p, n); break;
            case InputOperation.TypeText(var t) when Focused: Field = Selected ? t : Field + t; Selected = false; break;
            case InputOperation.Key(var combo, _):
                if (combo.CanonicalName == "a" && combo.Modifiers != Modifiers.None) Selected = Focused;
                else if (combo.CanonicalName is "escape" or "esc") Menu = 0;
                else if (combo.CanonicalName is "backspace" or "delete" && Focused) { Field = Selected || Field.Length == 0 ? "" : Field[..^1]; Selected = false; }
                break;
        }
        return Task.CompletedTask;
    }

    // The user

    /// <summary>The first step that does something, and the waits before it.</summary>
    public (DateTime At, string What)? FirstAct;
    public int Waits;
    public List<string> Log = [];
    public DateTime Born = DateTime.UtcNow;
    public bool Speaking;
    public Func<bool> Adding = () => false;
    public bool UserIsSpeaking() => Speaking;
    public bool UserIsAddingWords() => Adding();
    public void AgentEvent(AgentEvent @event)
    {
        if (@event is not Kitte.Core.AgentEvent.ActionStarted began) return;
        Log.Add($"{(DateTime.UtcNow - Born).TotalSeconds.Plain("0.0")} {began.Summary}");
        if (FirstAct is not null) return;
        if (began.Symbol == new ComputerAction.Wait(1).SymbolName) Waits++;
        else if (began.Symbol != new ComputerAction.Screenshot().SymbolName) FirstAct = (DateTime.UtcNow, began.Summary);
    }
    public Task<ConfirmationDecision> Confirm(ConfirmationRequest request) => Task.FromResult<ConfirmationDecision>(ConfirmationDecision.Approve.It);
    public Task<string?> Ask(string question) => Task.FromResult<string?>("כן, תמשיך");
    public void ShowAnnotations(IReadOnlyList<Annotation> annotations, bool clearPrevious, double seconds) { }
    public Task WillPerform(ComputerAction action, CGPoint? at, DisplayInfo display) => Task.CompletedTask;
    public RiskContext RiskContext() => new("garden.exe", "Garden");
    public IReadOnlyList<Annotation> UserMarks() => [];
    public IReadOnlyList<WindowOwner> WindowOwners() => [new WindowOwner(Display.Frame, "garden.exe", "Garden")];
}
