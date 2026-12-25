using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Text;

namespace Kitte.App;

/// <summary>Reads the front app's controls (and open menus, dialogs and the taskbar)
/// through UI Automation, so the model can target a button or link by name in
/// any app or web page, including ones it has never seen.</summary>
public sealed class ElementReader : IElementProvider
{
    /// <summary>When the screen last changed (the live view), null without one.</summary>
    public Func<DateTime?>? LastChange { get; set; }
    /// <summary>How many readings done ahead were used (for the log).</summary>
    public int EarlyUsed { get; private set; }
    private (RunningApp App, DateTime StartedAt, Task<UISnapshot?> Reading)? early;

    /// <summary>Reads the controls now, for a task that is probably about to start.</summary>
    public void Prepare()
    {
        if (!MayLook() || FrontApp.Current is not { } front) return;
        early = (front, DateTime.UtcNow, Read());
    }

    public void DropPrepared() => early = null;

    /// <summary>False while the user asked not to look: nothing is read either.</summary>
    public Func<bool> MayLook { get; set; } = () => true;

    public async Task<UISnapshot?> Snapshot()
    {
        if (!MayLook()) return null;
        var snap = await Current();
        if (!MayLook()) return null;
        if (snap is not null) VoiceController.OnScreen = ScreenNames.Pick(snap);
        return snap;
    }

    private async Task<UISnapshot?> Current()
    {
        // A reading done ahead serves once, and only if nothing changed since.
        if (early is { } e)
        {
            early = null;
            var snap = await e.Reading;
            if (snap is not null && EarlyLook.IsCurrent(e.StartedAt, sameApp: FrontApp.Current?.Window == e.App.Window, LastChange?.Invoke()))
            {
                EarlyUsed += 1;
                return snap;
            }
        }
        return await Read();
    }

    private static async Task<UISnapshot?> Read()
    {
        if (FrontApp.Current is not { IsKitte: false } front) return null;
        var read = new Reading(front);
        // The taskbar belongs to another program: both are asked at the same time.
        var taskbar = Uia.Run(TaskbarButtons, 0.7, []);
        // A program that does not answer at all gives what was read until then.
        await Uia.Run(() => { read.Window(); return true; }, 1.2, false);
        var snap = read.Result();
        var items = await taskbar;
        return items.Count == 0 ? snap : snap with { Elements = snap.Elements.Concat(items.Select(i => new UIElement("dock item", i.Name, i.Frame))).ToValueList() };
    }

    public async Task<TextSelection?> Selection()
    {
        if (FrontApp.Current is not { IsKitte: false } front) return null;
        var (known, found) = await Uia.Run(SelectedText.Read, 0.8, (true, null));
        return known ? found : await SelectedText.ThroughClipboard(front);
    }

    // MARK: Reading (off the main thread)

    private static readonly Dictionary<ControlType, string> Roles = new()
    {
        [ControlType.Button] = "button", [ControlType.SplitButton] = "menu button", [ControlType.CheckBox] = "checkbox", [ControlType.RadioButton] = "radio",
        [ControlType.ComboBox] = "popup", [ControlType.Edit] = "text field", [ControlType.Hyperlink] = "link", [ControlType.Slider] = "slider",
        [ControlType.Spinner] = "stepper", [ControlType.MenuItem] = "menu item", [ControlType.TabItem] = "tab", [ControlType.ListItem] = "row",
        [ControlType.DataItem] = "row", [ControlType.TreeItem] = "row", [ControlType.HeaderItem] = "button", [ControlType.Image] = "image", [ControlType.Text] = "text",
    };

    /// <summary>Their own text is already their label.</summary>
    private static readonly HashSet<ControlType> Whole = [ControlType.Button, ControlType.Hyperlink, ControlType.MenuItem, ControlType.ComboBox, ControlType.SplitButton, ControlType.HeaderItem, ControlType.CheckBox, ControlType.RadioButton];
    /// <summary>Bars with a handful of controls: read in one go.</summary>
    private static readonly HashSet<ControlType> Bars = [ControlType.TitleBar, ControlType.MenuBar, ControlType.ToolBar, ControlType.StatusBar];

    private static readonly HashSet<int> Woken = [];

