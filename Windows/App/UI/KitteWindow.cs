using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Kitte.App;

/// <summary>Leaves a window out of every capture, Kitte's own and others'.</summary>
public static partial class CaptureShield
{
    private const uint ExcludeFromCapture = 0x11;

    /// <summary>For an ordinary window; a <see cref="KitteWindow"/> does it by itself.</summary>
    public static void Hide(Window window)
    {
        var helper = new WindowInteropHelper(window);
        if (helper.Handle != 0) Hide(helper.Handle);
        else window.SourceInitialized += (_, _) => Hide(new WindowInteropHelper(window).Handle);
    }

    public static bool Hide(nint handle)
    {
#if KITTE_TEST_HOOKS
        // A check takes pictures of Kitte itself.
        if (Environment.GetEnvironmentVariable("KITTE_IN_PICTURES") == "1") return true;
#endif
        return SetWindowDisplayAffinity(handle, ExcludeFromCapture);
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowDisplayAffinity(nint window, uint affinity);
}

/// <summary>A floating window of Kitte's: no border, always on top, not in the
/// taskbar, never takes the front from the user's app, not in captures.</summary>
public partial class KitteWindow : Window
{
    /// <summary>A click on it gives it the keyboard (a place to write).</summary>
    public bool TakesKeyboard
    {
        get => takesKeyboard;
        set { takesKeyboard = value; ApplyStyle(); }
    }
    private bool takesKeyboard;

    /// <summary>The mouse passes through to what is under it.</summary>
    public bool ClickThrough
    {
        get => clickThrough;
        set { if (clickThrough == value) return; clickThrough = value; ApplyStyle(); }
    }
    private bool clickThrough;

    public nint Handle { get; private set; }
    private CGRect? waiting;

    public KitteWindow()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        FontFamily = Theme.Font;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Handle = new WindowInteropHelper(this).Handle;
        ApplyStyle();
        CaptureShield.Hide(Handle);
        if (waiting is { } place) PlaceAt(place);
    }

    /// <summary>Physical pixels per WPF unit where the window is now.</summary>
    public double UiScale => Handle == 0 ? 1 : VisualTreeHelper.GetDpi(this).DpiScaleX;

    /// <summary>Moves and sizes it, in global points (physical pixels).</summary>
    public void PlaceAt(CGRect place)
    {
        if (Handle == 0) { waiting = place; return; }
        int x = (int)Math.Round(place.X), y = (int)Math.Round(place.Y), w = (int)Math.Round(place.Width), h = (int)Math.Round(place.Height);
        SetWindowPos(Handle, Topmosts, x, y, w, h, NoActivate | NoOwnerZOrder);
        // On the way to a display of another scale WPF gives it another size: once more, now that it is there.
        if (GetWindowRect(Handle, out var r) && (r.Left != x || r.Top != y || r.Right - r.Left != w || r.Bottom - r.Top != h))
            SetWindowPos(Handle, Topmosts, x, y, w, h, NoActivate | NoOwnerZOrder);
    }

    private readonly FewTries tries = new();

    /// <summary>It came to a display of another scale: puts it in its place again, in a moment.
    /// Just at the edge between two displays its new size may take it back to the first
    /// one, and so on for ever: after a few tries it stays.</summary>
    protected void AfterScale(Action place)
    {
        if (!tries.Begin(Environment.TickCount64 / 1000.0)) return;
        MainActor.Post(() => { try { place(); } finally { tries.Done(); } });
    }

    /// <summary>Moves it without changing its size.</summary>
    public void MoveTo(CGPoint topLeft)
    {
        if (Handle != 0) SetWindowPos(Handle, Topmosts, (int)Math.Round(topLeft.X), (int)Math.Round(topLeft.Y), 0, 0, NoActivate | NoOwnerZOrder | NoSize);
    }

    /// <summary>Where it is now, in global points.</summary>
    public CGRect Place => Handle != 0 && GetWindowRect(Handle, out var r) ? new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top) : waiting ?? CGRect.Null;

    /// <summary>Puts it over other always-on-top windows again (some programs push theirs above).</summary>
    public void Raise()
    {
        if (Handle != 0) SetWindowPos(Handle, Topmosts, 0, 0, 0, 0, NoActivate | NoOwnerZOrder | NoSize | NoMove);
    }

    private void ApplyStyle()
    {
        if (Handle == 0) return;
        var style = GetWindowLongPtr(Handle, ExStyle) | ToolWindow;
        style = takesKeyboard ? style & ~NoActivateStyle : style | NoActivateStyle;
        style = clickThrough ? style | Transparent : style & ~Transparent;
        SetWindowLongPtr(Handle, ExStyle, style);
    }

    private const int ExStyle = -20;
    private const nint Transparent = 0x20, ToolWindow = 0x80, NoActivateStyle = 0x08000000;
    private const nint Topmosts = -1;
    private const uint NoSize = 0x1, NoMove = 0x2, NoActivate = 0x10, NoOwnerZOrder = 0x200;

    [StructLayout(LayoutKind.Sequential)]
    private struct Sides { public int Left, Top, Right, Bottom; }

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static partial nint GetWindowLongPtr(nint window, int index);
    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static partial nint SetWindowLongPtr(nint window, int index, nint value);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetWindowRect(nint window, out Sides sides);
}
