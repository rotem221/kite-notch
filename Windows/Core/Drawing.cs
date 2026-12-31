using System.Globalization;
using System.Text;

namespace Kitte.Core;

// Names here that could not follow the Swift ones (a C# type cannot hold an
// inner type and a member with one name): `Drawing.Words.Anchor` is
// `Drawing.WordsAnchor`. `Drawing(svg:)`, which may give nothing, is
// `Drawing.FromSvg`.

/// <summary>A drawing as a list of strokes and fills, in the order they are drawn.
/// The model writes it as SVG; <see cref="FromSvg"/> also reads one that is still
/// being written, up to its last whole element, so Kitte can draw along.</summary>
public sealed partial record Drawing
{
    public abstract record Step
    {
        public sealed record Move(CGPoint Value) : Step;
        public sealed record Line(CGPoint Value) : Step;
        public sealed record Curve(CGPoint A, CGPoint B, CGPoint P) : Step;
        public sealed record Close : Step { public static readonly Close It = new(); }
    }

    /// <param name="Hex">null: the ink of the paper it is on ("currentColor").</param>
    /// <param name="Alpha">0...1.</param>
    public sealed record Ink(string? Hex, double Alpha);

    public abstract record Paint
    {
        public sealed record Ink(Drawing.Ink Value) : Paint;
        public sealed record Linear(ValueList<Stop> Stops, CGPoint From, CGPoint To) : Paint;
        public sealed record Radial(ValueList<Stop> Stops, CGPoint Center, double Radius) : Paint;
    }

    public sealed record Stop(double At, Ink Ink);

    public enum WordsAnchor { Start, Middle, End }

    /// <param name="Text">What is written.</param>
    /// <param name="At">On the baseline.</param>
    /// <param name="Size">The size of the letters.</param>
    /// <param name="Bold">Heavy letters.</param>
    /// <param name="Anchor">Which part of the line is at <paramref name="At"/>.</param>
    /// <param name="Font">As it was written, one name or several (<see cref="FontBook.Family"/>).</param>
    public sealed record Words(string Text, CGPoint At, double Size, bool Bold, WordsAnchor Anchor, string? Font = null);

    public sealed partial record Element
    {
        public ValueList<Step> Path { get; init; } = [];
        public Words? Words { get; init; }
        public Paint? Fill { get; init; }
        public Paint? Stroke { get; init; }
        public double Width { get; init; } = 1;
        public bool RoundCap { get; init; } = true;
        public bool RoundJoin { get; init; } = true;
        public ValueList<double> Dash { get; init; } = [];
        public double Opacity { get; init; } = 1;
        public bool EvenOdd { get; init; }
        /// <summary>The ids it was written in, from the outermost group to its own.</summary>
        public ValueList<string> Parts { get; init; } = [];

        public Element() { }

        // Drawing it

        /// <summary>How far the pen travels, in the drawing's own units.</summary>
        public double Length
        {
            get
            {
                if (Words is { } words) return words.Text.CharCount() * words.Size * 0.6;
                double total = 0;
                CGPoint at = CGPoint.Zero, start = CGPoint.Zero;
                void To(CGPoint p) { total += at.DistanceTo(p); at = p; }
                foreach (var step in Path)
                    switch (step)
                    {
                        case Step.Move(var p): at = p; start = p; break;
                        case Step.Line(var p): To(p); break;
                        case Step.Curve(var a, var b, var p):
                            var from = at;
                            for (var k = 1; k <= 8; k++)
                            {
                                double t = k / 8.0, u = 1 - t;
                                double w0 = u * u * u, w1 = 3 * u * u * t, w2 = 3 * u * t * t, w3 = t * t * t;
                                To(new(w0 * from.X + w1 * a.X + w2 * b.X + w3 * p.X, w0 * from.Y + w1 * a.Y + w2 * b.Y + w3 * p.Y));
                            }
                            break;
                        case Step.Close: To(start); break;
                    }
                return total;
            }
        }

        public CGRect Bounds => SVGReader.Bounds(Path);

        /// <summary>A mark on the screen as the same kind of stroke. A path runs smoothly
        /// through its points, and keeps the corners that are meant as corners.</summary>
        public Element(Annotation mark)
        {
            var p = mark.Points;
            if (p.Count == 0 || mark.Kind == AnnotationKind.Text) return;
            var first = p[0];
            Stroke = new Paint.Ink(new(mark.ColorHex, 1));
            Width = mark.LineWidth ?? (mark.ByUser ? 4 : 5);
            Fill = mark.FillHex is { } hex ? new Paint.Ink(new(hex, 1)) : null;
            var box = SVGReader.Bounds([.. p.Select(q => (Step)new Step.Line(q))]);
            // A ring or a box around something leaves it some room; a drawn shape keeps its size.
            CGRect Room(double d) => mark.FillHex is null ? box.InsetBy(-d, -d) : box;
            switch (mark.Kind)
            {
                case AnnotationKind.Freehand:
                    Path = Through(p, mark.Closed == true).ToValueList();
                    if (mark.Closed != true) Fill = null;
                    break;
                case AnnotationKind.Circle:
                    Path = SVGReader.Ellipse(box.MidX, box.MidY, Room(6).Width / 2, Room(6).Height / 2).ToValueList();
                    break;
                case AnnotationKind.Rect: Path = SVGReader.Rounded(Room(4), 8).ToValueList(); break;
                case AnnotationKind.Highlight:
                    Path = SVGReader.Rounded(box, Math.Min(6, Math.Min(box.Width, box.Height) / 2)).ToValueList();
                    Fill = new Paint.Ink(new(mark.ColorHex, 0.28));
                    Width = 2;
                    break;
                case AnnotationKind.Arrow:
                    var end = p[^1];
                    if (end == first) return;
                    // Slightly bent, as a hand draws it, with the head last.
                    double dx = end.X - first.X, dy = end.Y - first.Y, far = first.DistanceTo(end);
                    var bend = Math.Min(24, far * 0.1) / far;
                    var mid = new CGPoint((first.X + end.X) / 2 - dy * bend, (first.Y + end.Y) / 2 + dx * bend);
                    double angle = Math.Atan2(end.Y - mid.Y, end.X - mid.X), head = Math.Min(Math.Max(18, Width * 3.6), far * 0.5);
                    CGPoint Side(double a) => new(end.X - head * Math.Cos(angle + a), end.Y - head * Math.Sin(angle + a));
                    Path =
                    [
                        new Step.Move(first),
                        new Step.Curve(new(first.X + (mid.X - first.X) * 2 / 3, first.Y + (mid.Y - first.Y) * 2 / 3),
                                       new(end.X + (mid.X - end.X) * 2 / 3, end.Y + (mid.Y - end.Y) * 2 / 3), end),
                        new Step.Move(Side(0.45)), new Step.Line(end), new Step.Line(Side(-0.45)),
                    ];
                    break;
            }
        }

