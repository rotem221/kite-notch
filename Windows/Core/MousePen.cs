namespace Kitte.Core;

/// <summary>The lines the mouse follows when Kitte draws in the app that is open.</summary>
public static class MousePen
{
    /// <summary>The largest place in <paramref name="room"/> with the proportions of <paramref name="size"/>, in its middle.</summary>
    internal static CGRect Fit(CGSize size, CGRect room)
    {
        var k = Math.Min(room.Width / Math.Max(size.Width, 0.0001), room.Height / Math.Max(size.Height, 0.0001));
        double w = size.Width * k, h = size.Height * k;
        return new(room.MidX - w / 2, room.MidY - h / 2, w, h);
    }

    /// <summary>Reads the lines of an SVG. One written with neither a colour nor a fill
    /// is a line too: here the app's pen gives the colour.</summary>
    internal static Drawing? Read(string svg)
    {
        var open = svg.IndexOf("<svg", StringComparison.Ordinal);
        var end = open < 0 ? -1 : svg.IndexOf('>', open);
        if (end < 0) return null;
        var close = svg.LastIndexOf("</svg>", StringComparison.Ordinal);
        if (close > end) svg = svg.Insert(close, "</g>");
        return Drawing.FromSvg(svg.Insert(end + 1, "<g stroke='#000000'>"));
    }

    /// <summary>Every line of a drawing in its place on the screen. With a brush, what
    /// has a fill is also painted in.</summary>
    internal static List<List<CGPoint>> Lines(Drawing drawing, CGRect room, double? brush = null)
    {
        var box = drawing.Box;
        var place = Fit(new(box.Width, box.Height), room);
        var k = place.Width / Math.Max(box.Width, 0.0001);
        CGPoint At(CGPoint p) => new(place.MinX + (p.X - box.MinX) * k, place.MinY + (p.Y - box.MinY) * k);
        List<List<CGPoint>> all = [];
        foreach (var e in drawing.Elements.Where(e => e.Path.Count > 0))
        {
            var own = Flat(e.Path, At);
            if (brush is { } b && e.Fill is not null) all.AddRange(Painted(own, b, room));
            foreach (var line in own) all.AddRange(Clipped(line, room));
        }
        return all;
    }

    /// <summary>The parts of a line inside its place: as in any SVG, what is outside is not drawn.</summary>
    internal static List<List<CGPoint>> Clipped(IReadOnlyList<CGPoint> line, CGRect room)
    {
        // (A point more is no cut: a curve along the edge stays whole.)
        double left = room.MinX - 1, right = room.MaxX + 1, top = room.MinY - 1, bottom = room.MaxY + 1;
        CGPoint Inside(double x, double y) => new(Math.Min(room.MaxX, Math.Max(room.MinX, x)), Math.Min(room.MaxY, Math.Max(room.MinY, y)));
        List<List<CGPoint>> all = [];
        List<CGPoint> part = [];
        void End()
        {
            if (part.Count > 1) all.Add(part);
            part = [];
        }
        for (var i = 1; i < line.Count; i++)
        {
            CGPoint a = line[i - 1], b = line[i];
            double t0 = 0, t1 = 1, dx = b.X - a.X, dy = b.Y - a.Y;
            foreach (var (d, space) in new[] { (-dx, a.X - left), (dx, right - a.X), (-dy, a.Y - top), (dy, bottom - a.Y) })
            {
                if (d == 0) { if (space < 0) t1 = -1; }
                else if (d < 0) t0 = Math.Max(t0, space / d);
                else t1 = Math.Min(t1, space / d);
            }
            if (t0 >= t1) { End(); continue; }
            if (part.Count == 0) part.Add(Inside(a.X + dx * t0, a.Y + dy * t0));
            part.Add(Inside(a.X + dx * t1, a.Y + dy * t1));
            if (t1 < 1) End();
        }
        End();
        return all;
    }

