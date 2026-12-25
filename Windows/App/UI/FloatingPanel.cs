using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace Kitte.App;

/// <summary>The floating assistant panel: always on top, does not take the front
/// when it opens, never appears in pictures of the screen, and steps aside when
/// the agent is about to act under it. Hosts <see cref="PanelView"/>.</summary>
public sealed class FloatingPanel : KitteWindow
{
    private const string Saved = "KitePanel";

    public FloatingPanel(CGRect place)
    {
        TakesKeyboard = true;
        // (Without it Windows does not let its edges be dragged. It draws no frame.)
        ResizeMode = ResizeMode.CanResize;
        MinWidth = 320;
        MinHeight = 220;
        Title = "Kitte";
        new WindowInteropHelper(this).EnsureHandle();
        PlaceAt(Remembered() ?? place);
        LocationChanged += (_, _) => Remember();
        SizeChanged += (_, _) => Remember();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        HwndSource.FromHwnd(Handle)?.AddHook(Edges);
    }

    /// <summary>The close button of the window's own (Alt+F4) only puts it away.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (Application.Current?.Dispatcher.HasShutdownStarted != true) { e.Cancel = true; Hide(); }
        base.OnClosing(e);
    }

    /// <summary>Its edges and corners change its size, though it has no frame.</summary>
    private nint Edges(nint window, int message, nint w, nint l, ref bool handled)
    {
        const int hitTest = 0x84;
        if (message != hitTest) return 0;
        double x = (short)(l & 0xFFFF), y = (short)((l >> 16) & 0xFFFF);
        var r = Place;
        double edge = 6 * UiScale, corner = 14 * UiScale;
        bool Near(double a, double b, double far) => Math.Abs(a - b) <= far;
        bool left = Near(x, r.MinX, edge), right = Near(x, r.MaxX, edge), top = Near(y, r.MinY, edge), bottom = Near(y, r.MaxY, edge);
        if (!left && !right && !top && !bottom) return 0;
        bool nearLeft = Near(x, r.MinX, corner), nearRight = Near(x, r.MaxX, corner), nearTop = Near(y, r.MinY, corner), nearBottom = Near(y, r.MaxY, corner);
        handled = true;
        return nearTop && nearLeft ? 13 : nearTop && nearRight ? 14 : nearBottom && nearLeft ? 16 : nearBottom && nearRight ? 17
            : left ? 10 : right ? 11 : top ? 12 : 15;
    }

    // Where it was left, also after Kitte was closed.

    private void Remember()
    {
        if (!IsVisible) return;
        var r = Place;
        if (r.IsNull || r.Width < 50) return;
        Preferences.Set(Saved + ".x", r.X);
        Preferences.Set(Saved + ".y", r.Y);
        Preferences.Set(Saved + ".width", r.Width);
        Preferences.Set(Saved + ".height", r.Height);
    }

    private static CGRect? Remembered()
    {
        if (!Preferences.Has(Saved + ".width")) return null;
        var r = new CGRect(Preferences.Double(Saved + ".x"), Preferences.Double(Saved + ".y"), Preferences.Double(Saved + ".width"), Preferences.Double(Saved + ".height"));
        // (The display it was on may be gone.)
        return r.Width > 50 && r.Height > 50 && Screens.All.Any(s => s.Work.Contains(new CGPoint(r.MidX, r.MinY + 10))) ? r : null;
    }
}

public sealed class PanelController
{
    public FloatingPanel Panel { get; }
    public AppModel Model { get; }
    public Action? OpenSettingsAction { get; set; }

