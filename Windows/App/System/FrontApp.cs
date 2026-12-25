using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Kitte.App;

/// <summary>A program with a window, as the user sees it: what
/// <c>NSRunningApplication</c> is on the Mac. The file windows, the desktop and
/// the taskbar are one process but three of these, told apart by the window.
/// A Store app stands inside a frame that belongs to Windows
/// (<c>ApplicationFrameHost</c>): this is the program itself, not the frame.</summary>
public sealed record RunningApp
{
    internal nint Window { get; init; }
    public int ProcessIdentifier { get; init; }
    /// <summary>The program's file name in lower case, or "desktop" / "taskbar".</summary>
    public string? AppId { get; init; }
    /// <summary>Its name for people ("Google Chrome", "מחשבון").</summary>
    public string? LocalizedName { get; init; }
    public string? Path { get; init; }
    /// <summary>Its id in the Start menu's list, when the window or the process says one.</summary>
    internal string? UserModelId { get; init; }

    public bool IsKitte => ProcessIdentifier == Environment.ProcessId;
    /// <summary>Where a risk is judged.</summary>
    public RiskContext Context => new(AppId, LocalizedName);

    /// <summary>The same program to the user, whichever window or process it is. (Web apps
    /// installed from a browser share its file, and differ by their id.)</summary>
    internal bool IsSame(RunningApp other) => AppId == other.AppId && WebApp == other.WebApp && (AppId != "javaw.exe" || ProcessIdentifier == other.ProcessIdentifier);
    private string? WebApp => UserModelId is { } id && id.Has("_crx_") ? id : null;
}

/// <summary>The app in front, and which program a window belongs to. Quick, and safe
/// from any thread.</summary>
public static class FrontApp
{
    /// <summary>The app the user works in. When one of Kitte's floating windows has the
    /// keyboard (the line to write in), it is the one below it, as on the Mac,
    /// where such a window never makes Kitte the app in front. With Kitte's own
    /// settings open it is Kitte. Null: nothing is in front.</summary>
    public static RunningApp? Current
    {
        get
        {
            var window = Native.GetForegroundWindow();
            if (window != 0) window = Native.GetAncestor(window, Native.GaRoot) is var root and not 0 ? root : window;
            var mine = window != 0 && Native.PidOf(window) == Environment.ProcessId;
            if (window == 0 || mine && (Native.ExStyleOf(window) & Native.ExToolWindow) != 0)
                return WindowLookup.Below() is { } below ? Of(below) : Desktop;
            return Of(window);
        }
    }

    public static RiskContext Context() => Current?.Context ?? new RiskContext();

    /// <summary>The app a click at <paramref name="at"/> lands in (the taskbar or another
    /// window rather than the app in front), with the name of the button there.</summary>
    public static RiskContext Context(CGPoint? at)
    {
        if (at is not { } point || WindowLookup.Owner(point) is not { } app) return Context();
        return app.Context with { TargetLabel = AppLauncher.Label(point, app) };
    }

    public static RiskContext Context(RunningApp app) => app.Context;

    /// <summary>Every program with a window of its own (minimised ones too), front to back, once each.</summary>
    public static List<RunningApp> RunningApps()
    {
        var all = new List<RunningApp>();
        foreach (var window in WindowLookup.AppWindows())
            if (Of(window) is { IsKitte: false, AppId: not ("desktop" or "taskbar") } app && !all.Any(app.IsSame)) all.Add(app);
        return all;
    }

    private static RunningApp? Desktop
    {
        get
        {
            var window = Native.FindWindowExW(0, 0, "Progman", null);
            return window == 0 ? null : Of(window);
        }
    }

    // MARK: Whose window is it

    private static readonly HashSet<string> DesktopClasses = new(StringComparer.Ordinal) { "Progman", "WorkerW" };
    private static readonly HashSet<string> TaskbarClasses = new(StringComparer.Ordinal)
    {
        "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland",
        "TaskListThumbnailWnd", "XamlExplorerHostIslandWindow", "MultitaskingViewFrame", "TaskSwitcherWnd", "SystemTray_Main",
    };

    internal static bool IsDesktop(string className) => DesktopClasses.Contains(className);
    internal static bool IsTaskbar(string className) => TaskbarClasses.Contains(className);

    /// <summary>The process that draws the content: for a Store app the one inside the frame.</summary>
    internal static int RealPid(nint window, string className)
    {
        var pid = Native.PidOf(window);
        if (className != "ApplicationFrameWindow") return pid;
        for (nint inner = 0; (inner = Native.FindWindowExW(window, inner, "Windows.UI.Core.CoreWindow", null)) != 0;)
            if (Native.PidOf(inner) is var real && real != 0 && real != pid) return real;
        return pid;
    }

