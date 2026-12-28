namespace Kitte.App;

/// <summary>Finds the window an action lands on, so "did the screen react?" can
/// watch that window instead of the whole display.</summary>
public static class WindowLookup
{
    private readonly record struct Win(nint Id, int Pid, string Class, CGRect Frame, bool Normal, double Alpha, bool SeeThrough)
    {
        public bool IsKitte => Pid == Environment.ProcessId;
    }

    /// <summary>What Windows itself and programs put over the windows (menus, tips, the
    /// Start menu, notifications): layers other than the normal one on the Mac.</summary>
    private static readonly HashSet<string> Layers = new(StringComparer.Ordinal)
    {
        "#32768", "tooltips_class32", "SysShadow", "MsoSplash", "ComboLBox", "DropDown", "Shell_LightDismissOverlay", "ControlCenterWindow",
        "Windows.UI.Core.CoreWindow", "ForegroundStaging", "IME", "MSCTFIME UI", "Xaml_WindowedPopupClass", "Microsoft.UI.Content.PopupWindowSiteBridge",
        "NativeHWNDHost", "Net UI Tool Window", "EdgeUiInputTopWndClass", "EdgeUiInputWndClass",
    };

    private static bool IsNormal(string name, long style, long ex)
    {
        if ((ex & Native.ExAppWindow) != 0 && !Layers.Contains(name)) return true;
        return (ex & (Native.ExToolWindow | Native.ExNoActivate)) == 0 && (style & Native.WsChild) == 0 && !Layers.Contains(name) && !FrontApp.IsTaskbar(name);
    }

    /// <summary>Everything on the screen but the desktop itself, front to back.</summary>
    private static List<Win> Windows()
    {
        var all = new List<Win>();
        Native.EnumWindow each = (window, _) =>
        {
            if (!Native.IsWindowVisible(window) || Native.IsIconic(window) || Native.IsCloaked(window)) return true;
            var name = Native.ClassOf(window);
            if (FrontApp.IsDesktop(name) || Native.FrameOf(window) is not { } frame || frame.Width < 1 || frame.Height < 1) return true;
            var ex = Native.ExStyleOf(window);
            var alpha = (ex & Native.ExLayered) != 0 && Native.GetLayeredWindowAttributes(window, out var key, out var a, out var flags) && (flags & 2) != 0 ? a / 255.0 : 1;
            // The mouse goes through it: an overlay of a recorder or a game bar.
            var through = (ex & (Native.ExTransparent | Native.ExLayered)) == (Native.ExTransparent | Native.ExLayered);
            all.Add(new(window, FrontApp.RealPid(window, name), name, frame, IsNormal(name, Native.StyleOf(window), ex), alpha, through));
            return true;
        };
        Native.EnumWindows(each, 0);
        GC.KeepAlive(each);
        return all;
    }

    private static IEnumerable<Win> Others() => Windows().Where(w => !w.IsKitte && !w.SeeThrough);

    /// <summary>The front normal window that is not Kitte's (below one of Kitte's floating ones).</summary>
    internal static nint? Below() => Others().Where(w => w.Normal && w.Frame is { Width: > 80, Height: > 60 }).Select(w => (nint?)w.Id).FirstOrDefault();

    /// <summary>The windows a user would call windows: those of Alt+Tab, minimised ones and
    /// those on another virtual desktop too, front to back.</summary>
    internal static List<nint> AppWindows()
    {
        var all = new List<nint>();
        Native.EnumWindow each = (window, _) =>
        {
            if (!Native.IsWindowVisible(window) || Native.TitleOf(window).Length == 0) return true;
            var ex = Native.ExStyleOf(window);
            var name = Native.ClassOf(window);
            if (FrontApp.IsDesktop(name) || !IsNormal(name, Native.StyleOf(window), ex)) return true;
            // A dialog belongs to the window that opened it.
            if ((ex & Native.ExAppWindow) == 0 && Native.GetWindow(window, Native.GwOwner) != 0) return true;
            // Hidden by Windows: on another desktop it is still a window; here it is a Store app that sleeps.
            if (Native.IsCloaked(window) && VirtualDesktops.IsOnThisOne(window)) return true;
            all.Add(window);
            return true;
        };
        Native.EnumWindows(each, 0);
        GC.KeepAlive(each);
        return all;
    }

