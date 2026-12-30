using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Input;
using Microsoft.Win32;

namespace Kitte.App;

/// <summary>Opens, brings forward and closes programs, opens addresses, chooses from
/// menus: what <c>AppModel</c> asks for on behalf of the brain. Main thread;
/// whatever may take time runs beside it. Each returns null when it worked,
/// else a sentence for the brain.</summary>
public static class AppLauncher
{
    private static AppModel? Model => AppDelegate.Shared?.Model;
    private static Task Glide(CGPoint? to, string label) => Model?.GlideCursor(to, label) ?? Task.CompletedTask;
    private static void ShowClick() => Model?.OverlayModel.Click();

    /// <summary>The strip the taskbar keeps on a display (global points), when it is shown.</summary>
    public static CGRect? DockFrame()
    {
        foreach (var monitor in Native.Monitors().OrderByDescending(m => Native.Monitor(m, out _, out _, out var main, out _) && main))
        {
            if (!Native.Monitor(monitor, out var f, out var v, out _, out _)) continue;
            if (f.MaxY - v.MaxY > 8) return new(f.MinX, v.MaxY, f.Width, f.MaxY - v.MaxY);
            if (v.MinY - f.MinY > 8) return new(f.MinX, f.MinY, f.Width, v.MinY - f.MinY);
            if (v.MinX - f.MinX > 8) return new(f.MinX, f.MinY, v.MinX - f.MinX, f.Height);
            if (f.MaxX - v.MaxX > 8) return new(v.MaxX, f.MinY, f.MaxX - v.MaxX, f.Height);
        }
        return null;
    }

    /// <summary>A program's name for people by its id in the Start menu's list. Never waits:
    /// null until the list was read.</summary>
    public static string? NameOf(string id) => StartMenu.NameOf(id);

    // MARK: Opening

    public static async Task<string?> OpenApp(string named)
    {
        var name = named.Trim();
        if (name.Length == 0) return "No app name.";
        var (running, item) = await Task.Run(async () =>
        {
            await StartMenu.Ready();
            var found = StartMenu.Find(name);
            var open = RunningApp(name) ?? (found is null ? null : FrontApp.RunningApps().FirstOrDefault(a => StartMenu.IsOf(a, found)));
            // A window's program in that list: opening it once more works like its button.
            return (open, found ?? (open is null ? null : StartMenu.ItemOf(open)));
        });
        var shown = running?.LocalizedName ?? item?.Name ?? name;
        await Glide(await WindowLookup.DockIcon(shown, item?.Id ?? running?.UserModelId), Say($"פותח את {shown}", $"Opening {shown}"));
        ShowClick();

        // Already running: bring its window to the front.
        if (running is not null)
        {
            if (Native.IsHungAppWindow(running.Window)) return $"{shown} does not respond right now: it cannot come to the front. Tell the user.";
            await Task.Run(() => BringForward(FrontMost(running), harder: false));
            if (await WaitUntilFront(a => a.IsSame(running), orGiveUpAfter: FrontWait.Ignored)) return null;
            // Windows did not let it come forward (it only flashes the button): the other ways, and wait again.
            await Task.Run(() => BringForward(FrontMost(running), harder: true));
            if (await WaitUntilFront(a => a.IsSame(running))) return null;
            var front = FrontApp.Current?.LocalizedName ?? "another app";
            return $"{shown} did not come to the front ({front} is still in front): keys now would go to {front}. Click {shown}'s window or its taskbar button, then look.";
        }

        var file = item is null ? await Task.Run(() => StartMenu.ProgramFile(name)) : null;
        if (item is null && file is null) return $"No app named \"{name}\" was found. Try its English name, or look in the Start menu.";
        var before = WindowLookup.AppWindows().ToHashSet();
        try { await Task.Run(() => { if (item is not null) Launch(item); else Shell(file!); }); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or COMException or InvalidOperationException or System.IO.IOException)
        {
            return $"Could not open {shown}: {e.Message}";
        }
        // (Its first window may belong to another process: a new window in front is it.)
        if (await WaitUntilFront(a => item is not null && StartMenu.IsOf(a, item) || !before.Contains(a.Window) && a.AppId is not ("desktop" or "taskbar"), justLaunched: true, before: before)) return null;
        return $"{shown} opened but is not in front yet ({FrontApp.Current?.LocalizedName ?? "another app"} is): look before typing.";
    }

