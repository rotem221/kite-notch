using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Kitte.App;

/// <summary>Kitte's icon by the clock: all there is of Kitte at rest. Red when the
/// microphone is muted. Left click opens the line to write in, right click the
/// menu. Windows keeps a new icon behind the arrow until the user takes it
/// out, so nothing depends on its being seen. Main thread.</summary>
public sealed class TrayIcon : IDisposable
{
    private const uint Id = 1, Callback = 0x8001; // WM_APP + 1
    private readonly AppModel model;
    private readonly IDisposable following;
    // Held here: WPF keeps hooks weakly.
    private readonly HwndSourceHook hook;
    private readonly uint taskbarCreated = Native.RegisterWindowMessageW("TaskbarCreated");
    private nint icon;
    private (int Size, Color Color, bool Struck) drawn;
    private string tip = "";
    private bool shown, over;
    private Job? again;
    private DateTime lineClosedAt = DateTime.MinValue;

    public TrayIcon(AppModel model)
    {
        this.model = model;
        hook = Heard;
        HiddenWindow.Listen(hook);
        // Also when Kitte was started as administrator: Explorer, which is not, tells of a new taskbar.
        ChangeWindowMessageFilterEx(HiddenWindow.Handle, taskbarCreated, 1, 0);
        ChangeWindowMessageFilterEx(HiddenWindow.Handle, Callback, 1, 0);
        var line = model.Follow(() => { if (!model.BubbleExpanded) lineClosedAt = DateTime.UtcNow; }, nameof(AppModel.BubbleExpanded));
        var state = model.Follow(Update, nameof(AppModel.IsListeningSession), nameof(AppModel.AmbientMuted), nameof(AppModel.StatusText), nameof(AppModel.WorkState), nameof(AppModel.Settings));
        following = new Both(line, state);
        Add();
    }

    private sealed class Both(IDisposable one, IDisposable two) : IDisposable { public void Dispose() { one.Dispose(); two.Dispose(); } }

    public void Dispose()
    {
        if (over) return;
        over = true;
        following.Dispose();
        again?.Cancel();
        if (shown) Tell(2 /* NIM_DELETE */, 0);
        shown = false;
        if (icon != 0) DestroyIcon(icon);
        icon = 0;
    }

    // MARK: The icon

    /// <summary>Not listening, and not only between one listening and the next.</summary>
    private bool Muted => !model.IsListeningSession && !(model.Settings.AlwaysListen && !model.AmbientMuted);

    /// <summary>Just after signing in the taskbar may not be up yet: again, a few times.</summary>
    private void Add(int tries = 6)
    {
        if (over) return;
        again?.Cancel();
        Draw();
        tip = Tip;
        // (Still there from before: only the rest is told.)
        shown = Tell(0 /* NIM_ADD */, 1 | 2 | 4 | 0x80) || Tell(1 /* NIM_MODIFY */, 1 | 2 | 4 | 0x80);
        if (shown) Tell(4 /* NIM_SETVERSION */, 0);
        else if (tries > 1) again = Job.After(3, () => Add(tries - 1));
    }

    private void Update()
    {
        if (over || !shown) return;
        var text = Tip;
        if (!Draw() && text == tip) return;
        tip = text;
        Tell(1 /* NIM_MODIFY */, 2 | 4 | 0x80);
    }

    private string Tip
    {
        get
        {
            var state = model.WorkState is null && Muted ? Say("המיקרופון מושתק", "Microphone muted") : model.StatusText;
            return $"Kitte: {state}".First(120);
        }
    }

    private unsafe bool Tell(uint what, uint flags)
    {
        var d = new IconData { Size = (uint)sizeof(IconData), Window = HiddenWindow.Handle, Id = Id, Flags = flags, Message = Callback, Icon = icon, Version = 4 /* NOTIFYICON_VERSION_4 */ };
        tip.AsSpan(0, Math.Min(tip.Length, 127)).CopyTo(new Span<char>(d.Tip, 128));
        return Shell_NotifyIconW(what, &d);
    }

