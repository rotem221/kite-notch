namespace Kitte.Tests;

/// <summary>A made-up drawing site that works like the common ones (tools with letter
/// keys, drag to draw, Return to write inside a box) at the pace of Kitte's
/// real hands, so that drawing along with a talk can be timed off the screen.</summary>
internal sealed class PretendBoard : IScreenProvider, IInputDriver, IElementProvider, IAgentDelegate
{
    public sealed class Shape(string kind, CGPoint a, CGPoint b)
    {
        public readonly string Kind = kind;
        public CGPoint A = a, B = b;
        public string Text = "";
        public CGRect Rect => new(Math.Min(A.X, B.X), Math.Min(A.Y, B.Y), Math.Abs(A.X - B.X), Math.Abs(A.Y - B.Y));
    }
    public static readonly DisplayInfo Display = new(1, "Main", new CGRect(0, 0, 1800, 1130), scaleFactor: 2, isMain: true);
    public static readonly (string Name, string Key)[] Tools =
        [("Hand", "h"), ("Selection", "v"), ("Rectangle", "r"), ("Diamond", "d"), ("Ellipse", "o"), ("Arrow", "a"), ("Line", "l"), ("Draw", "p"), ("Text", "t"), ("Eraser", "e")];
    public List<Shape> Shapes = [];
    public string Tool = "Selection";
    public int? Selected, Editing;
    public int Acts, Captures;
    public double Busy;
    public List<string> Asked = [], Said = [];
    public DateTime Began = DateTime.UtcNow;
    public string Name = "";
    /// <summary>The user went to a chat with an AI, over the board.</summary>
    public bool Away;
    public bool Slow;
    /// <summary>Letter keys do nothing (a page that does not know them, or gets them in another language).</summary>
    public bool Deaf;
    public int Missed;
    /// <summary>(seconds from the beginning, what came on the board)</summary>
    public List<(double At, string What)> Log = [];
    public double Now => (DateTime.UtcNow - Began).TotalSeconds;
    public void Note(string s) { var t = Now; Log.Add((t, s)); Console.WriteLine($"{Name} {t.Plain("0.0"),6}      {s}"); }

    private static CGRect Tab(int i) => new(640 + i * 46, 140, 40, 40);

    public async Task Perform(InputOperation op)
    {
        var began = DateTime.UtcNow;
        Acts++;
        if (Away) { Note($"INTO THE OTHER APP: {op}"); return; }
        // The cursor's way and the press; keys have no way to go.
        // (As Kitte's own log showed them; `Slow`: before the pauses were shortened.)
        var keys = op is InputOperation.Key or InputOperation.TypeText or InputOperation.Paste;
        await MainActor.Sleep(keys ? Slow ? 0.36 : 0.08 : Slow ? 0.45 : 0.29);
        switch (op)
        {
            case InputOperation.Move(var p): Cursor = p; break;
            case InputOperation.Click(_, var n, var p, _):
                Cursor = p;
                FinishText();
                if (Enumerable.Range(0, Tools.Length).Where(i => Tab(i).Contains(p)).Select(i => Tools[i].Name).FirstOrDefault() is { } picked) { Tool = picked; break; }
                if (Tool == "Text") { Write(p); Tool = "Selection"; break; }
                Selected = Shapes.FindLastIndex(s => s.Kind == "Text" ? TextRect(s).Contains(p) : s.Rect.InsetBy(-6, -6).Contains(p)) is >= 0 and var hit ? hit : null;
                if (n >= 2) { if (Selected is { } s) Editing = s; else Write(p); }
                break;
            case InputOperation.Drag(var a, var b, _):
                await MainActor.Sleep(Slow ? 0.3 : 0.18);
                Cursor = b;
                FinishText();
                if (Tool is "Rectangle" or "Diamond" or "Ellipse" or "Arrow" or "Line" or "Draw")
                {
                    Shapes.Add(new Shape(Tool, a, b));
                    Selected = Shapes.Count - 1;
                    Note($"+ {Tool}");
                    Tool = "Selection";
                }
                else if (Tool == "Selection" && Shapes.FindLast(s => s.Rect.InsetBy(-4, -4).Contains(a)) is { } moved)
                {
                    moved.A = new CGPoint(moved.A.X + b.X - a.X, moved.A.Y + b.Y - a.Y);
                    moved.B = new CGPoint(moved.B.X + b.X - a.X, moved.B.Y + b.Y - a.Y);
                }
                break;
            case InputOperation.TypeText(var t): await Typed(t); break;
            case InputOperation.Paste(var t): await Typed(t); break;
            case InputOperation.Key(var combo, _):
                var k = combo.CanonicalName?.Lower() ?? "";
                if (combo.Modifiers == Modifiers.Control)
                {
                    if (k == "a") allSelected = Editing is not null;
                    if (k == "z" && Shapes.Count > 0) Shapes.RemoveAt(Shapes.Count - 1);
                    break;
                }
                Key(k);
                break;
        }
        Busy += (DateTime.UtcNow - began).TotalSeconds;
    }