    private static void Launch(StartMenu.Item item)
    {
        GetTheRight();
        // Store apps by their id; the rest, and when that fails, as a click in the Start menu does.
        if (!item.Id.Has("!") || !StartMenu.Activate(item.Id)) Shell(@"shell:AppsFolder\" + item.Id);
    }

    private static void Shell(string what)
    {
        GetTheRight();
        using var _ = Process.Start(new ProcessStartInfo(what) { UseShellExecute = true });
    }

    /// <summary>Its window that was used last, minimised ones last.</summary>
    private static nint FrontMost(RunningApp app)
    {
        var all = WindowLookup.WindowsOf(app);
        return all.Where(w => !Native.IsIconic(w)).Append(all.FirstOrDefault()).FirstOrDefault(w => w != 0) is var w and not 0 ? w : app.Window;
    }

    /// <summary>Typing before the app is in front would land in whatever was there
    /// before: wait (up to 3 s) until it is frontmost with a window on screen.</summary>
    /// <param name="before">The windows from before it was started: a new one that stays behind is brought forward.</param>
    private static async Task<bool> WaitUntilFront(Func<RunningApp, bool> isIt, bool justLaunched = false, double? orGiveUpAfter = null, HashSet<nint>? before = null)
    {
        var start = DateTime.UtcNow;
        DateTime? front = null;
        static double Since(DateTime t) => (DateTime.UtcNow - t).TotalSeconds;
        for (var i = 0; i < 60; i++)
        {
            var now = FrontApp.Current is { IsKitte: false } f && isIt(f) ? f : null;
            front = now is null ? null : front ?? DateTime.UtcNow;
            var hasWindow = now is not null && WindowLookup.HasWindow(now);
            var since = front is { } at ? Since(at) : (double?)null;
            // (Asked only when it matters: the question itself takes time.)
            var windows = now is not null && !hasWindow && since >= 0.6 ? WindowLookup.WindowsOf(now).Count : (int?)null;
            if (FrontWait.Ready(since, hasWindow, launched: now is not null && !Native.IsHungAppWindow(now.Window), windows, justLaunched))
            {
                VoiceLog.Write($"in front after {Since(start).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)} s{(hasWindow ? "" : ", no window")}");
                return true;
            }
            if (front is null && orGiveUpAfter is { } patience && Since(start) >= patience)
            {
                VoiceLog.Write("request to come forward ignored");
                return false;
            }
            // It has a window, but behind the others or minimised.
            if (front is null && i is 12 or 40 && before is not null && WindowLookup.AppWindows().FirstOrDefault(w => !before.Contains(w)) is var made and not 0)
                await Task.Run(() => BringForward(made, harder: i == 40));
            await MainActor.Sleep(0.05);
        }
        return FrontApp.Current is { IsKitte: false } last && isIt(last);
    }

    // MARK: To the front

    /// <summary>Windows lets only the program with the latest input bring windows forward.
    /// An input of Kitte's own that does nothing makes it that one; what Kitte
    /// starts may then come forward too.</summary>
    private static void GetTheRight()
    {
        try { InputController.Post(new Native.Input { Type = Native.InputMouse, Data = new() { Mouse = new() { Extra = InputController.Marker } } }); }
        catch (InputError) { }
        Native.AllowSetForegroundWindow(uint.MaxValue); // ASFW_ANY
    }

    /// <summary>Restores it when minimised (its desktop comes with it) and asks for the front.
    /// Off the main thread: a window of a program that hangs could hold this up.</summary>
    internal static void BringForward(nint window, bool harder)
    {
        if (window == 0 || Native.IsHungAppWindow(window)) return;
        if (Native.IsIconic(window)) Native.ShowWindowAsync(window, Native.SwRestore);
        // A question it has open is what can take the keyboard.
        var target = Native.GetLastActivePopup(window) is var popup and not 0 && Native.IsWindowVisible(popup) ? popup : window;
        bool Front() => Native.GetForegroundWindow() is var now && (now == target || now == window);
        GetTheRight();
        Native.SetForegroundWindow(target);
        if (Front() || !harder) return;

        // While an Alt key is down Windows allows it. (Another key, one that
        // means nothing, keeps the Alt from opening a menu.)
        if (!InputController.UserHolds(Modifiers.Alt | Modifiers.Control | Modifiers.Shift | Modifiers.Win))
        {
            try
            {
                InputController.Post(Key(0x12, 0), Key(0xE8, 0), Key(0xE8, Native.KeyUp));
                Native.SetForegroundWindow(target);
            }
            catch (InputError) { }
            finally { try { InputController.Post(Key(0x12, Native.KeyUp)); } catch (InputError) { } }
            if (Front()) return;
        }
        // As part of the program in front.
        var other = Native.GetForegroundWindow();
        uint mine = Native.GetCurrentThreadId(), its = other == 0 || Native.IsHungAppWindow(other) ? 0 : Native.GetWindowThreadProcessId(other, out _);
        if (its != 0 && its != mine && Native.AttachThreadInput(mine, its, true))
            try
            {
                Native.BringWindowToTop(target);
                Native.SetForegroundWindow(target);
            }
            finally { Native.AttachThreadInput(mine, its, false); }
        if (!Front()) Native.SwitchToThisWindow(target, true);
    }

    private static Native.Input Key(ushort key, uint flags) => new() { Type = Native.InputKeyboard, Data = new() { Key = new() { Key = key, Flags = flags, Extra = InputController.Marker } } };

    // MARK: Running programs

    /// <summary>A program with a window by the name a person gives it: its name in Hebrew or
    /// English, its file name, or another name it is known by.</summary>
    internal static RunningApp? RunningApp(string named)
    {
        var key = StartMenu.Key(named);
        if (key.Length == 0) return null;
        var apps = FrontApp.RunningApps();
        // (Web apps share the browser's file: they go by their own name only.)
        static string File(RunningApp a) => a.UserModelId is { } id && id.Has("_crx_") ? "" : StartMenu.Key(a.AppId ?? "");
        static string Name(RunningApp a) => StartMenu.Key(a.LocalizedName ?? "");
        if (apps.FirstOrDefault(a => Name(a) == key) is { } exact) return exact;
        if (apps.FirstOrDefault(a => File(a) == key) is { } byFile) return byFile;
        if (StartMenu.OtherNames(key) is { } names && apps.FirstOrDefault(a => names.Contains(Name(a)) || names.Contains(File(a))) is { } known) return known;
        return key.CharCount() >= 4 ? apps.FirstOrDefault(a => Name(a).Has(key)) : null;
    }

    public static RiskContext? RunningAppContext(string named) => RunningApp(named)?.Context;

    // MARK: Closing

    /// <summary>Asks its windows to close, as their X does: never by force. (A PC has no
    /// "quit" for a program apart from its windows; some go on by the clock.)</summary>
    public static async Task<string?> QuitApp(string named)
    {
        if (RunningApp(named) is not { } app) return $"{named} is not running (it has no open window).";
        var name = app.LocalizedName ?? named;
        if (Native.IsAboveKitte(app.ProcessIdentifier)) return $"{name} runs as administrator, so Windows does not let Kitte close it. Only the user can; do not work around it. Tell them.";
        // To the window's close button (or its taskbar button).
        CGPoint? close = null;
        if (WindowLookup.FrontWindow(app) is { } r)
        {
            var scale = Native.UiScaleOf(Native.MonitorFromPoint(new() { X = (int)r.MidX, Y = (int)r.MidY }, 2));
            // In a right-to-left Windows it is on the left.
            var mirrored = (Native.ExStyleOf(app.Window) & 0x400000 /* WS_EX_LAYOUTRTL */) != 0;
            close = new(mirrored ? r.MinX + 23 * scale : r.MaxX - 23 * scale, r.MinY + 16 * scale);
        }
        await Glide(close ?? await WindowLookup.DockIcon(name, app.UserModelId), Say($"סוגר את {name}", $"Closing {name}"));
        ShowClick();
        var windows = WindowLookup.WindowsOf(app);
        foreach (var window in windows)
            // One that is disabled waits for the answer to a question of its own.
            if (Native.IsWindowEnabled(window)) Native.PostMessageW(window, Native.WmClose, 0, 0);
        bool Open(nint w) => Native.IsWindow(w) && Native.IsWindowVisible(w) && !(Native.IsCloaked(w) && VirtualDesktops.IsOnThisOne(w));
        for (var i = 0; i < 40 && windows.Any(Open); i++) await MainActor.Sleep(0.05);
        var left = windows.FirstOrDefault(Open);
        if (left == 0) return null;
        // What it asks should be seen.
        await Task.Run(() => BringForward(left, harder: false));
        return $"{name} did not close yet: it is probably asking about unsaved work. Look at the screenshot; ask the user before choosing Delete or Don't Save.";
    }

    // MARK: Addresses

    private static readonly string[] Browsers = ["chrome.exe", "msedge.exe", "firefox.exe", "brave.exe", "opera.exe", "vivaldi.exe", "launcher.exe", "arc.exe", "chromium.exe", "iexplore.exe"];

    public static async Task<string?> OpenURL(Uri url, string? app)
    {
        // Anything else could start a program or a file.
        if (!url.IsAbsoluteUri || url.Scheme is not ("http" or "https")) return "Only http and https addresses can be opened.";
        var host = url.IdnHost;
        // To the address bar of the browser in front, else the middle of the screen.
        CGPoint? bar = null;
        if (WindowLookup.WindowInUse() is { } w)
        {
            var scale = Native.UiScaleOf(Native.MonitorFromPoint(new() { X = (int)w.MidX, Y = (int)w.MidY }, 2));
            bar = new(w.MinX + Math.Min(320 * scale, w.Width / 2), w.MinY + 60 * scale);
        }
        await Glide(bar, Say($"פותח {(host.Length == 0 ? "כתובת" : host)}", $"Opening {(host.Length == 0 ? "a page" : host)}"));
        ShowClick();
        string? browser;
        try
        {
            browser = await Task.Run(() =>
            {
                if (app is { Length: > 0 } && NamedBrowser(app) is { } path)
                {
                    GetTheRight();
                    var start = new ProcessStartInfo(path) { UseShellExecute = false };
                    start.ArgumentList.Add(url.AbsoluteUri);
                    using var _ = Process.Start(start);
                    return System.IO.Path.GetFileName(path).Lower();
                }
                Shell(url.AbsoluteUri);
                return DefaultBrowser();
            });
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or System.IO.IOException)
        {
            return $"Could not open {url.AbsoluteUri}: {e.Message}";
        }
        // A browser that already runs may open the page behind the window in front.
        if (browser is null) return null;
        bool IsIt(RunningApp a) => a.AppId == browser;
        if (!await WaitUntilFront(IsIt, orGiveUpAfter: 0.7) && FrontApp.RunningApps().FirstOrDefault(IsIt) is { } open)
        {
            await Task.Run(() => BringForward(FrontMost(open), harder: true));
            await WaitUntilFront(IsIt, orGiveUpAfter: 0.7);
        }
        return null;
    }

    /// <summary>Only a program that is known to be a browser gets an address.</summary>
    private static string? NamedBrowser(string app)
    {
        var key = StartMenu.Key(app);
        var names = StartMenu.OtherNames(key);
        foreach (var exe in Browsers)
        {
            var bare = exe[..^4];
            if ((bare == key || names?.Contains(bare) == true) && StartMenu.AppPath(exe) is { } path) return path;
        }
        return null;
    }

    /// <summary>The file name of the browser the user chose in Windows.</summary>
    private static string? DefaultBrowser()
    {
        try
        {
            if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice", "ProgId", null) is not string id) return null;
            using var key = Registry.ClassesRoot.OpenSubKey(id + @"\shell\open\command");
            if (key?.GetValue(null) is not string command) return null;
            var path = command.Starts("\"") ? command[1..].Parts("\"")[0] : command.Parts(" ")[0];
            return System.IO.Path.GetFileName(path).Lower() is { Length: > 0 } file ? file : null;
        }
        catch (Exception) { return null; }
    }

    // MARK: Menus

    private sealed record Entry(AutomationElement Element, string Name, CGRect? Frame, bool Enabled);

    /// <summary>Through UI Automation: a menu bar where the program has one, else the tabs of a ribbon.</summary>
    public static async Task<string?> ChooseMenu(IReadOnlyList<string> path)
    {
        if (path.Count == 0) return "No menu was named.";
        if (FrontApp.Current is not { IsKitte: false, AppId: not ("desktop" or "taskbar") } app) return "No app is in front.";
        var name = app.LocalizedName ?? "The app";
        if (Native.IsAboveKitte(app.ProcessIdentifier)) return $"{name} runs as administrator, so Windows does not let Kitte use its menus. Only the user can; tell them.";
        var (items, ribbon) = await Uia.Run(() => MenuBar(app.Window), 1.5, ([], false));
        if (items.Count == 0) return $"{name} has no menu bar. Click its own buttons instead.";
        Entry? opened = null;
        async Task Close()
        {
            if (opened is not { } top || ribbon) return;
            await Uia.Run(() => { if (top.Element.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var p)) ((ExpandCollapsePattern)p).Collapse(); return true; }, 0.5, false);
        }
        for (var i = 0; i < path.Count; i++)
        {
            var key = Plain(path[i]);
            var item = items.FirstOrDefault(e => Plain(e.Name) == key) ?? (key.Length == 0 ? null : items.FirstOrDefault(e => Plain(e.Name).Has(key)));
            if (item is null)
            {
                await Close();
                return $"No \"{path[i]}\" in this menu. Items: {items.Select(e => e.Name.Parts("\t")[0]).Take(30).Joined(", ")}";
            }
            if (!item.Enabled)
            {
                await Close();
                return $"\"{path[i]}\" is greyed out (not available now).";
            }
            if (Model is { Settings.ShowAgentCursor: true } model && item.Frame is { Width: > 0 } frame)
            {
                model.OverlayModel.MoveCursor(frame.Center, from: model.CursorHome, label: path[i]);
                await MainActor.Sleep(0.22);
            }
            if (i == path.Count - 1)
            {
                ShowClick();
                // A question that opens may hold the answer back until it is closed: that is success.
                if (await Uia.Run(() => Choose(item.Element), 1, true)) return null;
                await Close();
                return $"\"{path[i]}\" could not be chosen this way: click it.";
            }
            var before = WindowLookup.PopupsOver(app.Window, app.ProcessIdentifier);
            if (!await Uia.Run(() => Open(item.Element), 1, true))
            {
                await Close();
                return $"\"{path[i]}\" could not be opened this way: click it.";
            }
            opened ??= item;
            await MainActor.Sleep(0.25);
            var inRibbon = ribbon;
            items = await Uia.Run(() => inRibbon && item.Frame is { } tab && !IsMenu(item) ? RibbonItems(app.Window, tab) : Inside(app, item.Element, before), 1.2, []);
        }
        return null;
    }

