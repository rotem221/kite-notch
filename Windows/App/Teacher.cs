namespace Kitte.App;

/// <summary>"תראה איך אני עושה את זה": notes what the user does (which app, which
/// button, which keys) until they say they are done. Kitte itself writes none of
/// it down; the lesson goes to the brain like any request. Nothing from
/// password fields or from apps Kitte never looks at. Nothing here runs
/// when the user is not showing something. Main thread.</summary>
public sealed class Teacher(string topic)
{
    public Demonstration Demo { get; } = new(topic);
    private readonly List<ImagePayload> pictures = [];
    public IReadOnlyList<ImagePayload> Pictures => pictures;
    /// <summary>Too long, or too many steps.</summary>
    public Action? OnFull { get; set; }
    /// <summary>Not to be noted: a password field, a blocked app.</summary>
    public Func<RiskContext, bool>? IsPrivate { get; set; }
    public Func<CGPoint, Task<ImagePayload?>>? Picture { get; set; }

    private IDisposable? monitor;
    private Job? timer;
    private readonly List<Task> naming = [];

    public void SetTopic(string topic) { if (topic.Length > 0) Demo.Topic = topic; }

    public void Start()
    {
        monitor = UserInput.Listen(Heard);
        Foreground.Watch();
        Foreground.Changed += FrontChanged;
        timer = Job.After(Demonstration.MaxMinutes * 60, () => OnFull?.Invoke());
        if (FrontApp.Current is { IsKitte: false, LocalizedName: { } name }) Add(new Demonstration.Act.App(name), app: name);
    }

    public void Stop()
    {
        monitor?.Dispose();
        monitor = null;
        Foreground.Changed -= FrontChanged;
        timer?.Cancel();
        timer = null;
    }

    /// <summary>The last steps and the names of their controls may still be on their way.
    /// One that does not come (the program did not answer) is left out.</summary>
    public async Task Settle()
    {
        var limit = DateTime.UtcNow.AddSeconds(3);
        while ((working || naming.Exists(t => !t.IsCompleted)) && DateTime.UtcNow < limit) await MainActor.Sleep(0.03);
    }

    public void Said(string text) => Demo.Add(new Demonstration.Act.Said(text));

    private int Add(Demonstration.Act act, string? app = null, string? window = null)
    {
        var step = Demo.Add(act, app, window);
        if (Demo.IsFull) OnFull?.Invoke();
        return step;
    }

    // MARK: What happened, in order

    // Whether the keyboard is in a password field takes a moment to ask, and
    // what comes meanwhile must not overtake it.

    /// <param name="App">Where it was done, as things stood at that moment.</param>
    private sealed record Moment(HandEvent? Event, RunningApp? App, string Text = "");
    private readonly Queue<Moment> waiting = new();
    private bool working;

    private void FrontChanged()
    {
        // (The taskbar and Alt+Tab are only the way to another program.)
        if (Foreground.Window is var now && now != 0 && !Foreground.IsKitte(now) && FrontApp.Of(now) is { AppId: not "taskbar" } app) Take(new(null, app));
    }

    private void Heard(HandEvent e)
    {
        if (e.Kind == HandKind.Drag) return;
        // A click belongs to the window under it: its app may not be in front yet.
        var app = e.Kind is HandKind.LeftDown or HandKind.RightDown or HandKind.MiddleDown ? WindowLookup.Owner(e.At) ?? FrontApp.Current : FrontApp.Current;
        // (What a key writes depends on the language that is on at this moment.)
        Take(new(e, app, e.Kind == HandKind.KeyDown ? e.Text : ""));
    }

    private void Take(Moment moment)
    {
        waiting.Enqueue(moment);
        if (working) return;
        working = true;
        _ = MainActor.Start(async () =>
        {
            try { while (waiting.TryDequeue(out var next)) await Note(next); }
            finally { working = false; }
        });
    }

    private (int Step, CGPoint At)? down;
    private (CGPoint At, uint Time, int Count) lastClick;

    /// <summary>1, 2 or 3: by the time and the distance Windows itself uses.</summary>
    private int ClickCount(HandEvent e)
    {
        var near = Math.Abs(e.At.X - lastClick.At.X) * 2 <= Native.GetSystemMetrics(36) && Math.Abs(e.At.Y - lastClick.At.Y) * 2 <= Native.GetSystemMetrics(37); // SM_CXDOUBLECLK, SM_CYDOUBLECLK
        var count = lastClick.Count > 0 && near && unchecked(e.Time - lastClick.Time) <= Native.GetDoubleClickTime() ? lastClick.Count + 1 : 1;
        lastClick = (e.At, e.Time, count);
        return count;
    }