    /// <summary>Draws it for the taskbar as it is now. False when nothing changed.</summary>
    private bool Draw()
    {
        var bar = Native.FindWindowExW(0, 0, "Shell_TrayWnd", null);
        var dpi = (uint)Math.Round(Native.UiScaleOf(Native.MonitorFromWindow(bar, 1)) * 96);
        var size = Math.Max(16, Native.GetSystemMetricsForDpi(49 /* SM_CXSMICON */, dpi));
        // With high contrast the user's own colours count: muted is told by a line through it.
        var plain = SystemParameters.HighContrast;
        var color = plain ? SystemColors.WindowTextColor : Muted ? Theme.Muted : TaskbarIsLight ? Colors.Black : Colors.White;
        var wanted = (size, color, plain && Muted);
        if (icon != 0 && wanted == drawn) return false;
        var made = Made(size, color, plain && Muted);
        if (made == 0) return false;
        var old = icon;
        icon = made;
        drawn = wanted;
        // Windows took a copy of the old one.
        if (old != 0) DestroyIcon(old);
        return true;
    }

    private static bool TaskbarIsLight
    {
        get
        {
            try { return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0) is 1; }
            catch (Exception) { return false; }
        }
    }

    private static unsafe nint Made(int size, Color color, bool struck)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            // The shape stands in -6 -8 350 290.
            var scale = size / 350.0;
            dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, 6 * scale, (size - 290 * scale) / 2 + 8 * scale));
            dc.DrawGeometry(Brushes.White, null, Theme.KiteShape);
            dc.Pop();
            if (struck) dc.DrawLine(new Pen(Brushes.White, Math.Max(1.5, size / 10.0)), new Point(1, 1), new Point(size - 1, size - 1));
        }
        var picture = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        picture.Render(visual);
        var pixels = new byte[size * size * 4];
        picture.CopyPixels(pixels, size * 4, 0);
        // An icon wants its colour whole beside the opacity, not multiplied by it.
        for (var i = 0; i < pixels.Length; i += 4) { pixels[i] = color.B; pixels[i + 1] = color.G; pixels[i + 2] = color.R; }

        var header = new Native.BitmapInfoHeader { Size = (uint)sizeof(Native.BitmapInfoHeader), Width = size, Height = -size, Planes = 1, BitCount = 32 };
        nint sheet = Native.CreateDIBSection(0, &header, 0, out var bits, 0, 0), mask = 0;
        try
        {
            if (sheet == 0 || bits == 0) return 0;
            Marshal.Copy(pixels, 0, bits, pixels.Length);
            // Rows of whole 16-bit words, all zero: the opacity above decides.
            fixed (byte* none = new byte[(size + 15) / 16 * 2 * size]) mask = CreateBitmap(size, size, 1, 1, none);
            var info = new IconInfo { IsIcon = 1, Mask = mask, Color = sheet };
            return mask == 0 ? 0 : CreateIconIndirect(&info);
        }
        finally
        {
            if (sheet != 0) Native.DeleteObject(sheet);
            if (mask != 0) Native.DeleteObject(mask);
        }
    }

    // MARK: What comes from it

    private nint Heard(nint window, int message, nint w, nint l, ref bool handled)
    {
        if (over) return 0;
        if ((uint)message == taskbarCreated) { shown = false; Add(); return 0; }
        switch (message)
        {
            // Another theme, colours, displays or scale: a moment later, when Windows is done.
            case 0x001A or 0x007E or 0x02E0 or 0x0015 or 0x031A: // WM_SETTINGCHANGE, DISPLAYCHANGE, DPICHANGED, SYSCOLORCHANGE, THEMECHANGED
                Job.After(0.5, Update);
                break;
            case (int)Callback:
                handled = true;
                // The low half is what happened; the place is in w, as two signed halves.
                switch ((int)((long)l & 0xFFFF))
                {
                    case 0x400 or 0x401: Clicked(); break; // NIN_SELECT, NIN_KEYSELECT
                    case 0x7B: // WM_CONTEXTMENU
                        int x = (short)((long)w & 0xFFFF), y = (short)(((long)w >> 16) & 0xFFFF);
                        // (Not from inside this message: the menu stays open for as long as the user likes.)
                        MainActor.Post(() => ShowMenu(x, y));
                        break;
                }
                break;
        }
        return 0;
    }

    /// <summary>The line to write in, as the shortcut opens it; a second click closes it
    /// (it has closed already, because the click was outside it).</summary>
    private void Clicked()
    {
        if (model.BubbleExpanded) { model.SetBubbleExpanded(false); return; }
        if ((DateTime.UtcNow - lineClosedAt).TotalSeconds < 0.4) return;
        model.SetBubbleExpanded(true, focus: true);
    }

    private bool menuIsOpen;

    private void ShowMenu(int x, int y)
    {
        if (over || menuIsOpen || AppDelegate.Shared is not { } app) return;
        var lines = app.MenuLines();
        var menu = CreatePopupMenu();
        if (menu == 0) return;
        menuIsOpen = true;
        // The window the user was in: the menu takes the keyboard from it.
        var below = WindowLookup.Below();
        var chosen = 0;
        try
        {
            for (var i = 0; i < lines.Count; i++)
                if (lines[i] is { } line) AppendMenuW(menu, line.Checked ? 0x8u : 0, i + 1, line.Title.With("&", "&&") + (line.Keys.Length > 0 ? "\t" + line.Keys : ""));
                else AppendMenuW(menu, 0x800 /* a line between */, 0, null);
            var rtl = Languages.Current == AppLanguage.Hebrew;
            // TPM_RIGHTBUTTON, NONOTIFY, RETURNCMD; from right to left in Hebrew; on the side Windows is set to.
            var flags = 0x2u | 0x80 | 0x100 | (rtl ? 0x8000u : 0) | (Native.GetSystemMetrics(40 /* SM_MENUDROPALIGNMENT */) != 0 ? 0x8u : 0);
            // In front, a click anywhere else closes it; and without the message after it, it would not open a second time.
            Native.SetForegroundWindow(HiddenWindow.Handle);
            chosen = TrackPopupMenuEx(menu, flags, x, y, HiddenWindow.Handle, 0);
            Native.PostMessageW(HiddenWindow.Handle, Native.WmNull, 0, 0);
        }
        finally
        {
            DestroyMenu(menu);
            menuIsOpen = false;
        }
        // Back to where the user was, unless they clicked into another program.
        if (below is { } was && Native.GetForegroundWindow() is var now && (now == 0 || now == HiddenWindow.Handle)) Native.SetForegroundWindow(was);
        if (chosen > 0 && chosen <= lines.Count) lines[chosen - 1]?.Run();
    }

    // MARK: Windows

    /// <summary>NOTIFYICONDATAW, 976 bytes.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct IconData
    {
        public uint Size; public nint Window; public uint Id, Flags, Message; public nint Icon;
        public fixed char Tip[128];
        public uint State, StateMask;
        public fixed char Info[256];
        public uint Version;
        public fixed char InfoTitle[64];
        public uint InfoFlags; public Guid Item; public nint Balloon;
    }
    [StructLayout(LayoutKind.Sequential)] private struct IconInfo { public int IsIcon; public uint X, Y; public nint Mask, Color; }

    [DllImport("shell32.dll", ExactSpelling = true)] private static extern unsafe bool Shell_NotifyIconW(uint what, IconData* data);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern unsafe nint CreateIconIndirect(IconInfo* info);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool DestroyIcon(nint icon);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern unsafe nint CreateBitmap(int width, int height, uint planes, uint bits, byte* pixels);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern bool AppendMenuW(nint menu, uint flags, nint id, string? text);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint window, nint area);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool ChangeWindowMessageFilterEx(nint window, uint message, uint action, nint result);
}
