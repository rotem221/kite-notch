namespace Kitte.Tests;

/// <summary>A correction changes the part it is about, and nothing else.</summary>
public sealed class DrawingChangeTests
{
    private const string Svg = """
        <svg viewBox='0 0 200 200' id='all'><linearGradient id='sun'><stop offset='0' stop-color='gold'/><stop offset='1' stop-color='red'/></linearGradient>
        <rect id='ground' y='150' width='200' height='50' fill='green'/>
        <g id='cat' transform='translate(100 0)' stroke='black'><circle id='head' cx='0' cy='60' r='20' fill='gray'/>
        <g id='ears'><path d='M-15 45L-10 30L-5 42z' fill='pink'/><path d='M5 42L10 30L15 45z' fill='pink'/></g></g>
        <text id='name' x='100' y='190' text-anchor='middle' font-size='20'>מיצי</text><circle cx='5' cy='5' r='2'/></svg>
        """;
    private readonly Drawing cat = Drawing.FromSvg(Svg)!;

    private static JSONValue L(params double[] numbers) => JSONValue.FromItems([.. numbers.Select(n => (JSONValue)n)]);
    private static JSONValue Names(params string[] names) => JSONValue.FromItems([.. names.Select(n => (JSONValue)n)]);
    private static JSONValue Adjust(params (string, JSONValue)[] all) => JSONValue.FromItems([JSONValue.Object(all)]);
    private (Drawing Drawing, ValueList<int> Pen) Change(params (string, JSONValue)[] input) => Change(cat, input);
    private static (Drawing Drawing, ValueList<int> Pen) Change(Drawing drawing, params (string, JSONValue)[] input) => drawing.Changed(new DrawingChange(JSONValue.Object(input)));
    private static Drawing.ChangeError? Refused(Action change)
    {
        try { change(); return null; } catch (Drawing.ChangeError e) { return e; }
    }

    [Test] public void PartsHaveNamesAndPlaces()
    {
        Expect(cat.Elements.Count == 6);
        Same(cat.Parts(), ["ground", "cat", "head", "ears", "name"]);
        Same(cat.Elements[2].Parts, ["cat", "ears"]);
        Same(cat.BoundsOf("ears"), new CGRect(85, 30, 30, 15));
        Expect(cat.PartsText().Starts("ground 0,150,200,200 · cat 80,30,120,80"));
    }

    [Test] public void APartWrittenAnewTakesItsPlace()
    {
        var (d, pen) = Change(("svg", "<g id='ears'><path d='M-15 45L-10 5L-5 42z' fill='red'/></g>"));
        // In its old group (moved by 100, a black line), where it lay before; the rest is the very same.
        Expect(d.Elements.Count == 5);
        Same(pen, [2]);
        Same(d.Elements[2].Parts, ["cat", "ears"]);
        Same(d.Elements[2].Path[1], new Drawing.Step.Line(new(90, 5)));
        Expect(d.Elements[2].Stroke is not null);
        Expect(d.Elements.Take(2).SequenceEqual(cat.Elements.Take(2)) && d.Elements.Skip(3).SequenceEqual(cat.Elements.Skip(4)));
        // Once more, on top of that.
        var again = Change(d, ("svg", "<circle id='head' cx='0' cy='60' r='30'/>"));
        Same(again.Pen, [1]);
        Same(again.Drawing.Elements[2], d.Elements[2]);
        Same(again.Drawing.BoundsOf("head"), new CGRect(70, 30, 60, 60));
    }

