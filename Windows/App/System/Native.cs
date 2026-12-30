using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace Kitte.App;

/// <summary>The Win32 calls that more than one file needs. Structures are laid
/// out for 64-bit Windows (x64 and arm64 are the same here). Every text is
/// UTF-16, every BOOL four bytes, every handle an <c>nint</c>.</summary>
internal static unsafe class Native
{
    // MARK: Structures

    [StructLayout(LayoutKind.Sequential)]
    public struct Point { public int X, Y; public readonly CGPoint Cg => new(X, Y); }

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect
    {
        public int Left, Top, Right, Bottom;
        public readonly CGRect Cg => new(Left, Top, Right - Left, Bottom - Top);
    }

    /// <summary>40 bytes: the kind, four empty bytes, and 32 of the largest member.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct Input { public uint Type; public InputUnion Data; }

    [StructLayout(LayoutKind.Explicit)]
    public struct InputUnion
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyInput Key;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MouseInput { public int X, Y; public uint Data, Flags, Time; public nuint Extra; }

    [StructLayout(LayoutKind.Sequential)]
    public struct KeyInput { public ushort Key, Scan; public uint Flags, Time; public nuint Extra; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MouseHook { public Point At; public uint Data, Flags, Time; public nuint Extra; }

    [StructLayout(LayoutKind.Sequential)]
    public struct KeyHook { public uint Key, Scan, Flags, Time; public nuint Extra; }

    [StructLayout(LayoutKind.Sequential)]
    public struct Message { public nint Window; public uint Id; public nint W, L; public uint Time; public Point At; public uint Private; }

    /// <summary>MONITORINFOEXW, 104 bytes.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct MonitorInfo { public uint Size; public Rect Monitor, Work; public uint Flags; public fixed char Device[32]; }

    [StructLayout(LayoutKind.Sequential)]
    public struct GuiThreadInfo { public uint Size, Flags; public nint Active, Focus, Capture, MenuOwner, MoveSize, Caret; public Rect CaretRect; }

    [StructLayout(LayoutKind.Sequential)]
    public struct LastInput { public uint Size, Time; }

    [StructLayout(LayoutKind.Sequential)]
    public struct BitmapInfoHeader { public uint Size; public int Width, Height; public ushort Planes, BitCount; public uint Compression, SizeImage; public int XPerMeter, YPerMeter; public uint Used, Important; }

    // MARK: Numbers

    public const uint InputMouse = 0, InputKeyboard = 1;
    public const uint MouseMove = 0x0001, LeftDown = 0x0002, LeftUp = 0x0004, RightDown = 0x0008, RightUp = 0x0010, MiddleDown = 0x0020, MiddleUp = 0x0040,
        Wheel = 0x0800, HorizontalWheel = 0x1000, VirtualDesk = 0x4000, Absolute = 0x8000;
    public const uint KeyExtended = 0x1, KeyUp = 0x2, KeyUnicode = 0x4;

    public const int GwlStyle = -16, GwlExStyle = -20;
    public const long WsVisible = 0x10000000, WsPopup = 0x80000000, WsChild = 0x40000000;
    public const long ExTopmost = 0x8, ExTransparent = 0x20, ExToolWindow = 0x80, ExAppWindow = 0x40000, ExLayered = 0x80000, ExNoActivate = 0x08000000;

    public const uint WmNull = 0x0000, WmClose = 0x0010, WmQuit = 0x0012, WmGetObject = 0x003D, WmTimer = 0x0113, WmHotKey = 0x0312, WmSessionChange = 0x02B1;
    public const int SwRestore = 9;
    public const uint GwOwner = 4, GaRoot = 2, GaRootOwner = 3;

    // MARK: Windows

