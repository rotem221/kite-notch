using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;

namespace Kitte.App;

/// <summary>The fonts that are installed on this PC, as WPF knows them.</summary>
internal sealed class InstalledFonts : IFontCatalog
{
    private static readonly XmlLanguage english = XmlLanguage.GetLanguage("en-us");

    public IReadOnlyList<string> Families
    {
        get
        {
            List<string> all = [];
            foreach (var family in Fonts.SystemFontFamilies)
            {
                // (A damaged font file must not take the others with it.)
                try
                {
                    var name = family.FamilyNames.TryGetValue(english, out var known) ? known : family.Source;
                    if (name.Length == 0 || name.StartsWith('.')) continue;
                    all.Add(name);
                    // "Arial Black" is a weight of Arial here, and a font of its own to people.
                    if (family.FamilyTypefaces.Any(t => t.Weight == FontWeights.Black) && !name.EndsWith("Black", StringComparison.Ordinal)) all.Add(name + " Black");
                }
                catch (Exception e) when (e is IOException or FileFormatException or ArgumentException or UnauthorizedAccessException) { }
            }
            return all;
        }
    }

    public bool HasHebrew(string family)
    {
        try { return new Typeface(family).TryGetGlyphTypeface(out var g) && g.CharacterToGlyphMap.ContainsKey('\u05D0'); }
        catch (Exception e) when (e is IOException or FileFormatException or ArgumentException or UnauthorizedAccessException) { return false; }
    }

    public double Width(string text, string family) =>
        new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(family), 100, Brushes.Black, 1).WidthIncludingTrailingWhitespace / 100;
}
