namespace Kitte.Core;

/// <summary>What the PC knows about its fonts. The app sets it when it starts.</summary>
public interface IFontCatalog
{
    IReadOnlyList<string> Families { get; }
    bool HasHebrew(string family);
    /// <summary>How wide words are in it, in units of the font's size.</summary>
    double Width(string text, string family);
}

/// <summary>The fonts of this PC, by the names people and models give them.</summary>
public static class FontBook
{
    public static IFontCatalog? Catalog { get; set; }

    private static readonly Lock gate = new();
    // Asked for in every frame of a drawing, so what was found is kept for a while.
    private static (DateTime At, IFontCatalog? Of, IReadOnlyList<string> Families, Dictionary<string, string?> Found) known = (DateTime.MinValue, null, [], []);

    private static void Refresh()
    {
        if (known.Of == Catalog && (DateTime.UtcNow - known.At).TotalSeconds < 60) return;
        known = (DateTime.UtcNow, Catalog, [.. (Catalog?.Families ?? []).Distinct().Order(StringComparer.OrdinalIgnoreCase)], []);
    }

    public static IReadOnlyList<string> Families { get { lock (gate) { Refresh(); return known.Families; } } }

    /// <summary>The installed family for a name, or for the first that is here of
    /// several ("David, Times New Roman, serif"). null: none of them is.</summary>
    public static string? Family(string? asked)
    {
        if (string.IsNullOrEmpty(asked)) return null;
        lock (gate)
        {
            Refresh();
            if (!known.Found.TryGetValue(asked, out var family)) known.Found[asked] = family = Find(asked, known.Families);
            return family;
        }
    }

    private static readonly Dictionary<string, string> general = new(StringComparer.OrdinalIgnoreCase)
    {
        ["serif"] = "Times New Roman", ["monospace"] = "Courier New", ["monospaced"] = "Courier New", ["cursive"] = "Segoe Script", ["handwriting"] = "Segoe Print",
    };

    /// <summary>The regular font, by the names web pages give it.</summary>
    private static readonly HashSet<string> regular = new(StringComparer.OrdinalIgnoreCase) { "sans-serif", "ui-sans-serif", "system", "system-ui", "-apple-system", "BlinkMacSystemFont" };
    private static string[] Names(string asked) => [.. asked.Split(',').Select(n => n.Trim(' ', '\'', '"')).Where(n => n.Length > 0)];

    internal static string? Find(string asked, IReadOnlyList<string> families)
    {
        static string Plain(string s) => string.Concat(s.Where(char.IsLetterOrDigit)).ToLowerInvariant();
        var all = families.Select(f => (Name: f, Plain: Plain(f))).ToArray();
        foreach (var name in Names(asked))
        {
            if (regular.Contains(name)) return null;
            var key = Plain(general.GetValueOrDefault(name, name));
            if (key.Length == 0) continue;
            if (all.FirstOrDefault(f => f.Plain == key).Name is { } same) return same;
            if (key.Length < 4) continue;
            // "Frank Ruhl" for "Frank Ruhl Libre", and "Segoe UI Light" for its family.
            if (all.Where(f => f.Plain.StartsWith(key, StringComparison.Ordinal)).OrderBy(f => f.Plain.Length).FirstOrDefault().Name is { } longer) return longer;
            if (all.Where(f => f.Plain.Length >= 4 && key.StartsWith(f.Plain, StringComparison.Ordinal)).OrderByDescending(f => f.Plain.Length).FirstOrDefault().Name is { } shorter) return shorter;
        }
        return null;
    }

    /// <summary>What the model has to know about the fonts it asked for; "" when all are as asked.</summary>
    internal static string News(IEnumerable<string> fonts, string text)
    {
        var asked = fonts.Where(f => f.Length > 0).Distinct().ToArray();
        var missing = asked.Where(f => Family(f) is null && !(Names(f) is [var first, ..] && regular.Contains(first))).ToArray();
        var hebrew = text.Any(c => c is >= '\u05D0' and <= '\u05EA');
        var without = hebrew ? asked.Select(Family).OfType<string>().Where(f => !HasHebrew(f)).ToArray() : [];
        if (missing.Length == 0 && without.Length == 0) return "";
        var said = "";
        if (missing.Length > 0) said += $" Not installed here, so shown in the regular font: {missing.Joined("; ")}.";
        if (without.Length > 0) said += $" No Hebrew letters in: {without.Joined(", ")} (the Hebrew is shown in a substitute).";
        // The regular font was named as good enough: no list to choose again from.
        if (without.Length == 0 && missing.All(f => Names(f).Any(regular.Contains))) return said;
        return said + (hebrew ? $" Installed with Hebrew letters: {Families.Where(HasHebrew).Joined(", ")}." : $" Installed: {Families.Joined(", ")}.");
    }

    private static bool HasHebrew(string family) => Catalog?.HasHebrew(family) == true;

    internal static string News(Drawing? drawing)
    {
        var words = drawing?.Elements.Select(e => e.Words).OfType<Drawing.Words>().Where(w => w.Font is not null).ToArray() ?? [];
        return News(words.Select(w => w.Font!), words.Select(w => w.Text).Joined(" "));
    }
}
