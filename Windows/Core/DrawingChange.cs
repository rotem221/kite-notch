namespace Kitte.Core;

// Names here that could not follow the Swift ones (a C# type cannot hold an
// inner type and a member with one name): `DrawingChange.Adjust` is
// `DrawingChange.Adjustment`.

/// <summary>A correction of a drawing that is there already: only the parts it names
/// change, and everything else stays as the user knows it. A part is what
/// carries an id in the SVG, an element or a whole group.</summary>
public sealed record DrawingChange
{
    public sealed record Adjustment(string Part)
    {
        public double MoveX { get; init; }
        public double MoveY { get; init; }
        /// <summary>Around the middle of the part.</summary>
        public double Scale { get; init; } = 1;
        /// <summary>Degrees, clockwise.</summary>
        public double Turn { get; init; }
        public Drawing.Ink? Fill { get; init; }
        public Drawing.Ink? Stroke { get; init; }
    }

    public ValueList<string> Remove { get; init; } = [];
    public ValueList<Adjustment> Adjust { get; init; } = [];
    /// <summary>New and rewritten parts, without the &lt;svg&gt; around them.</summary>
    public string Svg { get; init; } = "";
    /// <summary>New parts go under this one (default: on top).</summary>
    public string? Under { get; init; }
    /// <summary>A larger (or smaller) sheet, in the drawing's coordinates.</summary>
    public CGRect? Sheet { get; init; }
    /// <summary>What cannot be done as it was asked.</summary>
    internal string? Wrong { get; }

    public DrawingChange(JSONValue input)
    {
        static List<double> Numbers(JSONValue? v) => [.. (v?.ArrayValue ?? []).Select(x => x.DoubleValue).OfType<double>().Select(SVGReader.Sane)];
        string? wrong = null;
        Drawing.Ink? Ink(JSONValue? v)
        {
            if (v?.StringValue is not { Length: > 0 } name) return null;
            var ink = SVGReader.Known(name) ? SVGReader.Color(name) : null;
            if (ink is null) wrong = $"\"{name}\" is not a colour for adjust: give one like #FF8800. For a gradient, or for none at all, write the part anew in svg.";
            return ink;
        }
        Remove = (input["remove"]?.ArrayValue ?? []).Select(v => v.StringValue).OfType<string>().ToValueList();
        Svg = input["svg"]?.StringValue ?? "";
        Under = input["under"]?.StringValue is { Length: > 0 } under ? under : null;
        if (Numbers(input["sheet"]) is { Count: 4 } r && r[2] - r[0] > 1 && r[3] - r[1] > 1) Sheet = new CGRect(r[0], r[1], r[2] - r[0], r[3] - r[1]);
        List<Adjustment> all = [];
        foreach (var a in input["adjust"]?.ArrayValue ?? [])
        {
            if (a["part"]?.StringValue is not { } part) continue;
            var move = Numbers(a["move"]) is { Count: 2 } m ? m : [0, 0];
            all.Add(new Adjustment(part)
            {
                MoveX = move[0],
                MoveY = move[1],
                Scale = a["scale"]?.DoubleValue is { } s && s > 0 ? Math.Min(50, Math.Max(0.01, s)) : 1,
                Turn = SVGReader.Sane(a["turn"]?.DoubleValue ?? 0),
                Fill = Ink(a["fill"]),
                Stroke = Ink(a["stroke"]),
            });
        }
        Adjust = all.ToValueList();
        Wrong = wrong;
    }

    public bool IsEmpty => Sheet is null && Remove.IsEmpty && Adjust.IsEmpty && string.IsNullOrWhiteSpace(Svg);
}

public sealed partial record Drawing
{
    public sealed class ChangeError(string message) : Exception(message);

    // (Methods, not properties: the text of a record tells every property.)

    /// <summary>The parts by their names, in the order they lie on each other.</summary>
    public IReadOnlyList<string> Parts() => [.. Elements.SelectMany(e => e.Parts).Distinct(StringComparer.Ordinal)];

    /// <summary>Where a part is, in the drawing's own coordinates.</summary>
    public CGRect? BoundsOf(string part)
    {
        CGRect? all = null;
        foreach (var e in Elements) if (e.Parts.Contains(part)) all = all is { } a ? a.Union(e.Shape()) : e.Shape();
        return all;
    }