    internal static List<nint> WindowsOf(RunningApp app) => AppWindows().Where(w => FrontApp.Of(w) is { } a && a.IsSame(app)).ToList();

    /// <summary>The normal window under <paramref name="at"/> (global points), widened a little for
    /// popovers and menus near it. Null when the point is on the taskbar, a
    /// menu or another system layer: then the whole screen counts.</summary>
    public static CGRect? FocusRect(CGPoint at)
    {
        foreach (var w in Others())
            if (w.Frame.Contains(at)) return w.Normal ? w.Frame.InsetBy(-60, -60) : null;
        return null;
    }

    /// <summary>The window the user is working in: the front window of the frontmost
    /// app that is not Kitte, exact frame.</summary>
    public static CGRect? WindowInUse() => FrontOne(80, 60);

    private static CGRect? FrontOne(double width, double height)
    {
        if (FrontApp.Current is not { IsKitte: false } front) return null;
        foreach (var w in Others())
            if (w.Normal && w.Frame.Width > width && w.Frame.Height > height && Belongs(w, front)) return w.Frame;
        return null;
    }

    private static bool Belongs(Win w, RunningApp app) => w.Id == app.Window || w.Pid == app.ProcessIdentifier && FrontApp.Of(w.Id) is { } a && a.IsSame(app);

    /// <summary>The normal window that holds <paramref name="containing"/> (not Kitte), exact frame.</summary>
    public static CGRect? Window(CGPoint containing)
    {
        foreach (var w in Others())
            if (w.Normal && w.Frame.Contains(containing) && w.Frame.Width > 80) return w.Frame;
        return null;
    }

    private static Win? Top(CGPoint at)
    {
        foreach (var w in Others())
            if (w.Alpha > 0.05 && w.Frame.Contains(at)) return w;
        return null;
    }

    /// <summary>The app that owns the topmost visible window at <paramref name="at"/> (not Kitte);
    /// the desktop where no window is. (A process id would not do: the desktop,
    /// the taskbar and the file windows share one.)</summary>
    public static RunningApp? Owner(CGPoint at)
    {
        if (Top(at) is { } w) return FrontApp.Of(w.Id);
        var desktop = Native.FindWindowExW(0, 0, "Progman", null);
        return desktop == 0 ? null : FrontApp.Of(desktop);
    }

    /// <summary>The window of another program under the point, for asking its controls.</summary>
    internal static nint WindowAt(CGPoint at) => Top(at)?.Id ?? 0;

    /// <summary>The normal windows on screen but Kitte's, front to back, with their apps.</summary>
    public static List<WindowOwner> Owners()
    {
        var all = new List<WindowOwner>();
        foreach (var w in Others())
        {
            if (!w.Normal || w.Alpha <= 0.05 || w.Frame.Width <= 4 || w.Frame.Height <= 4) continue;
            var app = FrontApp.Of(w.Id);
            all.Add(new(w.Frame, app?.AppId, app?.LocalizedName ?? "another app"));
        }
        return all;
    }

    /// <summary>Whether the app has a regular window on screen.</summary>
    public static bool HasWindow(RunningApp app) => Others().Any(w => w.Normal && w.Frame.Width > 50 && w.Frame.Height > 50 && Belongs(w, app));

    /// <summary>The front window of the frontmost app (keyboard actions land there).</summary>
    public static CGRect? FrontWindowRect() => FrontOne(50, 50)?.InsetBy(-60, -60);

    /// <summary>One window on screen, front to back.</summary>
    /// <param name="Solid">Covers what is behind it (not a see-through overlay).</param>
    public sealed record StackEntry(nint Id, CGRect Frame, bool Solid);