    [Test] public void PartsMoveGrowAndTakeColour()
    {
        var (d, pen) = Change(("adjust", Adjust(("part", "ears"), ("move", L(10, -5)), ("scale", 2), ("fill", "blue"))));
        Expect(pen.IsEmpty && d.Elements.Count == 6);
        Same(d.BoundsOf("ears"), new CGRect(80, 17.5, 60, 30));
        Same(d.Elements[2].Fill, new Drawing.Paint.Ink(new("#007AFF", 1)));
        Same(d.Elements[2].Width, 2.0);
        Same(d.Elements[1], cat.Elements[1]);
        // A line has no inside to colour.
        var line = Drawing.FromSvg("<svg viewBox='0 0 9 9'><path id='l' d='M0 0L5 5' fill='none' stroke='red'/></svg>")!;
        Expect(Change(line, ("adjust", Adjust(("part", "l"), ("fill", "blue")))).Drawing.Elements[0].Fill is null);
        var turned = Change(("adjust", Adjust(("part", "ground"), ("turn", 90)))).Drawing.BoundsOf("ground")!.Value;
        Expect(Math.Abs(turned.Width - 50) < 0.01 && Math.Abs(turned.Height - 200) < 0.01 && Math.Abs(turned.MidX - 100) < 0.01);
        var text = Change(("adjust", Adjust(("part", "name"), ("scale", 1.5), ("move", L(0, -10))))).Drawing;
        Expect(text.Elements[4].Words is { Size: 30, Text: "מיצי" });
        // What is written of a part after it moved comes with the move.
        var moved = Change(d, ("svg", "<path id='tip' d='M0 0L1 1' stroke='red'/><g id='ears'><path d='M-15 45L-10 30L-5 42z'/><path d='M5 42L10 30L15 45z'/></g>"));
        Same(moved.Drawing.BoundsOf("ears"), new CGRect(80, 17.5, 60, 30));
    }

    [Test] public void PartsComeAndGo()
    {
        const string hat = "<rect id='hat' x='90' y='10' width='20' height='20' fill='url(#sun)'/>";
        // On top, with a gradient that was written for the first drawing.
        var (top, pen) = Change(("svg", hat));
        Same(pen, [6]);
        Same(top.Elements[6].Parts, ["hat"]);
        Expect(top.Elements[6].Fill is Drawing.Paint.Linear);
        var (under, below) = Change(("svg", hat), ("under", "cat"));
        Same(below, [1]);
        Same(under.Elements[1].Parts, ["hat"]);
        Same(under.Elements[2], cat.Elements[1]);
        var (less, none) = Change(("remove", Names("ears", "name")));
        Expect(none.IsEmpty);
        Same(less.Parts(), ["ground", "cat", "head"]);
        // Taken away and written anew in one step: it keeps its place.
        var (swap, at) = Change(("remove", Names("ground")), ("svg", "<rect id='ground' y='140' width='200' height='60'/>"));
        Same(at, [0]);
        Expect(swap.Elements.Count == 6);
    }

    [Test] public void AWrongNameIsAnsweredWithTheRightOnes()
    {
        var wrong = Refused(() => Change(("remove", Names("tail"))));
        Expect(wrong?.Message.Has("\"tail\"") == true && wrong.Message.Has("ears 85,30"));
        Expect(Refused(() => Change(("svg", "longer ears"))) is not null);
        Expect(Refused(() => Change(Change(("remove", Names("ground", "cat", "name")), ("svg", "")).Drawing, ("remove", Names("cat")))) is not null);
    }

    [Test] public void ThePenDrawsOnlyWhatIsNew()
    {
        var plan = new PenPlan([750, 750, 375, 750], pen: [2, 1], now: 10);
        Expect(plan.Progress(0, 10) == 1 && plan.Progress(3, 10) == 1 && plan.Progress(1, 10) == 0);
        Expect(plan.Strokes[1].Start == 10 && plan.Strokes[2].Start == 11 && plan.End == 11.5);
        Same(new PenPlan([750, 750], pen: [], now: 10).End, 0.0);
        // The pen is at the stroke it began last, also when what comes after it is there already.
        Expect(plan.At(10.5) == 1 && plan.At(11.2) == 2 && plan.At(20) == 2 && new PenPlan().At(1) is null);
        // Corrected while the pen was still on its way: what it had not reached is there, and only the new is drawn.
        var first = new PenPlan();
        first.Take([750, 750, 750], now: 0, complete: true);
        Expect(first.At(1.5) == 1 && first.Progress(2, 1.5) == 0);
        var mended = new PenPlan([750, 750, 750], pen: [0], now: 1.5);
        Expect(mended.Progress(0, 1.6) is > 0 and < 1 && mended.Progress(1, 1.6) == 1 && mended.Progress(2, 1.6) == 1 && mended.At(1.6) == 0);
    }

