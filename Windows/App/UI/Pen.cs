using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using MediaPen = System.Windows.Media.Pen;

namespace Kitte.App;

/// <summary>The time the pen goes by, in seconds: it never jumps when the PC's clock is set.</summary>
public static class PenClock
{
    public static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
}

/// <summary>A line as short straight pieces, with its length: so a part of it can be drawn.</summary>
public sealed class FlatLine
{
    private readonly List<List<Point>> runs = [];
    public double Length { get; }

    public FlatLine(IEnumerable<Drawing.Step> steps)
    {
        Point at = default, start = default;
        List<Point>? run = null;
        void To(Point p)
        {
            if (run is null) runs.Add(run = [at]);
            run.Add(p);
            at = p;
        }
        foreach (var step in steps)
            switch (step)
            {
                case Drawing.Step.Move(var p): at = start = PenStrokes.Pt(p); run = null; break;
                case Drawing.Step.Line(var p): To(PenStrokes.Pt(p)); break;
                case Drawing.Step.Curve(var a, var b, var p):
                    Point from = at, c1 = PenStrokes.Pt(a), c2 = PenStrokes.Pt(b), end = PenStrokes.Pt(p);
                    var about = (c1 - from).Length + (c2 - c1).Length + (end - c2).Length;
                    var pieces = (int)Math.Clamp(Math.Ceiling(about / 4), 6, 48);
                    for (var k = 1; k <= pieces; k++)
                    {
                        double t = k / (double)pieces, u = 1 - t;
                        double w0 = u * u * u, w1 = 3 * u * u * t, w2 = 3 * u * t * t, w3 = t * t * t;
                        To(new Point(w0 * from.X + w1 * c1.X + w2 * c2.X + w3 * end.X, w0 * from.Y + w1 * c1.Y + w2 * c2.Y + w3 * end.Y));
                    }
                    break;
                case Drawing.Step.Close: To(start); run = null; break;
            }
        Length = Measure();
    }

    /// <summary>One line through these points.</summary>
    public FlatLine(IEnumerable<Point> points)
    {
        runs.Add([.. points]);
        Length = Measure();
    }

    private double Measure()
    {
        double total = 0;
        foreach (var r in runs) for (var i = 1; i < r.Count; i++) total += (r[i] - r[i - 1]).Length;
        return total;
    }

    /// <summary>The part between two places (0...1), and where it ends.</summary>
    public (Geometry Part, Point? End) Trimmed(double from, double to)
    {
        double a = Math.Clamp(from, 0, 1) * Length, b = Math.Clamp(to, 0, 1) * Length, gone = 0;
        var part = new StreamGeometry();
        Point? end = null;
        using (var pen = part.Open())
        {
            foreach (var r in runs)
            {
                var down = false;
                for (var i = 1; i < r.Count; i++)
                {
                    var way = r[i] - r[i - 1];
                    var length = way.Length;
                    double s = gone, e = gone + length;
                    gone = e;
                    if (e <= a || length == 0) continue;
                    if (s >= b) break;
                    if (!down) { pen.BeginFigure(s >= a ? r[i - 1] : r[i - 1] + way * ((a - s) / length), false, false); down = true; }
                    var stop = e <= b ? r[i] : r[i - 1] + way * ((b - s) / length);
                    pen.LineTo(stop, true, true);
                    end = stop;
                }
                if (gone >= b) break;
            }
        }
        part.Freeze();
        return (part, end);
    }
}

/// <summary>One stroke with what drawing it needs, worked out once.</summary>
public sealed class PenStroke(Drawing.Element element)
{
    public Drawing.Element Element { get; } = element;
    private Geometry? whole;
    private FlatLine? line, brush;
    public double BrushWidth { get; private set; } = 1;