    /// <summary>Every window on screen but Kitte's, front to back.</summary>
    public static List<StackEntry> Stack()
    {
        var screen = CGRect.Null;
        foreach (var m in Native.Monitors()) if (Native.Monitor(m, out var whole, out _, out _, out _)) screen = screen.Union(whole);
        var all = new List<StackEntry>();
        foreach (var w in Windows())
        {
            if (w.IsKitte || w.Frame.Width <= 4 || w.Frame.Height <= 4) continue;
            // Big windows above the normal ones are see-through overlays
            // (other programs' pointer or drawing layers): they hide nothing.
            var overlay = w.SeeThrough || !w.Normal && w.Frame.Area > 0.6 * screen.Area;
            all.Add(new(w.Id, w.Frame, w.Alpha > 0.05 && !overlay));
        }
        return all;
    }

    /// <summary>The normal window (not Kitte) under <paramref name="containing"/>, with its id.</summary>
    public static StackEntry? Entry(CGPoint containing)
    {
        foreach (var w in Others())
        {
            // System layers (see-through full-screen windows, menus) are not
            // what the mark is on: look under them.
            if (!w.Normal || w.Alpha <= 0.05 || !w.Frame.Contains(containing)) continue;
            return w.Frame.Width > 80 ? new(w.Id, w.Frame, true) : null;
        }
        return null;
    }

    /// <summary>The front window of an app (exact frame).</summary>
    public static CGRect? FrontWindow(RunningApp app)
    {
        foreach (var w in Others())
            if (w.Normal && w.Frame.Width > 80 && w.Frame.Height > 60 && Belongs(w, app)) return w.Frame;
        return null;
    }

    /// <summary>Small windows of other programs that are always on top, for the capsule to
    /// stand aside: the volume sign, voice typing, a video in a small window.</summary>
    internal static List<CGRect> AlwaysOnTop(CGRect display) => Windows()
        .Where(w => !w.IsKitte && !w.SeeThrough && w.Alpha > 0.05 && !FrontApp.IsTaskbar(w.Class) && (Native.ExStyleOf(w.Id) & Native.ExTopmost) != 0
            && w.Frame.Intersects(display) && Seat.Counts(w.Frame, display))
        .Select(w => w.Frame).ToList();

    /// <summary>What Windows opened beside the window in front and belongs to it: menus, lists, flyouts.</summary>
    internal static List<nint> PopupsOver(nint window, int pid)
    {
        var all = new List<nint>();
        foreach (var w in Windows())
        {
            if (w.Id == window) break;
            if (w.IsKitte || w.SeeThrough || w.Alpha <= 0.05 || w.Frame.Width < 8 || w.Frame.Height < 8 || w.Class is "tooltips_class32" or "SysShadow" || FrontApp.IsTaskbar(w.Class)) continue;
            var owned = Native.GetAncestor(w.Id, Native.GaRootOwner) == Native.GetAncestor(window, Native.GaRootOwner);
            // Other windows of the same program are not the focus.
            if (w.Class == "#32768" || owned || w.Pid == pid && !w.Normal) all.Add(w.Id);
            if (all.Count == 8) break;
        }
        return all;
    }

    // MARK: The control that has the keyboard

    // UI Automation asks the other program, which may answer slowly or never.
    // So none of these holds the main thread for longer than it says.

    private static readonly Uia.Latest<bool> Secure = new(() => Uia.Focused() is { } e && e.Cached.IsPassword, every: 0.3, within: 1, first: 0.2);
    private static readonly Uia.Latest<CGPoint?> Caret = new(ReadCaret, every: 0.05, within: 0.3);

    /// <summary>True when the focused field is a password field (anywhere: apps or web pages).
    /// The last known answer, asked again in the background for as long as
    /// somebody wants to know; an old kind of field is known at once.</summary>
    public static bool FocusedIsSecure() => ClassicPassword() || Secure.Value;

    /// <summary>The same, asked now (half a second at most).</summary>
    internal static Task<bool> FocusedIsSecureNow() =>
        ClassicPassword() ? Task.FromResult(true) : Uia.Run(() => Uia.Focused() is { } e && e.Cached.IsPassword, 0.5, false);

