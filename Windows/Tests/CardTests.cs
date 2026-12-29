namespace Kitte.Tests;

public sealed class CardTests
{
    // FakeScreen.Display: 1000x500 at x = 100; screenshot 500x250 px (2 points a pixel).
    private readonly ScreenshotGeometry geo = new(FakeScreen.Display, 500, 250);

    private static JSONValue Json(string s) => Require(JSONValue.Parse(s));

    [Test] public void SizeColoursAndPlacement()
    {
        var card = ScreenCard.Parse(Json("""
            {"id": "warn", "text": "# זהירות", "size": "huge", "text_color": "red", "background": "#fff", "opacity": 0.5,
             "near": [10, 20, 60, 40], "ring": true, "seconds": 0}
            """), geo, "card-1");
        Same(card.Id, "warn");
        Same(card.FontSize, 38);
        Same(card.TextHex, "#FF3B30");
        Same(card.BackgroundHex, "#FFFFFF");
        Same(card.Opacity, 0.5);
        Expect(card.Ring);
        Same(card.Seconds, 0);
        Same(card.Placement, new CardPlacement.Near(new(120, 40, 100, 40)));
    }

    [Test] public void TransparentAndExactFontSize()
    {
        var card = ScreenCard.Parse(Json("""{"text": "hi", "background": "none", "font_size": 300, "at": [100, 50]}"""), geo, "card-2");
        Expect(!card.HasBackground);
        Expect(card.FontSize is > 60 and <= 300);
        Same(card.Placement, new CardPlacement.At(new(300, 100)));
        Same(card.Id, "card-2");
        Same(card.Seconds, ScreenCard.ReadingTime("hi"));
    }

    // MARK: "Say hello, big, on the screen"

    private static ScreenCard Big(string text, double size) =>
        ScreenCard.Parse(JSONValue.Object(("text", text), ("font_size", size), ("place", "center")),
            new ScreenshotGeometry(new(1, "Main", new CGRect(0, 0, 1440, 900), scaleFactor: 2, isMain: true), 1440, 900), "big");

    [Test] public void OneWordFillsTheScreen()
    {
        Expect(Big("שלום", 300).FontSize > 260);
        Same(Big("שלום אביב", 160).FontSize, 160);
        Expect(Big("שלום אביב", 160).MaxWidth > 1000);
    }

    [Test] public void WhatDoesNotFitIsMadeSmaller()
    {
        foreach (var text in new[] { "בוקר טוב לכולם, הפגישה מתחילה בעשר בחדר הגדול", "supercalifragilisticexpialidocious", "# בוקר טוב\nהיום יום שלישי" })
        {
            var c = Big(text, 300);
            var longest = text.Split(' ', '\n').Max(w => w.Length);
            Expect(c.FontSize is < 300 and >= 60);
            Expect(longest * 0.62 * c.FontSize <= c.MaxWidth);
            Expect(c.MaxWidth + c.FontSize * 1.6 <= 1440);
        }
    }

    [Test] public void AnswersStayAsTheyWere()
    {
        Same(Big("18", 38).FontSize, 38);
        Same(Big("18", 38).MaxWidth, 640);
    }

    [Test] public void NamedPlaceAndBadColour()
    {
        var card = ScreenCard.Parse(Json("""{"text": "x", "place": "bottom_right", "text_color": "not-a-colour"}"""), geo, "c");
        Same(card.Placement, new CardPlacement.Place(ScreenCard.Place.BottomRight));
        Same(card.TextHex, null);
    }

    private const string Red = "<svg viewBox='0 0 200 100'><circle cx='50' cy='50' r='40' fill='red'/></svg>";

    [Test] public void ADrawingIsASheetOfPaper()
    {
        var sheet = ScreenCard.Drawing(JSONValue.Object(("svg", Red), ("width", 400)), geo, "drawing-1");
        Expect(sheet.PictureSize == new CGSize(400, 200) && sheet.BackgroundHex == "#FFFFFF");
        Expect(sheet.Placement == new CardPlacement.Place(ScreenCard.Place.Center) && sheet.Seconds == 0 && sheet.Text.Length == 0);
        // In a region: exactly there, on the screen itself, its shape kept.
        var there = ScreenCard.Drawing(Json($$"""{"svg": "{{Red}}", "region": [0, 0, 100, 100]}"""), geo, "d");
        CGPoint a = geo.ToGlobal(CGPoint.Zero), b = geo.ToGlobal(new(100, 100));
        Expect(there.PictureSize == new CGSize(b.X - a.X, (b.X - a.X) / 2) && !there.HasBackground);
        Same(there.Placement, new CardPlacement.At(new(a.X, a.Y + (b.Y - a.Y - there.PictureSize.Height) / 2)));
    }

    [Test] public void ADrawingStartsBeforeItIsWritten()
    {
        var unfinished = JSONValue.Object(("svg", "<svg viewBox='0 0 9 9'><circle"));
        var begun = ScreenCard.Drawing(unfinished, geo, "d", complete: false);
        Expect(begun.Picture is { Complete: false, Elements.IsEmpty: true });
        Expect(Throws<ScreenCard.ParseError>(() => ScreenCard.Drawing(unfinished, geo, "d")));
        // Left without its end, it is still finished.
        Expect(ScreenCard.Drawing(JSONValue.Object(("svg", "<svg viewBox='0 0 9 9'><circle r='3'/>")), geo, "d").Picture?.Complete == true);
    }