        internal static IReadOnlyList<Step> Through(IReadOnlyList<CGPoint> points, bool closed)
        {
            var p = points.ToList();
            if (closed && p.Count > 2 && p[0] == p[^1]) p.RemoveAt(p.Count - 1);
            if (p.Count == 0) return [];
            var n = p.Count;
            if (n <= 2) return [new Step.Move(p[0]), .. p.Skip(1).Select(q => (Step)new Step.Line(q))];
            // The way the line runs through a point; none at a corner.
            (double Dx, double Dy) Way(int i)
            {
                if (!closed && (i == 0 || i == n - 1)) return (0, 0);
                CGPoint a = p[(i + n - 1) % n], b = p[i], c = p[(i + 1) % n];
                var turn = Math.Abs(Math.Atan2((b.X - a.X) * (c.Y - b.Y) - (b.Y - a.Y) * (c.X - b.X), (b.X - a.X) * (c.X - b.X) + (b.Y - a.Y) * (c.Y - b.Y)));
                var far = a.DistanceTo(c);
                return turn > 1.1 || far == 0 ? (0, 0) : ((c.X - a.X) / far, (c.Y - a.Y) / far);
            }
            List<Step> steps = [new Step.Move(p[0])];
            for (var i = 0; i < (closed ? n : n - 1); i++)
            {
                CGPoint a = p[i], b = p[(i + 1) % n];
                var u = Way(i);
                var v = Way((i + 1) % n);
                var reach = a.DistanceTo(b) / 3;
                steps.Add(u == (0, 0) && v == (0, 0) ? new Step.Line(b)
                    : new Step.Curve(new(a.X + u.Dx * reach, a.Y + u.Dy * reach), new(b.X - v.Dx * reach, b.Y - v.Dy * reach), b));
            }
            if (closed) steps.Add(Step.Close.It);
            return steps;
        }
    }

    /// <summary>The drawing's own coordinates.</summary>
    public CGRect Box { get; init; }
    public ValueList<Element> Elements { get; init; }
    /// <summary>The whole drawing is written.</summary>
    public bool Complete { get; init; }
    /// <summary>For a later change (DrawingChange.cs): how each part was written (its group's
    /// colours and place; "" is the whole sheet), and the gradients.</summary>
    internal IReadOnlyDictionary<string, SVGReader.Style> Places { get; init; } = new Dictionary<string, SVGReader.Style>();
    internal string Defs { get; init; } = "";

    /// <summary>What is seen of it: not how it was written.</summary>
    public bool Equals(Drawing? other) =>
        other is not null && (ReferenceEquals(this, other) || Box == other.Box && Complete == other.Complete && Elements.Equals(other.Elements));
    public override int GetHashCode() => HashCode.Combine(Box, Complete, Elements.Count);

    public Drawing(CGRect box, ValueList<Element> elements, bool complete = true)
    {
        Box = box;
        Elements = elements;
        Complete = complete;
    }

    /// <summary>null until the opening tag with its size is there (Swift's <c>Drawing(svg:)</c>).</summary>
    public static Drawing? FromSvg(string svg) => new SVGReader(svg).Read();
}

/// <summary>Reads the part of SVG that drawings are made of. Anything else in it
/// (scripts, links, images, filters) is skipped.</summary>
internal sealed class SVGReader(string svg)
{
    /// <summary>(Its text and its equality are not used: a copy is made with <c>with</c>.)</summary>
    internal sealed record Style
    {
        public string? Fill { get; set; } = "black";
        public string? Stroke { get; set; }
        public double FillAlpha { get; set; } = 1;
        public double StrokeAlpha { get; set; } = 1;
        public double Opacity { get; set; } = 1;
        public double Width { get; set; } = 1;
        public string Cap { get; set; } = "";
        public string Join { get; set; } = "";
        public IReadOnlyList<double> Dash { get; set; } = [];
        public bool EvenOdd { get; set; }
        public double FontSize { get; set; } = 16;
        public bool Bold { get; set; }
        public string? Font { get; set; }
        public Drawing.WordsAnchor Anchor { get; set; } = Drawing.WordsAnchor.Start;
        public CGAffineTransform Transform { get; set; } = CGAffineTransform.Identity;
        public ValueList<string> Parts { get; set; } = [];
        /// <summary>The known part that is written anew here.</summary>
        public string? Owner { get; set; }
        /// <summary>How much longer a line becomes.</summary>
        public double Grown => Math.Sqrt(Math.Abs(Transform.A * Transform.D - Transform.B * Transform.C));
    }

    private sealed class Gradient(bool radial, Dictionary<string, string> attributes, List<Drawing.Stop> stops)
    {
        public bool Radial => radial;
        public Dictionary<string, string> Attributes => attributes;
        public List<Drawing.Stop> Stops => stops;
    }