    /// <summary>One reading of the front app. What was found until the time ran out counts.</summary>
    private sealed class Reading(RunningApp app)
    {
        private readonly List<UIElement> elements = [];
        private readonly CacheRequest children = Uia.Request(TreeScope.Element | TreeScope.Children), all = Uia.Request(TreeScope.Element | TreeScope.Descendants);
        private int visited;
        private bool complete = true, finished;
        private string? url;
        private DateTime deadline;

        public UISnapshot Result()
        {
            lock (elements) return new(app.LocalizedName ?? "App", Native.TitleOf(app.Window) is { Length: > 0 } t ? t : null, url, [.. elements], complete && finished);
        }

        public void Window()
        {
            var window = app.Window;
            if (Wake(window, app.ProcessIdentifier)) Thread.Sleep(150);
            deadline = DateTime.UtcNow.AddSeconds(0.6);
            Visit(AutomationElement.FromHandle(window), 0, Native.FrameOf(window), known: false, inside: null);
            // Menus, lists and dialogs that stand outside the window.
            foreach (var popup in WindowLookup.PopupsOver(window, app.ProcessIdentifier))
                try { Visit(AutomationElement.FromHandle(popup), 0, null, known: false, inside: null); }
                catch (Exception e) when (e is ElementNotAvailableException or System.Runtime.InteropServices.COMException) { } // closed meanwhile
            finished = true;
        }

        private void Visit(AutomationElement e, int depth, CGRect? clip, bool known, ControlType? inside, bool whole = false)
        {
            if (visited >= 4000 || DateTime.UtcNow >= deadline) { complete = false; return; }
            if (depth >= 60) return;
            visited += 1;
            if (!known)
            {
                e = e.GetUpdatedCache(children);
                if (e is null) return;
            }
            var c = e.Cached;
            var type = c.ControlType;
            if (depth > 0 && c.IsOffscreen) return; // scrolled out of view
            var f = Uia.Frame(e);
            if (f is { } r && clip is { } bounds && !r.IsEmpty && !r.Intersects(bounds)) return;
            var web = type == ControlType.Document && c.FrameworkId is "Chrome" or "Gecko" or "InternetExplorer" or "WebKit";
            if (web && url is null) url = Uia.Value(e) is { } address && address.Has(":") ? address : null;
            var area = type == ControlType.Document && !web && c.IsKeyboardFocusable;

            if ((area || Roles.ContainsKey(type)) && f is { Width: >= 2, Height: >= 2 } frame)
            {
                var role = area ? "text area" : Roles[type];
                var isField = area || type == ControlType.Edit;
                var label = Uia.Clean(c.Name);
                string? value = null;
                if (c.IsPassword) role = "password field";
                else if (isField || type == ControlType.ComboBox)
                {
                    value = Uia.Value(e, out var readOnly);
                    if (area && value is null) value = Uia.VisibleText(e);
                    // A list one can also write in.
                    if (type == ControlType.ComboBox && value is not null && !readOnly) { role = "combo box"; isField = true; }
                }
                if (label.Length == 0 && Uia.Clean(c.HelpText) is { Length: > 0 } help) label = isField ? "placeholder: " + help : help;
                if (Uia.State(e) is { } on && (type != ControlType.TabItem && type != ControlType.ListItem)) value = on ? "on" : "off";
                if (type == ControlType.MenuItem && inside == ControlType.MenuBar) role = "menu";
                if (type == ControlType.Button && c.ClassName.Has("ToggleSwitch")) role = "switch";
                if (type == ControlType.Edit && !c.IsPassword && (c.AutomationId + " " + c.ClassName).Lower().Has("search")) role = "search field";
                if (type == ControlType.Button && inside == ControlType.TitleBar && c.AutomationId == "Close") { role = "close button"; if (label.Length == 0) label = "close"; }
                if (type == ControlType.Text && Uia.IsHeading(e)) role = "heading";
                // Plain text and images only when they say something short.
                var quiet = type == ControlType.Text && label.CharCount() > 120 || type == ControlType.Image && label.Length == 0;
                if ((label.Length > 0 || isField || c.IsPassword) && !quiet)
                    lock (elements) elements.Add(new(role, label.Length == 0 ? "(empty)" : label, frame, value, c.IsEnabled, c.HasKeyboardFocus));
                if (area || type == ControlType.Edit || type == ControlType.Text || type == ControlType.Image) return;
                if (label.Length > 0 && (Whole.Contains(type) && !Uia.IsOpen(e) || type == ControlType.ListItem && c.ClassName == "UIItem")) return;
            }

            if (!whole)
            {
                // Only now is the program asked for what is inside.
                var bar = Bars.Contains(type);
                if (known || bar) e = e.GetUpdatedCache(bar ? all : children);
                if (e is null) return;
                whole = bar;
            }
            var inner = f is { IsEmpty: false } own && (web || type == ControlType.List || type == ControlType.Tree || type == ControlType.DataGrid || type == ControlType.Pane && c.ClassName.Has("Scroll")) ? clip?.Intersection(own) ?? own : clip;
            foreach (AutomationElement child in e.CachedChildren)
                try { Visit(child, depth + 1, inner, known: true, type, whole); }
                // Gone while reading, or a control that answers with an error: the others are still read.
                catch (Exception x) when (x is ElementNotAvailableException or InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException) { }
        }
    }