    [Test] public void EmptyCardIsRefused() => Expect(Throws<ScreenCard.ParseError>(() => ScreenCard.Parse(Json("""{"text": "  "}"""), geo, "e")));

    [Test] public void Blocks() => Same(CardBlock.Parse("# Title\nfirst line\nsecond line\n\n- one\n2. two\n```\ncode()\n```"),
    [
        new CardBlock.Heading("Title", 1),
        new CardBlock.Paragraph("first line\nsecond line"),
        new CardBlock.Bullet("one"),
        new CardBlock.Step(2, "two"),
        new CardBlock.Code("code()"),
    ]);

    /// <summary>A card keeps clear of the capsule, at the bottom in the middle, on any display and scale.</summary>
    [Test] public void TheCapsuleHasItsOwnRoom()
    {
        Same(ScreenCard.CapsuleRoom(new(0, 0, 1920, 1032), 1), new CGRect(730, 892, 460, 140));
        Same(ScreenCard.CapsuleRoom(new(-2880, -200, 2880, 1728), 1.5), new CGRect(-1785, 1318, 690, 210));
    }

    // The tools

    private static (AgentLoop Loop, FakeDelegate Delegate) MakeLoop(params ModelTurn[] turns)
    {
        var @delegate = new FakeDelegate();
        return (new AgentLoop(new FakeSession(turns), new FakeScreen(), new FakeInput(), @delegate, new SafetyPolicy(), new AgentOptions(settleDelay: 0, autoScreenshotAfterBatch: false)), @delegate);
    }

    [Test] public async Task ShowCardReachesTheDelegate()
    {
        var (loop, @delegate) = MakeLoop(ToolTurn(Call("show_card", JSONValue.Object(("text", "שלום"), ("size", "large"), ("background", "none")), toolset: null)), EndTurn("done"));
        await loop.Run("show a card");
        var card = Require(@delegate.Cards.FirstOrDefault());
        Same(card.Text, "שלום");
        Same(card.FontSize, 26);
        Expect(!card.HasBackground);
        Expect(loop.ShownCards);
    }

    // The brain can move one of its blocks (content kept), and knows where they are.

    [Test] public async Task MovesAnExistingBlockAside()
    {
        var (loop, @delegate) = MakeLoop(ToolTurn(Call("move_card", Json("""{"id": "answer", "away_from": [100, 100, 600, 400]}"""), toolset: null)), EndTurn("done"));
        @delegate.OnScreen = [new ScreenCardInfo("answer", "# תשובה\n- שורה", new(200, 150, 300, 120))];
        await loop.Run("move your answer aside");
        Same(@delegate.Moves.Count, 1);
        var (id, to) = @delegate.Moves[0];
        Same(id, "answer");
        Expect(to is CardPlacement.Near, "expected beside the area");
        Expect(@delegate.Cards.Count == 0); // not shown again, not replaced
    }

    [Test] public async Task AnUnknownBlockIsAnError()
    {
        var (loop, @delegate) = MakeLoop(ToolTurn(Call("move_card", JSONValue.Object(("id", "nope"), ("place", "bottom_left")), toolset: null)), EndTurn("done"));
        await loop.Run("move it");
        Expect(@delegate.Moves.Count == 0);
    }

    [Test] public void ToolIsListed() => Expect(KitteTools.All.Any(t => t.Name == "move_card"));

    // Long answers

    [Test] public void ShortTextStays() => Same(ScreenCard.Condense("# תל אביב\n- 497,454 תושבים"), "# תל אביב\n- 497,454 תושבים");

    [Test] public void LongListIsCut()
    {
        var output = ScreenCard.Condense(Enumerable.Range(1, 20).Select(i => $"- נקודה {i}").Joined("\n"));
        Same(output.Parts("\n").Length, 7); // 6 lines and "…"
        Expect(output.Ends("…"));
    }

    [Test] public void OneLongParagraphIsShortened()
    {
        var output = ScreenCard.Condense(Enumerable.Repeat("מילה ", 200).Joined(""));
        Expect(output.CharCount() <= 362);
        Expect(output.Ends("…"));
    }

    // A markdown table in a card is a table, not lines of "|".

    [Test] public void HeaderAndRows()
    {
        var blocks = CardBlock.Parse("# הזמנות\n| מספר | לקוח | סכום |\n|---|---|---|\n| 1001 | אבי לוי | 1,250 |\n| 1002 | רונית כהן | 560 |\nסך הכול: 1,810");
        Same(blocks.Count, 3);
        Same(blocks[1], new CardBlock.Table(["מספר", "לקוח", "סכום"], [["1001", "אבי לוי", "1,250"], ["1002", "רונית כהן", "560"]]));
        Same(blocks[2], new CardBlock.Paragraph("סך הכול: 1,810"));
    }

    [Test] public void ASinglePipeLineStaysText()
    {
        Same(CardBlock.Parse("| רק שורה אחת |"), [new CardBlock.Paragraph("| רק שורה אחת |")]);
        Same(CardBlock.Parse("| a | b |\n| 1 | 2 |"), [new CardBlock.Table(null, [["a", "b"], ["1", "2"]])]);
        Same(CardBlock.Parse("text\n```\n  # not a title\n\n| x | y |"), [new CardBlock.Paragraph("text"), new CardBlock.Code("  # not a title\n\n| x | y |")]);
        Same(CardBlock.Parse("#### four\n#tag\n-5 degrees"), [new CardBlock.Paragraph("#### four\n#tag\n-5 degrees")]);
        Same(CardBlock.Parse(""), []);
    }
}