    private static unsafe Native.GuiThreadInfo Gui()
    {
        var info = new Native.GuiThreadInfo { Size = (uint)sizeof(Native.GuiThreadInfo) };
        var window = Native.GetForegroundWindow();
        return window != 0 && Native.GetGUIThreadInfo(Native.GetWindowThreadProcessId(window, out _), ref info) ? info : default;
    }

    /// <summary>The window that keys go to now (a part of the one in front). 0: none.</summary>
    internal static nint WithKeyboard() => Gui().Focus is var focus && focus != 0 ? focus : Native.GetForegroundWindow();

    private static bool ClassicPassword()
    {
        var focus = Gui().Focus;
        return focus != 0 && Native.ClassOf(focus).Lower().Has("edit") && (Native.StyleOf(focus) & 0x20 /* ES_PASSWORD */) != 0;
    }

    /// <summary>What the focused one-line text field holds (search boxes, forms), or
    /// null when the focus is elsewhere, is a password, or cannot be read.</summary>
    public static string? FocusedFieldText() => Uia.Wait(SelectedText.ReadField, 0.25, null);

    /// <summary>The end of the text caret in the focused field (global points), so
    /// the writing dot can follow the text as it is typed. The last known one.</summary>
    public static CGPoint? CaretPoint() => ClassicCaret() is { } r ? new(r.MidX, r.MidY) : Caret.Value;

    /// <summary>The line the caret stands on: from Windows' own caret, else from the field's text.</summary>
    internal static CGRect? ClassicCaret()
    {
        var info = Gui();
        if (info.Caret == 0) return null;
        var r = info.CaretRect.Cg;
        if (r.Height is <= 1 or >= 200) return null;
        var at = new Native.Point { X = info.CaretRect.Left, Y = info.CaretRect.Top };
        return Native.ClientToScreen(info.Caret, ref at) ? new(at.X, at.Y, Math.Max(1, r.Width), r.Height) : null;
    }

    private static CGPoint? ReadCaret()
    {
        if (Uia.Focused() is not { } e || e.Cached.IsPassword || Uia.CaretLine(e) is not { } line) return null;
        // Right-to-left text ends on the left of its last character; the
        // field's own direction is not exposed, so use the character's script.
        var rtl = line.Text.LastOrDefault(char.IsLetter) is >= '\u0590' and <= '\u08FF';
        return new(rtl ? line.Rect.MinX - 7 : line.Rect.MaxX + 7, line.Rect.MidY);
    }

    /// <summary>The middle of the text field or control that has the keyboard (global points).</summary>
    public static CGPoint? FocusedPoint() => Uia.Wait<CGPoint?>(() =>
    {
        if (Uia.Focused() is not { } e || Uia.Frame(e) is not { } f || f.Width is <= 2 or >= 6000 || f.Height <= 2) return null;
        // A long field: near its start, where typing shows.
        return new(f.Width > 260 ? f.MinX + Math.Min(60, f.Width / 2) : f.MidX, f.MidY);
    }, 0.2, null);

    /// <summary>Where an app's button is on the taskbar (global points); null when it is
    /// not there or the taskbar is hidden.</summary>
    public static async Task<CGPoint?> DockIcon(string named, string? app = null)
    {
        var key = named.Lower();
        foreach (var item in await Uia.Run(ElementReader.TaskbarButtons, 0.5, []))
        {
            var title = item.Name.Lower();
            var byId = app is not null && item.Id is not null && string.Equals(item.Id, app, StringComparison.OrdinalIgnoreCase);
            var byName = title.Length > 0 && (title == key || title.Starts(key + " ") || key.Starts(title + " "));
            if (!byId && !byName) continue;
            var c = item.Frame.Center;
            foreach (var m in Native.Monitors())
                if (Native.Monitor(m, out var whole, out _, out _, out _) && whole.InsetBy(2, 2).Contains(c)) return c;
            return null;
        }
        return null;
    }
}
