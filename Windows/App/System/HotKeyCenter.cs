using System.Runtime.InteropServices;
using System.Windows.Input;

namespace Kitte.App;

/// <summary>System-wide shortcuts through <c>RegisterHotKey</c> (needs no permission and
/// works while other apps are active). Main thread only.</summary>
public sealed class HotKeyCenter
{
    public static HotKeyCenter Shared { get; } = new();
    private readonly Dictionary<uint, (KeyShortcut Shortcut, Action Handler)> handlers = [];
    private readonly System.Windows.Interop.HwndSourceHook hook;
    private bool installed;

    private HotKeyCenter() => hook = Heard;

    /// <summary>False when Windows refused it: another program has it.</summary>
    public bool Register(uint id, KeyShortcut shortcut, Action handler)
    {
        InstallIfNeeded();
        Unregister(id);
        if (!RegisterHotKey(HiddenWindow.Handle, (int)id, shortcut.Modifiers.Flags() | NoRepeat, (uint)shortcut.Key)) return false;
        handlers[id] = (shortcut, handler);
        return true;
    }

    private void Unregister(uint id)
    {
        if (handlers.Remove(id)) UnregisterHotKey(HiddenWindow.Handle, (int)id);
    }

    /// <summary>Lets go of all of them (before new ones, or while one is being chosen).</summary>
    public void UnregisterAll()
    {
        foreach (var id in handlers.Keys.ToList()) Unregister(id);
    }

    /// <summary>One of Kitte's own: pressing it is not work in another app.</summary>
    internal bool Uses(int key, Modifiers modifiers) => handlers.Values.Any(h => h.Shortcut.Key == key && h.Shortcut.Modifiers.Flags() == modifiers.Flags());

    /// <summary>Shortcuts that other programs use now, and those that write a sign on one of
    /// the user's keyboards (the right Alt key is Ctrl+Alt to Windows). Windows
    /// has no list to ask for, so each one is tried and let go at once.</summary>
    public static HashSet<KeyShortcut> TakenByPC()
    {
        var taken = new HashSet<KeyShortcut>();
        var mine = Shared.handlers.Values.Select(h => h.Shortcut).ToHashSet();
        var window = HiddenWindow.Handle;
        const int trial = 0xBFFF; // the last id a program may use
        var keys = KeyShortcut.Letters.Keys.Concat(KeyShortcut.FunctionKeys.Keys).Concat(KeyShortcut.Others.Keys).Append(KeyShortcut.Space);
        var written = Written();
        foreach (var key in keys)
            for (var m = 1; m < 16; m++)
            {
                var s = new KeyShortcut(key, (KeyShortcutModifiers)m);
                if (!s.IsSafe || mine.Contains(s)) continue;
                if ((s.Modifiers & ~KeyShortcutModifiers.Shift) == (KeyShortcutModifiers.Control | KeyShortcutModifiers.Alt) && written.Contains((key, s.Modifiers.HasFlag(KeyShortcutModifiers.Shift)))) { taken.Add(s); continue; }
                if (RegisterHotKey(window, trial, s.Modifiers.Flags() | NoRepeat, (uint)key)) UnregisterHotKey(window, trial);
                // 1409: somebody has it. (Any other failure says nothing about this one.)
                else if (Marshal.GetLastPInvokeError() == 1409) taken.Add(s);
            }
        return taken;
    }

    /// <summary>The keys that write something with Ctrl+Alt, on any keyboard the user has.</summary>
    private static unsafe HashSet<(int Key, bool Shift)> Written()
    {
        var found = new HashSet<(int, bool)>();
        var layouts = stackalloc nint[32];
        var count = GetKeyboardLayoutList(32, layouts);
        var state = stackalloc byte[256];
        var text = stackalloc char[8];
        for (var i = 0; i < count; i++)
            foreach (var key in KeyShortcut.Letters.Keys)
                foreach (var shift in new[] { false, true })
                {
                    new Span<byte>(state, 256).Clear();
                    state[0x11] = state[0xA2] = state[0x12] = state[0xA5] = 0x80;
                    if (shift) state[0x10] = state[0xA0] = 0x80;
                    var scan = Native.MapVirtualKeyExW((uint)key, 0, layouts[i]);
                    var n = Native.ToUnicodeEx((uint)key, scan, state, text, 8, 4, layouts[i]);
                    // (An accent that waits for its letter counts too.)
                    if (n < 0 || n > 0 && !char.IsControl(text[0])) found.Add((key, shift));
                }
        return found;
    }

    private void Fire(uint id) { if (handlers.TryGetValue(id, out var h)) h.Handler(); }

    private void InstallIfNeeded()
    {
        if (installed) return;
        installed = true;
        HiddenWindow.Listen(hook);
    }

    private nint Heard(nint window, int message, nint w, nint l, ref bool handled)
    {
        if (message != Native.WmHotKey) return 0;
        handled = true;
        var id = (uint)w;
        MainActor.Post(() => Fire(id));
        return 0;
    }

    /// <summary>Held down, it counts once.</summary>
    private const uint NoRepeat = 0x4000;

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)] private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool UnregisterHotKey(nint window, int id);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern unsafe int GetKeyboardLayoutList(int count, nint* list);
}

/// <summary>The modifiers as <c>RegisterHotKey</c> and as WPF write them.</summary>
public static class ShortcutKeys
{
    private static readonly (KeyShortcutModifiers Own, uint Win32, ModifierKeys Wpf)[] Pairs =
    [
        (KeyShortcutModifiers.Control, 0x2, ModifierKeys.Control), (KeyShortcutModifiers.Alt, 0x1, ModifierKeys.Alt),
        (KeyShortcutModifiers.Shift, 0x4, ModifierKeys.Shift), (KeyShortcutModifiers.Win, 0x8, ModifierKeys.Windows),
    ];

    public static uint Flags(this KeyShortcutModifiers m) => Pairs.Where(p => m.HasFlag(p.Own)).Aggregate(0u, (all, p) => all | p.Win32);

    internal static uint Flags(this Modifiers m) =>
        (m.Contains(Modifiers.Control) ? 0x2u : 0) | (m.Contains(Modifiers.Alt) ? 0x1u : 0) | (m.Contains(Modifiers.Shift) ? 0x4u : 0) | (m.Contains(Modifiers.Win) ? 0x8u : 0);

    /// <summary>What is held now, for choosing a shortcut in Settings.</summary>
    public static KeyShortcutModifiers From(ModifierKeys keys) => Pairs.Where(p => keys.HasFlag(p.Wpf)).Aggregate(KeyShortcutModifiers.None, (all, p) => all | p.Own);

    /// <summary>The shortcut a key press in a window of Kitte's stands for.</summary>
    public static KeyShortcut From(KeyEventArgs e)
    {
        // With Alt held WPF puts the key elsewhere.
        var key = e.Key switch { Key.System => e.SystemKey, Key.ImeProcessed => e.ImeProcessedKey, Key.DeadCharProcessed => e.DeadCharProcessedKey, var k => k };
        return new(KeyInterop.VirtualKeyFromKey(key), From(e.KeyboardDevice.Modifiers));
    }
}