    /// <summary>"head 60,40,140,120 · ear-left 62,30,84,66": for a brain that did not draw it itself.</summary>
    public string PartsText() => Parts().Select(p => BoundsOf(p) is { } b ? $"{p} {Corners(b)}" : p).Joined(" · ");

    /// <summary>"60,40,140,120", whatever the numbers are.</summary>
    internal static string Corners(CGRect r) => new[] { r.MinX, r.MinY, r.MaxX, r.MaxY }.Select(v => ((int)SVGReader.Sane(v)).Plain()).Joined(",");

    /// <summary>Its parts as they are now, whatever groups they were first written in.</summary>
    public Drawing Settled() => this with { Places = Places.ToDictionary(p => p.Key, p => p.Value with { Transform = CGAffineTransform.Identity }, StringComparer.Ordinal) };

    /// <summary>The whole drawing written once more: what the pen draws is only what
    /// differs from <paramref name="old"/>. null: it is another picture.</summary>
    public ValueList<int>? Differs(Drawing old)
    {
        if (Box != old.Box) return null;
        static Element Bare(Element e) => e with { Parts = [] };
        var left = old.Elements.Select(Bare).ToList();
        // (What is found is taken out, so that two of a kind need two.)
        var fresh = Enumerable.Range(0, Elements.Count).Where(i => !left.Remove(Bare(Elements[i]))).ToValueList();
        return fresh.Count * 3 <= Elements.Count * 2 ? fresh : null;
    }

    /// <summary>The drawing after the change, and which of its elements the pen draws:
    /// the new and the rewritten ones. The others are the very same.</summary>
    public (Drawing Drawing, ValueList<int> Pen) Changed(DrawingChange c)
    {
        if (c.Wrong is { } odd) throw new ChangeError(odd);
        var known = Parts();
        foreach (var name in c.Remove.Concat(c.Adjust.Select(a => a.Part)).Concat(c.Under is { } u ? [u] : []))
            if (!known.Contains(name))
                throw new ChangeError($"There is no part \"{name}\" in it. " + (known.Count == 0 ? "None of its parts has a name: draw it again with an id on every part." : $"Its parts: {PartsText()}"));
        var changed = c.Sheet is { } sheet ? this with { Box = sheet } : this;
        // First what moves, each on top of the one before: what is written
        // comes to the place its part has then.
        foreach (var a in c.Adjust)
        {
            if (changed.BoundsOf(a.Part) is not { } box) continue;
            var t = CGAffineTransform.Translation(-box.MidX, -box.MidY).Concatenating(CGAffineTransform.Scale(a.Scale, a.Scale))
                .Concatenating(CGAffineTransform.Rotation(a.Turn * Math.PI / 180)).Concatenating(CGAffineTransform.Translation(box.MidX + a.MoveX, box.MidY + a.MoveY));
            changed = changed with
            {
                Elements = changed.Elements.Select(e => e.Parts.Contains(a.Part) ? e.Adjusted(t, a) : e).ToValueList(),
                Places = changed.Places.ToDictionary(p => p.Key,
                    p => p.Key == a.Part || p.Value.Parts.Contains(a.Part) ? p.Value with { Transform = p.Value.Transform.Concatenating(t) } : p.Value, StringComparer.Ordinal),
            };
        }
        List<(Element Element, string? Owner)> written = [];
        if (!string.IsNullOrWhiteSpace(c.Svg))
        {
            // Read as if it was written in this drawing, each part in its old place.
            var reader = new SVGReader(c.Svg, changed);
            if (reader.Read() is { } p)
            {
                changed = changed with { Places = p.Places, Defs = p.Defs };
                written = [.. p.Elements.Zip(reader.Owners)];
            }
            if (written.Count == 0) throw new ChangeError("There is no shape in svg: give the new or changed elements, each with its id.");
        }
        // (One that is removed and written anew keeps its place.)
        var gone = c.Remove.Except(written.Select(w => w.Owner).OfType<string>()).ToHashSet(StringComparer.Ordinal);
        List<(Element Element, bool New)> now = [.. changed.Elements.Select(e => (e, false))];
        List<(Element Element, bool New)> loose = [];
        HashSet<string> placed = new(StringComparer.Ordinal);
        foreach (var (element, owner) in written)
        {
            if (owner is null) { loose.Add((element, true)); continue; }
            if (placed.Contains(owner)) continue;
            var at = now.FindIndex(n => !n.New && n.Element.Parts.Contains(owner));
            if (at < 0) { loose.Add((element, true)); continue; }
            placed.Add(owner);
            now.RemoveAll(n => !n.New && n.Element.Parts.Contains(owner));
            now.InsertRange(Math.Min(at, now.Count), written.Where(w => w.Owner == owner).Select(w => (w.Element, true)));
        }
        var under = c.Under is { } below ? now.FindIndex(n => n.Element.Parts.Contains(below)) : -1;
        now.InsertRange(under < 0 ? now.Count : under, loose);
        // (Last, so that a new part can go under one that is taken away.)
        now.RemoveAll(n => !n.New && n.Element.Parts.Any(gone.Contains));
        if (now.Count == 0) throw new ChangeError("Nothing would be left of it: close it with clear_cards instead.");
        now = [.. now.Take(SVGReader.Most)];
        return (changed with { Elements = now.Select(n => n.Element).ToValueList() },
                Enumerable.Range(0, now.Count).Where(i => now[i].New).ToValueList());
    }