    public Geometry Whole => whole ??= PenStrokes.Shape(Element.Path, Element.EvenOdd);
    public FlatLine Line => line ??= new FlatLine(Element.Path);
    /// <summary>Strokes from side to side that together cover it.</summary>
    public FlatLine Brush
    {
        get
        {
            if (brush is not null) return brush;
            var r = Whole.Bounds;
            if (r.IsEmpty) r = new Rect(0, 0, 1, 1);
            var tall = r.Height >= r.Width;
            double longer = tall ? r.Height : r.Width, shorter = tall ? r.Width : r.Height;
            var passes = Math.Min(9, Math.Max(2, Math.Ceiling(longer / Math.Max(1, shorter) * 3)));
            var gap = longer / passes;
            var points = new List<Point>();
            for (var k = 0; k <= (int)passes; k++)
            {
                double along = k * gap, across = k % 2 == 0 ? 0 : shorter;
                points.Add(tall ? new Point(r.Left + across, r.Top + along) : new Point(r.Left + along, r.Top + across));
            }
            BrushWidth = Math.Max(1, gap * 2.3);
            return brush = new FlatLine(points);
        }
    }

    /// <summary>Where the line ends.</summary>
    public Point? Last
    {
        get
        {
            Point? at = null, start = null;
            foreach (var step in Element.Path)
                switch (step)
                {
                    case Drawing.Step.Move(var p): at = start = PenStrokes.Pt(p); break;
                    case Drawing.Step.Line(var p): at = PenStrokes.Pt(p); break;
                    case Drawing.Step.Curve(_, _, var p): at = PenStrokes.Pt(p); break;
                    case Drawing.Step.Close: at = start; break;
                }
            return at;
        }
    }
}

/// <summary>Draws strokes the way a hand does: the line grows from its start, the
/// inside is coloured in with a brush, words are written in their direction.
/// The same pen draws pictures and the marks on the screen.
/// (The Mac's <c>Pen</c>; that name is WPF's own here.)</summary>
public static class PenStrokes
{
    public static Point Pt(CGPoint p) => new(p.X, p.Y);

    public static Geometry Shape(IReadOnlyList<Drawing.Step> steps, bool evenOdd = false)
    {
        var g = new StreamGeometry { FillRule = evenOdd ? FillRule.EvenOdd : FillRule.Nonzero };
        using (var pen = g.Open())
        {
            Point at = default, start = default;
            var open = false;
            for (var i = 0; i < steps.Count; i++)
            {
                if (steps[i] is Drawing.Step.Move(var to)) { at = start = Pt(to); open = false; continue; }
                if (steps[i] is Drawing.Step.Close) { at = start; open = false; continue; }
                if (!open)
                {
                    // Whether the figure is closed is said when it begins.
                    var closed = false;
                    for (var k = i; k < steps.Count && steps[k] is not Drawing.Step.Move; k++) if (steps[k] is Drawing.Step.Close) { closed = true; break; }
                    pen.BeginFigure(at, true, closed);
                    open = true;
                }
                switch (steps[i])
                {
                    case Drawing.Step.Line(var p): pen.LineTo(at = Pt(p), true, false); break;
                    case Drawing.Step.Curve(var a, var b, var p): pen.BezierTo(Pt(a), Pt(b), at = Pt(p), true, false); break;
                }
            }
        }
        g.Freeze();
        return g;
    }

    public static Color Color(Drawing.Ink i, Color ink) => (i.Hex is { } hex ? Theme.Hex(hex) : ink).With(i.Alpha);

    private static Brush Shading(Drawing.Paint paint, Color ink)
    {
        GradientStopCollection Stops(IEnumerable<Drawing.Stop> stops) => new(stops.OrderBy(s => s.At).Select(s => new GradientStop(Color(s.Ink, ink), s.At)));
        Brush brush = paint switch
        {
            Drawing.Paint.Ink(var i) => new SolidColorBrush(Color(i, ink)),
            Drawing.Paint.Linear(var s, var a, var b) => new LinearGradientBrush(Stops(s), Pt(a), Pt(b)) { MappingMode = BrushMappingMode.Absolute },
            Drawing.Paint.Radial(var s, var c, var r) => new RadialGradientBrush(Stops(s)) { MappingMode = BrushMappingMode.Absolute, Center = Pt(c), GradientOrigin = Pt(c), RadiusX = r, RadiusY = r },
            _ => new SolidColorBrush(ink),
        };
        brush.Freeze();
        return brush;
    }

