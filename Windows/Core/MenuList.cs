namespace Kitte.Core;

/// <summary>A program's commands as the brain reads them: one line for each menu.</summary>
public static class MenuList
{
    /// <param name="Path">The item, or the submenu and the item in it.</param>
    /// <param name="Shortcut">"Ctrl+N", as the program writes it; empty when it has none.</param>
    /// <param name="Enabled">It can be chosen now.</param>
    public sealed record Item(IReadOnlyList<string> Path, string Shortcut, bool Enabled)
    {
        internal string Text => Path.Joined(" > ") + (Shortcut.Length == 0 ? "" : " " + Shortcut) + (Enabled ? "" : " (off now)");

        /// <summary>From a menu's own words: "&amp;Save as...\tCtrl+Shift+S".</summary>
        public static Item? Written(IReadOnlyList<string> above, string words, bool enabled)
        {
            var parts = words.Split('\t');
            var name = Name(parts[0]);
            return name.Length == 0 ? null : new([.. above, name], parts.Length > 1 ? parts[1].Trim() : "", enabled);
        }
    }

    public sealed record Menu(string Title, IReadOnlyList<Item> Items);

    /// <summary>Without the mark of the key that opens it ("&amp;File"; "&amp;&amp;" is a real one).</summary>
    public static string Name(string words) => words.With("&&", "\0").With("&", "").With("\0", "&").Trim();

    public static string Text(string app, IReadOnlyList<Menu> menus, string? find, int limit = 7000)
    {
        var word = find?.Trim().Lower() ?? "";
        var text = $"Commands of {app}:";
        var any = false;
        foreach (var m in menus)
        {
            var items = word.Length == 0 ? m.Items : [.. m.Items.Where(i => m.Title.Lower().Has(word) || i.Path.Any(p => p.Lower().Has(word)))];
            if (items.Count == 0) continue;
            any = true;
            text += $"\n{m.Title}: {items.Select(i => i.Text).Joined(" · ")}";
        }
        if (!any) return word.Length == 0 ? $"{app} shows no commands this way: look at its window." : $"No command with \"{find}\" in {app}. It has: {menus.Select(m => m.Title).Joined(", ")}.";
        return text.Length > limit ? text[..limit] + "… (more: use find)" : text;
    }
}
