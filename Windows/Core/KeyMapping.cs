using System.Collections.Frozen;

namespace Kitte.Core;

/// <summary>Modifier keys, independent of the flag types of Win32 and WPF.
/// (The Mac's Command and Option are Win and Alt; there is no fn: on a PC that
/// key never reaches Windows.)</summary>
[Flags]
public enum Modifiers { None = 0, Shift = 1 << 0, Control = 1 << 1, Alt = 1 << 2, Win = 1 << 3 }

public static class ModifiersExtensions
{
    /// <summary>Order in which modifiers are pressed (and reversed on release).</summary>
    public static readonly ValueList<Modifiers> PressOrder = [Modifiers.Win, Modifiers.Control, Modifiers.Alt, Modifiers.Shift];

    public static bool Contains(this Modifiers m, Modifiers other) => (m & other) == other;
    public static bool IsEmpty(this Modifiers m) => m == Modifiers.None;

    public static ValueList<ushort> KeyCodes(this Modifiers m) => PressOrder.Where(p => m.Contains(p)).Select(p => KeyMapping.ModifierKeyCode[p]).ToValueList();

    /// <summary>"Ctrl+Alt", in the order Windows writes them.</summary>
    public static string DisplayString(this Modifiers m)
    {
        var s = new List<string>(4);
        if (m.Contains(Modifiers.Win)) s.Add("Win");
        if (m.Contains(Modifiers.Control)) s.Add("Ctrl");
        if (m.Contains(Modifiers.Alt)) s.Add("Alt");
        if (m.Contains(Modifiers.Shift)) s.Add("Shift");
        return s.Joined("+");
    }
}

/// <summary>A parsed key combination such as "ctrl+shift+t" or "Return".</summary>
public sealed record KeyCombo
{
    public KeyCombo(Modifiers modifiers, ushort? keyCode, string? keyName)
    {
        Modifiers = modifiers;
        KeyCode = keyCode;
        KeyName = keyName;
    }

    public Modifiers Modifiers { get; init; }
    /// <summary>Virtual key code (<c>VK_*</c>), null for a modifiers-only combo ("shift").</summary>
    public ushort? KeyCode { get; init; }
    /// <summary>Normalized name of the main key, for display and risk checks.</summary>
    public string? KeyName { get; init; }

    /// <summary>One name per physical key, whatever the brain called it ("del" and
    /// "Delete" are the same key). Risk is judged by this name.</summary>
    public string? CanonicalName => KeyCode switch
    {
        0x0D => "return",
        0x08 => "backspace",
        0x2E => "delete",
        0x1B => "escape",
        _ => KeyName,
    };

    /// <summary>What the key writes: a plain letter, digit or sign goes with its own
    /// character. By its place on the keyboard alone, "r" comes out as "ר" while the
    /// keyboard is in Hebrew (<see cref="LetterKeys"/>).</summary>
    public string? Character
    {
        get
        {
            if (KeyName is not { Length: 1 } name || name == " " || (Modifiers & ~Modifiers.Shift) != Modifiers.None) return null;
            if (!Modifiers.Contains(Modifiers.Shift)) return name;
            if (char.IsLetter(name[0])) return name.Upper();
            return KeyMapping.ShiftedCharacters.ContainsKey(name) ? name : KeyMapping.ShiftedCharacters.FirstOrDefault(s => s.Value == name).Key;
        }
    }

    public string DisplayString
    {
        get
        {
            var key = KeyName is { } k ? k.CharCount() == 1 ? k.Upper() : k : "";
            return Modifiers == Modifiers.None ? key : key.Length == 0 ? Modifiers.DisplayString() : Modifiers.DisplayString() + "+" + key;
        }
    }
}

public abstract class KeyMappingError(string message) : Exception(message)
{
    public sealed class Empty() : KeyMappingError("Empty key combination");
    public sealed class UnknownKey(string name) : KeyMappingError($"Unknown key name: {name}");
    public override bool Equals(object? obj) => obj is KeyMappingError e && e.GetType() == GetType() && e.Message == Message;
    public override int GetHashCode() => HashCode.Combine(GetType(), Message);
}

/// <summary>Parses xdotool-style key names (what computer-use models emit) into
/// Windows virtual keys. The Hebrew keyboards give the same virtual keys as the
/// English one, so shortcuts work whatever language is active.</summary>
public static class KeyMapping
{
    internal static readonly FrozenDictionary<Modifiers, ushort> ModifierKeyCode = new Dictionary<Modifiers, ushort>
    {
        [Modifiers.Win] = 0x5B, [Modifiers.Shift] = 0x10, [Modifiers.Alt] = 0x12, [Modifiers.Control] = 0x11,
    }.ToFrozenDictionary();