    private readonly string s = svg;
    private int i;
    private List<Style> stack = [new Style()];
    private readonly Dictionary<string, Gradient> gradients = [];
    private string? openGradient;
    private CGRect? box;
    private readonly List<Drawing.Element> drawn = [];
    /// <summary>Which known part each of them belongs to, when a drawing is changed.</summary>
    public List<string?> Owners { get; } = [];
    private readonly Dictionary<string, Style> places = [];
    private readonly StringBuilder defs = new();
    private int? defsFrom;
    /// <summary>The drawing that is being changed.</summary>
    private readonly IReadOnlyDictionary<string, Style>? old;
    /// <summary>Text waiting for its closing tag.</summary>
    private (Style Style, CGPoint At, StringBuilder Text)? words;
    internal const int Most = 600;

    /// <summary>Parts for a drawing that is there.</summary>
    public SVGReader(string svg, Drawing d) : this(string.Create(CultureInfo.InvariantCulture,
        $"<svg viewBox='{d.Box.MinX} {d.Box.MinY} {d.Box.Width} {d.Box.Height}'>{d.Defs}{svg}</svg>"))
    {
        old = d.Places;
        places = new(d.Places);
    }

    public Drawing? Read()
    {
        var ended = false;
        while (i < s.Length && drawn.Count < Most)
        {
            if (s[i] != '<')
            {
                words?.Text.Append(s[i]);
                i++;
                continue;
            }
            if (string.CompareOrdinal(s, i, "<!--", 0, 4) == 0)
            {
                if (Find("-->") is not { } end) break;
                i = end;
                continue;
            }
            if (TagEnd() is not { } close) break; // still being written
            var tag = s[(i + 1)..close];
            var from = i;
            i = close + 1;
            if (tag.StartsWith('?') || tag.StartsWith('!')) continue;
            if (tag.StartsWith('/'))
            {
                switch (tag[1..].Trim())
                {
                    case "svg": ended = true; break;
                    case "g" or "a": if (stack.Count > 1) stack.RemoveAt(stack.Count - 1); break;
                    case "text": EndWords(); break;
                    case "linearGradient" or "radialGradient":
                        openGradient = null;
                        if (defsFrom is { } f) { defs.Append(s, f, i - f); defsFrom = null; }
                        break;
                }
                if (ended) break;
                continue;
            }
            if (tag.Starts("linearGradient") || tag.Starts("radialGradient"))
            {
                if (tag.EndsWith('/')) defs.Append(s, from, i - from); else defsFrom = from;
            }
            Open(tag);
        }
        return box is { } b ? new Drawing(b, drawn.ToValueList(), ended) { Places = places, Defs = defs.ToString() } : null;
    }

    // Tags

    /// <summary>The index after <paramref name="t"/>, from here.</summary>
    private int? Find(string t) => s.IndexOf(t, i, StringComparison.Ordinal) is var at and >= 0 ? at + t.Length : null;

    private int? TagEnd()
    {
        char? quote = null;
        for (var j = i + 1; j < s.Length; j++)
        {
            if (quote is { } q) { if (s[j] == q) quote = null; }
            else if (s[j] is '"' or '\'') quote = s[j];
            else if (s[j] == '>') return j;
        }
        return null;
    }