    private bool allSelected;
    private void Write(CGPoint at) { Shapes.Add(new Shape("Text", at, at)); Editing = Shapes.Count - 1; }
    private async Task Typed(string t)
    {
        await MainActor.Sleep(t.CharCount() * (Slow ? 0.045 : 0.022));
        if (Editing is { } e)
        {
            if (allSelected) Shapes[e].Text = "";
            allSelected = false;
            Shapes[e].Text += t;
        }
        else if (t.CharCount() == 1) Key(t);
    }
    private void Key(string k)
    {
        if (k is "escape" or "esc") { FinishText(); Selected = null; Tool = "Selection"; return; }
        if (k is "return" or "enter") { if (Editing is { } e) Shapes[e].Text += "\n"; else if (Selected is { } s) Editing = s; return; }
        if (k is "delete" or "backspace") { if (Selected is { } s && Editing is null) { Shapes.RemoveAt(s); Selected = null; } return; }
        if (Editing is not null) return;
        string[] numbered = ["", "Selection", "Rectangle", "Diamond", "Ellipse", "Arrow", "Line", "Draw", "Text"];
        if (k.Whole() is > 0 and < 9 and { } n) Tool = numbered[n];
        else if (Tools.FirstOrDefault(t => t.Key == k).Name is { } name) { if (Deaf) Missed++; else Tool = name; }
    }
    private void FinishText()
    {
        if (Editing is not { } e) return;
        Editing = null;
        allSelected = false;
        if (Shapes[e].Text.Length > 0) Note($"+ text: {Shapes[e].Text.With("\n", " ")}");
        else if (Shapes[e].Kind == "Text") { Shapes.RemoveAt(e); Selected = null; }
    }
    private static CGRect TextRect(Shape s) => new(s.A.X - 10, s.A.Y - 18, s.Text.CharCount() * 13 + 20, 36);

    public Task<IReadOnlyList<DisplayInfo>> Displays() => Task.FromResult<IReadOnlyList<DisplayInfo>>([Display]);
    public Task<ImagePayload> Capture(DisplayInfo display, ImageLimits limits, IReadOnlyList<Annotation> marks) { Captures++; return Task.FromResult(Image(Away).Image()); }
    public Task<ImagePayload> CaptureRegion(CGRect rect, DisplayInfo display, ImageLimits limits) => Task.FromResult(Image(Away).Image());
    public async Task<bool?> WaitForScreen(DateTime since, double minimum) { await MainActor.Sleep(Math.Max(0.12, minimum)); return true; }
    public async Task<bool> WaitUntilQuiet(double maximum) { await MainActor.Sleep(Math.Min(maximum, 0.5)); return true; }
    public Task<UISnapshot?> Snapshot() => Task.FromResult<UISnapshot?>(new UISnapshot("Google Chrome", "Drawing board",
        elements: [.. Tools.Select((t, i) => new UIElement("radio button", $"{t.Name} — {t.Key.Upper()}", Tab(i), value: Tool == t.Name ? "1" : "0"))]));