    /// <summary>Which element of <paramref name="old"/> each one is (null: a new one), for the pen: a
    /// stroke it had not come to is still to be drawn.</summary>
    public IReadOnlyList<int?> Was(Drawing old, IReadOnlyCollection<int> pen)
    {
        var left = Enumerable.Range(0, old.Elements.Count).ToList();
        var found = new int?[Elements.Count];
        // The very same first, and then what has the same names.
        foreach (var same in new Func<Element, Element, bool>[] { (a, b) => a == b, (a, b) => a.Parts.Equals(b.Parts) })
            for (var i = 0; i < found.Length; i++)
            {
                if (found[i] is not null || pen.Contains(i)) continue;
                var at = left.FindIndex(k => same(Elements[i], old.Elements[k]));
                if (at < 0) continue;
                found[i] = left[at];
                left.RemoveAt(at);
            }
        return found;
    }

    public sealed partial record Element
    {
        /// <summary>The room it takes, words by their usual width.</summary>
        internal CGRect Shape()
        {
            if (Words is not { } w) return SVGReader.Bounds(Path);
            var wide = w.Text.CharCount() * w.Size * 0.55;
            var x = w.Anchor switch { WordsAnchor.Start => w.At.X, WordsAnchor.Middle => w.At.X - wide / 2, _ => w.At.X - wide };
            return new(x, w.At.Y - w.Size * 0.8, wide, w.Size);
        }

        internal Element Adjusted(CGAffineTransform t, DrawingChange.Adjustment a)
        {
            // (A shape without a fill stays a line.)
            Paint? Coloured(Paint? p, Ink? ink) => p is null ? null : ink is not null ? new Paint.Ink(ink) : p switch
            {
                Paint.Linear(var s, var from, var to) => new Paint.Linear(s, t.Apply(from), t.Apply(to)),
                Paint.Radial(var s, var c, var r) => new Paint.Radial(s, t.Apply(c), r * a.Scale),
                _ => p,
            };
            // (Words stay level: turned, they only go round with the rest.)
            var mid = Shape().Center;
            var to = t.Apply(mid);
            return this with
            {
                Path = Path.Select(s => SVGReader.Apply(t, s)).ToValueList(),
                Words = Words is { } w ? w with { At = new(to.X + (w.At.X - mid.X) * a.Scale, to.Y + (w.At.Y - mid.Y) * a.Scale), Size = Math.Min(400, Math.Max(1, w.Size * a.Scale)) } : null,
                Width = Width * a.Scale,
                Dash = Dash.Select(d => d * a.Scale).ToValueList(),
                Fill = Coloured(Fill, a.Fill),
                Stroke = Coloured(Stroke, a.Stroke),
            };
        }
    }
}