    /// <summary>A brain used to a Mac says cmd for what is Ctrl here.</summary>
    internal static readonly FrozenDictionary<string, Modifiers> ModifierNames = new Dictionary<string, Modifiers>
    {
        ["cmd"] = Modifiers.Control, ["command"] = Modifiers.Control, ["⌘"] = Modifiers.Control,
        ["ctrl"] = Modifiers.Control, ["control"] = Modifiers.Control, ["⌃"] = Modifiers.Control,
        ["super"] = Modifiers.Win, ["meta"] = Modifiers.Win, ["win"] = Modifiers.Win, ["windows"] = Modifiers.Win, ["⊞"] = Modifiers.Win,
        ["alt"] = Modifiers.Alt, ["option"] = Modifiers.Alt, ["opt"] = Modifiers.Alt, ["⌥"] = Modifiers.Alt,
        ["altgr"] = Modifiers.Control | Modifiers.Alt,
        ["shift"] = Modifiers.Shift, ["⇧"] = Modifiers.Shift,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    internal static readonly FrozenDictionary<string, ushort> KeyCodes = Names();

    private static FrozenDictionary<string, ushort> Names()
    {
        var m = new Dictionary<string, ushort>(StringComparer.Ordinal)
        {
            ["="] = 0xBB, ["-"] = 0xBD, ["["] = 0xDB, ["]"] = 0xDD, ["'"] = 0xDE, [";"] = 0xBA, ["\\"] = 0xDC, [","] = 0xBC, ["/"] = 0xBF, ["."] = 0xBE, ["`"] = 0xC0,
            ["return"] = 0x0D, ["enter"] = 0x0D, ["kp_enter"] = 0x0D,
            ["tab"] = 0x09, ["space"] = 0x20, [" "] = 0x20,
            ["backspace"] = 0x08, ["back_space"] = 0x08,
            // On a PC "delete" is the key that deletes forward.
            ["delete"] = 0x2E, ["del"] = 0x2E, ["forwarddelete"] = 0x2E,
            ["escape"] = 0x1B, ["esc"] = 0x1B,
            ["capslock"] = 0x14, ["caps_lock"] = 0x14,
            ["home"] = 0x24, ["end"] = 0x23,
            ["pageup"] = 0x21, ["page_up"] = 0x21, ["prior"] = 0x21, ["pgup"] = 0x21,
            ["pagedown"] = 0x22, ["page_down"] = 0x22, ["next"] = 0x22, ["pgdn"] = 0x22,
            ["left"] = 0x25, ["up"] = 0x26, ["right"] = 0x27, ["down"] = 0x28,
            ["help"] = 0x2F, ["insert"] = 0x2D, ["ins"] = 0x2D,
            ["minus"] = 0xBD, ["equal"] = 0xBB, ["plus"] = 0xBB, ["comma"] = 0xBC, ["period"] = 0xBE, ["slash"] = 0xBF,
            ["backslash"] = 0xDC, ["semicolon"] = 0xBA, ["apostrophe"] = 0xDE, ["quote"] = 0xDE, ["grave"] = 0xC0,
            ["bracketleft"] = 0xDB, ["bracketright"] = 0xDD,
            // xdotool aliases.
            ["arrowleft"] = 0x25, ["arrowright"] = 0x27, ["arrowup"] = 0x26, ["arrowdown"] = 0x28,
            // Keys a Mac does not have.
            ["printscreen"] = 0x2C, ["print"] = 0x2C, ["prtsc"] = 0x2C, ["prtscn"] = 0x2C, ["snapshot"] = 0x2C,
            ["pause"] = 0x13, ["apps"] = 0x5D, ["menu"] = 0x5D, ["contextmenu"] = 0x5D,
            ["numlock"] = 0x90, ["scrolllock"] = 0x91,
            ["kpmultiply"] = 0x6A, ["kpadd"] = 0x6B, ["kpsubtract"] = 0x6D, ["kpdecimal"] = 0x6E, ["kpdivide"] = 0x6F,
            // Media keys, with xdotool's names too.
            ["mute"] = 0xAD, ["volumemute"] = 0xAD, ["volumedown"] = 0xAE, ["volumeup"] = 0xAF,
            ["medianext"] = 0xB0, ["nexttrack"] = 0xB0, ["mediaprevious"] = 0xB1, ["mediaprev"] = 0xB1, ["previoustrack"] = 0xB1, ["prevtrack"] = 0xB1,
            ["mediastop"] = 0xB2, ["mediaplaypause"] = 0xB3, ["mediaplay"] = 0xB3, ["mediapause"] = 0xB3, ["playpause"] = 0xB3,
            ["xf86audiomute"] = 0xAD, ["xf86audiolowervolume"] = 0xAE, ["xf86audioraisevolume"] = 0xAF,
            ["xf86audionext"] = 0xB0, ["xf86audioprev"] = 0xB1, ["xf86audiostop"] = 0xB2, ["xf86audioplay"] = 0xB3, ["xf86audiopause"] = 0xB3,
            ["browserback"] = 0xA6, ["xf86back"] = 0xA6, ["browserforward"] = 0xA7, ["xf86forward"] = 0xA7,
        };
        for (var c = 'a'; c <= 'z'; c++) m[c.ToString()] = (ushort)(0x41 + c - 'a');
        for (var c = '0'; c <= '9'; c++) { m[c.ToString()] = (ushort)(0x30 + c - '0'); m["kp" + c] = (ushort)(0x60 + c - '0'); }
        for (var i = 1; i <= 24; i++) m["f" + i.Plain()] = (ushort)(0x70 + i - 1);
        return m.ToFrozenDictionary(StringComparer.Ordinal);
    }

    /// <summary>Keys that need Shift on a US layout when named by their character.</summary>
    internal static readonly FrozenDictionary<string, string> ShiftedCharacters = new Dictionary<string, string>
    {
        ["!"] = "1", ["@"] = "2", ["#"] = "3", ["$"] = "4", ["%"] = "5", ["^"] = "6", ["&"] = "7", ["*"] = "8", ["("] = "9", [")"] = "0",
        ["_"] = "-", ["+"] = "=", ["{"] = "[", ["}"] = "]", ["|"] = "\\", [":"] = ";", ["\""] = "'", ["<"] = ",", [">"] = ".", ["?"] = "/",
        ["~"] = "`",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    public static Modifiers? Modifier(string named)
    {
        var n = named.Lower();
        if (ModifierNames.TryGetValue(n, out var m)) return m;
        // "shift_l", "control_r", "super_l", "alt_l"
        var underscore = n.IndexOf('_', StringComparison.Ordinal);
        return underscore >= 0 && ModifierNames.TryGetValue(n[..underscore], out m) ? m : null;
    }

    public static ushort? KeyCode(string named)
    {
        var n = named.Lower();
        return KeyCodes.TryGetValue(n, out var code) || KeyCodes.TryGetValue(n.With("_", ""), out code) ? code : null;
    }

    /// <summary>Parses "ctrl+shift+t", "cmd+s", "Return", "alt+Tab", "ctrl++", "shift".</summary>
    public static KeyCombo Parse(string text)
    {
        var trimmed = text.Trim(' ', '\t', '\u00A0');
        if (trimmed.Length == 0) throw new KeyMappingError.Empty();
        var parts = trimmed.Parts("+").ToList();
        // "ctrl++" -> ["ctrl", "", ""]: the key is "+".
        if (trimmed == "+") parts = ["+"];
        else if (parts.Count >= 2 && parts[^1].Length == 0 && parts[^2].Length == 0)
        {
            parts.RemoveRange(parts.Count - 2, 2);
            parts.Add("+");
        }

        var modifiers = Modifiers.None;
        string? main = null;
        foreach (var part in parts.Select(p => p.Trim(' ', '\t', '\u00A0')).Where(p => p.Length > 0))
        {
            if (Modifier(part) is { } m) modifiers |= m;
            else if (main is null) main = part;
            else throw new KeyMappingError.UnknownKey(part);
        }
        if (main is not { } name) return new KeyCombo(modifiers, null, null);
        if (KeyCode(name) is { } code)
        {
            // An uppercase single letter means Shift+letter ("A").
            if (name.Length == 1 && char.IsUpper(name[0]) && modifiers == Modifiers.None) modifiers |= Modifiers.Shift;
            return new KeyCombo(modifiers, code, name.Lower());
        }
        if (ShiftedCharacters.TryGetValue(name, out var plain) && KeyCodes.TryGetValue(plain, out code))
            return new KeyCombo(modifiers | Modifiers.Shift, code, name);
        throw new KeyMappingError.UnknownKey(name);
    }
}