    public Canvas Image(bool chat = false)
    {
        const int w = 1800, h = 1130;
        var on = new Canvas(w, h);
        on.Fill(new CGRect(0, 0, w, 110), 0x333333);
        for (var i = 0; i < Tools.Length; i++)
        {
            on.Fill(Tab(i), Tool == Tools[i].Name ? 0xE7CBF5 : 0xF0F0F0);
            on.Text(Tools[i].Key.Upper(), Tab(i).MinX + 14, Tab(i).MinY + 13, 16);
        }
        if (chat)
        {
            on.Fill(new CGRect(0, 0, w, h), 0xF7F7F7);
            on.Text("Claude — how can I help you today?", 600, 500, 30);
            return on;
        }
        foreach (var s in Shapes)
        {
            var r = s.Rect;
            switch (s.Kind)
            {
                case "Rectangle": on.Box(r); break; // (Its corners are round on the Mac.)
                case "Ellipse": on.Oval(r); break;
                case "Diamond": on.Path([new(r.MidX, r.MinY), new(r.MaxX, r.MidY), new(r.MidX, r.MaxY), new(r.MinX, r.MidY)]); break;
                case "Arrow" or "Line" or "Draw":
                    on.Line(s.A, s.B);
                    if (s.Kind != "Arrow") break;
                    var g = Math.Atan2(s.B.Y - s.A.Y, s.B.X - s.A.X);
                    foreach (var d in new[] { 2.6, -2.6 }) on.Line(s.B, new CGPoint(s.B.X + Math.Cos(g + d) * 22, s.B.Y + Math.Sin(g + d) * 22));
                    break;
            }
            if (s.Text.Length == 0) continue;
            if (s.Kind == "Text")
            {
                var lines = s.Text.Split('\n');
                for (var i = 0; i < lines.Length; i++) on.Text(lines[i], s.A.X, s.A.Y - 8 + i * 29, 24);
                continue;
            }
            // Inside a shape the text is in its middle, in as many lines as it needs.
            var rows = Wrapped(s.Text, r.Width - 16);
            for (var i = 0; i < rows.Count; i++) on.Text(rows[i], r.MidX - Canvas.WidthOf(rows[i], 24) / 2, r.MidY - rows.Count * 14.5 + 6 + i * 29, 24);
        }
        return on;
    }
    private static List<string> Wrapped(string text, double width)
    {
        List<string> rows = [];
        foreach (var line in text.Split('\n'))
        {
            var row = "";
            foreach (var word in line.Words())
            {
                if (row.Length > 0 && Canvas.WidthOf(row + " " + word, 24) > width) { rows.Add(row); row = ""; }
                row += (row.Length == 0 ? "" : " ") + word;
            }
            rows.Add(row);
        }
        return rows;
    }

    public CGPoint Cursor = new(900, 800);
    public CGPoint CursorLocation() => Cursor;
    public void ReleaseAll() { }
    public async Task<string?> OpenURL(Uri url, string? app) { await MainActor.Sleep(1); return null; }
    public Task<string?> OpenApp(string named)
    {
        if (Away) { Note($"PULLED THE USER OUT to {named}"); Away = false; }
        return Task.FromResult<string?>(null);
    }

    public void AgentEvent(AgentEvent @event)
    {
        switch (@event)
        {
            case Kitte.Core.AgentEvent.AssistantText(var t): Said.Add(t); Note($"KITTE SAYS: {t}"); break;
            case Kitte.Core.AgentEvent.Following(var on): Note(on ? "following" : "no longer following"); break;
        }
    }
    public Task<ConfirmationDecision> Confirm(ConfirmationRequest request) { Asked.Add(request.Title); return Task.FromResult<ConfirmationDecision>(ConfirmationDecision.Approve.It); }
    public Task<string?> Ask(string question) { Asked.Add(question); Note($"ASKED: {question}"); return Task.FromResult<string?>(null); }
    public void ShowCard(ScreenCard card) => Note($"CARD: {card.Text.First(60)}");
    public void ShowAnnotations(IReadOnlyList<Annotation> annotations, bool clearPrevious, double seconds) { }
    public Task WillPerform(ComputerAction action, CGPoint? at, DisplayInfo display) => Task.CompletedTask;
    public RiskContext RiskContext() => Away ? new("claude.exe", "Claude") : new("chrome.exe", "Google Chrome");
    public IReadOnlyList<Annotation> UserMarks() => [];
    public IReadOnlyList<WindowOwner> WindowOwners() => [Away ? new WindowOwner(Display.Frame, "claude.exe", "Claude") : new WindowOwner(Display.Frame, "chrome.exe", "Google Chrome")];
}