    /// <summary>"שמור בשם…", "Save &amp;As...", "Save\tCtrl+S": only the words.</summary>
    private static string Plain(string t) => Uia.Clean(t.Parts("\t")[0]).Lower().With("…", "").With("...", "").With("&", "").Trim();

    private static bool IsMenu(Entry e) => e.Element.Cached.ControlType is var t && (t == ControlType.MenuItem || t == ControlType.SplitButton || t == ControlType.ComboBox);

    private static (List<Entry> Items, bool Ribbon) MenuBar(nint window)
    {
        using var _ = Uia.Request(TreeScope.Element).Activate();
        var top = AutomationElement.FromHandle(window);
        foreach (AutomationElement bar in top.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuBar)))
        {
            // The small menu of the window itself (move, minimise, close).
            if (bar.Cached.AutomationId.Has("SystemMenuBar") || bar.Cached.IsOffscreen) continue;
            if (Entries(bar.FindAll(TreeScope.Children, MenuItems)) is { Count: > 1 } items) return (items, false);
        }
        var tabs = new List<Entry>();
        foreach (var e in Entries(top.FindAll(TreeScope.Descendants, new OrCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TabItem), new PropertyCondition(AutomationElement.AutomationIdProperty, "FileTabButton")))))
            if (e.Element.Cached.ClassName.Has("Ribbon") || e.Element.Cached.AutomationId == "FileTabButton") tabs.Add(e);
        return (tabs, true);
    }

    private static readonly PropertyCondition MenuItems = new(AutomationElement.ControlTypeProperty, ControlType.MenuItem);

    private static List<Entry> Entries(AutomationElementCollection found)
    {
        var all = new List<Entry>();
        foreach (AutomationElement e in found)
            if (Uia.Clean(e.Cached.Name) is { Length: > 0 } name) all.Add(new(e, name, Uia.Frame(e), e.Cached.IsEnabled));
        return all;
    }

    /// <summary>The items of the menu (or submenu) that has just opened: inside the item, or in a window of its own.</summary>
    private static List<Entry> Inside(RunningApp app, AutomationElement item, List<nint> before)
    {
        using var _ = Uia.Request(TreeScope.Element).Activate();
        if (Entries(item.FindAll(TreeScope.Descendants, MenuItems)) is { Count: > 0 } own) return own;
        var popups = WindowLookup.PopupsOver(app.Window, app.ProcessIdentifier);
        foreach (var popup in popups.Where(p => !before.Contains(p)).Concat(popups.Where(before.Contains)))
            try { if (Entries(AutomationElement.FromHandle(popup).FindAll(TreeScope.Descendants, MenuItems)) is { Count: > 0 } items) return items; }
            catch (ElementNotAvailableException) { } // closed meanwhile
        return [];
    }

    /// <summary>What stands on the ribbon under a tab.</summary>
    private static List<Entry> RibbonItems(nint window, CGRect tab)
    {
        using var _ = Uia.Request(TreeScope.Element).Activate();
        var kinds = new[] { ControlType.Button, ControlType.SplitButton, ControlType.MenuItem, ControlType.CheckBox, ControlType.ComboBox }
            .Select(Condition (t) => new PropertyCondition(AutomationElement.ControlTypeProperty, t)).ToArray();
        // About six rows of its tabs high.
        var bottom = tab.MaxY + 6 * tab.Height;
        return Entries(AutomationElement.FromHandle(window).FindAll(TreeScope.Descendants, new OrCondition(kinds)))
            .Where(e => e.Frame is { } f && f.MinY >= tab.MaxY - 4 && f.MaxY <= bottom).ToList();
    }

    /// <summary>Opens a menu, or turns to a tab of the ribbon.</summary>
    private static bool Open(AutomationElement e)
    {
        try
        {
            if (e.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var p) && ((ExpandCollapsePattern)p).Current.ExpandCollapseState != ExpandCollapseState.LeafNode) ((ExpandCollapsePattern)p).Expand();
            else if (e.TryGetCurrentPattern(SelectionItemPattern.Pattern, out p)) ((SelectionItemPattern)p).Select();
            else if (e.TryGetCurrentPattern(InvokePattern.Pattern, out p)) ((InvokePattern)p).Invoke();
            else return false;
            return true;
        }
        catch (Exception x) when (x is ElementNotAvailableException or ElementNotEnabledException or InvalidOperationException or COMException) { return false; }
    }

    private static bool Choose(AutomationElement e)
    {
        try
        {
            if (e.TryGetCurrentPattern(InvokePattern.Pattern, out var p)) ((InvokePattern)p).Invoke();
            else if (e.TryGetCurrentPattern(TogglePattern.Pattern, out p)) ((TogglePattern)p).Toggle();
            else return Open(e);
            return true;
        }
        catch (Exception x) when (x is ElementNotAvailableException or ElementNotEnabledException or InvalidOperationException or COMException) { return false; }
    }

    // MARK: What a program can do

    /// <summary>Its menus as they are, without opening them; in a program without any, the buttons that show in its window.</summary>
    public static async Task<string> Commands(string? find)
    {
        if (FrontApp.Current is not { IsKitte: false, AppId: not ("desktop" or "taskbar") } app) return "No app is in front.";
        var name = app.LocalizedName ?? "The app";
        var menus = await Uia.Run(() => WrittenMenus(app.Window), 1.5, []);
        if (menus.Count == 0) menus = await Uia.Run(() => ShownCommands(app.Window), 4, []);
        return MenuList.Text(name, menus, find);
    }

    private static List<MenuList.Menu> WrittenMenus(nint window)
    {
        List<MenuList.Menu> menus = [];
        if (Native.GetMenu(window) is not (var bar and not 0)) return menus;
        var end = DateTime.UtcNow.AddSeconds(1.3);
        for (var i = 0; i < Math.Min(Native.GetMenuItemCount(bar), 40) && DateTime.UtcNow < end; i++)
        {
            var title = MenuList.Name(Native.MenuWords(bar, i));
            if (title.Length == 0) continue;
            List<MenuList.Item> items = [];
            if (Native.GetSubMenu(bar, i) is var inside and not 0) Read(inside, [], items, 0);
            menus.Add(new(title, items));
        }
        // (Titles alone say too little: some programs fill a menu only when it opens.)
        return menus.Any(m => m.Items.Count > 0) ? menus : [];

        void Read(nint menu, List<string> above, List<MenuList.Item> items, int depth)
        {
            for (var i = 0; i < Native.GetMenuItemCount(menu) && items.Count < 250 && DateTime.UtcNow < end; i++)
            {
                var state = Native.GetMenuState(menu, (uint)i, Native.MfByPosition);
                var inside = Native.GetSubMenu(menu, i);
                // The words of one the program draws itself are not there to read.
                // (With a submenu that part of the state is its number of items.)
                if (state == uint.MaxValue || inside == 0 && (state & (Native.MfOwnerDrawn | Native.MfSeparator)) != 0) continue;
                // (What is off now, a program often says only when the menu opens.)
                if (MenuList.Item.Written(above, Native.MenuWords(menu, i), true) is not { } item) continue;
                if (inside != 0 && depth < 3) Read(inside, [.. item.Path], items, depth + 1);
                else items.Add(item);
            }
        }
    }

    private static List<MenuList.Menu> ShownCommands(nint window)
    {
        var request = Uia.Request(TreeScope.Element);
        request.Add(AutomationElement.AcceleratorKeyProperty);
        using var _ = request.Activate();
        var kinds = new Dictionary<ControlType, string>
        {
            [ControlType.MenuItem] = "Menus", [ControlType.TabItem] = "Tabs", [ControlType.Button] = "Buttons", [ControlType.SplitButton] = "Buttons",
            [ControlType.RadioButton] = "Buttons", [ControlType.CheckBox] = "Buttons", [ControlType.ComboBox] = "Buttons",
        };
        // In one pass: a large window takes long enough as it is.
        var found = AutomationElement.FromHandle(window).FindAll(TreeScope.Descendants, new OrCondition(
            [.. kinds.Keys.Append(ControlType.Document).Select(t => new PropertyCondition(AutomationElement.ControlTypeProperty, t))])).Cast<AutomationElement>().ToList();
        // What is inside a page or a document is not the program's own.
        var pages = found.Where(e => e.Cached.ControlType == ControlType.Document).Select(Uia.Frame).OfType<CGRect>().ToList();
        List<MenuList.Menu> all = [];
        foreach (var group in found.Where(e => kinds.ContainsKey(e.Cached.ControlType) && !e.Cached.IsOffscreen).GroupBy(e => kinds[e.Cached.ControlType]))
        {
            var items = group.Where(e => Uia.Frame(e) is not { } f || !pages.Any(p => p.Contains(f.Center)))
                .Select(e => new MenuList.Item([Uia.Clean(e.Cached.Name).First(60)], Uia.Clean(e.Cached.AcceleratorKey), e.Cached.IsEnabled))
                .Where(i => i.Path[0].Length > 0).DistinctBy(i => i.Path[0]).Take(150).ToList();
            if (items.Count > 0) all.Add(new(group.Key, items));
        }
        return all;
    }

    // MARK: A part of the screen to the clipboard

    public static async Task<string?> CopyScreenArea(CGRect rect)
    {
        // Visibly mark the area: the cursor goes corner to corner and a frame shows.
        if (Model is { Settings.ShowAgentCursor: true } model)
        {
            model.OverlayModel.MoveCursor(rect.Origin, from: model.CursorHome, label: Say("מסמן אזור", "Selecting an area"));
            await MainActor.Sleep(0.25);
            model.ShowAnnotations([new Annotation(AnnotationKind.Rect, [rect.Origin, new CGPoint(rect.MaxX, rect.MaxY)], colorHex: "#3A7BFF")], clearPrevious: true, seconds: 2);
            model.OverlayModel.MoveCursor(new CGPoint(rect.MaxX, rect.MaxY), from: model.CursorHome, label: Say("מסמן אזור", "Selecting an area"));
            await MainActor.Sleep(0.45);
        }
        try
        {
            var image = await new ScreenCapturer().CaptureImage(rect);
            var png = await ScreenCapturer.FileOf(image, quality: null);
            var dib = await Task.Run(() => Dib(image));
            // Real data (not a promise), so it stays on the clipboard whatever happens to Kitte.
            if (!await UserClipboard.SetPicture(png, dib)) return "Could not copy the area: another program is using the clipboard. Try once more.";
            ShowClick();
            return null;
        }
        catch (CaptureError e) { return $"Could not copy the area: {e.Message}"; }
    }

    /// <summary>What older programs paste (CF_DIB): a header, then rows from the bottom,
    /// three bytes a pixel, each row filled up to four.</summary>
    private static byte[] Dib(ScreenImage image)
    {
        int stride = (image.Width * 3 + 3) / 4 * 4, size = stride * image.Height;
        var all = new byte[40 + size];
        BitConverter.TryWriteBytes(all.AsSpan(0), 40);
        BitConverter.TryWriteBytes(all.AsSpan(4), image.Width);
        BitConverter.TryWriteBytes(all.AsSpan(8), image.Height);
        BitConverter.TryWriteBytes(all.AsSpan(12), (short)1);
        BitConverter.TryWriteBytes(all.AsSpan(14), (short)24);
        BitConverter.TryWriteBytes(all.AsSpan(20), size);
        for (var y = 0; y < image.Height; y++)
        {
            int from = y * image.Width * 4, to = 40 + (image.Height - 1 - y) * stride;
            for (var x = 0; x < image.Width; x++, from += 4, to += 3)
            {
                all[to] = image.Pixels[from];
                all[to + 1] = image.Pixels[from + 1];
                all[to + 2] = image.Pixels[from + 2];
            }
        }
        return all;
    }

    // MARK: The keyboard

    /// <summary>Keys must reach the app being worked in. One of Kitte's own windows can
    /// still hold the keyboard (its line to write in was open).</summary>
    public static async Task GiveBackKeyboard()
    {
        var mine = Native.GetForegroundWindow();
        if (mine == 0 || Native.PidOf(mine) != Environment.ProcessId || (Native.ExStyleOf(mine) & Native.ExToolWindow) == 0) return;
        VoiceLog.Write("Kitte's own window had the keyboard: giving it back");
        Keyboard.ClearFocus();
        if (WindowLookup.Below() is { } below) await Task.Run(() => BringForward(below, harder: true));
        await MainActor.Sleep(0.06);
    }

    public static async Task<bool?> TypingMissed(string text)
    {
        if (await Missed() != true) return null;
        // A slow app: look once more before saying so.
        await MainActor.Sleep(0.35);
        if (await Missed() != true) return null;
        VoiceLog.Write("typed text is not in the focused field");
        return true;

        async Task<bool?> Missed() => TypingCheck.Missed(text, await Task.Run(WindowLookup.FocusedFieldText));
    }

    // MARK: The name of what is at a point

    private static readonly HashSet<ControlType> Pressable =
        [ControlType.Button, ControlType.Hyperlink, ControlType.MenuItem, ControlType.SplitButton, ControlType.ComboBox, ControlType.CheckBox, ControlType.RadioButton];

    /// <summary>The name of the button or link at a point: the control itself or, for text
    /// inside a button, the nearest pressable parent. Kitte's own windows step
    /// aside for the click, so they do not count: then the window under them is
    /// asked. Holds the caller for 0.35 s at most.</summary>
    public static string? Label(CGPoint at, RunningApp? app = null) => Uia.Wait(() =>
    {
        var point = new Native.Point { X = (int)Math.Floor(at.X), Y = (int)Math.Floor(at.Y) };
        var top = Native.WindowFromPoint(point);
        using var _ = Uia.Request(TreeScope.Element).Activate();
        AutomationElement? e;
        if (top != 0 && Native.PidOf(top) != Environment.ProcessId) e = AutomationElement.FromPoint(new System.Windows.Point(point.X, point.Y));
        else
        {
            var under = WindowLookup.WindowAt(at) is var w and not 0 ? w : app is { IsKitte: false } a ? a.Window : 0;
            e = under == 0 ? null : Deepest(AutomationElement.FromHandle(under), at);
        }
        string? fallback = null;
        for (var i = 0; i < 4 && e is not null; i++)
        {
            var name = Uia.Clean(e.Cached.Name) is { Length: > 0 } n ? n : null;
            if (Pressable.Contains(e.Cached.ControlType)) return name ?? fallback;
            fallback ??= name;
            e = TreeWalker.ControlViewWalker.GetParent(e, CacheRequest.Current);
        }
        return null;
    }, 0.35, null);

    private static AutomationElement Deepest(AutomationElement e, CGPoint at)
    {
        for (var depth = 0; depth < 40; depth++)
        {
            AutomationElement? inside = null;
            var smallest = double.MaxValue;
            foreach (AutomationElement child in e.FindAll(TreeScope.Children, Condition.TrueCondition))
                if (!child.Cached.IsOffscreen && Uia.Frame(child) is { } f && f.Contains(at) && f.Area < smallest) { smallest = f.Area; inside = child; }
            if (inside is null) break;
            e = inside;
        }
        return e;
    }
}

