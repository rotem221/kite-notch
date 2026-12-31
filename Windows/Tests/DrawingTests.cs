namespace Kitte.Tests;

public sealed class DrawingTests
{
    private static List<CGPoint> Ends(string d) => [.. SVGReader.Path(d).SelectMany(s => s switch
    {
        Drawing.Step.Move(var p) => new[] { p },
        Drawing.Step.Line(var p) => [p],
        Drawing.Step.Curve(_, _, var p) => [p],
        _ => [],
    })];
    private static bool Near(CGPoint a, double x, double y) => Math.Sqrt((a.X - x) * (a.X - x) + (a.Y - y) * (a.Y - y)) < 0.01;

    /// <summary>Dashes that nobody can see are a whole line: there would be hundreds of thousands of them.</summary>
    [Test] public void DashesTooSmallToSeeAreAWholeLine()
    {
        static int Dashes(string more) => new SVGReader($"<svg viewBox=\"0 0 100 100\"><g fill=\"none\" stroke=\"red\" {more}><path d=\"M0 0H90\" /></g></svg>").Read()!.Elements[0].Dash.Count;
        Same(Dashes("stroke-dasharray=\"0.01\""), 0);
        Same(Dashes("stroke-dasharray=\"0\""), 0);
        Same(Dashes("stroke-dasharray=\"6 4\""), 2);
        Same(Dashes("stroke-dasharray=\"0 8\""), 2);
        Same(Dashes("stroke-dasharray=\"0.1 0.1\" transform=\"scale(10)\""), 2);
    }

    // Reading a picture

    [Test] public void PathsInEveryCommand()
    {
        Same(Ends("M10 10 20 10h5v5l-5-5z"), [new(10, 10), new(20, 10), new(25, 10), new(25, 15), new(20, 10)]);
        Same(SVGReader.Path("M0 0C1 1 2 1 3 0S5-1 6 0"), [new Drawing.Step.Move(new(0, 0)), new Drawing.Step.Curve(new(1, 1), new(2, 1), new(3, 0)), new Drawing.Step.Curve(new(4, -1), new(5, -1), new(6, 0))]);
        Same(Ends("M0 0q5 5 10 0t10 0"), [new(0, 0), new(10, 0), new(20, 0)]);
        Same(Ends("M1.5.5-2-3e1"), [new(1.5, 0.5), new(-2, -30)]);
        // After a z, a relative move starts from where the shape started.
        Same(Ends("M10 10h10v10zm5 5h1")[^1], new CGPoint(16, 15));
    }

    [Test] public void ArcsKeepTheirRadius()
    {
        // Flags may touch the next number.
        var half = SVGReader.Path("M0 0a10 10 0 0120 0");
        Same(half.Count, 3);
        if (half[1] is not Drawing.Step.Curve(_, _, var top)) { Fail("no curve"); return; }
        Expect(Near(top, 10, -10));
        Expect(Near(Ends("M0 0a10 10 0 0120 0")[^1], 20, 0));
        Same(SVGReader.Path("M0 0A0 5 0 0 1 9 9")[^1], new Drawing.Step.Line(new(9, 9)));
    }

    [Test] public void AWholeDrawing()
    {
        var p = Require(Drawing.FromSvg("""
            <?xml version="1.0"?><svg viewBox="0 0 200 100"><defs><linearGradient id="sky" x1="0" y1="0" x2="0" y2="1"><stop offset="0%" stop-color="skyblue"/><stop offset="1" stop-color="#fff"/></linearGradient></defs>
            <rect width="200" height="100" fill="url(#sky)"/><!-- a <sun> -->
            <g transform="translate(10,20) scale(2)" fill="none" stroke="rgb(255, 0,0)" stroke-width="3"><circle cx="5" cy="5" r="5"/></g>
            <path d="M0 0L5 5" style="stroke:navy;fill:none"/><text x="100" y="50" text-anchor="middle" font-size="20">שלום &amp; ברכה</text></svg>
            """));
        Expect(p.Box == new CGRect(0, 0, 200, 100) && p.Complete && p.Elements.Count == 4);
        Same(p.Elements[0].Fill, new Drawing.Paint.Linear([new(0, new("#87CEEB", 1)), new(1, new("#FFFFFF", 1))], CGPoint.Zero, new(0, 100)));
        Same(p.Elements[1].Stroke, new Drawing.Paint.Ink(new("#FF0000", 1)));
        Expect(p.Elements[1].Fill is null && p.Elements[1].Width == 6);
        Same(p.Elements[1].Path[0], new Drawing.Step.Move(new(10, 30)));
        Same(p.Elements[2].Stroke, new Drawing.Paint.Ink(new("#000080", 1)));
        Expect(p.Elements[3].Words is { Text: "שלום & ברכה", Anchor: Drawing.WordsAnchor.Middle });
    }

    [Test] public void OneStillBeingWrittenGrows()
    {
        const string svg = """<svg viewBox="0 0 10 10"><circle cx="5" cy="5" r="4"/><g fill="red"><rect width="2" height="2"/></g><text x="1" y="1">היי</text></svg>""";
        IReadOnlyList<Drawing.Element> before = [];
        for (var n = 0; n <= svg.Length; n++)
        {
            if (Drawing.FromSvg(svg[..n]) is not { } p) continue;
            // What is drawn already never changes.
            Same(p.Elements.Take(before.Count), before);
            Same(p.Complete, n == svg.Length);
            before = p.Elements;
        }
        Same(before.Count, 3);
        Same(Drawing.FromSvg("<svg viewB"), null);
    }