    public PanelController(AppModel model)
    {
        Model = model;
        var screen = Screens.Main;
        var size = new CGSize(380 * screen.Scale, 560 * screen.Scale);
        var gap = 20 * screen.Scale;
        Panel = new FloatingPanel(new CGRect(new CGPoint(screen.Work.MaxX - size.Width - gap, screen.Work.MaxY - size.Height - gap), size));
        // The Mac's window has a title bar without a title: a strip to hold it by, with the close button.
        Panel.Content = new InLanguage(model, () =>
        {
            var strip = new Grid { Height = 24, Background = Ui.AlmostClear };
            strip.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) Panel.DragMove(); };
            var close = new CircleButton("xmark", Say("סגור", "Close"), Colors.Transparent, Theme.IsDark ? Colors.White : Colors.Black, () => Panel.Hide(), 20, 8)
            { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 4, 8, 0) };
            strip.Children.Add(close);
            var whole = new DockPanel();
            DockPanel.SetDock(strip, Dock.Top);
            whole.Children.Add(strip);
            whole.Children.Add(new PanelView(model));
            var ground = Theme.IsDark ? Theme.Hex("#1C1C1E") : Theme.Hex("#F6F6F8");
            var box = Ui.Box(whole, Theme.Brush(ground), 16, stroke: Theme.Brush(Theme.IsDark ? Colors.White : Colors.Black, 0.12));
            System.Windows.Documents.TextElement.SetForeground(box, Theme.IsDark ? Brushes.White : Brushes.Black);
            return box;
        });
        model.Panel = this;
    }

    public void Show()
    {
        Panel.Opacity = Model.Settings.PanelOpacity;
        if (Panel.WindowState == WindowState.Minimized) Panel.WindowState = WindowState.Normal;
        Panel.Show();
        Panel.Raise();
    }

    public void Toggle()
    {
        if (Panel.IsVisible) Panel.Hide(); else Show();
    }

    public void OpenSettings() => OpenSettingsAction?.Invoke();

    /// <summary>After the user submits a task, hand the keyboard back to the app they
    /// were working in, so the agent's keystrokes land there.</summary>
    public void ReturnFocusToFrontApp()
    {
        if (Panel.IsActive) Keyboard.ClearFocus();
        Foreground.GiveBack();
    }

    /// <summary>Moves the panel to another corner when <paramref name="global"/> falls under it.</summary>
    public void Avoid(CGPoint global)
    {
        if (!Panel.IsVisible) return;
        var place = Panel.Place;
        var screen = Screens.At(place.Center);
        if (PanelPlacement.Avoid(panel: place, target: new CGRect(global.X, global.Y, 1, 1), screen: screen.Work, margin: 48 * screen.Scale, inset: 16 * screen.Scale) is not { } origin) return;
        // Not animated: the click may follow right away.
        Panel.MoveTo(origin);
    }
}

// MARK: - Displays

/// <summary>One display, in global points (physical pixels). <c>Scale</c>: how many of
/// them make one unit of a window's content.</summary>
public sealed record ScreenArea(nint Handle, CGRect Frame, CGRect Work, double Scale, bool IsMain);

/// <summary>The displays, for placing Kitte's windows.</summary>
public static partial class Screens
{
    private static List<ScreenArea>? known;
    private static bool listening;
    /// <summary>A display came, went, or changed its size or scale. On the main thread.</summary>
    public static event Action? Changed;

    /// <summary>The main one first. Never empty.</summary>
    public static IReadOnlyList<ScreenArea> All => known ??= Read();
    public static ScreenArea Main => All[0];
    /// <summary>The display under a point, or the nearest one.</summary>
    public static ScreenArea At(CGPoint p) => All.FirstOrDefault(s => s.Frame.Contains(p)) ?? All.MinBy(s => Away(s.Frame, p))!;
    /// <summary>The display that has most of it.</summary>
    public static ScreenArea Of(CGRect r) => At(r.Center);
    public static double Scale(CGPoint p) => At(p).Scale;

    private static double Away(CGRect r, CGPoint p)
    {
        double dx = Math.Max(0, Math.Max(r.MinX - p.X, p.X - r.MaxX)), dy = Math.Max(0, Math.Max(r.MinY - p.Y, p.Y - r.MaxY));
        return dx * dx + dy * dy;
    }

    private static List<ScreenArea> Read()
    {
        Listen();
        var found = new List<ScreenArea>();
        Each visit = (nint monitor, nint _, nint _, nint _) =>
        {
            var info = new Info { Size = Marshal.SizeOf<Info>() };
            if (!GetMonitorInfo(monitor, ref info)) return 1;
            var scale = GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 && dpi > 0 ? dpi / 96.0 : 1;
            found.Add(new ScreenArea(monitor, info.Whole.Rect, info.Work.Rect, scale, (info.Flags & 1) != 0));
            return 1;
        };
        EnumDisplayMonitors(0, 0, Marshal.GetFunctionPointerForDelegate(visit), 0);
        GC.KeepAlive(visit);
        if (found.Count == 0) found.Add(new ScreenArea(0, new CGRect(0, 0, 1920, 1080), new CGRect(0, 0, 1920, 1040), 1, true));
        return [.. found.OrderByDescending(s => s.IsMain)];
    }

    private static void Listen()
    {
        if (listening) return;
        listening = true;
        SystemEvents.DisplaySettingsChanged += (_, _) => MainActor.Post(Again);
        // (The taskbar moved, or was made to hide itself.)
        SystemEvents.UserPreferenceChanged += (_, e) => { if (e.Category is UserPreferenceCategory.Desktop or UserPreferenceCategory.General or UserPreferenceCategory.Window) MainActor.Post(Again); };
    }