/// <summary>The programs of this PC as the Start menu lists them (<c>shell:AppsFolder</c>):
/// ordinary ones and those of the Store, by the names Windows shows in its own language.</summary>
internal static class StartMenu
{
    /// <param name="Id">Its AppUserModelID: "Chrome", "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", or a path that begins with a folder's GUID.</param>
    internal sealed record Item(string Name, string Id);

    private static readonly object Gate = new();
    private static List<Item> items = [];
    private static Dictionary<string, string> names = new(StringComparer.OrdinalIgnoreCase);
    private static DateTime readAt = DateTime.MinValue;
    private static Task? reading;

    /// <summary>Reads the list anew when it is older than a minute. A first reading is waited for (3 s at most).</summary>
    public static async Task Ready()
    {
        Task task;
        bool known;
        lock (Gate)
        {
            known = items.Count > 0;
            if (known && (DateTime.UtcNow - readAt).TotalSeconds < 60) return;
            task = Refresh();
        }
        await Task.WhenAny(task, Task.Delay(known ? 600 : 3000)).ConfigureAwait(false);
    }

    private static Task Refresh()
    {
        if (reading is { IsCompleted: false } now) return now;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // The shell's own objects want a thread of the old kind.
        var thread = new Thread(() =>
        {
            try
            {
                var all = Read();
                lock (Gate)
                {
                    readAt = DateTime.UtcNow;
                    if (all.Count > 0)
                    {
                        items = all;
                        var byId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var i in all) byId.TryAdd(i.Id, i.Name);
                        names = byId;
                    }
                }
            }
            catch (Exception) { lock (Gate) readAt = DateTime.UtcNow; }
            finally { done.TrySetResult(); }
        }) { IsBackground = true, Name = "Kitte: programs" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return reading = done.Task;
    }