    /// <summary>Chromium and Electron build their list of controls only when asked. True the
    /// first time a program is asked.</summary>
    private static bool Wake(nint window, int pid)
    {
        if (!Native.ClassOf(window).Starts("Chrome_WidgetWin")) return false;
        lock (Woken) { if (!Woken.Add(pid)) return false; }
        var pages = new List<nint> { window };
        Native.EnumWindow each = (child, _) => { if (Native.ClassOf(child) == "Chrome_RenderWidgetHostHWND") pages.Add(child); return true; };
        Native.EnumChildWindows(window, each, 0);
        GC.KeepAlive(each);
        // The object id 1 is the sign by which Chromium knows a reader of the screen.
        foreach (var page in pages) Native.SendMessageTimeoutW(page, Native.WmGetObject, 0, 1, 2 /* not when it hangs */, 100, out _);
        return true;
    }

    // MARK: The taskbar

    /// <param name="Name">The app's name, without "2 running windows".</param>
    /// <param name="Id">Its id in the Start menu's list, when it is an app's button.</param>
    internal sealed record TaskbarButton(string Name, string? Id, CGRect Frame);

    /// <summary>Everything that stands on the taskbar, for Kitte's own place in it. Null when it
    /// could not be read. Off the main thread.</summary>
    internal static List<CGRect>? OnTaskbar(nint bar)
    {
        var all = new List<CGRect>();
        using (Uia.Request(TreeScope.Element).Activate())
            foreach (AutomationElement e in AutomationElement.FromHandle(bar).FindAll(TreeScope.Descendants, System.Windows.Automation.Condition.TrueCondition))
            {
                var c = e.Cached;
                // (Only what is pressed or written in: the areas they stand in are larger than they are.)
                if (c.IsOffscreen || c.ControlType != ControlType.Button && c.ControlType != ControlType.SplitButton && c.ControlType != ControlType.Edit && c.ControlType != ControlType.ListItem && c.ControlType != ControlType.MenuItem && c.ControlType != ControlType.CheckBox) continue;
                if (Uia.Frame(e) is { Width: >= 2, Height: >= 2 } frame) all.Add(frame);
            }
        return all.Count == 0 ? null : all;
    }

    /// <summary>The taskbar: open any app by name. Off the main thread.</summary>
    internal static List<TaskbarButton> TaskbarButtons()
    {
        var all = new List<TaskbarButton>();
        var bar = Native.FindWindowExW(0, 0, "Shell_TrayWnd", null);
        if (bar == 0) return all;
        using (Uia.Request(TreeScope.Element).Activate())
            foreach (AutomationElement e in AutomationElement.FromHandle(bar).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)))
            {
                var c = e.Cached;
                var name = Uia.Clean(c.Name);
                if (c.IsOffscreen || name.Length == 0 || Uia.Frame(e) is not { Width: >= 2, Height: >= 2 } frame) continue;
                const string mark = "Appid: ";
                var id = c.AutomationId.Starts(mark) ? c.AutomationId[mark.Length..] : c.ClassName.Has("TaskList") || c.AutomationId.Has("!") ? c.AutomationId : null;
                if (id is { Length: > 0 })
                {
                    var end = name.LastIndexOf(" - ", StringComparison.Ordinal);
                    name = AppLauncher.NameOf(id) ?? (end > 0 ? name[..end] : name);
                }
                else id = null;
                all.Add(new(name, id, frame));
            }
        return all;
    }
}

