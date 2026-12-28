namespace Kitte.Core;

/// <summary>How a plain letter, digit or sign gets to a program as itself, whatever the
/// keyboard's language.
///
/// Windows sends a key by its place, and the program that has the keyboard reads it
/// in the language in use: "r" becomes "ר" with a Hebrew keyboard, and a page that
/// picks a tool by the letter does not know it. An event with the letter alone
/// (<c>KEYEVENTF_UNICODE</c>) is no answer: it names no key, so what goes by keys
/// (games, tools, menus) would miss it. So the window is put in English for a moment,
/// and what comes is a whole key. (On the Mac an event carries its letter along.)</summary>
public static class LetterKeys
{
    public abstract record Way
    {
        /// <summary>The key writes itself already, or nothing can be done about it.</summary>
        public sealed record AsItIs : Way { public static readonly AsItIs It = new(); }
        /// <summary>On this keyboard the sign is on another key ("/" on a German one is Shift+7).</summary>
        public sealed record OnKey(ushort Code, bool Shift) : Way;
        /// <summary>First the window goes over to this one of the user's own keyboards.</summary>
        public sealed record InLayout(nint Layout) : Way;
    }

    /// <param name="now">The keyboard of the window in use. 0: not known (a console).</param>
    /// <param name="all">The keyboards the user has. None is ever added.</param>
    /// <param name="writes">What a key writes on a keyboard, without and with Shift.</param>
    /// <param name="find">Where a keyboard has a sign, by itself or with Shift.</param>
    public static Way For(KeyCombo combo, nint now, IReadOnlyList<nint> all, Func<nint, ushort, bool, string> writes, Func<nint, char, (ushort Code, bool Shift)?> find)
    {
        if (now == 0 || combo.Character is not { } wanted || combo.KeyCode is not { } code) return Way.AsItIs.It;
        var shift = combo.Modifiers.Contains(Modifiers.Shift);
        bool Right(nint layout) => string.Equals(writes(layout, code, shift), wanted, StringComparison.Ordinal);
        bool Latin(nint layout) => writes(layout, 0x41, false) is [>= 'a' and <= 'z'];
        if (Right(now)) return Way.AsItIs.It;
        if (!Latin(now))
            foreach (var other in all)
                if (other != now && Latin(other) && Right(other)) return new Way.InLayout(other);
        // (A letter or a digit is its key: what goes by keys must not get Shift with it.)
        if (!char.IsAsciiLetterOrDigit(wanted[0]) && find(now, wanted[0]) is { } there) return new Way.OnKey(there.Code, there.Shift);
        return Way.AsItIs.It;
    }
}