    /// <summary>Curves as points close enough for a smooth line.</summary>
    internal static List<List<CGPoint>> Flat(IReadOnlyList<Drawing.Step> path, Func<CGPoint, CGPoint> at)
    {
        List<List<CGPoint>> all = [];
        List<CGPoint> line = [];
        // One point is only a place to go on from (after a move or a close): that is no line.
        void End()
        {
            line.RemoveAll(p => !(Math.Abs(p.X) < 1e9 && Math.Abs(p.Y) < 1e9));
            if (line.Count > 1) all.Add(line);
            line = [];
        }
        foreach (var step in path)
            switch (step)
            {
                case Drawing.Step.Move(var p): End(); line = [at(p)]; break;
                case Drawing.Step.Line(var p): line.Add(at(p)); break;
                case Drawing.Step.Curve(var c1, var c2, var p):
                {
                    if (line.Count == 0) { line = [at(p)]; break; }
                    CGPoint a = line[^1], b = at(c1), c = at(c2), d = at(p);
                    var length = a.DistanceTo(b) + b.DistanceTo(c) + c.DistanceTo(d);
                    var n = double.IsFinite(length) ? (int)Math.Clamp(length / 7, 3, 80) : 3;
                    for (var i = 1; i <= n; i++)
                    {
                        double t = (double)i / n, u = 1 - t;
                        double w0 = u * u * u, w1 = 3 * u * u * t, w2 = 3 * u * t * t, w3 = t * t * t;
                        line.Add(new(w0 * a.X + w1 * b.X + w2 * c.X + w3 * d.X, w0 * a.Y + w1 * b.Y + w2 * c.Y + w3 * d.Y));
                    }
                    break;
                }
                case Drawing.Step.Close:
                {
                    if (line.Count == 0) break;
                    var first = line[0];
                    if (line.Count == 1 || line[^1] != first) line.Add(first); // (alone: a dot)
                    End();
                    line = [first];
                    break;
                }
            }
        End();
        return all;
    }

    private sealed record Shade(List<CGPoint> Stroke, double From, double To)
    {
        public bool Over(double from, double to) => Math.Min(To, to) - Math.Max(From, from) > 0;
    }

    /// <summary>Strokes side by side that paint what lies inside closed lines (a line
    /// inside another one is a hole). Unlike a paint bucket nothing leaks.</summary>
    internal static List<List<CGPoint>> Painted(IReadOnlyList<List<CGPoint>> closed, double brush, CGRect room)
    {
        List<List<CGPoint>> done = [];
        var points = closed.SelectMany(l => l).ToList();
        if (brush < 1 || points.Count == 0) return done;
        double top = Math.Max(room.MinY, points.Min(p => p.Y)), bottom = Math.Min(room.MaxY, points.Max(p => p.Y));
        // Row after row in one stroke, as a hand shades, as long as the shape
        // goes on below: far fewer strokes than one for each row.
        List<Shade> open = [];
        for (var y = top + brush / 2; y < bottom; y += brush * 0.7)
        {
            List<double> x = [];
            foreach (var line in closed.Where(l => l.Count > 2))
                for (var i = 0; i < line.Count; i++)
                {
                    CGPoint a = line[i], b = line[(i + 1) % line.Count];
                    if (a.Y <= y != b.Y <= y) x.Add(a.X + (y - a.Y) / (b.Y - a.Y) * (b.X - a.X));
                }
            x.Sort();
            List<(double From, double To)> rows = [];
            for (var i = 0; i + 1 < x.Count; i += 2)
            {
                double from = Math.Max(room.MinX, x[i]), to = Math.Min(room.MaxX, x[i + 1]);
                if (to - from > brush * 0.6) rows.Add((from, to));
            }
            List<Shade> next = [];
            foreach (var r in rows)
            {
                var trim = Math.Min(brush / 2, (r.To - r.From) / 2);
                CGPoint a = new(r.From + trim, y), b = new(r.To - trim, y);
                // Only where one part goes on as one part, and the way down stays in the shape.
                var over = open.Where(o => o.Over(r.From, r.To)).ToList();
                if (over.Count == 1 && rows.Count(q => over[0].Over(q.From, q.To)) == 1)
                {
                    var last = over[0].Stroke[^1];
                    var left = Math.Abs(last.X - a.X) < Math.Abs(last.X - b.X);
                    if (Math.Abs(last.X - (left ? a : b).X) < brush * 2)
                    {
                        over[0].Stroke.AddRange(left ? [a, b] : [b, a]);
                        next.Add(new(over[0].Stroke, r.From, r.To));
                        open.Remove(over[0]);
                        continue;
                    }
                }
                next.Add(new([a, b], r.From, r.To));
            }
            done.AddRange(open.Select(o => o.Stroke));
            open = next;
        }
        done.AddRange(open.Select(o => o.Stroke));
        return done;
    }