    public static string? NameOf(string id)
    {
        lock (Gate)
        {
            if (names.TryGetValue(id, out var name)) return name;
            if ((DateTime.UtcNow - readAt).TotalSeconds > 60) _ = Refresh();
            return null;
        }
    }

    // MARK: By name

    /// <summary>"Notepad.exe" and " notepad " are the same.</summary>
    public static string Key(string name)
    {
        var key = Uia.Clean(name).Lower();
        return key.Ends(".exe") ? key[..^4] : key.Ends(".lnk") ? key[..^4] : key;
    }

    /// <summary>Everyday programs under all the names people and brains give them. A Hebrew
    /// Windows lists some in Hebrew and some in English, so each group also has
    /// the English name, the file and a piece of the id.</summary>
    private static readonly string[][] Groups =
    [
        ["chrome", "google chrome", "כרום", "גוגל כרום"],
        ["msedge", "edge", "microsoft edge", "אדג׳", "אדג'", "מיקרוסופט אדג'"],
        ["firefox", "mozilla firefox", "פיירפוקס"],
        ["brave", "brave browser"],
        ["opera", "opera browser", "אופרה"],
        ["winword", "word", "microsoft word", "וורד", "מיקרוסופט וורד"],
        ["excel", "microsoft excel", "אקסל"],
        ["powerpnt", "powerpoint", "microsoft powerpoint", "פאוורפוינט", "פאוור פוינט", "מצגות"],
        ["outlook", "olk", "microsoft outlook", "outlook (classic)", "outlook (new)", "אאוטלוק"],
        ["onenote", "microsoft onenote", "וואן נוט"],
        ["ms-teams", "teams", "microsoft teams", "msteams", "טימס"],
        ["windowscalculator", "calculator", "calc", "calculatorapp", "מחשבון"],
        ["windowsnotepad", "notepad", "פנקס רשימות", "פנקס הרשימות"],
        ["windows.explorer", "file explorer", "explorer", "windows explorer", "finder", "files", "סייר הקבצים", "סייר קבצים", "סייר", "קבצים"],
        ["immersivecontrolpanel", "settings", "windows settings", "system settings", "systemsettings", "הגדרות", "הגדרות windows"],
        ["controlpanel", "control panel", "לוח הבקרה", "לוח בקרה"],
        ["microsoft.paint", "paint", "mspaint", "ms paint", "צייר"],
        ["windows.photos", "photos", "microsoft photos", "תמונות"],
        ["windowscamera", "camera", "מצלמה"],
        ["windowsalarms", "clock", "alarms & clock", "alarms", "שעון", "שעונים מעוררים", "שעון מעורר"],
        ["windowscommunicationsapps", "calendar", "mail and calendar", "לוח שנה"],
        ["windowsstore", "microsoft store", "store", "winstore.app", "app store", "חנות", "חנות microsoft", "החנות"],
        ["screensketch", "snipping tool", "snippingtool", "snip & sketch", "כלי החיתוך", "כלי חיתוך"],
        ["taskmgr", "task manager", "taskmanager", "activity monitor", "מנהל המשימות", "מנהל משימות"],
        ["windowsterminal", "terminal", "windows terminal", "מסוף", "טרמינל"],
        ["cmd", "command prompt", "שורת הפקודה", "שורת פקודה"],
        ["powershell", "windows powershell", "pwsh"],
        ["stickynotes", "sticky notes", "microsoft.notes", "notes", "פתקים", "פתקיות", "פתקים דביקים"],
        ["zunemusic", "media player", "windows media player", "נגן המדיה", "נגן מדיה"],
        ["zunevideo", "movies & tv", "films & tv", "סרטים וטלוויזיה"],
        ["windowssoundrecorder", "sound recorder", "voice recorder", "מקליט הקול", "מקליט"],
        ["windowsmaps", "maps", "מפות"],
        ["bingweather", "weather", "מזג אוויר", "מזג האוויר"],
        ["todos", "microsoft to do", "to do", "משימות"],
        ["copilot", "microsoft copilot"],
        ["spotify", "ספוטיפיי"],
        ["whatsapp", "whatsapp desktop", "ווטסאפ", "וואטסאפ", "וואטסאפ ווב"],
        ["telegram", "telegram desktop", "טלגרם"],
        ["zoom", "zoom workplace", "zoom meetings", "זום"],
        ["code", "visual studio code", "vs code", "vscode"],
        ["discord", "דיסקורד"],
        ["slack", "סלאק"],
        ["notepad++"],
        ["acrobat", "adobe acrobat", "adobe reader", "acrord32", "אקרובט"],
    ];

