using System.Runtime.InteropServices;

namespace Kitte.App;

/// <summary>Watches for the user's own mouse and keyboard while the agent works.
/// Events the agent posted carry <see cref="InputController.Marker"/> and are ignored.</summary>
public sealed class ActivityMonitor
{
    private IDisposable? monitor;
    private DateTime? lastEscape;
    public Action? OnUserActivity { get; set; }
    public Action? OnEscape { get; set; }

    public void Start()
    {
        Stop();
        monitor = UserInput.Listen(Handle);
    }

    public void Stop()
    {
        monitor?.Dispose();
        monitor = null;
    }

    private void Handle(HandEvent e)
    {
        if (e.Kind is HandKind.LeftUp) return;
        // Esc twice within a second stops the agent. One Esc is the user's
        // own (closing a menu or dialog in their app) and only counts as
        // activity, so working side by side never stops a task by accident.
        if (e.Kind == HandKind.KeyDown && e.Key == 0x1B && !e.Repeat)
        {
            if (lastEscape is { } last && (DateTime.UtcNow - last).TotalSeconds < 1)
            {
                lastEscape = null;
                OnEscape?.Invoke();
                return;
            }
            lastEscape = DateTime.UtcNow;
        }
        OnUserActivity?.Invoke();
    }
}

internal enum HandKind { LeftDown, LeftUp, RightDown, MiddleDown, Drag, Wheel, HorizontalWheel, KeyDown }

/// <summary>Something the user did with the mouse or the keyboard, outside Kitte.</summary>
internal readonly record struct HandEvent(HandKind Kind)
{
    public CGPoint At { get; init; }
    /// <summary>120 for one step of the wheel; positive is up, or right.</summary>
    public int Delta { get; init; }
    public ushort Key { get; init; }
    public ushort Scan { get; init; }
    /// <summary>The key is held and sends itself again.</summary>
    public bool Repeat { get; init; }
    public Modifiers Modifiers { get; init; }
    /// <summary>The right Alt key: with it Ctrl+Alt writes a sign and is no shortcut.</summary>
    public bool AltGr { get; init; }
    public bool Caps { get; init; }
    /// <summary>Windows' own clock, in milliseconds.</summary>
    public uint Time { get; init; }

    /// <summary>What the key writes in the program in front; empty when nothing.</summary>
    public unsafe string Text
    {
        get
        {
            // Text that another program types (dictation, the touch keyboard).
            if (Key == 0xE7) return Scan >= 0x20 ? ((char)Scan).ToString() : "";
            var state = stackalloc byte[256];
            new Span<byte>(state, 256).Clear();
            if (Modifiers.Contains(Modifiers.Shift)) state[0x10] = state[0xA0] = 0x80;
            if (Modifiers.Contains(Modifiers.Control)) state[0x11] = state[0xA2] = 0x80;
            if (Modifiers.Contains(Modifiers.Alt)) state[0x12] = state[AltGr ? 0xA5 : 0xA4] = 0x80;
            if (Caps) state[0x14] = 1;
            state[Key & 0xFF] |= 0x80;
            var layout = Native.GetKeyboardLayout(Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out _));
            var text = stackalloc char[8];
            // 4: leaves the keyboard's own state (an accent that waits for its letter) alone.
            var n = Native.ToUnicodeEx(Key, Scan, state, text, 8, 4, layout);
            return n <= 0 ? "" : new string([.. new string(text, 0, Math.Min(n, 8)).Where(c => !char.IsControl(c))]);
        }
    }
}

/// <summary>The low-level hooks, on a thread of their own that does nothing else, so
/// that the user's mouse never waits for Kitte. They are there only while
/// somebody listens. What happens in Kitte's own windows is not reported (as
/// on the Mac), and neither are Kitte's own shortcuts. Of a program that runs
/// as administrator Windows tells an ordinary one nothing.</summary>
internal static class UserInput
{
    private static readonly List<Action<HandEvent>> Listeners = [];
    private static Hooks? hooks;

    /// <summary>Main thread; told there too. Dispose of the result to stop.</summary>
    public static IDisposable Listen(Action<HandEvent> heard)
    {
        Listeners.Add(heard);
        hooks ??= new Hooks();
        return new Ending(() =>
        {
            Listeners.Remove(heard);
            if (Listeners.Count > 0) return;
            hooks?.Stop();
            hooks = null;
        });
    }

    private static void Tell(HandEvent e)
    {
        if (e.Kind == HandKind.KeyDown && HotKeyCenter.Shared.Uses(e.Key, e.Modifiers)) return;
        foreach (var heard in Listeners.ToArray()) heard(e);
    }

    private sealed class Ending(Action end) : IDisposable
    {
        private Action? end = end;
        public void Dispose() { end?.Invoke(); end = null; }
    }

    private sealed class Hooks
    {
        // Kept here for as long as Windows may call them.
        private readonly Native.HookProc onMouse, onKey;
        private nint mouse, keyboard;
        private uint thread;
        private volatile bool over;
        private readonly ManualResetEventSlim ready = new();

        private readonly long[] downAt = new long[256];
        private bool leftDown, caps;
        private CGPoint lastDrag;
        private uint lastSeen;

        public Hooks()
        {
            onMouse = Mouse;
            onKey = Key;
            new Thread(Run) { IsBackground = true, Name = "Kitte.UserInput", Priority = ThreadPriority.Highest }.Start();
        }

        public void Stop()
        {
            over = true;
            ready.Wait(1000);
            if (thread != 0) Native.PostThreadMessageW(thread, Native.WmQuit, 0, 0);
        }