    [Test] public void AWholeDrawingWrittenOnceMoreKeepsWhatIsTheSame()
    {
        var more = Drawing.FromSvg(Svg.With("r='20' fill='gray'", "r='22' fill='gray'"))!;
        Same(more.Differs(cat), [1]);
        Expect(Drawing.FromSvg("<svg viewBox='0 0 200 200'><circle r='9'/></svg>")!.Differs(cat) is null);
    }

    [Test] public void TheSheetGrowsAroundWhatIsThere()
    {
        var geo = new ScreenshotGeometry(FakeScreen.Display, 1000, 500);
        var card = ScreenCard.Drawing(JSONValue.Object(("svg", Svg), ("region", L(100, 100, 200, 200))), geo, "d");
        Same(card.PictureSize, new CGSize(100, 100));
        Same(card.Placement, new CardPlacement.At(new(200, 100)));
        var wide = card.Changed(Change(("sheet", L(-40, 0, 300, 200)), ("svg", "<rect id='box' x='220' y='20' width='60' height='60'/>")));
        Same(wide.PictureSize, new CGSize(170, 100));
        Same(wide.Placement, new CardPlacement.At(new(180, 100)));
        Same(wide.Pen, [6]);
        Same(wide.Picture!.Elements[0], cat.Elements[0]);
        Same(card.Changed(Change(("remove", Names("name")))).PictureSize, card.PictureSize);
    }

    [Test] public async Task KitteCorrectsItInPlace()
    {
        var session = new FakeSession([
            ToolTurn(Call("draw", JSONValue.Object(("id", "cat"), ("svg", Svg)), toolset: null, id: "d")),
            ToolTurn(Call("change_drawing", JSONValue.Object(("adjust", Adjust(("part", "ears"), ("scale", 1.5)))), toolset: null, id: "c")),
            ToolTurn(Call("change_drawing", JSONValue.Object(("id", "dog"), ("remove", Names("ears"))), toolset: null, id: "e")),
            ToolTurn(Call("draw", JSONValue.Object(("id", "cat"), ("svg", Svg.With("r='2'", "r='3'"))), toolset: null, id: "f")),
            EndTurn("done"), EndTurn("="),
        ]);
        var user = new FakeDelegate { OnScreen = [new ScreenCardInfo("cat", "", CGRect.Zero, IsDrawing: true)] };
        var loop = new AgentLoop(session, new FakeScreen(), new FakeInput(), user, new SafetyPolicy(), Quick);
        Same(await loop.Run("תצייר חתול"), new AgentOutcome.Completed("done"));
        Expect(user.Cards.Count == 3 && user.Cards.All(c => c.Id == "cat"));
        Expect(user.Cards[0].Pen is null && user.Cards[1].Pen is { IsEmpty: true } && user.Cards[1].Placement == user.Cards[0].Placement);
        var answer = session.Inputs[2].ToolResults[0];
        Expect(!answer.IsError && answer.Content.Any(c => c is ResultContent.Image));
        Expect(session.Inputs[3].ToolResults[0].IsError);
        // Drawn whole once more: only what differs is drawn.
        Expect(user.Cards[2].Pen?.Contains(5) == true);
    }

    private static int[] Box(Drawing d, string part) =>
        d.BoundsOf(part) is { } b ? [.. new[] { b.MinX, b.MinY, b.MaxX, b.MaxY }.Select(v => (int)Math.Round(v, MidpointRounding.AwayFromZero))] : [];