    /// <summary>The other names of the same program, null when it is not a known one.</summary>
    public static string[]? OtherNames(string key) => Groups.FirstOrDefault(g => g.Contains(key));

    public static Item? Find(string name)
    {
        var key = Key(name);
        if (key.Length == 0) return null;
        List<Item> all;
        lock (Gate) all = items;
        if (all.FirstOrDefault(i => Key(i.Name) == key) is { } exact) return exact;
        if (OtherNames(key) is { } others)
        {
            // In the group's own order: the names before the pieces of an id.
            foreach (var other in others.Skip(1)) if (all.FirstOrDefault(i => Key(i.Name) == other) is { } known) return known;
            if (all.FirstOrDefault(i => !IsAddress(i.Id) && IdHas(i.Id, others[0])) is { } byId) return byId;
        }
        if (all.FirstOrDefault(i => FileOf(i.Id) == key) is { } byFile) return byFile;
        if (AppPath(key + ".exe") is not null) return null; // the registry knows it exactly (ProgramFile)
        // Part of a name: the shortest that has it. (A menu also lists how to remove a program.)
        var usual = all.Where(i => !IsAddress(i.Id) && !Key(i.Name).Has("uninstall") && !Key(i.Name).Has("הסרת")).ToList();
        if (usual.Where(i => Words(Key(i.Name), key)).MinBy(i => i.Name.Length) is { } word) return word;
        return key.CharCount() >= 3 ? usual.Where(i => Key(i.Name).Has(key)).MinBy(i => i.Name.Length) : null;
    }

