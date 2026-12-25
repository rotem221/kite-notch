using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace Kite.App;

/// <summary>What is around the capsule: which display, its free area, and what must not
/// be covered. The questions are asked in the background, ten times a second
/// while somebody wants to know; the answers here are the last known ones, so
/// nothing waits. (<see cref="Seat"/> decides the place.)</summary>
public static class Surroundings
{
    private static readonly object Gate = new();
    private static CGPoint? work, nextClick;

    /// <summary>Where Kite works: while it does, the capsule is on that display.</summary>
    public static CGPoint? Work { get { lock (Gate) return work; } set { lock (Gate) work = value; } }
    /// <summary>Where Kite is about to click; null when it is done.</summary>
    public static CGPoint? NextClick { get { lock (Gate) return nextClick; } set { lock (Gate) nextClick = value; } }

    /// <summary>The place the user chose for the capsule, as a part of the display. (In the taskbar:
    /// right above it, for the line to write in and for what is drawn beside it.)</summary>
    public static CGPoint Spot => AppDelegate.Shared?.Model.Settings is not { } s ? Seat.Usual : s.KiteHome switch
    {
        KiteHome.Taskbar => lastSlot is { } slot ? TaskbarSeat.Above(slot) : Seat.Usual,
        KiteHome.Top => new(0.5, 0),
        _ => s.CapsuleSpot,
    };
    private static TaskbarSlot? lastSlot;

    private sealed record Place(CGRect Display, CGRect Free, double Scale, double HiddenTaskbar, ValueList<CGRect> OnTop);
    private static readonly Uia.Latest<Place?> Around = new(Look, every: 0.1, within: 1, first: 0.1);
    private static readonly Uia.Latest<CGRect?> Field = new(FieldWithKeyboard, every: 0.15, within: 1);
    private static readonly Uia.Latest<bool> Full = new(FillsTheScreen, every: 0.5, within: 3, first: 0.1);

    private static readonly Uia.Latest<TaskbarAnswer?> Bar = new(LookAtTaskbar, every: 1.5, within: 6, first: 0.25);
    private sealed record TaskbarAnswer(TaskbarSlot? Slot);
    private static TaskbarAnswer? lastBar;
    private static int unread;
    private static double? barAsked;

    /// <summary>Kite only rests in sight: once in a second is enough.</summary>
    public static bool Resting { set => Around.Slow = Field.Slow = Full.Slow = value; }

    /// <summary>Kite's place in the taskbar; null when there is none. Not known in the first
    /// moments: until then nothing is shown in another place. Main thread.</summary>
    public static (bool Known, TaskbarSlot? Slot) InTaskbar
    {
        get
        {
            barAsked ??= PenClock.Now;
            var answer = Bar.Value;
            lastSlot = answer?.Slot;
            return (answer is not null || PenClock.Now - barAsked > 4, lastSlot);
        }
    }

    /// <summary>Main thread.</summary>
    public static SeatSurroundings Now
    {
        get
        {
            if (AppDelegate.Shared?.Model.IsRunning != true) Work = null;
            var place = Around.Value ?? Of(Native.MonitorFromPoint(default, 1 /* the main one */)) ?? new(new(0, 0, 1920, 1080), new(0, 0, 1920, 1040), 1, 0, []);
            var inTheWay = place.OnTop.ToList();
            if (Field.Value is { } writing) inTheWay.Add(writing);
            if (NextClick is { } p) { var half = 24 * place.Scale; inTheWay.Add(new(p.X - half, p.Y - half, 2 * half, 2 * half)); }
            return new(place.Display, place.Free, place.Scale, place.HiddenTaskbar, inTheWay.Where(r => r.Intersects(place.Display)).ToValueList()) { Spot = Spot, IsTab = AppDelegate.Shared?.Model.Settings.KiteHome == KiteHome.Top };
        }
    }

    /// <summary>A film, a game or a presentation fills the display.</summary>
    public static bool FullScreen => Full.Value;

    // MARK: Asked in the background

    private static Place? Look()
    {
        nint monitor;
        if (Work is { } at) monitor = Native.MonitorFromPoint(new() { X = (int)at.X, Y = (int)at.Y }, 2 /* the nearest */);
        // (The desktop is one window over all displays: then where the mouse is.)
        else if (FrontApp.Current is { AppId: not ("desktop" or "taskbar"), Window: not 0 } front) monitor = Native.MonitorFromWindow(front.Window, 2);
        else { Native.GetCursorPos(out var mouse); monitor = Native.MonitorFromPoint(mouse, 2); }
        return Of(monitor) is { } place ? place with { OnTop = WindowLookup.AlwaysOnTop(place.Display).ToValueList() } : null;
    }

    private static Place? Of(nint monitor) =>
        Native.Monitor(monitor, out var whole, out var free, out _, out _) ? new(whole, free, Native.UiScaleOf(monitor), HiddenTaskbar(whole), []) : null;