    private static (string Name, Dictionary<string, string> All) Attributes(string tag)
    {
        ReadOnlySpan<char> body = tag;
        if (body.EndsWith("/")) body = body[..^1];
        var n = 0;
        while (n < body.Length && !char.IsWhiteSpace(body[n])) n++;
        var name = body[..n].ToString();
        body = body[n..];
        Dictionary<string, string> all = [];
        while (body.IndexOf('=') is var eq and >= 0)
        {
            var key = body[..eq].Trim().ToString();
            var rest = body[(eq + 1)..].TrimStart();
            if (rest.IsEmpty || rest[0] is not ('"' or '\'')) break;
            var q = rest[0];
            rest = rest[1..];
            var end = rest.IndexOf(q);
            all[key] = (end < 0 ? rest : rest[..end]).ToString();
            body = end < 0 ? [] : rest[(end + 1)..];
        }
        // style="fill:red; stroke:blue" says the same as the attributes, louder.
        foreach (var raw in all.GetValueOrDefault("style", "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var part = raw.TrimStart(':');
            var colon = part.AsSpan().IndexOf(':');
            if (colon > 0 && colon < part.Length - 1) all[part[..colon].Trim()] = part[(colon + 1)..].Trim();
        }
        return (name, all);
    }

    private void Open(string tag)
    {
        var (name, a) = Attributes(tag);
        var alone = tag.EndsWith('/');
        double N(string key, double d = 0) => Number(a.GetValueOrDefault(key)) ?? d;
        switch (name)
        {
            case "svg":
                if (box is not null) return;
                var v = Numbers(a.GetValueOrDefault("viewBox", ""));
                box = v.Count == 4 && v[2] > 0 && v[3] > 0 ? new(v[0], v[1], v[2], v[3])
                    : new(0, 0, Math.Max(1, N("width", 400)), Math.Max(1, N("height", 400)));
                // (The sheet's own id names no part.)
                a.Remove("id");
                stack = [old?.GetValueOrDefault("") ?? Styled(a)];
                places[""] = stack[0];
                break;
            case "g" or "a": if (!alone) stack.Add(Styled(a)); break;
            case "clipPath" or "mask" or "filter" or "symbol" or "pattern" or "marker" or "style" or "script" or "foreignObject" or "title" or "desc" or "metadata":
                if (alone) return;
                // Not drawn: go on after it (or stop here until it is written).
                i = Find($"</{name}>") ?? s.Length;
                break;
            case "linearGradient" or "radialGradient":
                if (!a.TryGetValue("id", out var id)) return;
                List<Drawing.Stop> known = a.TryGetValue("href", out var href) && href.Length > 0 && gradients.TryGetValue(href[1..], out var other) ? [.. other.Stops] : [];
                gradients[id] = new(name == "radialGradient", a, known);
                openGradient = alone ? null : id;
                break;
            case "stop":
                if (openGradient is null || Color(a.GetValueOrDefault("stop-color", "black")) is not { } c) return;
                var at = a.TryGetValue("offset", out var offset) ? (Number(offset) ?? 0) / (offset.EndsWith('%') ? 100 : 1) : 0;
                if (gradients.TryGetValue(openGradient, out var g))
                    g.Stops.Add(new(Math.Min(1, Math.Max(0, at)), new(c.Hex, c.Alpha * N("stop-opacity", 1))));
                break;
            case "path": Add(Path(a.GetValueOrDefault("d", "")), a); break;
            case "rect":
                double w = N("width"), h = N("height");
                if (!(w > 0 && h > 0)) return;
                var r = Math.Min(Math.Max(N("rx", N("ry")), 0), Math.Min(w, h) / 2);
                Add(Rounded(new(N("x"), N("y"), w, h), r), a);
                break;
            case "circle": Add(Ellipse(N("cx"), N("cy"), N("r"), N("r")), a); break;
            case "ellipse": Add(Ellipse(N("cx"), N("cy"), N("rx"), N("ry")), a); break;
            case "line": Add([new Drawing.Step.Move(new(N("x1"), N("y1"))), new Drawing.Step.Line(new(N("x2"), N("y2")))], a); break;
            case "polyline" or "polygon":
                var p = Numbers(a.GetValueOrDefault("points", ""));
                if (p.Count < 4) return;
                List<Drawing.Step> steps = [new Drawing.Step.Move(new(p[0], p[1]))];
                for (var k = 2; k < p.Count - 1; k += 2) steps.Add(new Drawing.Step.Line(new(p[k], p[k + 1])));
                if (name == "polygon") steps.Add(Drawing.Step.Close.It);
                Add(steps, a);
                break;
            case "text": if (!alone) words = (Styled(a), new(N("x"), N("y")), new()); break;
        }
    }

    private Style Styled(Dictionary<string, string> a)
    {
        var t = (stack.Count > 0 ? stack[^1] : new Style()) with { };
        string? S(string key) => a.GetValueOrDefault(key);
        double? D(string key) => Number(S(key));
        if (S("id") is { Length: > 0 } id)
        {
            // Written anew: in the group, the colours and the place it had.
            if (t.Owner is null && old?.GetValueOrDefault(id) is { } was) t = was with { Owner = id };
            // (A group and a shape in it with one name: the place counts once.)
            else if (!t.Parts.Contains(id)) places[id] = t with { Owner = null };
            t.Parts = t.Parts.Adding(id);
        }
        if (S("fill") is { } fill) t.Fill = fill == "none" ? null : fill;
        if (S("stroke") is { } stroke) t.Stroke = stroke == "none" ? null : stroke;
        if (D("fill-opacity") is { } fillAlpha) t.FillAlpha = fillAlpha;
        if (D("stroke-opacity") is { } strokeAlpha) t.StrokeAlpha = strokeAlpha;
        if (D("opacity") is { } opacity) t.Opacity *= opacity;
        if (D("stroke-width") is { } width) t.Width = width;
        if (S("stroke-linecap") is { } cap) t.Cap = cap;
        if (S("stroke-linejoin") is { } join) t.Join = join;
        if (S("stroke-dasharray") is { } dash) t.Dash = dash == "none" ? [] : [.. Numbers(dash).Where(n => n >= 0)];
        if (S("fill-rule") is { } rule) t.EvenOdd = rule == "evenodd";
        if (D("font-size") is { } size) t.FontSize = size;
        if (S("font-weight") is { } weight) t.Bold = weight == "bold" || (weight.Number() ?? 400) >= 600;
        if (S("font-family") is { } font) t.Font = font;
        if (S("text-anchor") is { } anchor) t.Anchor = anchor switch { "middle" => Drawing.WordsAnchor.Middle, "end" => Drawing.WordsAnchor.End, _ => Drawing.WordsAnchor.Start };
        if (S("transform") is { } transform) t.Transform = Transform(transform).Concatenating(t.Transform);
        return t;
    }

    private const double SmallestDash = 0.25;

    private void Add(IReadOnlyList<Drawing.Step> steps, Dictionary<string, string> a)
    {
        if (steps.Count <= 1) return;
        var t = Styled(a);
        var own = Bounds(steps);
        var fill = PaintOf(t.Fill, t.FillAlpha, own, t.Transform);
        var stroke = t.Width > 0 ? PaintOf(t.Stroke, t.StrokeAlpha, own, t.Transform) : null;
        if (fill is null && stroke is null || !(t.Opacity > 0)) return;
        var grown = t.Grown;
        drawn.Add(new Drawing.Element
        {
            Path = steps.Select(step => Apply(t.Transform, step)).ToValueList(),
            Fill = fill,
            Stroke = stroke,
            Width = t.Width * grown,
            // (Dashes too small to be seen make a whole line, and drawing hundreds of thousands of them can stop Windows' drawing.)
            Dash = t.Dash.Sum() / Math.Max(1, t.Dash.Count) * grown >= SmallestDash ? t.Dash.Select(d => d * grown).ToValueList() : [],
            RoundCap = t.Cap is not ("butt" or "square"),
            RoundJoin = t.Join is not ("miter" or "bevel"),
            Opacity = Math.Min(1, t.Opacity),
            EvenOdd = t.EvenOdd,
            Parts = t.Parts,
        });
        Owners.Add(t.Owner);
    }

    private void EndWords()
    {
        if (words is not { } w) return;
        words = null;
        var text = w.Text.ToString().Words().Joined(" ")
            .With("&lt;", "<").With("&gt;", ">")
            .With("&quot;", "\"").With("&#39;", "'").With("&amp;", "&");
        if (text.Length == 0) return;
        var t = w.Style;
        drawn.Add(new Drawing.Element
        {
            Words = new(text, t.Transform.Apply(w.At), Math.Min(400, Math.Max(1, t.FontSize * t.Grown)), t.Bold, t.Anchor, t.Font),
            Fill = PaintOf(t.Fill, t.FillAlpha, new(w.At, new CGSize(1, 1)), t.Transform),
            Opacity = Math.Min(1, t.Opacity),
            Parts = t.Parts,
        });
        Owners.Add(t.Owner);
    }

    // Colours

    private Drawing.Paint? PaintOf(string? value, double alpha, CGRect box, CGAffineTransform t)
    {
        if (value is null) return null;
        int from = value.AsSpan().IndexOf('#'), to = value.AsSpan().IndexOf(')');
        if (value.Starts("url(") && from >= 0 && to > from)
        {
            var id = value[(from + 1)..to].Trim('"', '\'', ' ');
            if (!gradients.TryGetValue(id, out var g) || g.Stops.Count == 0) return null;
            var stops = g.Stops.Select(x => new Drawing.Stop(x.At, new(x.Ink.Hex, x.Ink.Alpha * alpha))).ToValueList();
            if (stops.Count == 1) return new Drawing.Paint.Ink(stops[0].Ink);
            var absolute = g.Attributes.GetValueOrDefault("gradientUnits") == "userSpaceOnUse";
            double N(string key, double d) =>
                g.Attributes.TryGetValue(key, out var v) && Number(v) is { } x ? v.EndsWith('%') ? x / 100 : x : d;
            CGPoint At(double x, double y) =>
                t.Apply(absolute ? new(x, y) : new(box.MinX + x * box.Width, box.MinY + y * box.Height));
            if (g.Radial)
            {
                double cx = N("cx", 0.5), cy = N("cy", 0.5), r = N("r", 0.5);
                CGPoint c = At(cx, cy), edge = At(cx + r, cy), low = At(cx, cy + r);
                return new Drawing.Paint.Radial(stops, c, Math.Max(0.01, Math.Max(c.DistanceTo(edge), c.DistanceTo(low))));
            }
            return new Drawing.Paint.Linear(stops, At(N("x1", 0), N("y1", 0)), At(N("x2", 1), N("y2", 0)));
        }
        return Color(value) is { } ink && ink.Alpha * alpha > 0 ? new Drawing.Paint.Ink(new(ink.Hex, ink.Alpha * alpha)) : null;
    }

    internal static Drawing.Ink? Color(string value)
    {
        var v = value.Trim().Lower();
        if (v == "currentcolor") return new(null, 1);
        if (v is "none" or "transparent") return null;
        if (v.Starts("rgb") || v.Starts("hsl"))
        {
            var n = Numbers(string.Concat(v.SkipWhile(c => c != '(').Where(c => c is not ('(' or ')' or '/' or '%'))));
            if (n.Count < 3) return null;
            double[] rgb = [n[0], n[1], n[2]];
            if (v.Starts("hsl"))
            {
                double s = n[1] / 100, l = n[2] / 100, c = s * Math.Min(l, 1 - l);
                rgb = [.. new double[] { 0, 8, 4 }.Select(k =>
                {
                    var m = (k + n[0] / 30) % 12;
                    return 255 * (l - c * Math.Max(-1, Math.Min(Math.Min(m - 3, 9 - m), 1)));
                })];
            }
            else if (v.Has("%")) rgb = [.. rgb.Select(x => x * 2.55)];
            var hex = "#" + rgb.Select(x => ((int)Math.Min(255, Math.Max(0, Math.Round(x, MidpointRounding.AwayFromZero)))).ToString("X2", CultureInfo.InvariantCulture)).Joined();
            return new(hex, n.Count > 3 ? Math.Min(1, Math.Max(0, n[3])) : 1);
        }
        if (v.StartsWith('#') && v.Length == 9 && byte.TryParse(v.AsSpan(7), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var a))
            return new(ScreenCard.Color(v), a / 255.0);
        if (More.TryGetValue(v, out var known)) return new(known, 1);
        return new(ScreenCard.Color(v) ?? "#000000", 1);
    }

    /// <summary>CSS names that drawings use and cards do not know.</summary>
    private static readonly Dictionary<string, string> More = new()
    {
        ["tan"] = "#D2B48C", ["beige"] = "#F5F5DC", ["ivory"] = "#FFFFF0", ["gold"] = "#FFD700", ["goldenrod"] = "#DAA520", ["orange"] = "#FFA500", ["darkorange"] = "#FF8C00",
        ["coral"] = "#FF7F50", ["tomato"] = "#FF6347", ["salmon"] = "#FA8072", ["crimson"] = "#DC143C", ["maroon"] = "#800000", ["brown"] = "#A52A2A", ["sienna"] = "#A0522D",
        ["saddlebrown"] = "#8B4513", ["chocolate"] = "#D2691E", ["peru"] = "#CD853F", ["wheat"] = "#F5DEB3", ["khaki"] = "#F0E68C", ["olive"] = "#808000",
        ["darkgreen"] = "#006400", ["forestgreen"] = "#228B22", ["seagreen"] = "#2E8B57", ["limegreen"] = "#32CD32", ["lightgreen"] = "#90EE90", ["teal"] = "#008080",
        ["turquoise"] = "#40E0D0", ["skyblue"] = "#87CEEB", ["lightblue"] = "#ADD8E6", ["steelblue"] = "#4682B4", ["royalblue"] = "#4169E1", ["navy"] = "#000080",
        ["darkblue"] = "#00008B", ["indigo"] = "#4B0082", ["violet"] = "#EE82EE", ["plum"] = "#DDA0DD", ["lavender"] = "#E6E6FA", ["hotpink"] = "#FF69B4", ["lightpink"] = "#FFB6C1",
        ["silver"] = "#C0C0C0", ["lightgray"] = "#D3D3D3", ["lightgrey"] = "#D3D3D3", ["darkgray"] = "#A9A9A9", ["darkgrey"] = "#A9A9A9", ["dimgray"] = "#696969",
        ["slategray"] = "#708090", ["whitesmoke"] = "#F5F5F5", ["snow"] = "#FFFAFA", ["peachpuff"] = "#FFDAB9", ["bisque"] = "#FFE4C4", ["linen"] = "#FAF0E6",
    };

    // Numbers and shapes

    /// <summary>A number that can be drawn with, and turned into a whole one.</summary>
    internal static double Sane(double v) => double.IsFinite(v) ? Math.Min(1e6, Math.Max(-1e6, v)) : 0;

    /// <summary>Whether <see cref="Color"/> really knows it, and does not just take black.</summary>
    internal static bool Known(string value)
    {
        var v = value.Trim().Lower();
        return v == "currentcolor" || v.Starts("rgb") || v.Starts("hsl") || More.ContainsKey(v) || ScreenCard.Color(v) is not null;
    }

    internal static double? Number(string? v) => v is not null && Numbers(v) is { Count: > 0 } n ? n[0] : null;

    /// <summary>"10-5.5.3 1e2" is four numbers: SVG lets them touch.</summary>
    internal static List<double> Numbers(string v)
    {
        var scan = new Scan(v);
        List<double> all = [];
        while (!scan.AtEnd) { if (scan.Number() is { } n) all.Add(n); else scan.Skip(); }
        return all;
    }

    private sealed class Scan(string u)
    {
        private int i;
        private void Gap() { while (i < u.Length && (u[i] <= 32 || u[i] == ',')) i++; }
        public bool AtEnd { get { Gap(); return i >= u.Length; } }
        public void Skip() => i++;

        public char? Letter()
        {
            Gap();
            return i < u.Length && char.IsAsciiLetter(u[i]) ? u[i++] : null;
        }

        /// <summary>One digit: the flags of an arc may touch what follows.</summary>
        public double? Flag()
        {
            Gap();
            return i < u.Length && u[i] is '0' or '1' ? u[i++] - '0' : null;
        }

        public double? Number()
        {
            Gap();
            var j = i;
            bool digits = false, dot = false;
            if (j < u.Length && u[j] is '+' or '-') j++;
            while (j < u.Length)
            {
                if (char.IsAsciiDigit(u[j])) digits = true; else if (u[j] == '.' && !dot) dot = true; else break;
                j++;
            }
            if (!digits) return null;
            if (j + 1 < u.Length && u[j] is 'e' or 'E')
            {
                var k = j + 1;
                if (u[k] is '+' or '-') k++;
                if (k < u.Length && char.IsAsciiDigit(u[k]))
                {
                    while (k < u.Length && char.IsAsciiDigit(u[k])) k++;
                    j = k;
                }
            }
            var n = u[i..j].Number();
            i = j;
            return n is { } x && double.IsFinite(x) ? Math.Min(1e6, Math.Max(-1e6, x)) : null;
        }
    }

    internal static List<Drawing.Step> Path(string d)
    {
        var scan = new Scan(d);
        List<Drawing.Step> steps = [];
        CGPoint at = CGPoint.Zero, start = CGPoint.Zero;
        // The last control point, for the smooth commands.
        CGPoint? cubic = null, quad = null;
        var command = ' ';
        var rel = false;
        CGPoint? Point() => scan.Number() is { } x && scan.Number() is { } y ? rel ? new(at.X + x, at.Y + y) : new CGPoint(x, y) : null;
        void QuadTo(CGPoint c, CGPoint p)
        {
            steps.Add(new Drawing.Step.Curve(new(at.X + (c.X - at.X) * 2 / 3, at.Y + (c.Y - at.Y) * 2 / 3), new(p.X + (c.X - p.X) * 2 / 3, p.Y + (c.Y - p.Y) * 2 / 3), p));
            at = p; quad = c; cubic = null;
        }
        CGPoint Mirrored(CGPoint? c) => c is { } o ? new(2 * at.X - o.X, 2 * at.Y - o.Y) : at;
        while (!scan.AtEnd)
        {
            if (scan.Letter() is { } letter) command = letter; else if (command == ' ') return steps;
            rel = char.IsAsciiLetterLower(command);
            switch (char.ToUpperInvariant(command))
            {
                case 'M':
                    if (Point() is not { } m) return steps;
                    steps.Add(new Drawing.Step.Move(m)); at = m; start = m;
                    command = rel ? 'l' : 'L'; // more points are lines
                    cubic = null; quad = null;
                    break;
                case 'L':
                    if (Point() is not { } l) return steps;
                    steps.Add(new Drawing.Step.Line(l)); at = l; cubic = null; quad = null;
                    break;
                case 'H':
                    if (scan.Number() is not { } x) return steps;
                    at = at with { X = rel ? at.X + x : x };
                    steps.Add(new Drawing.Step.Line(at)); cubic = null; quad = null;
                    break;
                case 'V':
                    if (scan.Number() is not { } y) return steps;
                    at = at with { Y = rel ? at.Y + y : y };
                    steps.Add(new Drawing.Step.Line(at)); cubic = null; quad = null;
                    break;
                case 'C':
                    if (Point() is not { } c1 || Point() is not { } c2 || Point() is not { } c3) return steps;
                    steps.Add(new Drawing.Step.Curve(c1, c2, c3)); at = c3; cubic = c2; quad = null;
                    break;
                case 'S':
                    var s1 = Mirrored(cubic);
                    if (Point() is not { } s2 || Point() is not { } s3) return steps;
                    steps.Add(new Drawing.Step.Curve(s1, s2, s3)); at = s3; cubic = s2; quad = null;
                    break;
                case 'Q':
                    if (Point() is not { } q1 || Point() is not { } q2) return steps;
                    QuadTo(q1, q2);
                    break;
                case 'T':
                    var t1 = Mirrored(quad);
                    if (Point() is not { } t2) return steps;
                    QuadTo(t1, t2);
                    break;
                case 'A':
                    if (scan.Number() is not { } rx || scan.Number() is not { } ry || scan.Number() is not { } turn
                        || scan.Flag() is not { } large || scan.Flag() is not { } sweep || Point() is not { } a) return steps;
                    steps.AddRange(Arc(at, a, Math.Abs(rx), Math.Abs(ry), turn * Math.PI / 180, large == 1, sweep == 1));
                    at = a; cubic = null; quad = null;
                    break;
                case 'Z':
                    steps.Add(Drawing.Step.Close.It); at = start; cubic = null; quad = null;
                    command = ' ';
                    break;
                default: return steps;
            }
        }
        return steps;
    }

    /// <summary>An arc as curves of at most a quarter turn each (SVG 2, appendix B.2.4).</summary>
    internal static List<Drawing.Step> Arc(CGPoint from, CGPoint to, double rx, double ry, double turn, bool large, bool sweep)
    {
        CGPoint a = from, b = to;
        if (!(rx > 0 && ry > 0) || a == b) return [new Drawing.Step.Line(b)];
        double c = Math.Cos(turn), s = Math.Sin(turn);
        double hx = (a.X - b.X) / 2, hy = (a.Y - b.Y) / 2;
        double x = c * hx + s * hy, y = -s * hx + c * hy;
        var need = x * x / (rx * rx) + y * y / (ry * ry);
        if (need > 1) { rx *= Math.Sqrt(need); ry *= Math.Sqrt(need); }
        var under = rx * rx * y * y + ry * ry * x * x;
        var k = (large == sweep ? -1.0 : 1.0) * Math.Sqrt(Math.Max(0, (rx * rx * ry * ry - under) / under));
        double mx = k * rx * y / ry, my = -k * ry * x / rx;
        var center = new CGPoint(c * mx - s * my + (a.X + b.X) / 2, s * mx + c * my + (a.Y + b.Y) / 2);
        var first = Math.Atan2((y - my) / ry, (x - mx) / rx);
        var sweepBy = Math.Atan2((-y - my) / ry, (-x - mx) / rx) - first;
        if (sweep && sweepBy < 0) sweepBy += 2 * Math.PI; else if (!sweep && sweepBy > 0) sweepBy -= 2 * Math.PI;
        var count = Math.Max(1, (int)Math.Ceiling(Math.Abs(sweepBy) / (Math.PI / 2)));
        double part = sweepBy / count, reach = 4.0 / 3 * Math.Tan(part / 4);
        CGPoint On(double t, double along)
        {
            double px = rx * (Math.Cos(t) - along * Math.Sin(t)), py = ry * (Math.Sin(t) + along * Math.Cos(t));
            return new(center.X + c * px - s * py, center.Y + s * px + c * py);
        }
        List<Drawing.Step> steps = [];
        for (var n = 0; n < count; n++)
        {
            var t = first + n * part;
            steps.Add(new Drawing.Step.Curve(On(t, reach), On(t + part, -reach), n == count - 1 ? b : On(t + part, 0)));
        }
        return steps;
    }

    internal static List<Drawing.Step> Ellipse(double cx, double cy, double rx, double ry)
    {
        if (!(rx > 0 && ry > 0)) return [];
        CGPoint l = new(cx - rx, cy), r = new(cx + rx, cy);
        return [new Drawing.Step.Move(l), .. Arc(l, r, rx, ry, 0, false, true), .. Arc(r, l, rx, ry, 0, false, true), Drawing.Step.Close.It];
    }

    internal static List<Drawing.Step> Rounded(CGRect r, double c)
    {
        static Drawing.Step Line(double x, double y) => new Drawing.Step.Line(new(x, y));
        if (!(c > 0)) return [new Drawing.Step.Move(new(r.MinX, r.MinY)), Line(r.MaxX, r.MinY), Line(r.MaxX, r.MaxY), Line(r.MinX, r.MaxY), Drawing.Step.Close.It];
        List<Drawing.Step> Corner(double x0, double y0, double x1, double y1) => Arc(new(x0, y0), new(x1, y1), c, c, 0, false, true);
        return
        [
            new Drawing.Step.Move(new(r.MinX + c, r.MinY)), Line(r.MaxX - c, r.MinY), .. Corner(r.MaxX - c, r.MinY, r.MaxX, r.MinY + c),
            Line(r.MaxX, r.MaxY - c), .. Corner(r.MaxX, r.MaxY - c, r.MaxX - c, r.MaxY),
            Line(r.MinX + c, r.MaxY), .. Corner(r.MinX + c, r.MaxY, r.MinX, r.MaxY - c),
            Line(r.MinX, r.MinY + c), .. Corner(r.MinX, r.MinY + c, r.MinX + c, r.MinY), Drawing.Step.Close.It,
        ];
    }

    internal static Drawing.Step Apply(CGAffineTransform t, Drawing.Step s) => s switch
    {
        Drawing.Step.Move(var p) => new Drawing.Step.Move(t.Apply(p)),
        Drawing.Step.Line(var p) => new Drawing.Step.Line(t.Apply(p)),
        Drawing.Step.Curve(var a, var b, var p) => new Drawing.Step.Curve(t.Apply(a), t.Apply(b), t.Apply(p)),
        _ => s,
    };

    internal static CGRect Bounds(IReadOnlyList<Drawing.Step> steps)
    {
        double x0 = double.PositiveInfinity, y0 = x0, x1 = double.NegativeInfinity, y1 = x1;
        void Take(CGPoint p) { x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y); x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y); }
        foreach (var s in steps)
            switch (s)
            {
                case Drawing.Step.Move(var p): Take(p); break;
                case Drawing.Step.Line(var p): Take(p); break;
                case Drawing.Step.Curve(var a, var b, var p): Take(a); Take(b); Take(p); break;
            }
        return x1 < x0 ? CGRect.Zero : new(x0, y0, x1 - x0, y1 - y0);
    }

    internal static CGAffineTransform Transform(string v)
    {
        var all = CGAffineTransform.Identity;
        foreach (var part in v.Split(')', StringSplitOptions.RemoveEmptyEntries))
        {
            var open = part.AsSpan().IndexOf('(');
            if (open < 0) continue;
            var n = Numbers(part[(open + 1)..]);
            if (n.Count == 0) continue;
            var x = n[0];
            double? y = n.Count > 1 ? n[1] : null;
            CGAffineTransform t;
            switch (part[..open].Trim(' ', ',', '\n', '\t'))
            {
                case "translate": t = CGAffineTransform.Translation(x, y ?? 0); break;
                case "scale": t = CGAffineTransform.Scale(x, y ?? x); break;
                case "rotate":
                    var c = n.Count >= 3 ? new CGPoint(n[1], n[2]) : CGPoint.Zero;
                    t = CGAffineTransform.Translation(c.X, c.Y).RotatedBy(x * Math.PI / 180).TranslatedBy(-c.X, -c.Y);
                    break;
                case "skewX": t = new(1, 0, Math.Tan(x * Math.PI / 180), 1, 0, 0); break;
                case "skewY": t = new(1, Math.Tan(x * Math.PI / 180), 0, 1, 0, 0); break;
                case "matrix" when n.Count >= 6: t = new(n[0], n[1], n[2], n[3], n[4], n[5]); break;
                default: continue;
            }
            all = t.Concatenating(all); // the last one written is applied first
        }
        return all;
    }
}