    /// <summary>The name stands in it as whole words.</summary>
    private static bool Words(string name, string key) => (" " + name + " ").Has(" " + key + " ");
    /// <summary>A web page or a help file that a program put in the Start menu.</summary>
    private static bool IsAddress(string id) => id.Has("://") || id.Lower() is var l && (l.Ends(".chm") || l.Ends(".url") || l.Ends(".html") || l.Ends(".htm") || l.Ends(".txt") || l.Ends(".pdf"));
    /// <summary>A whole piece of the id, not letters in the middle of a word ("code" in "Barcode").</summary>
    private static bool IdHas(string id, string piece)
    {
        var text = id.Lower();
        for (var at = text.IndexOf(piece, StringComparison.Ordinal); at >= 0; at = text.IndexOf(piece, at + 1, StringComparison.Ordinal))
            if ((at == 0 || !char.IsLetterOrDigit(text[at - 1])) && (at + piece.Length == text.Length || !char.IsLetterOrDigit(text[at + piece.Length]))) return true;
        return false;
    }
    private static string? FileOf(string id) => id.Lower() is var l && l.Ends(".exe") ? Key(l[(l.LastIndexOf('\\') + 1)..]) : null;

    /// <summary>The window's program is this one of the list.</summary>
    public static bool IsOf(RunningApp app, Item item)
    {
        if (app.UserModelId is { } id && string.Equals(id, item.Id, StringComparison.OrdinalIgnoreCase)) return true;
        if (app.UserModelId?.Has("_crx_") == true || item.Id.Has("_crx_")) return false;
        var file = Key(app.AppId ?? "");
        if (file.Length == 0) return false;
        // Several Store apps may share one frame: only their id tells them apart.
        if (file is "applicationframehost" or "javaw") return false;
        return FileOf(item.Id) == file || Key(item.Name) == file || OtherNames(Key(item.Name))?.Contains(file) == true || !item.Id.Has("!") && IdHas(item.Id, file);
    }