    [Test] public void WhatIsNotADrawingIsLeftOut()
    {
        var p = Require(Drawing.FromSvg("""<svg viewBox="0 0 9 9"><style>.a{fill:red}</style><script>x("<rect width='1' height='1'/>")</script><image href="https://example.com/a.png"/><clipPath id="c"><rect width="1" height="1"/></clipPath><path d="M0 0 oops"/><path d=""/><rect width="3" height="3" fill="none"/><line x1="0" y1="0" x2="3" y2="3" stroke="#0008"/></svg>"""));
        Same(p.Elements.Count, 1);
    }

    [Test] public void Colours()
    {
        Same(SVGReader.Color("hsl(120, 100%, 25%)"), new Drawing.Ink("#008000", 1));
        Same(SVGReader.Color("rgba(10,20,30,.5)"), new Drawing.Ink("#0A141E", 0.5));
        Same(SVGReader.Color("#f00"), new Drawing.Ink("#FF0000", 1));
        Same(SVGReader.Color("currentColor"), new Drawing.Ink(null, 1));
        Same(SVGReader.Color("none"), null);
    }

    [Test] public void ARotationTurnsAroundItsPoint() =>
        Expect(SVGReader.Apply(SVGReader.Transform("translate(5 0) rotate(90 10 10)"), new Drawing.Step.Move(new(20, 10))) is Drawing.Step.Move(var p) && Near(p, 15, 20));

    // The pen

    [Test] public void DrawingGetsTheStrongModel()
    {
        Expect(RequestTier.Classify("תצייר לי חתול") == RequestTier.Standard && RequestTier.Classify("draw a cat") == RequestTier.Standard);
        Same(RequestTier.Classify("תפתח מחשבון"), RequestTier.Quick);
    }

    [Test] public void ThePenKeepsAHandsPace()
    {
        var plan = new PenPlan();
        plan.Take([750, 375], now: 10, complete: false);
        Same(plan.Strokes.Select(s => s.Start), [10, 11]);
        Same(plan.End, 11.5);
        Expect(plan.Progress(0, 9.9) == 0 && plan.Progress(0, 11) == 1 && plan.Progress(1, 10.9) == 0);
        // More came in: what has begun keeps its time.
        plan.Take([750, 375, 750], now: 10.5, complete: true);
        Same(plan.Strokes.Select(s => s.Start), [10, 11, 11.5]);
        // It had finished and waited: the next stroke starts now, not in the past.
        plan.Take([750, 375, 750, 75], now: 20, complete: true);
        Same(plan.Strokes[3].Start, 20);
    }

    [Test] public void ItHurriesWhenBehind()
    {
        var plan = new PenPlan();
        plan.Take([.. Enumerable.Repeat(750.0, 100)], now: 0, complete: true);
        Expect(Math.Abs(plan.End - 9) < 0.001);
        var still = new PenPlan();
        still.Take([750, 750], now: 5, complete: true, instant: true);
        Same(still.Progress(1, 5), 1);
    }

    [Test] public void MarksBecomeStrokes()
    {
        // A wave runs smoothly; a diamond keeps its corners.
        var wave = Drawing.Element.Through([new(0, 0), new(10, 3), new(20, 0), new(30, 3)], closed: false);
        Expect(wave.Skip(1).All(s => s is Drawing.Step.Curve));
        var diamond = Drawing.Element.Through([new(5, 0), new(10, 5), new(5, 10), new(0, 5)], closed: true);
        Expect(diamond.Skip(1).SkipLast(1).All(s => s is Drawing.Step.Line) && diamond[^1] is Drawing.Step.Close);
        var ring = new Drawing.Element(new Annotation(AnnotationKind.Circle, [new(0, 0), new(20, 20)]));
        Expect(ring.Bounds.MinX == -6 && ring.Fill is null && Math.Abs(ring.Length - 2 * Math.PI * 16) < 1);
        var arrow = new Drawing.Element(new Annotation(AnnotationKind.Arrow, [new(0, 0), new(100, 0)]));
        Expect(arrow.Path.Contains(new Drawing.Step.Line(new(100, 0))));
    }

    [Test] public void ADrawingIsReadWhileItIsWritten()
    {
        const string text = """מצייר ```json {"calls": [{"tool": "left_click", "coordinate": [1, 2]}, {"tool": "draw", "paper": "none", "svg": "<svg viewBox='0 0 9 9'><path d=\"M0 0\"/><circle r='3'/></svg>"}]} ```""";
        var stream = new CallStream();
        List<string> seen = [];
        var calls = 0;
        foreach (var c in text)
        {
            calls += stream.Feed(c.ToString()).Count;
            if (c == '>' && stream.Unfinished("draw") is { } raw) seen.Add(raw["svg"]?.StringValue ?? "");
        }
        Expect(calls == 2 && seen.Count == 4, $"{calls} calls, {seen.Count} seen");
        Expect(seen[0] == "<svg viewBox='0 0 9 9'>" && seen[1].Ends("<path d=\"M0 0\"/>"));
        Same(stream.Unfinished("draw"), null);
    }
}
