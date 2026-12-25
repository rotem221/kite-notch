using System.Runtime.InteropServices;

namespace Kitte.App;

/// <summary>Whether the screen is locked. A question of Windows' own that takes the
/// whole screen (administrator's permission) counts too: nobody may look at
/// it or act on it.</summary>
public static class LockState
{
    private static volatile bool locked;
    private static bool listening;
    private static readonly System.Windows.Interop.HwndSourceHook Hook = Heard;

    /// <summary>It was locked or opened (main thread).</summary>
    public static event Action<bool>? Changed;

    /// <summary>Asks Windows to tell. Main thread, once, when Kitte starts.</summary>
    public static void Start()
    {
        if (listening) return;
        listening = true;
        HiddenWindow.Listen(Hook);
        Register(5);
        locked = AskedNow();
    }

    /// <summary>Just after signing in the service that tells may not be up yet: asked again.</summary>
    private static void Register(int tries)
    {
        if (WTSRegisterSessionNotification(HiddenWindow.Handle, 0 /* this session */) || tries <= 1) return;
        Job.After(5, () => Register(tries - 1));
    }

    public static bool ScreenIsLocked => locked || !DesktopIsOurs;

    /// <summary>The desktop that has the keyboard is the user's own. On the locked screen
    /// and behind an administrator's question it is one Kitte may not open.</summary>
    internal static bool DesktopIsOurs
    {
        get
        {
            var desktop = OpenInputDesktop(0, false, 0x0100 /* DESKTOP_SWITCHDESKTOP */);
            if (desktop == 0) return false;
            CloseDesktop(desktop);
            return true;
        }
    }

    private static nint Heard(nint window, int message, nint w, nint l, ref bool handled)
    {
        if (message != Native.WmSessionChange) return 0;
        // 7 locked, 8 opened; 2 and 4: another user, or a remote one, took the screen or left.
        bool? now = w switch { 7 => true, 8 => false, 2 or 4 => true, 1 or 3 => AskedNow(), _ => null };
        if (now is { } on && on != locked)
        {
            locked = on;
            Changed?.Invoke(on);
        }
        return 0;
    }

    /// <summary>WTSINFOEXW: the level (4 bytes, 4 empty), then session, state and flags.</summary>
    private static bool AskedNow()
    {
        if (!WTSQuerySessionInformationW(0, -1, 25 /* WTSSessionInfoEx */, out var info, out var size) || info == 0) return false;
        try { return size >= 20 && Marshal.ReadInt32(info) == 1 && Marshal.ReadInt32(info, 16) == 0; /* 0 locked, 1 not */ }
        finally { WTSFreeMemory(info); }
    }

    [DllImport("wtsapi32.dll", ExactSpelling = true)] private static extern bool WTSRegisterSessionNotification(nint window, uint which);
    [DllImport("wtsapi32.dll", ExactSpelling = true)] private static extern bool WTSQuerySessionInformationW(nint server, int session, int kind, out nint info, out uint size);
    [DllImport("wtsapi32.dll", ExactSpelling = true)] private static extern void WTSFreeMemory(nint memory);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool CloseDesktop(nint desktop);
}