    /// <summary>Reads them again, and tells whoever listens when something is different.</summary>
    public static void Again()
    {
        var old = known;
        known = Read();
        if (old is null || !old.SequenceEqual(known)) Changed?.Invoke();
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int Each(nint monitor, nint context, nint sides, nint data);
    [StructLayout(LayoutKind.Sequential)] private struct Sides { public int Left, Top, Right, Bottom; public readonly CGRect Rect => new(Left, Top, Right - Left, Bottom - Top); }
    [StructLayout(LayoutKind.Sequential)] private struct Info { public int Size; public Sides Whole, Work; public uint Flags; }
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool EnumDisplayMonitors(nint context, nint clip, nint each, nint data);
    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetMonitorInfo(nint monitor, ref Info info);
    [LibraryImport("shcore.dll")] private static partial int GetDpiForMonitor(nint monitor, int kind, out uint x, out uint y);
}

// MARK: - The app in front

/// <summary>Which window has the front, and the last one that was not Kitte's: the
/// keyboard goes back there. Windows tells when it changes; nothing asks.</summary>
public static partial class Foreground
{
    /// <summary>Another window came to the front. On the main thread.</summary>
    public static event Action? Changed;
    /// <summary>The last window in front that was not Kitte's (0: none yet).</summary>
    public static nint Other { get; private set; }
    public static nint Window => GetForegroundWindow();

    private static WinEvent? heard;

    /// <summary>From the main thread, once.</summary>
    public static void Watch()
    {
        if (heard is not null) return;
        heard = (_, _, window, _, _, _, _) =>
        {
            // Windows calls this from inside its own code, where an error would end Kitte.
            try { if (Counts(window)) Other = window; } catch (Exception e) { MainActor.Report(e); }
            MainActor.Post(() => Changed?.Invoke());
        };
        SetWinEventHook(ForegroundChanged, ForegroundChanged, 0, Marshal.GetFunctionPointerForDelegate(heard), 0, 0, 0);
        if (Window is var now && Counts(now)) Other = now;
    }

    /// <summary>A click on Kitte's icon goes through the taskbar: that is no place to go back to.</summary>
    private static bool Counts(nint window) => window != 0 && !IsKitte(window) && !FrontApp.IsTaskbar(Native.ClassOf(window));

    public static bool IsKitte(nint window)
    {
        _ = GetWindowThreadProcessId(window, out var process);
        return process == Environment.ProcessId;
    }

    /// <summary>When one of Kitte's windows has the keyboard: back to the window that had it before.</summary>
    public static void GiveBack()
    {
        if (Window is var now && now != 0 && !IsKitte(now)) return;
        if (Other != 0 && IsWindowVisible(Other)) SetForegroundWindow(Other);
    }

    private const uint ForegroundChanged = 3;
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] internal delegate void WinEvent(nint hook, uint kind, nint window, int thing, int child, uint thread, uint time);
    [LibraryImport("user32.dll")] internal static partial nint SetWinEventHook(uint from, uint to, nint module, nint heard, uint process, uint thread, uint flags);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static partial bool UnhookWinEvent(nint hook);
    [LibraryImport("user32.dll")] internal static partial uint GetWindowThreadProcessId(nint window, out int process);
    [LibraryImport("user32.dll")] private static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetForegroundWindow(nint window);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsWindowVisible(nint window);
}

// MARK: - Moving a window

/// <summary>Moves a small window at the display's own rate, and only until it is
/// there: nothing in it is drawn again.</summary>
public sealed class WindowGlide(KitteWindow window)
{
    private CGPoint from, to;
    private double seconds;
    private TimeSpan? began;
    private Action? done;
    private bool running;

    public bool IsMoving => running;

    public void Go(CGPoint target, double length, Action? finished = null)
    {
        from = window.Place.Origin;
        to = target;
        seconds = length;
        began = null;
        done = finished;
        if (!Theme.Moves || length <= 0) { Finish(); return; }
        if (running) return;
        running = true;
        CompositionTarget.Rendering += Step;
    }

    public void Stop()
    {
        if (!running) return;
        running = false;
        CompositionTarget.Rendering -= Step;
    }

    private void Step(object? sender, EventArgs e) => Frames.Run(() => Picture(e), Stop);

    private void Picture(EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        began ??= now;
        var t = (now - began.Value).TotalSeconds / seconds;
        if (t >= 1) { Finish(); return; }
        var k = t * t * (3 - 2 * t);
        window.MoveTo(new CGPoint(from.X + (to.X - from.X) * k, from.Y + (to.Y - from.Y) * k));
    }

    private void Finish()
    {
        Stop();
        window.MoveTo(to);
        var tell = done;
        done = null;
        tell?.Invoke();
    }
}
