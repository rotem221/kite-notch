namespace Kitte.Tests;

/// <summary>A font the user asks for is the one that is shown.</summary>
public sealed class FontTests
{
    /// <summary>A made-up PC. (The fonts of a real one: the app's self-test.)</summary>
    private sealed class MadeUp : IFontCatalog
    {
        public IReadOnlyList<string> Families { get; } = ["Arial", "Arial Black", "Courier New", "Frank Ruhl Libre", "Segoe Script", "Segoe UI", "Times New Roman"];
        public bool HasHebrew(string family) => family is not ("Segoe Script" or "Arial Black");
        public double Width(string text, string family) => text.Length * (family == "Arial Black" ? 0.9 : 0.6);
    }

    private readonly ScreenshotGeometry geo = new(FakeScreen.Display, 500, 250);
    public FontTests() => FontBook.Catalog = new MadeUp();

    [Test] public void NamesAsPeopleWriteThem()
    {
        var all = new MadeUp().Families;
        Same(FontBook.Find("arial", all), "Arial");
        Same(FontBook.Find("Arial-Black", all), "Arial Black");
        Same(FontBook.Find("Frank Ruhl", all), "Frank Ruhl Libre");
        Same(FontBook.Find("Segoe UI Light", all), "Segoe UI");
        Same(FontBook.Find("Nothing Such, 'Courier New', monospace", all), "Courier New");
        Same(FontBook.Find("serif", all), "Times New Roman");
        // The regular font is Kitte's own, whatever is installed.
        Expect(FontBook.Find("sans-serif", [.. all, "Sans Serif Collection"]) is null);
        Expect(FontBook.Find("Nothing Such, system-ui, Arial", all) is null);
        Expect(FontBook.Find("Nothing Such", all) is null);
        Expect(FontBook.Find("", all) is null);
        Expect(FontBook.Family(null) is null);
    }

    private ScreenCard Card(string text, params string[] fonts) =>
        ScreenCard.Parse(JSONValue.Object(("text", text), ("fonts", new JSONValue.Array(fonts.Select(f => (JSONValue)f).ToValueList()))), geo, "c");

    [Test] public void OneForTheCardOrOneForEachLine()
    {
        Expect(Card("# שלום\nמה שלומך\nהיום?", "Arial").Blocks().Select(b => b.Font).SequenceEqual(["Arial", "Arial"]));
        // Written as one name, or under the name a model may guess.
        Same(ScreenCard.Parse(JSONValue.Object(("text", "a"), ("font", "Courier New")), geo, "c").Blocks()[0].Font, "Courier New");
        var many = Card("Arial\nCourier New\n\nNothing Such\nlast", "Arial", "Courier New", "Nothing Such").Blocks();
        Expect(many.Select(b => b.Font).SequenceEqual(["Arial", "Courier New", null, null]));
        Expect(many.Select(b => b.Block).SequenceEqual([new CardBlock.Paragraph("Arial"), new CardBlock.Paragraph("Courier New"), new CardBlock.Paragraph("Nothing Such"), new CardBlock.Paragraph("last")]));
        Expect(Card("a\nb").Blocks().Select(b => b.Font).SequenceEqual([null]));
    }

    [Test] public void LinesThatAreOneThingStayTogether()
    {
        var table = Card("| a | b |\n|---|---|\n| 1 | 2 |", "Arial", "Courier New").Blocks();
        Expect(table.Count == 1 && table[0].Font == "Arial");
        // An empty one is a line in the regular font; one too many is nothing.
        Expect(Card("Fonts\none\ntwo", "", "Arial", "Courier New").Blocks().Select(b => b.Font).SequenceEqual([null, "Arial", "Courier New"]));
        Expect(Card("one\ntwo", "", "Arial", "Courier New").Blocks().Select(b => b.Font).SequenceEqual(["Arial", "Courier New"]));
    }

    [Test] public void AWideFontIsMadeToFit()
    {
        var screen = new CGRect(0, 0, 1512, 982);
        var usual = ScreenCard.Fitted(300, 1400, "WONDERFUL", screen);
        var wide = ScreenCard.Fitted(300, 1400, "WONDERFUL", screen, ["Arial Black"]);
        Expect(wide.Size < usual.Size);
        Expect(9 * 0.9 * wide.Size <= wide.Width);
    }

    [Test] public void ADrawingHasItsFonts()
    {
        var d = Require(Drawing.FromSvg("<svg viewBox='0 0 100 100'><g font-family=\"'Courier New', monospace\"><text x='1' y='20'>one</text><text x='1' y='40' font-family='Arial'>שתיים</text></g><text x='1' y='60'>three</text></svg>"));
        Expect(d.Elements.Select(e => FontBook.Family(e.Words?.Font)).SequenceEqual(["Courier New", "Arial", null]));
        Same(FontBook.News(d), "");
    }

    [Test] public void TheModelHearsWhatIsNotHere()
    {
        Same(FontBook.News([], "hello"), "");
        Same(FontBook.News(["Arial", ""], "שלום"), "");
        var missing = FontBook.News(["Nothing Such"], "hello");
        Expect(missing.Has("Not installed here") && missing.Has("Nothing Such") && missing.Has("Courier New"));
        // With the regular font named after it, no list; the regular font alone, no word.
        Same(FontBook.News(["Nothing Such, sans-serif"], "hello"), " Not installed here, so shown in the regular font: Nothing Such, sans-serif.");
        Same(FontBook.News(["system-ui, sans-serif", "-apple-system"], "hello"), "");
        var latin = FontBook.News(["Segoe Script"], "שלום");
        Expect(latin.Has("No Hebrew letters in: Segoe Script") && latin.Has("Arial"));
        Same(FontBook.News(["Segoe Script"], "hello"), "");
    }
}