    internal static double Length(IReadOnlyList<CGPoint> line)
    {
        var total = 0.0;
        for (var i = 1; i < line.Count; i++) total += line[i - 1].DistanceTo(line[i]);
        return total;
    }
}

/// <summary>A picture's dots: red, green, blue, row after row from the top.</summary>
public sealed record PictureDots(int Width, int Height, byte[] Rgb);

/// <summary>The outlines of a shape in a picture (a logo, a sign, a figure), taken from
/// the picture itself and not from an estimate by eye.</summary>
public sealed class ShapeCopy
{
    /// <summary>Closed lines, y downwards; the picture is 1 wide.</summary>
    public IReadOnlyList<List<CGPoint>> Outlines { get; }
    public CGSize Size { get; }

    private ShapeCopy(IReadOnlyList<List<CGPoint>> outlines, CGSize size) => (Outlines, Size) = (outlines, size);

    /// <param name="picture">Its dots.</param>
    /// <param name="detail">1 the main lines, 2 as usual, 3 also the small ones.</param>
    public static ShapeCopy? From(PictureDots picture, int detail = 2)
    {
        int w = picture.Width, h = picture.Height;
        if (w < 8 || h < 8 || picture.Rgb.Length < w * h * 3) return null;
        var far = FromGround(picture);
        if (Threshold(far) is not { } level) return null;
        double[] small = [0.05, 0.015, 0.006];
        var least = small[Math.Clamp(detail, 1, 3) - 1] * Math.Max(w, h);
        var near = Math.Max(0.4, 0.0011 * Math.Max(w, h));
        List<List<CGPoint>> all = [];
        foreach (var ring in Rings(far, w, h, level))
        {
            double x0 = ring.Min(p => p.X), x1 = ring.Max(p => p.X), y0 = ring.Min(p => p.Y), y1 = ring.Max(p => p.Y);
            if (Math.Max(x1 - x0, y1 - y0) <= least) continue;
            // The edge of the picture itself is no line of it.
            if (x1 - x0 > 0.985 * w && y1 - y0 > 0.985 * h) continue;
            var line = Simple(ring, near);
            if (line.Count > 3) all.Add(line);
        }
        if (all.Count == 0) return null;
        // The box is that of the shape, not of the margin around it.
        var points = all.SelectMany(l => l).ToList();
        double left = points.Min(p => p.X), top = points.Min(p => p.Y);
        var size = new CGSize((points.Max(p => p.X) - left) / w, (points.Max(p => p.Y) - top) / w);
        return new([.. all.OrderByDescending(MousePen.Length).Take(300).Select(l => l.Select(p => new CGPoint((p.X - left) / w, (p.Y - top) / w)).ToList())], size);
    }

    internal List<List<CGPoint>> Lines(CGRect room, double? brush = null)
    {
        var place = MousePen.Fit(Size, room);
        var k = place.Width / Math.Max(Size.Width, 0.0001);
        List<List<CGPoint>> own = [.. Outlines.Select(l => l.Select(p => new CGPoint(place.MinX + p.X * k, place.MinY + p.Y * k)).ToList())];
        return brush is { } b ? [.. MousePen.Painted(own, b, room), .. own] : own;
    }