    /// <summary>The main taskbar: only a visible one, along the lower edge.</summary>
    private static TaskbarAnswer? LookAtTaskbar()
    {
        var none = new TaskbarAnswer(null);
        var bar = Native.FindWindowExW(0, 0, "Shell_TrayWnd", null);
        if (bar == 0 || !Native.IsWindowVisible(bar) || !Native.GetWindowRect(bar, out var place)) return lastBar = none;
        var monitor = Native.MonitorFromWindow(bar, 2);
        if (!Native.Monitor(monitor, out var display, out _, out _, out _) || HiddenTaskbar(display) > 0) return lastBar = none;
        var frame = place.Cg;
        if (frame.Width < display.Width * 0.5 || Math.Abs(frame.MaxY - display.MaxY) > 2) return lastBar = none;
        var taken = ElementReader.OnTaskbar(bar);
        // A round without an answer (Explorer is busy) moves nothing.
        if (taken is null) return ++unread < 6 ? lastBar : lastBar = none;
        unread = 0;
        // The clock and the icons beside it have a window of their own.
        var clock = Native.FindWindowExW(bar, 0, "TrayNotifyWnd", null);
        CGRect? tray = clock != 0 && Native.GetWindowRect(clock, out var t) && t.Cg is { Width: > 20 } c && c.Width < frame.Width / 2 ? c : null;
        if (tray is { } end) taken.Add(end);
        else if (taken.Count == 0) return lastBar = none;
        // (Without it: the end that has something at its very edge.)
        var atRight = tray is { } known ? known.MidX > frame.MidX : frame.MaxX - taken.Max(r => r.MaxX) <= taken.Min(r => r.MinX) - frame.MinX;
        return lastBar = new(TaskbarSeat.Slot(new(display, frame, Native.UiScaleOf(monitor), atRight, taken.ToValueList())));
    }

    /// <summary>The height of a taskbar at the bottom of this display that hides itself.</summary>
    private static unsafe double HiddenTaskbar(CGRect display)
    {
        var bar = new BarData { Size = (uint)sizeof(BarData) };
        if (((long)SHAppBarMessage(4 /* ABM_GETSTATE */, &bar) & 1 /* ABS_AUTOHIDE */) == 0) return 0;
        bar = new BarData { Size = (uint)sizeof(BarData), Edge = 3 /* the bottom */, Place = new() { Left = (int)display.MinX, Top = (int)display.MinY, Right = (int)display.MaxX, Bottom = (int)display.MaxY } };
        var window = SHAppBarMessage(0xB /* ABM_GETAUTOHIDEBAREX */, &bar);
        return window != 0 && Native.GetWindowRect(window, out var r) && r.Bottom - r.Top is > 0 and < 300 and var height ? height : 0;
    }

    /// <summary>The field the user writes in; of a large one (a document, a page of an
    /// editor) only the line they are on.</summary>
    private static CGRect? FieldWithKeyboard()
    {
        if (Uia.Focused() is not { } e || e.Cached.IsOffscreen) return null;
        var kind = e.Cached.ControlType;
        // (A terminal calls itself text.)
        var isField = kind == ControlType.Edit || kind == ControlType.Document || kind == ControlType.ComboBox;
        if (!isField && kind != ControlType.Text && kind != ControlType.Custom) return null;
        if (!e.Cached.IsPassword && e.TryGetCurrentPattern(ValuePattern.Pattern, out var p) && ((ValuePattern)p).Current.IsReadOnly) return null;
        if (Uia.Frame(e) is not { IsEmpty: false } frame) return null;
        var monitor = Native.MonitorFromPoint(new() { X = (int)frame.MidX, Y = (int)frame.MidY }, 2);
        if (!Native.Monitor(monitor, out var display, out _, out _, out _)) return null;
        if (isField && frame.Height <= display.Height / 3) return frame;
        if ((WindowLookup.ClassicCaret() ?? (e.Cached.IsPassword ? null : Uia.CaretLine(e)?.Rect)) is not { } line) return null;
        var unit = Native.UiScaleOf(monitor);
        // What stands beside the caret matters too.
        return new CGRect(line.MinX - 220 * unit, line.MinY - 6 * unit, line.Width + 440 * unit, line.Height + 12 * unit).Intersection(frame) is { IsEmpty: false } around ? around : line;
    }

    private static bool FillsTheScreen()
    {
        // A game that owns the display, or presentation mode. (The state "busy" is
        // not asked: Kite's own clear layer over the display can cause it.)
        if (SHQueryUserNotificationState(out var state) == 0 && state is 3 or 4) return true;
        if (FrontApp.Current is not { IsKite: false, AppId: not ("desktop" or "taskbar"), Window: not 0 } front) return false;
        // Maximised, with a taskbar that hides itself, is still an ordinary window.
        if ((Native.StyleOf(front.Window) & (0x01000000 | 0x00C00000)) == (0x01000000 | 0x00C00000)) return false; // WS_MAXIMIZE with WS_CAPTION
        return Native.Monitor(Native.MonitorFromWindow(front.Window, 2), out var whole, out _, out _, out _) && Native.FrameOf(front.Window) is { } frame && frame.InsetBy(-1, -1).Contains(whole);
    }

    /// <summary>APPBARDATA, 48 bytes.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct BarData { public uint Size; public nint Window; public uint Message, Edge; public Native.Rect Place; public nint Data; }
    [DllImport("shell32.dll", ExactSpelling = true)] private static extern unsafe nint SHAppBarMessage(uint message, BarData* data);
    [DllImport("shell32.dll", ExactSpelling = true)] private static extern int SHQueryUserNotificationState(out int state);
}