    private static MediaPen Outline(Drawing.Element e, Color ink)
    {
        var cap = e.RoundCap ? PenLineCap.Round : PenLineCap.Flat;
        var pen = new MediaPen(Shading(e.Stroke!, ink), e.Width)
        {
            StartLineCap = cap, EndLineCap = cap, DashCap = cap, LineJoin = e.RoundJoin ? PenLineJoin.Round : PenLineJoin.Miter, MiterLimit = 10,
        };
        // WPF counts dashes in widths of the line.
        if (e.Dash.Count > 0 && e.Width > 0) pen.DashStyle = new DashStyle((e.Dash.Count % 2 == 0 ? e.Dash : e.Dash.Concat(e.Dash)).Select(d => d / e.Width), 0);
        pen.Freeze();
        return pen;
    }

    /// <summary>Paints it as far as <paramref name="progress"/> (0-1) and returns where the pen is.</summary>
    public static Point? Paint(DrawingContext dc, PenStroke stroke, double progress, Color ink)
    {
        if (progress <= 0) return null;
        var e = stroke.Element;
        // (See-through as one shape, not where its line and its inside overlap.)
        var faint = e.Opacity < 1;
        if (faint) dc.PushOpacity(e.Opacity);
        var tip = e.Words is { } words ? Write(dc, words, e.Fill, progress, ink) : Line(dc, stroke, progress, ink);
        if (faint) dc.Pop();
        return tip;
    }

    private static Point? Line(DrawingContext dc, PenStroke stroke, double progress, Color ink)
    {
        var e = stroke.Element;
        Point? tip = null;
        // With an outline the colour goes in behind it, a little later.
        var line = e.Stroke is null ? 1 : Math.Min(1, progress / (e.Fill is null ? 1 : 0.55));
        var inside = e.Stroke is null ? progress : Math.Max(0, (progress - 0.4) / 0.6);
        if (e.Fill is { } fill && inside > 0)
        {
            if (inside >= 1) dc.DrawGeometry(Shading(fill, ink), null, stroke.Whole);
            else
            {
                var (part, end) = stroke.Brush.Trimmed(0, inside);
                var pen = new MediaPen(Shading(fill, ink), stroke.BrushWidth) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
                pen.Freeze();
                dc.PushClip(stroke.Whole);
                dc.DrawGeometry(null, pen, part);
                dc.Pop();
                tip = end;
            }
        }
        if (e.Stroke is not null)
        {
            if (line >= 1) dc.DrawGeometry(null, Outline(e, ink), stroke.Whole);
            else
            {
                var (part, end) = stroke.Line.Trimmed(0, line);
                dc.DrawGeometry(null, Outline(e, ink), part);
                tip = end;
            }
        }
        return tip ?? stroke.Last;
    }

    public static FormattedText Words(string text, double size, FontWeight weight, Brush brush, string? family = null) => new(text, CultureInfo.InvariantCulture,
        text.IsHebrew() ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
        new Typeface(Theme.Named(family), FontStyles.Normal, weight, FontStretches.Normal), size, brush, 1);

    /// <summary>Draws words with their upper left corner at a place, also the ones
    /// that are written from the right (WPF places those by their right side).</summary>
    public static void DrawWords(DrawingContext dc, FormattedText words, Point topLeft)
    {
        var lies = words.BuildHighlightGeometry(new Point(0, 0))?.Bounds.X ?? 0;
        dc.DrawText(words, new Point(topLeft.X - lies, topLeft.Y));
    }

    private static FormattedText Words(Drawing.Words w, Brush brush) => FontBook.Family(w.Font) is { } family
        ? Words(w.Text, w.Size, w.Bold ? FontWeights.Bold : FontWeights.Normal, brush, family)
        : Words(w.Text, w.Size, w.Bold ? FontWeights.Bold : FontWeights.Medium, brush);

    private static double Left(Drawing.Words w, double width) => w.Anchor switch
    {
        Drawing.WordsAnchor.Start => w.At.X, Drawing.WordsAnchor.Middle => w.At.X - width / 2, _ => w.At.X - width,
    };