    public delegate bool EnumWindow(nint window, nint data);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool EnumWindows(EnumWindow each, nint data);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool EnumChildWindows(nint parent, EnumWindow each, nint data);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] public static extern nint FindWindowExW(nint parent, nint after, string? className, string? title);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern nint GetForegroundWindow();
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool AllowSetForegroundWindow(uint pid);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool BringWindowToTop(nint window);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern void SwitchToThisWindow(nint window, bool altTab);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool AttachThreadInput(uint thread, uint to, bool attach);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern uint GetWindowThreadProcessId(nint window, out uint pid);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int GetClassNameW(nint window, char* text, int size);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int InternalGetWindowText(nint window, char* text, int size);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool IsWindow(nint window);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool IsWindowEnabled(nint window);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool IsIconic(nint window);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool IsHungAppWindow(nint window);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern nint GetWindow(nint window, uint which);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern nint GetAncestor(nint window, uint which);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern nint GetLastActivePopup(nint window);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern nint GetWindowLongPtrW(nint window, int index);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool GetLayeredWindowAttributes(nint window, out uint key, out byte alpha, out uint flags);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool ShowWindowAsync(nint window, int how);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern nint WindowFromPoint(Point at);
    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)] public static extern bool PostMessageW(nint window, uint message, nint w, nint l);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern nint SendMessageTimeoutW(nint window, uint message, nint w, nint l, uint flags, uint milliseconds, out nint result);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessageW(string name);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool ClientToScreen(nint window, ref Point at);
    [DllImport("dwmapi.dll", ExactSpelling = true)] private static extern int DwmGetWindowAttribute(nint window, uint attribute, void* value, uint size);

    [DllImport("user32.dll", ExactSpelling = true)] public static extern nint GetMenu(nint window);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern nint GetSubMenu(nint menu, int at);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern int GetMenuItemCount(nint menu);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern uint GetMenuState(nint menu, uint item, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int GetMenuStringW(nint menu, uint item, char* text, int size, uint flags);
    public const uint MfByPosition = 0x400, MfOwnerDrawn = 0x100, MfSeparator = 0x800;

    /// <summary>The words of an item by its place, as written: "&amp;Save\tCtrl+S".</summary>
    public static string MenuWords(nint menu, int at)
    {
        var text = stackalloc char[256];
        return new string(text, 0, Math.Max(0, GetMenuStringW(menu, (uint)at, text, 256, MfByPosition)));
    }

    public static string ClassOf(nint window)
    {
        var text = stackalloc char[257];
        return new string(text, 0, Math.Max(0, GetClassNameW(window, text, 257)));
    }

    /// <summary>Its title, without a message to it (a program that hangs does not hold Kitte up).</summary>
    public static string TitleOf(nint window)
    {
        var text = stackalloc char[512];
        return new string(text, 0, Math.Max(0, InternalGetWindowText(window, text, 512)));
    }

    public static int PidOf(nint window) { _ = GetWindowThreadProcessId(window, out var pid); return (int)pid; }
    public static long StyleOf(nint window) => GetWindowLongPtrW(window, GwlStyle) & 0xFFFFFFFF;
    public static long ExStyleOf(nint window) => GetWindowLongPtrW(window, GwlExStyle) & 0xFFFFFFFF;

    /// <summary>What is seen of it: without the shadow and the invisible edges Windows 10 and 11 add.</summary>
    public static CGRect? FrameOf(nint window)
    {
        Rect r;
        if (DwmGetWindowAttribute(window, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, &r, (uint)sizeof(Rect)) == 0 && r.Right > r.Left && r.Bottom > r.Top) return r.Cg;
        return GetWindowRect(window, out r) ? r.Cg : null;
    }

    /// <summary>Hidden by Windows itself: on another virtual desktop, or a Store app that sleeps.</summary>
    public static bool IsCloaked(nint window)
    {
        uint cloaked = 0;
        return DwmGetWindowAttribute(window, 14 /* DWMWA_CLOAKED */, &cloaked, sizeof(uint)) == 0 && cloaked != 0;
    }

    // MARK: Mouse, keyboard, time

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)] public static extern uint SendInput(uint count, Input* inputs, int size);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool GetCursorPos(out Point at);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern uint GetDoubleClickTime();
    [DllImport("user32.dll", ExactSpelling = true)] public static extern uint MapVirtualKeyExW(uint code, uint type, nint layout);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern nint GetKeyboardLayout(uint thread);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int GetKeyboardLayoutList(int count, nint* list);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern short VkKeyScanExW(char character, nint layout);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool SystemParametersInfoW(uint what, uint number, void* value, uint how);
    /// <summary>The keyboards the user has, in their order.</summary>
    public static nint[] KeyboardLayouts()
    {
        var list = stackalloc nint[32];
        return new ReadOnlySpan<nint>(list, Math.Max(0, GetKeyboardLayoutList(32, list))).ToArray();
    }
    /// <summary>Each window keeps a language of its own (a choice in Windows' settings; usually one serves all).</summary>
    public static bool LanguagePerWindow { get { int own = 0; return SystemParametersInfoW(0x104E /* SPI_GETTHREADLOCALINPUTSETTINGS */, 0, &own, 0) && own != 0; } }
    /// <summary>What a key writes on a keyboard by itself, or with Shift. Leaves the keyboard's own state alone.</summary>
    public static string Writes(nint layout, ushort key, bool shift)
    {
        var state = stackalloc byte[256];
        new Span<byte>(state, 256).Clear();
        if (shift) state[0x10] = state[0xA0] = 0x80;
        var text = stackalloc char[8];
        var n = ToUnicodeEx(key, MapVirtualKeyExW(key, 0, layout), state, text, 8, 4, layout);
        return n <= 0 ? "" : new string(text, 0, Math.Min(n, 8));
    }
    [DllImport("user32.dll", ExactSpelling = true)] public static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern short GetKeyState(int key);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern int ToUnicodeEx(uint key, uint scan, byte* state, char* text, int size, uint flags, nint layout);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool GetLastInputInfo(ref LastInput info);

    // MARK: Hooks and message loops

    public delegate nint HookProc(int code, nint w, nint l);
    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)] public static extern nint SetWindowsHookExW(int kind, HookProc proc, nint module, uint thread);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern nint CallNextHookEx(nint hook, int code, nint w, nint l);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern int GetMessageW(out Message message, nint window, uint first, uint last);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool PeekMessageW(out Message message, nint window, uint first, uint last, uint remove);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool PostThreadMessageW(uint thread, uint message, nint w, nint l);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern nuint SetTimer(nint window, nuint id, uint milliseconds, nint proc);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool KillTimer(nint window, nuint id);
    public delegate void WinEventProc(nint hook, uint what, nint window, int objectId, int childId, uint thread, uint time);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern nint SetWinEventHook(uint first, uint last, nint module, WinEventProc proc, uint pid, uint thread, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool UnhookWinEvent(nint hook);
    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] public static extern nint GetModuleHandleW(string? name);
    [DllImport("kernel32.dll", ExactSpelling = true)] public static extern uint GetCurrentThreadId();

    // MARK: Displays and drawing

    public delegate bool EnumMonitor(nint monitor, nint dc, nint rect, nint data);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool EnumDisplayMonitors(nint dc, nint clip, EnumMonitor each, nint data);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool GetMonitorInfoW(nint monitor, MonitorInfo* info);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern nint MonitorFromPoint(Point at, uint otherwise);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern nint MonitorFromWindow(nint window, uint otherwise);
    [DllImport("shcore.dll", ExactSpelling = true)] public static extern int GetDpiForMonitor(nint monitor, int kind, out uint x, out uint y);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern nint GetDC(nint window);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern int ReleaseDC(nint window, nint dc);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool PrintWindow(nint window, nint dc, uint flags);
    [DllImport("gdi32.dll", ExactSpelling = true)] public static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll", ExactSpelling = true)] public static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll", ExactSpelling = true)] public static extern nint CreateDIBSection(nint dc, BitmapInfoHeader* info, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll", ExactSpelling = true)] public static extern nint SelectObject(nint dc, nint thing);
    [DllImport("gdi32.dll", ExactSpelling = true)] public static extern bool DeleteObject(nint thing);
    [DllImport("gdi32.dll", ExactSpelling = true)] public static extern bool BitBlt(nint to, int x, int y, int width, int height, nint from, int fromX, int fromY, uint how);
    [DllImport("gdi32.dll", ExactSpelling = true)] public static extern bool GdiFlush();

    /// <summary>A display's whole area, the area without the taskbar, and its device name.</summary>
    public static bool Monitor(nint monitor, out CGRect whole, out CGRect work, out bool main, out string device)
    {
        var info = new MonitorInfo { Size = (uint)sizeof(MonitorInfo) };
        var ok = GetMonitorInfoW(monitor, &info);
        whole = info.Monitor.Cg;
        work = info.Work.Cg;
        main = (info.Flags & 1) != 0;
        device = ok ? new string(info.Device) : "";
        return ok;
    }

    public static List<nint> Monitors()
    {
        var all = new List<nint>();
        EnumMonitor each = (monitor, _, _, _) => { all.Add(monitor); return true; };
        EnumDisplayMonitors(0, 0, each, 0);
        GC.KeepAlive(each);
        return all;
    }

    /// <summary>1 at 100 %, 1.5 at 150 %.</summary>
    public static double UiScaleOf(nint monitor) => GetDpiForMonitor(monitor, 0, out var x, out _) == 0 && x > 0 ? x / 96.0 : 1;

    // MARK: Processes

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)] public static extern nint OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll", ExactSpelling = true)] public static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern nint GetCurrentProcess();
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern bool QueryFullProcessImageNameW(nint process, uint flags, char* path, ref uint size);
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern int GetApplicationUserModelId(nint process, ref uint length, char* id);
    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)] private static extern bool OpenProcessToken(nint process, uint access, out nint token);
    [DllImport("advapi32.dll", ExactSpelling = true)] private static extern bool GetTokenInformation(nint token, int kind, void* info, uint size, out uint needed);
    [DllImport("advapi32.dll", ExactSpelling = true)] private static extern byte* GetSidSubAuthorityCount(nint sid);
    [DllImport("advapi32.dll", ExactSpelling = true)] private static extern uint* GetSidSubAuthority(nint sid, uint index);

    private const uint QueryLimited = 0x1000;
    private const int AccessDenied = 5;

    /// <summary>The program file of a process, or null when Windows does not say.</summary>
    public static string? PathOf(int pid)
    {
        var process = OpenProcess(QueryLimited, false, (uint)pid);
        if (process == 0) return null;
        try
        {
            const int longest = 32768;
            var buffer = new char[longest];
            uint size = longest;
            fixed (char* p = buffer) return QueryFullProcessImageNameW(process, 0, p, ref size) ? new string(p, 0, (int)size) : null;
        }
        finally { CloseHandle(process); }
    }

    /// <summary>The Start menu id of a Store app's process; null for ordinary programs.</summary>
    public static string? UserModelIdOf(int pid)
    {
        var process = OpenProcess(QueryLimited, false, (uint)pid);
        if (process == 0) return null;
        try
        {
            var text = stackalloc char[256];
            uint size = 256;
            return GetApplicationUserModelId(process, ref size, text) == 0 && size > 1 ? new string(text) : null;
        }
        finally { CloseHandle(process); }
    }

    /// <summary>Kitte's own level: 0x2000 for an ordinary program, 0x3000 as administrator.</summary>
    private static readonly uint OwnLevel = LevelOf(GetCurrentProcess(), out _) ?? 0x2000;

    private static uint? LevelOf(nint process, out bool denied)
    {
        denied = false;
        if (!OpenProcessToken(process, 0x0008 /* TOKEN_QUERY */, out var token)) { denied = Marshal.GetLastPInvokeError() == AccessDenied; return null; }
        try
        {
            // TOKEN_MANDATORY_LABEL: a pointer to the SID and its attributes, then the SID itself.
            var info = stackalloc byte[128];
            if (!GetTokenInformation(token, 25 /* TokenIntegrityLevel */, info, 128, out _)) return null;
            var sid = *(nint*)info;
            var count = *GetSidSubAuthorityCount(sid);
            return count == 0 ? null : *GetSidSubAuthority(sid, (uint)(count - 1));
        }
        finally { CloseHandle(token); }
    }

    /// <summary>The program runs above Kitte (as administrator, or part of
    /// Windows' own protection): Windows then drops what Kitte sends to it and
    /// tells nobody, so it is asked first.</summary>
    public static bool IsAboveKitte(int pid)
    {
        if (pid <= 0 || pid == Environment.ProcessId) return false;
        var process = OpenProcess(QueryLimited, false, (uint)pid);
        // Anything but "denied" (it has just ended) is not a reason to refuse.
        if (process == 0) return Marshal.GetLastPInvokeError() == AccessDenied;
        try
        {
            // An ordinary program may not even look at the token of one that is above it.
            return LevelOf(process, out var denied) is { } level ? level > OwnLevel : denied;
        }
        finally { CloseHandle(process); }
    }
}

/// <summary>One window of Kitte's that is never shown: it receives the
/// shortcuts, the clicks on the icon by the clock and the news about a locked
/// screen, and owns what Kitte puts on the clipboard. Main thread only.</summary>
internal static class HiddenWindow
{
    private static HwndSource? source;

    public static nint Handle => Source.Handle;

    /// <summary>Hears every message that comes to it. (Hooks are held weakly by
    /// WPF: the caller keeps the delegate.)</summary>
    public static void Listen(HwndSourceHook hook) => Source.AddHook(hook);

    private static HwndSource Source => source ??= new HwndSource(new HwndSourceParameters("Kitte messages")
    {
        // An ordinary top-level window without WS_VISIBLE: a message-only one
        // gets no broadcasts ("TaskbarCreated").
        WindowStyle = unchecked((int)0x80000000),
        ExtendedWindowStyle = (int)(Native.ExToolWindow | Native.ExNoActivate),
        PositionX = 0, PositionY = 0, Width = 0, Height = 0,
    });
}