/// <summary>UI Automation with a time limit. The program that owns a control answers
/// for it, and may do so slowly or never: every question is asked off the main
/// thread, and the asker goes on without the answer when it takes too long.</summary>
internal static class Uia
{
    private static int stuck;

    /// <summary><paramref name="otherwise"/>: when it fails or takes longer than <paramref name="limit"/> seconds.</summary>
    public static async Task<T> Run<T>(Func<T> ask, double limit, T otherwise)
    {
        // Many questions without an answer: a program hangs, and more would only pile up.
        if (Volatile.Read(ref stuck) >= 12) return otherwise;
        var asked = Asked(ask, otherwise);
        return await Task.WhenAny(asked, Task.Delay(TimeSpan.FromSeconds(limit))) == asked ? await asked : otherwise;
    }

    /// <summary>The same for who cannot await. Holds the caller for at most <paramref name="limit"/> seconds.</summary>
    public static T Wait<T>(Func<T> ask, double limit, T otherwise)
    {
        if (Volatile.Read(ref stuck) >= 12) return otherwise;
        var asked = Asked(ask, otherwise);
        return asked.Wait(TimeSpan.FromSeconds(limit)) ? asked.Result : otherwise;
    }

    private static Task<T> Asked<T>(Func<T> ask, T otherwise)
    {
        Interlocked.Increment(ref stuck);
        return Task.Run(() =>
        {
            try { return ask(); }
            // Programs answer with whatever they like: an error of theirs is no answer.
            catch (Exception) { return otherwise; }
            finally { Interlocked.Decrement(ref stuck); }
        });
    }

    /// <summary>An answer that is asked again in the background for as long as somebody
    /// wants to know it, so that reading it never waits.</summary>
    /// <param name="every">Seconds between questions.</param>
    /// <param name="within">Nobody asked for so long: it stops.</param>
    /// <param name="first">How long the first asker may wait.</param>
    public sealed class Latest<T>(Func<T> ask, double every, double within, double first = 0)
    {
        private readonly object gate = new();
        private readonly T none = default!;
        private T value = default!;
        private DateTime wanted;
        private bool running;
        private volatile bool slow;
        /// <summary>Once in a second is enough: Kitte only rests in sight.</summary>
        public bool Slow { get => slow; set => slow = value; }

        public T Value
        {
            get
            {
                Task<T>? now = null;
                lock (gate)
                {
                    wanted = DateTime.UtcNow;
                    if (running) return value;
                    running = true;
                    value = none;
                    now = Asked(ask, none);
                }
                _ = Follow(now);
                if (first > 0 && now.Wait(TimeSpan.FromSeconds(first))) return now.Result;
                lock (gate) return value;
            }
        }

        private async Task Follow(Task<T> now)
        {
            while (true)
            {
                var got = await now.ConfigureAwait(false);
                lock (gate)
                {
                    value = got;
                    if ((DateTime.UtcNow - wanted).TotalSeconds > (slow ? Math.Max(within, 4) : within)) { running = false; return; }
                }
                await Task.Delay(TimeSpan.FromSeconds(slow ? Math.Max(every, 1) : every)).ConfigureAwait(false);
                now = Asked(ask, none);
            }
        }
    }

    // MARK: Questions (off the main thread)

    /// <summary>Everything a reading needs, in one answer. Never what a field holds: that is
    /// asked for by itself, and not of a password.</summary>
    public static CacheRequest Request(TreeScope scope)
    {
        var r = new CacheRequest { TreeScope = scope, TreeFilter = Automation.ControlViewCondition, AutomationElementMode = AutomationElementMode.Full };
        foreach (var p in new[]
        {
            AutomationElement.ControlTypeProperty, AutomationElement.NameProperty, AutomationElement.BoundingRectangleProperty, AutomationElement.IsOffscreenProperty,
            AutomationElement.IsEnabledProperty, AutomationElement.IsPasswordProperty, AutomationElement.HasKeyboardFocusProperty, AutomationElement.IsKeyboardFocusableProperty,
            AutomationElement.AutomationIdProperty, AutomationElement.ClassNameProperty, AutomationElement.FrameworkIdProperty, AutomationElement.HelpTextProperty,
            AutomationElement.HeadingLevelProperty, AutomationElement.ProcessIdProperty,
            TogglePattern.ToggleStateProperty, SelectionItemPattern.IsSelectedProperty, ExpandCollapsePattern.ExpandCollapseStateProperty,
        }) r.Add(p);
        return r;
    }