/// <summary>When each stroke of a drawing is drawn. Strokes come in while the model
/// is still writing: the pen keeps a hand's pace, and hurries when it falls behind.</summary>
public sealed class PenPlan : IEquatable<PenPlan>
{
    private List<(double Start, double Duration)> strokes = [];
    public IReadOnlyList<(double Start, double Duration)> Strokes => strokes;

    public bool Equals(PenPlan? other) => other is not null && strokes.SequenceEqual(other.strokes);
    public override bool Equals(object? obj) => Equals(obj as PenPlan);
    public override int GetHashCode() => strokes.Count;

    public PenPlan() { }

    /// <summary>A changed drawing: only the strokes in <paramref name="pen"/> are drawn, the others are there.
    /// The pen was still at work on it (<paramref name="before"/>, with the stroke each one
    /// <paramref name="was"/>)? Then what it had not come to is drawn too.</summary>
    public PenPlan(IReadOnlyList<double> lengths, IEnumerable<int> pen, double now, bool instant = false, PenPlan? before = null, IReadOnlyList<int?>? was = null)
    {
        HashSet<int> all = [.. pen.Where(i => i >= 0 && i < lengths.Count)];
        Dictionary<int, (double Start, double Duration)> begun = [];
        if (before is not null && was is not null && !instant)
            for (var i = 0; i < Math.Min(was.Count, lengths.Count); i++)
            {
                if (all.Contains(i) || was[i] is not { } k || k < 0 || k >= before.strokes.Count || before.Progress(k, now) >= 1) continue;
                if (before.strokes[k].Start < now) begun[i] = before.strokes[k]; else all.Add(i);
            }
        List<int> drawn = [.. all.Order()];
        var plan = new PenPlan();
        plan.Take([.. drawn.Select(i => lengths[i])], now, complete: true, instant: instant);
        strokes = [.. lengths.Select((_, i) => begun.GetValueOrDefault(i))];
        foreach (var (k, i) in drawn.Index()) strokes[i] = plan.strokes[k];
    }