    public static Item? ItemOf(RunningApp app)
    {
        lock (Gate) return items.FirstOrDefault(i => string.Equals(i.Id, app.UserModelId, StringComparison.OrdinalIgnoreCase)) ?? items.FirstOrDefault(i => IsOf(app, i));
    }

    /// <summary>A program that is registered but not in the Start menu.</summary>
    public static string? ProgramFile(string name)
    {
        var key = Key(name);
        foreach (var one in (OtherNames(key) ?? []).Prepend(key)) if (AppPath(one + ".exe") is { } path) return path;
        return null;
    }

    /// <summary>The registry's list by which Windows' own "Run" finds programs.</summary>
    public static string? AppPath(string file)
    {
        if (file.IndexOfAny(['\\', '/', ':', '*', '?', '"']) >= 0) return null;
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
            try
            {
                using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + file);
                if (key?.GetValue(null) is string { Length: > 0 } path && Environment.ExpandEnvironmentVariables(path.Trim().Trim('"')) is var full && System.IO.File.Exists(full)) return full;
            }
            catch (Exception) { }
        return null;
    }

    // MARK: The shell

    private static unsafe List<Item> Read()
    {
        var all = new List<Item>();
        nint folder = 0, list = 0;
        try
        {
            var asItem = new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"); // IShellItem
            Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName("shell:AppsFolder", 0, &asItem, &folder));
            var inside = new Guid("94f60519-2850-4924-aa5a-d15e84868039"); // BHID_EnumItems
            var asList = new Guid("70629033-e363-4a28-a567-0db78006e6d7"); // IEnumShellItems
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint, Guid*, Guid*, nint*, int>)(*(nint**)folder)[3])(folder, 0, &inside, &asList, &list));
            var next = (delegate* unmanaged[Stdcall]<nint, uint, nint*, uint*, int>)(*(nint**)list)[3];
            while (all.Count < 5000)
            {
                nint one = 0;
                uint got = 0;
                if (next(list, 1, &one, &got) != 0 || got == 0 || one == 0) break;
                try { if (Named(one, 0) is { } name && Named(one, 0x80018001 /* SIGDN_PARENTRELATIVEPARSING */) is { } id) all.Add(new(Uia.Clean(name), id)); }
                finally { Marshal.Release(one); }
            }
        }
        finally
        {
            if (list != 0) Marshal.Release(list);
            if (folder != 0) Marshal.Release(folder);
        }
        return all;
    }

    private static unsafe string? Named(nint item, uint how)
    {
        nint text = 0;
        if (((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)(*(nint**)item)[5])(item, how, &text) < 0 || text == 0) return null;
        try { return Marshal.PtrToStringUni(text) is { Length: > 0 } s ? s : null; }
        finally { Marshal.FreeCoTaskMem(text); }
    }

    /// <summary>Starts a Store app, or brings it forward when it runs. Off the main thread.</summary>
    public static unsafe bool Activate(string id)
    {
        var manager = new Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C"); // ApplicationActivationManager
        var iid = new Guid("2e941141-7f97-4756-ba1d-9decde894a3d");
        nint made = 0;
        if (CoCreateInstance(&manager, 0, 4 /* CLSCTX_LOCAL_SERVER */, &iid, &made) < 0 && CoCreateInstance(&manager, 0, 1 /* in process */, &iid, &made) < 0 || made == 0) return false;
        try
        {
            _ = CoAllowSetForegroundWindow(made, 0);
            uint pid = 0;
            fixed (char* text = id) return ((delegate* unmanaged[Stdcall]<nint, char*, char*, int, uint*, int>)(*(nint**)made)[3])(made, text, null, 0, &pid) >= 0;
        }
        finally { Marshal.Release(made); }
    }

    [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern unsafe int SHCreateItemFromParsingName(string name, nint context, Guid* iid, nint* item);
    [DllImport("ole32.dll", ExactSpelling = true)] internal static extern unsafe int CoCreateInstance(Guid* what, nint outer, uint where, Guid* iid, nint* made);
    [DllImport("ole32.dll", ExactSpelling = true)] private static extern int CoAllowSetForegroundWindow(nint thing, nint reserved);
}

/// <summary>Windows' virtual desktops (Win+Tab).</summary>
internal static class VirtualDesktops
{
    /// <summary>True also when Windows does not say.</summary>
    public static unsafe bool IsOnThisOne(nint window)
    {
        var manager = new Guid("aa509086-5ca9-4c25-8f95-589d3c07b48a");
        var iid = new Guid("a5cd92ff-29be-454c-8d04-d82879fb3f1b"); // IVirtualDesktopManager
        nint made = 0;
        if (StartMenu.CoCreateInstance(&manager, 0, 1 /* in process */, &iid, &made) < 0 || made == 0) return true;
        try
        {
            var here = 1;
            return ((delegate* unmanaged[Stdcall]<nint, nint, int*, int>)(*(nint**)made)[3])(made, window, &here) < 0 || here != 0;
        }
        finally { Marshal.Release(made); }
    }
}