        private void Run()
        {
            // Asking for a message makes the queue, so that "quit" can reach it.
            Native.PeekMessageW(out _, 0, 0, 0, 0);
            thread = Native.GetCurrentThreadId();
            ready.Set();
            caps = (Native.GetKeyState(0x14) & 1) != 0;
            Hook();
            var timer = Native.SetTimer(0, 0, 10_000, 0);
            while (!over && Native.GetMessageW(out var m, 0, 0, 0) > 0)
                if (m.Id == Native.WmTimer) CheckAlive();
            Native.KillTimer(0, timer);
            Unhook();
        }

        private void Hook()
        {
            lastSeen = (uint)Environment.TickCount;
            var module = Native.GetModuleHandleW(null);
            mouse = Native.SetWindowsHookExW(14, onMouse, module, 0);
            keyboard = Native.SetWindowsHookExW(13, onKey, module, 0);
        }

        private void Unhook()
        {
            if (mouse != 0) Native.UnhookWindowsHookEx(mouse);
            if (keyboard != 0) Native.UnhookWindowsHookEx(keyboard);
            mouse = keyboard = 0;
        }

        /// <summary>A hook that once answered too late (the PC was very busy) is taken out
        /// by Windows without a word. Input that the hooks did not see tells.</summary>
        private void CheckAlive()
        {
            var last = new Native.LastInput { Size = 8 };
            if (!Native.GetLastInputInfo(ref last) || unchecked((int)(last.Time - lastSeen)) < 3000) return;
            Unhook();
            Hook();
        }

        private unsafe nint Mouse(int code, nint w, nint l)
        {
            if (code == 0)
            {
                var e = (Native.MouseHook*)l;
                lastSeen = e->Time;
                if (e->Extra != InputController.Marker) Mouse((int)w, e);
            }
            return Native.CallNextHookEx(0, code, w, l);
        }

        private unsafe void Mouse(int message, Native.MouseHook* e)
        {
            var at = e->At.Cg;
            HandKind kind;
            switch (message)
            {
                case 0x0200: // moved
                    // Only with the button held, and not for tiny jitter.
                    if (!leftDown || at.DistanceTo(lastDrag) < 6) return;
                    lastDrag = at;
                    Post(new(HandKind.Drag) { At = at, Time = e->Time });
                    return;
                case 0x0201: kind = HandKind.LeftDown; break;
                case 0x0202:
                    if (!leftDown) return;
                    leftDown = false;
                    Post(new(HandKind.LeftUp) { At = at, Time = e->Time });
                    return;
                case 0x0204: kind = HandKind.RightDown; break;
                case 0x0207 or 0x020B: kind = HandKind.MiddleDown; break; // (and the side buttons)
                case 0x020A: kind = HandKind.Wheel; break;
                case 0x020E: kind = HandKind.HorizontalWheel; break;
                default: return;
            }
            // Quick: this asks no other program.
            if (Native.PidOf(Native.WindowFromPoint(e->At)) == Environment.ProcessId) return;
            if (kind == HandKind.LeftDown) { leftDown = true; lastDrag = at; }
            Post(new(kind) { At = at, Time = e->Time, Delta = kind is HandKind.Wheel or HandKind.HorizontalWheel ? (short)(e->Data >> 16) : 0, Modifiers = Held(out _) });
        }

        private unsafe nint Key(int code, nint w, nint l)
        {
            if (code == 0)
            {
                var e = (Native.KeyHook*)l;
                lastSeen = e->Time;
                if (e->Extra != InputController.Marker) Key(e);
            }
            return Native.CallNextHookEx(0, code, w, l);
        }

        private unsafe void Key(Native.KeyHook* e)
        {
            var key = (int)(e->Key & 0xFF);
            if ((e->Flags & 0x80) != 0) { downAt[key] = 0; return; }
            var now = Environment.TickCount64;
            // (A key whose release was not seen, over a locked screen, is not held for ever.)
            var repeat = downAt[key] != 0 && now - downAt[key] < 1200;
            downAt[key] = now;
            if (key == 0x14 && !repeat) caps = !caps;
            // The modifiers by themselves are not work.
            if (key is 0x10 or 0x11 or 0x12 or 0x14 or 0x5B or 0x5C or (>= 0xA0 and <= 0xA5)) return;
            if (Native.PidOf(Native.GetForegroundWindow()) == Environment.ProcessId) return;
            var held = Held(out var altGr);
            Post(new(HandKind.KeyDown) { Key = (ushort)e->Key, Scan = (ushort)e->Scan, Repeat = repeat, Modifiers = held, AltGr = altGr, Caps = caps, Time = e->Time });
        }

        /// <summary>The modifiers the user holds: seen going down here (so not Kitte's), and still down.</summary>
        private Modifiers Held(out bool altGr)
        {
            bool Down(int key) => downAt[key] != 0 && Native.GetAsyncKeyState(key) < 0;
            var m = Modifiers.None;
            if (Down(0xA0) || Down(0xA1)) m |= Modifiers.Shift;
            if (Down(0xA2) || Down(0xA3)) m |= Modifiers.Control;
            altGr = Down(0xA5);
            if (altGr || Down(0xA4)) m |= Modifiers.Alt;
            if (Down(0x5B) || Down(0x5C)) m |= Modifiers.Win;
            return m;
        }

        private void Post(HandEvent e)
        {
            if (!over) MainActor.Post(() => { if (!over) Tell(e); });
        }
    }
}