    private async Task Note(Moment moment)
    {
        var title = moment.App?.LocalizedName;
        if (moment.Event is not { } e)
        {
            if (title is not null) Add(new Demonstration.Act.App(title), app: title);
            return;
        }
        var clicks = e.Kind == HandKind.LeftDown ? ClickCount(e) : 1;
        if (WindowLookup.FocusedIsSecure() || IsPrivate?.Invoke(moment.App?.Context ?? new RiskContext()) == true) { Demo.Add(Demonstration.Act.Hidden.It); return; }
        switch (e.Kind)
        {
            case HandKind.LeftDown or HandKind.RightDown:
                var step = Add(e.Kind == HandKind.RightDown ? Demonstration.Act.RightClick.It : new Demonstration.Act.Click(clicks), app: title);
                if (e.Kind == HandKind.LeftDown) down = (step, e.At);
                if (clicks <= 1) Name(step, e.At, moment.App);
                break;
            case HandKind.LeftUp:
                if (down is { } d && e.At.DistanceTo(d.At) > 12) Demo.TurnToDrag(d.Step);
                down = null;
                break;
            case HandKind.Wheel or HandKind.HorizontalWheel:
                if (e.Delta != 0) Add(new Demonstration.Act.Scroll(e.Kind == HandKind.HorizontalWheel ? "sideways" : e.Delta > 0 ? "up" : "down"), app: title);
                break;
            case HandKind.KeyDown:
                await Key(e, moment.Text, title);
                break;
        }
    }

    private static readonly Dictionary<ushort, string> Named = new()
    {
        [0x0D] = "Enter", [0x09] = "Tab", [0x1B] = "Esc", [0x08] = "Backspace", [0x2E] = "Delete", [0x2D] = "Insert",
        [0x25] = "Left arrow", [0x27] = "Right arrow", [0x26] = "Up arrow", [0x28] = "Down arrow",
        [0x24] = "Home", [0x23] = "End", [0x21] = "Page Up", [0x22] = "Page Down", [0x2C] = "Print Screen", [0x5D] = "Menu key", [0x13] = "Pause",
    };

    private async Task Key(HandEvent e, string text, string? app)
    {
        var mods = e.Modifiers;
        // The right Alt key counts as Ctrl+Alt and writes a sign (€, ₪): that is typing.
        if (e.AltGr && text.Length > 0) mods &= ~(Modifiers.Control | Modifiers.Alt);
        var name = Named.GetValueOrDefault(e.Key) ?? (e.Key is >= 0x70 and <= 0x87 ? "F" + (e.Key - 0x6F).Plain() : null);
        if (e.Key == 0x08 && mods.IsEmpty() && Demo.TakeBackLetter()) return;
        if (name is not null || (mods & (Modifiers.Control | Modifiers.Alt | Modifiers.Win)) != 0)
        {
            // The letter on the key, whatever language is on (Ctrl+ב is Ctrl+C).
            var letter = name ?? (e.Key == 0x20 ? "Space" : KeyMap.Names.GetValueOrDefault(e.Key)) ?? (text.Length > 0 ? text : "?");
            if (letter.CharCount() == 1) letter = letter.Upper();
            Add(new Demonstration.Act.Keys(mods.IsEmpty() ? letter : mods.DisplayString() + "+" + letter, 1), app: app);
        }
        else if (text.Length > 0)
        {
            // The first letter in a field: is it a password one?
            var goesOn = Demo.Steps is [.., { Act: Demonstration.Act.Typed } last] && last.App == app;
            if (!goesOn && await WindowLookup.FocusedIsSecureNow()) { Demo.Add(Demonstration.Act.Hidden.It); return; }
            Add(new Demonstration.Act.Typed(text), app: app);
        }
    }

    /// <summary>The control under a click, asked off the main thread so the user's own
    /// work is never held up. One without a name gets a small picture instead.</summary>
    private void Name(int step, CGPoint at, RunningApp? app)
    {
        naming.RemoveAll(t => t.IsCompleted);
        naming.Add(MainActor.Start(async () =>
        {
            if (await Task.Run(() => AppLauncher.Label(at, app)) is { } label) { Demo.SetTarget(label, of: step); return; }
            if (pictures.Count >= Demonstration.MaxPictures || IsPrivate?.Invoke(app?.Context ?? new RiskContext()) == true || Picture is not { } take || await take(at) is not { } picture) return;
            if (pictures.Count >= Demonstration.MaxPictures) return;
            pictures.Add(picture);
            Demo.SetPicture(pictures.Count, of: step);
        }));
    }
}

/// <summary>Latin names of the letter and digit keys by their place on the keyboard.</summary>
internal static class KeyMap
{
    public static readonly IReadOnlyDictionary<ushort, string> Names = "abcdefghijklmnopqrstuvwxyz0123456789-=[];',./\\`"
        .Select(c => (Name: c.ToString(), Code: KeyMapping.KeyCode(c.ToString()))).Where(k => k.Code is not null).ToDictionary(k => k.Code!.Value, k => k.Name);
}
