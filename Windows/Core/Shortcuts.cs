using System.Collections.Frozen;
using System.Text.Json.Serialization;

namespace Kitte.Core;

/// <summary>The modifiers of a <see cref="KeyShortcut"/> (<c>KeyShortcut.Modifiers</c> on the
/// Mac). Saved as a number.</summary>
[Flags]
public enum KeyShortcutModifiers { None = 0, Control = 1, Alt = 2, Shift = 4, Win = 8 }

/// <summary>A key with modifiers, by its virtual key (<c>VK_*</c>): the same key in Hebrew and
/// in English.</summary>
public sealed record KeyShortcut
{
    [JsonConstructor]
    public KeyShortcut(int key, KeyShortcutModifiers modifiers)
    {
        Key = key;
        Modifiers = modifiers;
    }

    public int Key { get; init; }
    public KeyShortcutModifiers Modifiers { get; init; }

    public const int Space = 0x20, Escape = 0x1B;

    private const KeyShortcutModifiers Control = KeyShortcutModifiers.Control, Alt = KeyShortcutModifiers.Alt, Shift = KeyShortcutModifiers.Shift, Win = KeyShortcutModifiers.Win;

    /// <summary>Keys that write a letter or a sign (as on an English keyboard).</summary>
    internal static readonly FrozenDictionary<int, string> Letters = Enumerable.Range('A', 26).Concat(Enumerable.Range('0', 10))
        .Select(c => (Key: c, Name: ((char)c).ToString()))
        .Concat<(int Key, string Name)>([(0xBB, "="), (0xBD, "-"), (0xDD, "]"), (0xDB, "["), (0xDE, "'"), (0xBA, ";"), (0xDC, "\\"), (0xBC, ","), (0xBF, "/"), (0xBE, "."), (0xC0, "`")])
        .ToFrozenDictionary(k => k.Key, k => k.Name);
    internal static readonly FrozenDictionary<int, string> FunctionKeys = Enumerable.Range(1, 24).ToFrozenDictionary(n => 0x70 + n - 1, n => "F" + n.Plain());
    internal static readonly FrozenDictionary<int, string> Others = new Dictionary<int, string>
    {
        [0x0D] = "Enter", [0x09] = "Tab", [0x08] = "Backspace", [0x2E] = "Delete", [0x2D] = "Insert", [0x24] = "Home", [0x23] = "End", [0x21] = "Page Up", [0x22] = "Page Down",
        [0x25] = "←", [0x27] = "→", [0x28] = "↓", [0x26] = "↑",
    }.ToFrozenDictionary();

    /// <summary>The letter for a menu. Empty for keys a menu has no letter for.</summary>
    [JsonIgnore]
    public string MenuKey => Key == Space ? " " : Letters.TryGetValue(Key, out var l) ? l.Lower() : "";

    /// <summary>"Ctrl+Alt+L", in the order Windows writes them.</summary>
    [JsonIgnore]
    public string Title
    {
        get
        {
            var parts = new List<string>(5);
            if (Has(Win)) parts.Add("Win");
            if (Has(Control)) parts.Add("Ctrl");
            if (Has(Alt)) parts.Add("Alt");
            if (Has(Shift)) parts.Add("Shift");
            parts.Add(Key == Space ? Say("רווח", "Space") : Letters.GetValueOrDefault(Key) ?? FunctionKeys.GetValueOrDefault(Key) ?? Others.GetValueOrDefault(Key) ?? "?");
            return parts.Joined("+");
        }
    }

    private bool Has(KeyShortcutModifiers m) => (Modifiers & m) == m;