    [Test] public void APartInsideANamelessGroupStillTakesItsPlace()
    {
        var made = Change(("svg", "<g stroke-width='2'><circle id='head' cx='0' cy='60' r='30'/></g>")).Drawing;
        Expect(made.Elements.Count == cat.Elements.Count);
        Same(Box(made, "head"), [70, 30, 130, 90]);
        // A group and a shape in it with one name: the place counts once.
        var twice = Drawing.FromSvg("<svg viewBox='0 0 200 200'><g id='a' transform='translate(90 0)'><circle id='a' r='5'/></g></svg>")!;
        Same(Box(Change(twice, ("svg", "<g id='a' transform='translate(90 0)'><circle id='a' r='5'/></g>")).Drawing, "a"), [85, -5, 95, 5]);
    }

    [Test] public void OneStepIsTheSameAsTwo()
    {
        const string ears = "<g id='ears'><path d='M-15 45L-10 20L15 45z'/></g>";
        var move = Adjust(("part", "cat"), ("move", L(50, 0)));
        var two = Change(Change(("adjust", move)).Drawing, ("svg", ears)).Drawing;
        var one = Change(("adjust", move), ("svg", ears)).Drawing;
        Same(Box(one, "ears"), [135, 20, 165, 45]);
        Same(Box(one, "ears"), Box(two, "ears"));
        var both = Change(("adjust", JSONValue.FromItems([JSONValue.Object(("part", "cat"), ("move", L(50, 0))), JSONValue.Object(("part", "ears"), ("scale", 2))]))).Drawing;
        Expect(Box(both, "ears")[0] == 120 && Box(both, "ears")[2] == 180);
    }

    [Test] public void WhatIsAskedOddlyIsAnsweredOrStillRight()
    {
        Expect(Refused(() => Change(("adjust", Adjust(("part", "head"), ("fill", "url(#sun)"))))) is not null);
        Expect(Refused(() => Change(("adjust", Adjust(("part", "head"), ("fill", "none"))))) is not null);
        Expect(Change(("adjust", Adjust(("part", "head"), ("fill", "gold")))).Drawing.Elements.Count == 6);
        Same(Change(("under", ""), ("svg", "<circle id='dot' r='4'/>")).Pen, [6]);
        Same(Change(("remove", Names("head")), ("under", "head"), ("svg", "<circle id='nose' cx='100' cy='60' r='4'/>")).Pen, [1]);
        // Turned words stay where they are.
        Same(Box(Change(("adjust", Adjust(("part", "name"), ("turn", 90)))).Drawing, "name"), Box(cat, "name"));
        // Numbers out of this world do not end the app.
        foreach (var (key, odd) in new (string, JSONValue)[]
        {
            ("adjust", Adjust(("part", "cat"), ("move", L(1e19, 0)))), ("sheet", L(0, 0, 1e20, 1e20)),
            ("svg", "<rect id='head' width='9' height='900' transform='skewX(90)'/>"),
            ("svg", "<g transform='scale(1000000)'><g transform='scale(1000000)'><g transform='scale(1000000)'><circle r='9'/></g></g></g>"),
        }) Expect(Change((key, odd)).Drawing.PartsText().Length > 0);
    }

    [Test] public void ThePenGoesOnWithWhatItHadNotComeTo()
    {
        double[] lengths = [750, 750, 750, 750, 750, 750];
        var plan = new PenPlan();
        plan.Take(lengths, now: 10, complete: true);
        var made = Change(("remove", Names("ground")), ("adjust", Adjust(("part", "ears"), ("scale", 1.1))), ("svg", "<circle id='dot' r='4'/>"));
        var was = made.Drawing.Was(cat, made.Pen);
        Same(was, [1, 2, 3, 4, 5, null]);
        var next = new PenPlan(lengths, made.Pen, now: 11.5, before: plan, was: was);
        Expect(next.Progress(0, 11.5) == plan.Progress(1, 11.5) && Enumerable.Range(1, 5).All(i => next.Progress(i, 11.5) == 0));
        Expect(Enumerable.Range(0, 6).All(i => next.Progress(i, 30) == 1));
    }

    private static ToolCall Draw(string id, params (string, JSONValue)[] input) => Call("draw", JSONValue.Object(input), id: id, toolset: null);
    private const string Dot = "<svg viewBox='0 0 9 9'><circle r='3'/></svg>";

