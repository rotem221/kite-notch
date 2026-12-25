using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Kitte.App;

/// <summary>Keeps a window from calling itself without end. Between two displays of different
/// scale, Windows tells a window that its scale changed and which size it should have now; WPF
/// takes that size inside the same call. With it most of the window may lie on the other display
/// again, Windows tells it so, and so on, each call inside the one before, until the stack is
/// full and Windows ends the program (0xC00000FD). So Kitte says itself which place it has.</summary>
public sealed partial class SteadyWindow
{
    private const uint DpiChanged = 0x02E0, NoClientDestroy = 0x0082;
    /// <summary>So many changes of scale in half a second are a circle, and not a person who moves a window.</summary>
    private const int Few = 3;
    private const double Lately = 0.5;

    private delegate nint Asked(nint window, uint message, nint w, nint l, nuint id, nuint own);

    private readonly nint window;
    // (Kept here for as long as Windows calls it.)
    private readonly Asked asked;
    private static readonly HashSet<SteadyWindow> all = [];
    private readonly Queue<double> changes = new();
    private Sides? placing;
    private static double told = double.NegativeInfinity;

    private SteadyWindow(nint window) { this.window = window; asked = Heard; }

    /// <summary>In front of WPF, and not as one of its hooks: it takes the new size before it asks those.</summary>
    public static SteadyWindow? Keep(nint window)
    {
        var care = new SteadyWindow(window);
        if (!SetWindowSubclass(window, care.asked, 1, 0)) { VoiceLog.Write("a window is not kept steady"); return null; }
        lock (all) all.Add(care);
        return care;
    }

    /// <summary>While <paramref name="move"/> runs, this is the place, whatever scale it finds there.</summary>
    public void Placing(int x, int y, int width, int height, Action move)
    {
        var before = placing;
        placing = new Sides { Left = x, Top = y, Right = x + width, Bottom = y + height };
        try { move(); } finally { placing = before; }
    }

    private nint Heard(nint handle, uint message, nint w, nint l, nuint id, nuint own)
    {
        // Whatever goes round in a circle ends here, and the log knows what it was.
        if (Guards && message != NoClientDestroy && !RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            var now = Seconds;
            if (now - told > 5) { told = now; MainActor.Post(() => VoiceLog.Write($"a window called itself without end, and was stopped: message 0x{message:X4}")); }
            return 0;
        }
        if (message == DpiChanged && l != 0 && Holds)
        {
            if (placing is { } place) Marshal.StructureToPtr(place, l, false);
            else if (TooOften() && GetWindowRect(window, out var here)) Marshal.StructureToPtr(here, l, false);
        }
        if (message == NoClientDestroy)
        {
            RemoveWindowSubclass(handle, asked, id);
            lock (all) all.Remove(this);
        }
        return DefSubclassProc(handle, message, w, l);
    }

    private static double Seconds => Environment.TickCount64 / 1000.0;

    private bool TooOften()
    {
        var now = Seconds;
        while (changes.Count > 0 && now - changes.Peek() > Lately) changes.Dequeue();
        changes.Enqueue(now);
        return changes.Count > Few;
    }

#if KITTE_TEST_HOOKS
    /// <summary>A check looks at what happens without them.</summary>
    internal static bool Holds { get; set; } = true;
    internal static bool Guards { get; set; } = true;
#else
    private const bool Holds = true, Guards = true;
#endif

    [StructLayout(LayoutKind.Sequential)]
    private struct Sides { public int Left, Top, Right, Bottom; }

    [LibraryImport("comctl32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetWindowSubclass(nint window, Asked asked, nuint id, nuint own);
    [LibraryImport("comctl32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool RemoveWindowSubclass(nint window, Asked asked, nuint id);
    [LibraryImport("comctl32.dll")] private static partial nint DefSubclassProc(nint window, uint message, nint w, nint l);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetWindowRect(nint window, out Sides sides);
}