    /// <summary>Would not get in the way of typing or of other apps' own shortcuts: two
    /// of Ctrl, Alt and Win, or one of them with the space bar or a function
    /// key. (On the Mac a function key alone is enough; on a PC F1, F2, F5 and
    /// F11 alone belong to every program.)</summary>
    [JsonIgnore]
    public bool IsSafe
    {
        get
        {
            var function = FunctionKeys.ContainsKey(Key);
            if (Key == Escape || !(Key == Space || function || Letters.ContainsKey(Key) || Others.ContainsKey(Key))) return false;
            var strong = (Has(Control) ? 1 : 0) + (Has(Alt) ? 1 : 0) + (Has(Win) ? 1 : 0);
            return (strong >= 2 || strong == 1 && (Key == Space || function)) && !WritesASign;
        }
    }

    /// <summary>The right Alt key (AltGr) is Ctrl+Alt to Windows, and writes the third sign
    /// of a key: with these, ₪ on the Hebrew keyboard and € on most others.
    /// What else the user's own keyboards write that way only Windows knows;
    /// the app hands it over as taken.</summary>
    private bool WritesASign => Key is '4' or 'E' && Has(Control | Alt) && !Has(Win);

    /// <summary>Windows' own. It has no list of them to ask for, and some of them can be
    /// registered all the same and then stop working for the user.</summary>
    [JsonIgnore]
    public bool IsOfWindows
    {
        get
        {
            // The Windows key with nothing stronger beside it is Windows' for every key.
            if (Has(Win) && !Has(Control) && !Has(Alt)) return true;
            // All four are the Office key.
            if (Modifiers == (Win | Control | Alt | Shift)) return true;
            var isDigit = Key is >= '0' and <= '9';
            if (Has(Win | Control) && !Has(Alt))
                // New desktop, magnifier, on-screen keyboard, colour filter, Quick Assist, sound output, taskbar numbers…
                return isDigit || Key is 'B' or 'C' or 'D' or 'F' or 'L' or 'M' or 'N' or 'O' or 'Q' or 'S' or 'T' or 'V' or Space or 0x0D or 0x25 or 0x27 or 0x73;
            if (Has(Win | Alt) && !Has(Control))
                // Recording a game, HDR, the microphone, snapping a window, jump lists…
                return isDigit || Key is 'B' or 'D' or 'G' or 'K' or 'M' or 'R' or 'T' or 'W' or 0x25 or 0x26 or 0x27 or 0x28;
            // Ctrl+Alt+Delete, and the list of windows.
            if (Has(Control | Alt) && !Has(Win)) return Key is 0x2E or 0x09;
            // A window's own menu, and closing it.
            if (Has(Alt) && !Has(Win)) return Key is Space or 0x73 or 0x09;
            return false;
        }
    }

    /// <summary>Why this cannot turn listening on and off; null when it can.
    /// <paramref name="takenByPC"/>: what else the app found taken on this PC.</summary>
    public KeyShortcutProblem? Problem(IReadOnlyCollection<KeyShortcut>? takenByPC = null)
    {
        if (!IsSafe) return KeyShortcutProblem.Unsafe;
        return IsOfWindows || takenByPC?.Contains(this) == true || Enum.GetValues<ShortcutAction>().Any(a => a != ShortcutAction.Listen && a.Original() == this)
            ? KeyShortcutProblem.Taken : null;
    }
}

/// <summary><c>KeyShortcut.Problem</c> on the Mac.</summary>
public enum KeyShortcutProblem { Unsafe, Taken }

public enum ShortcutAction { Listen, Write, Draw, Stop }

public static class ShortcutActions
{
    private const KeyShortcutModifiers ControlAlt = KeyShortcutModifiers.Control | KeyShortcutModifiers.Alt;

    /// <summary>What each has. Only the one of listening can be changed: it is the one
    /// used all day. None of them writes a sign on the Hebrew or the English
    /// keyboard, where Ctrl+Alt is also AltGr.</summary>
    public static KeyShortcut Original(this ShortcutAction action) => action switch
    {
        ShortcutAction.Listen => new('L', ControlAlt),
        ShortcutAction.Write => new('K', ControlAlt),
        ShortcutAction.Draw => new('D', ControlAlt),
        _ => new(0xBE, ControlAlt),
    };
}