    [Test] public async Task AClosedDrawingIsDrawnAnewAndNoneTakesItsName()
    {
        var user = new FakeDelegate();
        var loop = new AgentLoop(new FakeSession([ToolTurn(Draw("a", ("svg", Svg))), ToolTurn(Draw("b", ("id", "drawing-1"), ("svg", Svg))), ToolTurn(Draw("c", ("svg", Dot))), EndTurn("done"), EndTurn("=")]),
                                 new FakeScreen(), new FakeInput(), user, new SafetyPolicy(), Quick);
        Same(await loop.Run("תצייר"), new AgentOutcome.Completed("done"));
        Same(user.Cards.Select(c => c.Id), ["drawing-1", "drawing-1", "drawing-3"]);
        Expect(user.Cards[1].Pen is null);
        var later = new FakeDelegate();
        later.ShowCard(user.Cards[1]);
        loop = new AgentLoop(new FakeSession([ToolTurn(Draw("d", ("svg", Dot))), EndTurn("done"), EndTurn("=")]), new FakeScreen(), new FakeInput(), later, new SafetyPolicy(), Quick);
        Same(await loop.Run("תצייר כלב"), new AgentOutcome.Completed("done"));
        Same(later.Cards[^1].Id, "drawing-2");
    }

    /// <summary>Its picture shows the drawing, and not what the click before it did.</summary>
    [Test] public async Task TheLookAtADrawingIsNotALookAtTheScreen()
    {
        var fix = Call("change_drawing", JSONValue.Object(("adjust", Adjust(("part", "ears"), ("scale", 1.5)))), toolset: null, id: "c");
        var session = new FakeSession([ToolTurn(Draw("d", ("id", "cat"), ("svg", Svg))), ToolTurn(At("left_click", 100, 50, "k"), fix), EndTurn("done"), EndTurn("=")]);
        var user = new FakeDelegate();
        var loop = new AgentLoop(session, new FakeScreen(), new FakeInput(), user, new SafetyPolicy(), QuickWithLooks);
        Same(await loop.Run("תתקן"), new AgentOutcome.Completed("done"));
        var pictures = session.Inputs[2].ToolResults.SelectMany(r => r.Content).OfType<ResultContent.Image>().ToList();
        Same(pictures.Select(p => p.OfDrawing), [true, false]);
        Same(user.Cards.Count, 2);
    }

    [Test] public async Task ANewConversationSeesTheScreenAndNotJustADrawing()
    {
        var brain = new LongConversationTests.Brain { Notes = false, Calls = "{\"tool\":\"change_drawing\",\"remove\":[\"hat\"]},{\"tool\":\"screenshot\"}" };
        var s = new ClaudeCodeSession(ProviderConfig.ClaudeCodeDefault, [], brain);
        var picture = new ImagePayload("AQ==", "image/png", 10, 10);
        TurnInput Answer(ModelTurn t, int i, params ResultContent[] pictures) => new(toolResults: [new ToolResult(t.ToolCalls[i].Id, null, [new ResultContent.Text("OK"), .. pictures])]);
        var drawing = new ResultContent.Image(picture) { OfDrawing = true };
        var first = await s.Send(new TurnInput(userText: ["draw"], images: [.. Enumerable.Repeat(picture, ClaudeCodeSession.RenewFrom + 1)]));
        var second = await s.Send(Answer(first, 0, drawing));
        Expect(brain.RenewedAt.Count == 0 && s.Renewals == 0 && brain.Lines[1].Has("not the screen") && !brain.Lines[1].Has("[screenshot"));
        // The look after a click comes in the same answer as the drawing, and it is a look at the screen.
        await s.Send(Answer(second, 0, drawing, new ResultContent.Image(picture)));
        Same(brain.RenewedAt, [3]);
        Expect(s.Renewals == 1 && brain.Lines[2].Has("not the screen") && brain.Lines[2].Has("[screenshot"));
    }
}
