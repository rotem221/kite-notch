namespace Kitte.Core;

/// <summary>Where a bubble goes so it does not cover the window the user is working
/// in: beside it, above or below it, or in a free corner. All rects are
/// global, top-left origin.</summary>
public static class FreeSpot
{
    /// <summary><paramref name="scale"/>: the display's <c>UiScale</c>. A global point is a pixel
    /// here, so the distances to the edges grow with it.</summary>
    public static CGPoint Origin(CGSize size, CGRect display, IReadOnlyList<CGRect> avoid, CGPoint preferred, double margin = 12, double scale = 1)
    {
        var d = display;
        margin *= scale;
        double near = 8 * scale, top = 30 * scale, side = 16 * scale, below = 50 * scale, above = 100 * scale;
        CGPoint Clamp(CGPoint p) => new(
            Math.Min(Math.Max(p.X, d.MinX + near), d.MaxX - size.Width - near),
            Math.Min(Math.Max(p.Y, d.MinY + top), d.MaxY - size.Height - near));
        var spots = new List<CGPoint> { preferred };
        foreach (var a in avoid)
        {
            var y = Math.Min(Math.Max(preferred.Y, a.MinY), a.MaxY - size.Height);
            var x = Math.Min(Math.Max(preferred.X, a.MinX), a.MaxX - size.Width);
            spots.AddRange([
                new(a.MaxX + margin, y), new(a.MinX - margin - size.Width, y),
                new(x, a.MinY - margin - size.Height), new(x, a.MaxY + margin),
            ]);
        }
        spots.AddRange([
            new(d.MidX - size.Width / 2, d.MinY + below),
            new(d.MinX + side, d.MinY + below), new(d.MaxX - size.Width - side, d.MinY + below),
            new(d.MinX + side, d.MaxY - size.Height - above), new(d.MaxX - size.Width - side, d.MaxY - size.Height - above),
            new(d.MidX - size.Width / 2, d.MaxY - size.Height - above),
        ]);
        double Cost(CGPoint p)
        {
            var r = new CGRect(p, size);
            var covered = avoid.Sum(a => Shared(r, a));
            return covered * 10 + p.DistanceTo(preferred);
        }
        return spots.Select(Clamp).MinBy(Cost);
    }

    private static double Shared(CGRect a, CGRect b) => a.Intersection(b) is { IsNull: false } i ? i.Area : 0;

    /// <summary>How much of <paramref name="card"/> the rect covers, 0...1.</summary>
    public static double Coverage(CGRect card, CGRect by)
    {
        if (card.Intersection(by).IsNull || !(card.Width > 0 && card.Height > 0)) return 0;
        return Shared(card, by) / card.Area;
    }

    /// <summary>Snaps a mark to the control under it: the smallest element that holds
    /// the mark's centre and is about the mark's size. Models estimate
    /// positions from a scaled image; the element frame is exact.</summary>
    public static CGRect Snap(CGRect region, IReadOnlyList<CGRect> to, double pad = 6)
    {
        var c = region.Center;
        var area = Math.Max(1, region.Area);
        var fits = to.Where(e =>
        {
            var shared = Shared(e, region);
            return e.InsetBy(-4, -4).Contains(c) && e.Area > area * 0.2 && e.Area < area * 5 && shared / (e.Area + area - shared) > 0.3;
        }).ToList();
        return fits.Count == 0 ? region : fits.MinBy(e => e.Area).InsetBy(-pad, -pad);
    }
}