    private static Point? Write(DrawingContext dc, Drawing.Words w, Drawing.Paint? fill, double progress, Color ink)
    {
        var color = fill is Drawing.Paint.Ink(var i) ? Color(i, ink) : ink;
        var text = Words(w, Theme.Brush(color));
        double width = text.WidthIncludingTrailingWhitespace, x = Left(w, width), y = w.At.Y - text.Baseline, done = width * progress;
        var rtl = w.Text.IsHebrew();
        if (progress < 1) dc.PushClip(new RectangleGeometry(new Rect(rtl ? x + width - done : x, y, done, text.Height)));
        DrawWords(dc, text, new Point(x, y));
        if (progress < 1) dc.Pop();
        return new Point(rtl ? x + width - done : x + done, w.At.Y);
    }

    /// <summary>Where the pen is when this stroke is done.</summary>
    public static Point End(PenStroke s)
    {
        if (s.Element.Words is not { } w) return s.Last ?? default;
        double width = Words(w, Brushes.Black).WidthIncludingTrailingWhitespace, x = Left(w, width);
        return new Point(w.Text.IsHebrew() ? x : x + width, w.At.Y);
    }

    // MARK: The pencil

    private static readonly Geometry wood = Ui.Frozen(Geometry.Parse("M0,0 L4.5,-11 L-4.5,-11 Z")), lead = Ui.Frozen(Geometry.Parse("M0,0 L1.9,-4.6 L-1.9,-4.6 Z"));
    private static readonly Brush woodInk = Theme.Brush("#F3D9B1"), body = Theme.Brush("#3A6BFF"), shine = Theme.Brush("#8FB8FF"), cap = Theme.Brush("#22325A"), shade = Theme.Brush(Colors.Black, 0.09);

    /// <summary>The pencil, its point on <paramref name="tip"/> (in units of the window, whatever the drawing's scale).</summary>
    public static void Pencil(DrawingContext dc, Point tip, Color color)
    {
        dc.PushTransform(new TranslateTransform(tip.X, tip.Y));
        dc.PushTransform(new RotateTransform(32));
        // Its shadow: three soft bars, so that a frame costs no blur.
        for (var k = 0; k < 3; k++) dc.DrawRoundedRectangle(shade, null, new Rect(-2.5 - k, -40 - k, 9 + 2 * k, 34 + 2 * k), 3 + k, 3 + k);
        dc.DrawGeometry(woodInk, null, wood);
        dc.DrawGeometry(Theme.Brush(color), null, lead);
        dc.DrawRectangle(body, null, new Rect(-4.5, -36, 9, 25.2));
        dc.DrawRectangle(shine, null, new Rect(-1.5, -36, 3, 25.2));
        dc.DrawRoundedRectangle(cap, null, new Rect(-4.5, -41, 9, 6), 2.5, 2.5);
        dc.Pop();
        dc.Pop();
    }

    public static Color TipColor(Drawing.Element e, Color ink) => (e.Stroke ?? e.Fill) switch
    {
        Drawing.Paint.Ink(var i) => Color(i, ink),
        Drawing.Paint.Linear(var s, _, _) => s.Count > 0 ? Color(s[0].Ink, ink) : ink,
        Drawing.Paint.Radial(var s, _, _) => s.Count > 0 ? Color(s[0].Ink, ink) : ink,
        _ => ink,
    };
}

/// <summary>A drawing on its paper, drawn while the user looks. Every stroke is a
/// visual of its own: one that is finished is never drawn again.</summary>
public sealed class PictureView : FrameworkElement
{
    private readonly VisualCollection visuals;
    /// <summary>In the drawing's own coordinates.</summary>
    private readonly ContainerVisual paper = new();
    private readonly DrawingVisual pencil = new();
    private readonly List<(PenStroke Stroke, DrawingVisual Visual, double Shown)> strokes = [];
    private Drawing? picture;
    private PenPlan plan = new();
    private Size size;
    private Color ink;
    private bool drawing, running;
    /// <summary>(A fixed moment, for pictures of it.)</summary>
    private double? moment;
    private TimeSpan last;

    public PictureView()
    {
        visuals = new VisualCollection(this) { paper, pencil };
        IsHitTestVisible = false;
        FlowDirection = FlowDirection.LeftToRight;
        AutomationProperties.SetName(this, Say("ציור", "Drawing"));
        // Out of sight nothing is drawn.
        IsVisibleChanged += (_, _) => Run();
        Loaded += (_, _) => Run();
        Unloaded += (_, _) => Stop();
    }