    /// <param name="lengths">Every stroke so far, in screen points. The ones begun keep their time.</param>
    /// <param name="now">The time, in seconds, on the clock <see cref="Progress"/> is asked with.</param>
    /// <param name="complete">The whole drawing is written.</param>
    /// <param name="instant">Everything at once, with no movement.</param>
    public void Take(IReadOnlyList<double> lengths, double now, bool complete, bool instant = false)
    {
        if (instant)
        {
            strokes = [.. lengths.Select((_, i) => i < strokes.Count ? strokes[i] : (now, 0))];
            return;
        }
        var pace = lengths.Select(l => Math.Min(1.5, Math.Max(0.16, l / 750))).ToList();
        var begun = Math.Min(strokes.TakeWhile(s => s.Start <= now).Count(), lengths.Count);
        strokes = strokes[..begun];
        var at = Math.Max(now, strokes.Count > 0 ? strokes[^1].Start + strokes[^1].Duration : now);
        var waiting = pace.Skip(begun).Sum();
        var hurry = Math.Min(1, (complete ? 9 : 3.5) / Math.Max(0.01, waiting));
        foreach (var d in pace.Skip(begun))
        {
            strokes.Add((at, d * hurry));
            at += d * hurry;
        }
    }

    public double End => strokes.Select(s => s.Start + s.Duration).DefaultIfEmpty(0).Max();

    /// <summary>The stroke the pen is at: of those it has begun, the one that began last.
    /// (In a corrected drawing what comes after it may be there already.)</summary>
    public int? At(double now)
    {
        int? last = null;
        for (var i = 0; i < strokes.Count; i++)
            if (Progress(i, now) > 0 && (last is not { } l || strokes[i].Start >= strokes[l].Start)) last = i;
        return last;
    }

    /// <summary>0 before the stroke begins, 1 once it is drawn. Eased, like a hand.</summary>
    public double Progress(int i, double at)
    {
        if (i < 0 || i >= strokes.Count) return 0;
        var (start, duration) = strokes[i];
        if (!(duration > 0)) return at >= start ? 1 : 0;
        var t = Math.Min(1, Math.Max(0, (at - start) / duration));
        return t >= 1 ? 1 : t * (0.6 + t * (1.2 - 0.8 * t));
    }
}