    /// <summary>As a drawing, for the brain to compare with the picture.</summary>
    internal ScreenCard Shown()
    {
        var k = 400 / Math.Max(Size.Width, Size.Height);
        var elements = Outlines.Select(l => new Drawing.Element
        {
            Path = l.Select((p, i) => i == 0 ? (Drawing.Step)new Drawing.Step.Move(new(p.X * k, p.Y * k)) : new Drawing.Step.Line(new(p.X * k, p.Y * k))).ToValueList(),
            Stroke = new Drawing.Paint.Ink(new Drawing.Ink("#000000", 1)),
            Width = 1.5,
        }).ToValueList();
        CGSize size = new(Size.Width * k, Size.Height * k);
        return new ScreenCard("copied", "", new CardPlacement.Place(ScreenCard.Place.Center), CGRect.Zero, backgroundHex: "#FFFFFF") { Picture = new Drawing(new CGRect(0, 0, size.Width, size.Height), elements), PictureSize = size };
    }

    /// <summary>How far each dot's colour is from the ground around the shape, slightly smoothed.</summary>
    private static float[] FromGround(PictureDots p)
    {
        int w = p.Width, h = p.Height;
        var ground = new int[3];
        for (var c = 0; c < 3; c++)
        {
            List<byte> edge = [];
            for (var x = 0; x < w; x++) { edge.Add(p.Rgb[x * 3 + c]); edge.Add(p.Rgb[((h - 1) * w + x) * 3 + c]); }
            for (var y = 0; y < h; y++) { edge.Add(p.Rgb[y * w * 3 + c]); edge.Add(p.Rgb[(y * w + w - 1) * 3 + c]); }
            edge.Sort();
            ground[c] = edge[edge.Count / 2];
        }
        var raw = new float[w * h];
        for (var i = 0; i < raw.Length; i++)
        {
            double r = p.Rgb[i * 3] - ground[0], g = p.Rgb[i * 3 + 1] - ground[1], b = p.Rgb[i * 3 + 2] - ground[2];
            raw[i] = (float)Math.Sqrt((r * r + g * g + b * b) / 3);
        }
        var smooth = new float[raw.Length];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                float At(int dx, int dy) => raw[Math.Clamp(y + dy, 0, h - 1) * w + Math.Clamp(x + dx, 0, w - 1)];
                smooth[y * w + x] = (4 * At(0, 0) + 2 * (At(1, 0) + At(-1, 0) + At(0, 1) + At(0, -1)) + At(1, 1) + At(1, -1) + At(-1, 1) + At(-1, -1)) / 16;
            }
        return smooth;
    }

    /// <summary>What parts shape and ground best (Otsu); null when nothing stands out.</summary>
    private static double? Threshold(float[] far)
    {
        var count = new long[256];
        foreach (var v in far) count[Math.Clamp((int)v, 0, 255)]++;
        double all = far.Length, sum = 0;
        for (var i = 0; i < 256; i++) sum += i * (double)count[i];
        double below = 0, belowSum = 0, best = 0, low = 0, high = 0;
        for (var i = 0; i < 255; i++)
        {
            below += count[i];
            belowSum += i * (double)count[i];
            if (below == 0 || below == all) continue;
            double a = belowSum / below, b = (sum - belowSum) / (all - below), apart = below * (all - below) * (a - b) * (a - b);
            if (apart <= best) continue;
            (best, low, high) = (apart, a, b);
        }
        // Half way between the two: there the smoothed edge is where the real one is.
        return high - low < 18 ? null : (low + high) / 2;
    }

    /// <summary>The closed lines around what is above the level (marching squares), between the dots where the edge really is.</summary>
    private static List<List<CGPoint>> Rings(float[] far, int w, int h, double level)
    {
        // (One empty row around it, so that every line closes.)
        int across = w + 2, down = h + 2;
        double V(int x, int y) => x < 1 || y < 1 || x > w || y > h ? 0 : far[(y - 1) * w + x - 1];
        // An edge between two dots: its number, and where the line crosses it.
        int Flat(int x, int y) => 2 * (y * across + x);
        int Upright(int x, int y) => 2 * (y * across + x) + 1;
        CGPoint Crossing(int edge)
        {
            int x = edge / 2 % across, y = edge / 2 / across;
            var upright = edge % 2 == 1;
            double a = V(x, y), b = upright ? V(x, y + 1) : V(x + 1, y), t = Math.Clamp((level - a) / (b - a), 0, 1);
            return upright ? new(x - 0.5, y - 0.5 + t) : new(x - 0.5 + t, y - 0.5);
        }
        var next = new Dictionary<int, int>();
        for (var y = 0; y < down - 1; y++)
            for (var x = 0; x < across - 1; x++)
            {
                bool a = V(x, y) > level, b = V(x + 1, y) > level, c = V(x + 1, y + 1) > level, d = V(x, y + 1) > level;
                var kind = (a ? 8 : 0) | (b ? 4 : 0) | (c ? 2 : 0) | (d ? 1 : 0);
                if (kind is 0 or 15) continue;
                int top = Flat(x, y), bottom = Flat(x, y + 1), left = Upright(x, y), right = Upright(x + 1, y);
                // Always with the shape on the same side, so that each line has one way on.
                switch (kind)
                {
                    case 8: next[left] = top; break;
                    case 4: next[top] = right; break;
                    case 2: next[right] = bottom; break;
                    case 1: next[bottom] = left; break;
                    case 12: next[left] = right; break;
                    case 6: next[top] = bottom; break;
                    case 3: next[right] = left; break;
                    case 9: next[bottom] = top; break;
                    case 7: next[top] = left; break;
                    case 11: next[right] = top; break;
                    case 13: next[bottom] = right; break;
                    case 14: next[left] = bottom; break;
                    default:
                        var joined = (V(x, y) + V(x + 1, y) + V(x + 1, y + 1) + V(x, y + 1)) / 4 > level;
                        if (kind == 10) (next[left], next[right]) = joined ? (bottom, top) : (top, bottom);
                        else (next[top], next[bottom]) = joined ? (left, right) : (right, left);
                        break;
                }
            }
        List<List<CGPoint>> rings = [];
        foreach (var start in next.Keys.ToArray())
        {
            if (!next.ContainsKey(start)) continue;
            List<CGPoint> ring = [];
            for (var at = start; next.Remove(at, out var on); at = on) ring.Add(Crossing(at));
            if (ring.Count > 5) rings.Add(ring);
        }
        return rings;
    }

    /// <summary>The same closed line with only the points that matter (Douglas-Peucker); its first point is also its last.</summary>
    private static List<CGPoint> Simple(List<CGPoint> ring, double near)
    {
        var n = ring.Count;
        // From one far end to the other, so that both stay.
        var a = Enumerable.Range(0, n).MaxBy(i => ring[i].DistanceTo(ring[0]));
        List<CGPoint> line = [.. ring.Skip(a), .. ring.Take(a), ring[a]];
        var b = Enumerable.Range(0, n).MaxBy(i => line[i].DistanceTo(line[0]));
        var keep = new bool[line.Count];
        keep[0] = keep[b] = keep[^1] = true;
        var parts = new Stack<(int, int)>([(0, b), (b, line.Count - 1)]);
        while (parts.TryPop(out var part))
        {
            var (i, j) = part;
            double most = near, dx = line[j].X - line[i].X, dy = line[j].Y - line[i].Y, long2 = dx * dx + dy * dy;
            var at = -1;
            for (var k = i + 1; k < j; k++)
            {
                double px = line[k].X - line[i].X, py = line[k].Y - line[i].Y, t = long2 == 0 ? 0 : Math.Clamp((px * dx + py * dy) / long2, 0, 1);
                var off = double.Hypot(px - t * dx, py - t * dy);
                if (off > most) (most, at) = (off, k);
            }
            if (at < 0) continue;
            keep[at] = true;
            parts.Push((i, at));
            parts.Push((at, j));
        }
        return [.. line.Where((_, i) => keep[i])];
    }
}