    internal static RunningApp? Of(nint window)
    {
        if (window == 0 || !Native.IsWindow(window)) return null;
        var name = Native.ClassOf(window);
        var pid = RealPid(window, name);
        if (pid == 0) return null;
        if (IsDesktop(name)) return new() { Window = window, ProcessIdentifier = pid, AppId = "desktop", LocalizedName = Say("שולחן העבודה", "Desktop") };
        if (IsTaskbar(name)) return new() { Window = window, ProcessIdentifier = pid, AppId = "taskbar", LocalizedName = Say("שורת המשימות", "Taskbar") };
        var p = Process(pid);
        var id = WindowModelId(window) ?? p.UserModelId;
        // A frame whose app sleeps, or has not come up yet: its id still tells.
        var title = name == "ApplicationFrameWindow" ? Native.TitleOf(window) : "";
        var shown = (id is null ? null : AppLauncher.NameOf(id)) ?? (title.Length > 0 ? title : p.Description);
        return new() { Window = window, ProcessIdentifier = pid, AppId = p.File, LocalizedName = shown, Path = p.Path, UserModelId = id };
    }

    private sealed record ProcessFacts(string? Path, string File, string Description, string? UserModelId, DateTime At);
    private static readonly ConcurrentDictionary<int, ProcessFacts> Known = new();

    private static ProcessFacts Process(int pid)
    {
        // Windows gives the number of a program that ended to another one: asked again now and then.
        if (Known.TryGetValue(pid, out var known) && (DateTime.UtcNow - known.At).TotalSeconds < 20) return known;
        if (Known.Count > 400) Known.Clear();
        var path = Native.PathOf(pid);
        if (known is not null && known.Path == path && path is not null) return Known[pid] = known with { At = DateTime.UtcNow };
        var file = path is null ? null : System.IO.Path.GetFileName(path);
        if (file is null)
        {
            // Protected ones (the sign-in window) do not say where they are, but have a name.
            try { using var p = System.Diagnostics.Process.GetProcessById(pid); file = p.ProcessName + ".exe"; }
            catch (Exception) { file = "unknown.exe"; }
        }
        return Known[pid] = new(path, file.Lower(), Described(path, file), Native.UserModelIdOf(pid), DateTime.UtcNow);
    }

    /// <summary>"Google Chrome" from the file itself; without one, its name without ".exe".</summary>
    internal static string Described(string? path, string file)
    {
        if (string.Equals(file, "explorer.exe", StringComparison.OrdinalIgnoreCase)) return Say("סייר הקבצים", "File Explorer");
        var bare = System.IO.Path.GetFileNameWithoutExtension(file);
        if (path is null) return bare;
        try { return FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim() is { Length: > 0 and < 80 } d ? d : bare; }
        catch (Exception) { return bare; }
    }

    /// <summary>The id a window gives itself for the taskbar (web apps, Store apps).</summary>
    private static unsafe string? WindowModelId(nint window)
    {
        var iid = new Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"); // IPropertyStore
        nint store = 0;
        if (SHGetPropertyStoreForWindow(window, &iid, &store) != 0 || store == 0) return null;
        try
        {
            // PKEY_AppUserModel_ID
            var key = new PropertyKey { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = 5 };
            var value = new Variant();
            var getValue = (delegate* unmanaged[Stdcall]<nint, PropertyKey*, Variant*, int>)(*(nint**)store)[5];
            if (getValue(store, &key, &value) != 0) return null;
            try { return value.Kind == 31 /* VT_LPWSTR */ && value.Data != 0 ? Marshal.PtrToStringUni(value.Data) is { Length: > 0 } id ? id : null : null; }
            finally { PropVariantClear(&value); }
        }
        finally { Marshal.Release(store); }
    }

    [StructLayout(LayoutKind.Sequential)] private struct PropertyKey { public Guid Format; public uint Id; }
    /// <summary>PROPVARIANT: eight bytes of kind, then sixteen of value.</summary>
    [StructLayout(LayoutKind.Sequential)] private struct Variant { public ushort Kind, R1, R2, R3; public nint Data, More; }

    [DllImport("shell32.dll", ExactSpelling = true)] private static extern unsafe int SHGetPropertyStoreForWindow(nint window, Guid* iid, nint* store);
    [DllImport("ole32.dll", ExactSpelling = true)] private static extern unsafe int PropVariantClear(Variant* value);
}
