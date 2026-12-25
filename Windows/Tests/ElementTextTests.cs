namespace Kitte.Tests;

public sealed class ElementTextTests
{
    [Test] public void ListsControlsInScreenshotPixels()
    {
        // FakeScreen.Display: 1000x500 at x = 100; screenshot 500x250 px (half size).
        var geo = new ScreenshotGeometry(FakeScreen.Display, 500, 250);
        var snap = new UISnapshot("Edge", "Wikipedia", "https://he.wikipedia.org",
        [
            new("link", "Tel Aviv", new(300, 100, 100, 20)),
            new("search field", "Search", new(200, 40, 200, 20), value: "", focused: true),
            new("button", "Off screen", new(2000, 40, 20, 20)),
            new("link", "Tel Aviv", new(300, 100, 100, 20)), // duplicate
        ]);
        var text = Require(ElementText.Describe(snap, geo));
        Expect(text.Has("Front app: Edge, window \"Wikipedia\", page https://he.wikipedia.org"));
        Expect(text.Has("search field \"Search\" (100,25) focused"));   // centre (300,50) -> (100,25) px
        Expect(text.Has("link \"Tel Aviv\" (125,55)"));
        Expect(!text.Has("Off screen"));
        Same(text.Parts("Tel Aviv").Length, 2);                         // listed once
        // Top to bottom: the search field (y 40) comes before the link (y 100).
        Expect(text.At("search field") < text.At("link"));
    }

    /// <summary>A long list with tops a point or two apart is put in rows, each from the left.</summary>
    [Test] public void RowsAreReadFromTheLeft()
    {
        var geo = new ScreenshotGeometry(FakeScreen.Display, 1000, 500);
        var many = Enumerable.Range(0, 120).Select(i => new UIElement("button", $"b{i:000}", new(150 + (119 - i) % 12 * 70, 10 + i / 12 * 30 + i % 4, 20, 10))).ToList();
        var lines = Require(ElementText.Describe(new UISnapshot("App", null, elements: many), geo)).Parts("\n");
        Same(lines.Length, 121);
        Same(lines.Skip(1).Take(12).Select(l => l.Parts("\"")[1]), Enumerable.Range(0, 12).Reverse().Select(i => $"b{i:000}"));
    }
}