    /// <summary>The control that has the keyboard, outside Kitte.</summary>
    public static AutomationElement? Focused()
    {
        using (Request(TreeScope.Element).Activate())
            return AutomationElement.FocusedElement is { } e && e.Cached.ProcessId != Environment.ProcessId ? e : null;
    }

    public static CGRect? Frame(AutomationElement e)
    {
        var r = e.Cached.BoundingRectangle;
        return r.IsEmpty || double.IsInfinity(r.Width) || double.IsNaN(r.X) ? null : new CGRect(r.X, r.Y, r.Width, r.Height);
    }

    public static string? Value(AutomationElement e) => Value(e, out _);

    /// <summary>What a field holds. Null when it does not say, and always for a password.</summary>
    public static string? Value(AutomationElement e, out bool readOnly)
    {
        readOnly = true;
        if (e.Cached.IsPassword || !e.TryGetCurrentPattern(ValuePattern.Pattern, out var p) || p is not ValuePattern v) return null;
        var now = v.Current;
        readOnly = now.IsReadOnly;
        return Clean(now.Value);
    }

    /// <summary>The first lines of a large field that has no single value (an editor, a document).</summary>
    public static string? VisibleText(AutomationElement e)
    {
        if (e.Cached.IsPassword || !e.TryGetCurrentPattern(TextPattern.Pattern, out var p) || p is not TextPattern t) return null;
        return t.GetVisibleRanges().FirstOrDefault() is { } first ? Clean(first.GetText(200)) : null;
    }

    /// <summary>On or off, for what can be; null for the rest.</summary>
    public static bool? State(AutomationElement e) =>
        e.GetCachedPropertyValue(TogglePattern.ToggleStateProperty, true) is ToggleState t ? t == ToggleState.On
        : e.Cached.ControlType == ControlType.RadioButton && e.GetCachedPropertyValue(SelectionItemPattern.IsSelectedProperty, true) is bool on ? on : null;

    /// <summary>Its menu or list is open, inside it.</summary>
    public static bool IsOpen(AutomationElement e) => e.GetCachedPropertyValue(ExpandCollapsePattern.ExpandCollapseStateProperty, true) is ExpandCollapseState.Expanded;

    public static bool IsHeading(AutomationElement e) => e.GetCachedPropertyValue(AutomationElement.HeadingLevelProperty, true) is AutomationHeadingLevel and not AutomationHeadingLevel.None;

    /// <summary>The last character before the caret and where it stands. For an empty field,
    /// the caret's own place when the program tells it.</summary>
    public static (CGRect Rect, string Text)? CaretLine(AutomationElement e)
    {
        if (!e.TryGetCurrentPattern(TextPattern.Pattern, out var p) || p is not TextPattern t || t.SupportedTextSelection == SupportedTextSelection.None) return null;
        if (t.GetSelection() is not { Length: > 0 } marked) return null;
        var end = marked[^1].Clone();
        // From the end of what is selected, one character back.
        end.MoveEndpointByRange(TextPatternRangeEndpoint.Start, end, TextPatternRangeEndpoint.End);
        if (end.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -1) == 0) end.ExpandToEnclosingUnit(TextUnit.Character);
        return end.GetBoundingRectangles() is { Length: > 0 } rects && rects[^1] is { IsEmpty: false } r ? (new CGRect(r.X, r.Y, r.Width, r.Height), end.GetText(4)) : null;
    }

    /// <summary>Without the marks of direction that programs put around names.</summary>
    public static string Clean(string? s) => string.IsNullOrEmpty(s) ? "" : new string([.. s.Where(c => c is not ('\u200E' or '\u200F' or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069') or '\uFEFF'))]).Trim();
}