    /// <param name="picture">What to draw.</param>
    /// <param name="plan">When each stroke is drawn.</param>
    /// <param name="size">In units of the window.</param>
    /// <param name="ink">For what has no colour of its own.</param>
    /// <param name="drawing">Still being drawn, or still being written.</param>
    /// <param name="moment">Stay at this time of the plan.</param>
    public void Update(Drawing picture, PenPlan plan, Size size, Color ink, bool drawing, double? moment = null)
    {
        // More strokes at the end of the same drawing: the ones that are there stay.
        var same = this.picture is { } old && this.ink == ink && ReferenceEquals(this.plan, plan) && picture.Elements.Count >= old.Elements.Count
            && picture.Elements.Take(old.Elements.Count).SequenceEqual(old.Elements);
        if (!same) { strokes.Clear(); paper.Children.Clear(); }
        for (var i = strokes.Count; i < picture.Elements.Count; i++)
        {
            var v = new DrawingVisual();
            paper.Children.Add(v);
            strokes.Add((new PenStroke(picture.Elements[i]), v, 0));
        }
        this.picture = picture;
        this.plan = plan;
        this.ink = ink;
        this.drawing = drawing;
        this.moment = moment;
        if (this.size != size) { this.size = size; InvalidateMeasure(); }
        var k = size.Width / picture.Box.Width;
        paper.Transform = new MatrixTransform(k, 0, 0, k, -picture.Box.MinX * k, -picture.Box.MinY * k);
        paper.Clip = new RectangleGeometry(new Rect(picture.Box.MinX, picture.Box.MinY, picture.Box.Width, picture.Box.Height));
        Draw();
        Run();
    }

    protected override Size MeasureOverride(Size availableSize) => size;
    protected override int VisualChildrenCount => visuals.Count;
    protected override Visual GetVisualChild(int index) => visuals[index];

    // Only while there is a stroke to draw.

    private void Run()
    {
        if (!drawing || moment is not null || !IsVisible || strokes.All(s => s.Shown >= 1)) { Stop(); return; }
        if (running) return;
        running = true;
        CompositionTarget.Rendering += Tick;
    }

    private void Stop()
    {
        if (!running) return;
        running = false;
        CompositionTarget.Rendering -= Tick;
    }

    private void Tick(object? sender, EventArgs e) => Frames.Run(() => Picture(e), Stop);

    private void Picture(EventArgs e)
    {
        // Sixty times a second are enough for a line, on any display.
        var now = ((RenderingEventArgs)e).RenderingTime;
        if ((now - last).TotalSeconds is >= 0 and < 0.0145) return;
        last = now;
        Draw();
        if (strokes.All(s => s.Shown >= 1)) Stop();
    }

    private void Draw()
    {
        if (picture is null) return;
        var now = moment ?? (drawing ? PenClock.Now : double.PositiveInfinity);
        var on = drawing ? plan.At(now) : null;
        Point? tip = null;
        for (var i = 0; i < strokes.Count; i++)
        {
            var (stroke, visual, shown) = strokes[i];
            var p = drawing || moment is not null ? plan.Progress(i, now) : 1;
            if (p <= 0)
            {
                if (shown > 0)
                {
                    using (visual.RenderOpen()) { }
                    strokes[i] = (stroke, visual, 0);
                }
                continue;
            }
            if (p == shown) continue;
            Point? at;
            using (var dc = visual.RenderOpen()) at = PenStrokes.Paint(dc, stroke, p, ink);
            strokes[i] = (stroke, visual, p);
            if (i == on) tip = at;
        }
        using var pen = pencil.RenderOpen();
        if (!drawing) return;
        var scale = size.Width / picture.Box.Width;
        // (Between two strokes it rests where the last one ended.)
        var (point, color) = on is { } k && k < strokes.Count
            ? (tip ?? PenStrokes.End(strokes[k].Stroke), PenStrokes.TipColor(strokes[k].Stroke.Element, ink))
            : (new Point(picture.Box.MidX, picture.Box.MidY), ink);
        PenStrokes.Pencil(pen, new Point(Math.Clamp((point.X - picture.Box.MinX) * scale, 0, size.Width), Math.Clamp((point.Y - picture.Box.MinY) * scale, 0, size.Height)), color);
    }
}
