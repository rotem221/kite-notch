namespace Kitte.Core;

/// <summary>What is around the capsule, in physical pixels (y grows downwards).</summary>
/// <param name="Display">The whole display.</param>
/// <param name="Free">The display without the taskbar and other docked bars.</param>
/// <param name="Scale">Pixels in one unit of 1/96 inch.</param>
/// <param name="HiddenTaskbar">Height of a taskbar at the bottom that hides itself; 0 when there is none.</param>
/// <param name="InTheWay">What must not be covered: the field the user writes in, the place Kitte is about to click, small windows that are always on top.</param>
public sealed record SeatSurroundings(CGRect Display, CGRect Free, double Scale, double HiddenTaskbar, ValueList<CGRect> InTheWay)
{
    /// <summary>The place the user chose for the capsule (<see cref="Seat.Usual"/> until then).</summary>
    public CGPoint Spot { get; init; } = Seat.Usual;
    /// <summary>It is the tab at the upper edge of the display, and stays there.</summary>
    public bool IsTab { get; init; }
}

/// <summary>
/// Where the capsule sits: at the bottom of the display, in the middle, just
/// above the taskbar, and a little aside when that would cover something
/// (docs/PLACEMENT.md says why). The user may choose another place: from the
/// list in Settings, or by dragging the capsule there.
/// </summary>
public static class Seat
{
    /// <summary>Between the capsule and the taskbar, and between it and what it moved aside for.</summary>
    public const double Gap = 12;
    /// <summary>The way must be clear this long before it goes back, so that it does not dance.</summary>
    public const double Settle = 1.5;
    /// <summary>The highest it goes: this much of the display, from the bottom.</summary>
    public const double Highest = 0.4;

    /// <summary>A chosen place, as a part of the free area: 0 is its left (or upper) edge and 1
    /// its right (or lower) one, so that it fits every display.</summary>
    public static readonly CGPoint Usual = new(0.5, 1);

    /// <summary>The places that have a name. (Any other one is where the user dragged it.)</summary>
    public static IReadOnlyList<(CGPoint Spot, string Title)> Named =>
    [
        (Usual, Say("למטה באמצע", "Bottom")), (new(1, 1), Say("למטה מימין", "Bottom right")), (new(0, 1), Say("למטה משמאל", "Bottom left")),
        (new(0.5, 0), Say("למעלה באמצע", "Top")), (new(1, 0), Say("למעלה מימין", "Top right")), (new(0, 0), Say("למעלה משמאל", "Top left")),
    ];

    /// <summary>In the upper half its message hangs under it, and it moves aside downwards.</summary>
    public static bool HangsDown(CGPoint spot) => spot.Y < 0.5;

    public static bool IsSpot(CGPoint p) => p.X is >= 0 and <= 1 && p.Y is >= 0 and <= 1;

    /// <summary>The place the capsule was dropped at. Near an edge, or near the middle, it is
    /// exactly there.</summary>
    public static CGPoint Dropped(CGRect capsule, SeatSurroundings s)
    {
        double gap = Gap * s.Scale, near = 20 * s.Scale, floor = Floor(s);
        var x = capsule.MinX - s.Free.MinX - gap < near ? 0 : s.Free.MaxX - gap - capsule.MaxX < near ? 1
            : Math.Abs(capsule.MidX - s.Free.MidX) < near ? 0.5 : (capsule.MidX - s.Free.MinX) / s.Free.Width;
        var y = capsule.MidY < s.Free.MidY
            ? capsule.MinY - s.Free.MinY - gap < near ? 0 : Math.Min(0.499, (capsule.MinY - s.Free.MinY) / s.Free.Height)
            : floor - gap - capsule.MaxY < near ? 1 : Math.Max(0.5, (capsule.MaxY - s.Free.MinY) / s.Free.Height);
        return new(Math.Clamp(x, 0, 1), Math.Clamp(y, 0, 1));
    }

    /// <summary>While it is dragged: never out of the free area.</summary>
    public static CGRect Held(CGRect capsule, SeatSurroundings s) => Inside(capsule, s);

    private static double Floor(SeatSurroundings s) => Math.Min(s.Free.MaxY, s.Display.MaxY - s.HiddenTaskbar);

    /// <summary>Its place when nothing is in the way.</summary>
    public static CGRect Home(CGSize size, SeatSurroundings s)
    {
        if (s.IsTab) return new(Math.Round(s.Free.MidX - size.Width / 2), Math.Round(s.Free.MinY), size.Width, size.Height);
        // (Around the same middle, and from the same edge, however large it is.)
        var x = s.Free.MinX + s.Spot.X * s.Free.Width - size.Width / 2;
        var y = s.Free.MinY + s.Spot.Y * s.Free.Height - (HangsDown(s.Spot) ? 0 : size.Height);
        var home = Inside(new CGRect(x, y, size.Width, size.Height), s);
        return new(Math.Round(home.MinX), Math.Round(home.MinY), size.Width, size.Height);
    }

    /// <summary>The nearest free place: home, else straight up (down, from the upper half), else beside.</summary>
    public static CGRect Place(CGSize size, SeatSurroundings s)
    {
        var home = Home(size, s);
        if (s.IsTab || Free(home, s)) return home;
        var gap = Gap * s.Scale;
        var down = HangsDown(s.Spot);
        // As far as this, and from a chosen place in the middle of the display a quarter of it.
        var far = down ? Math.Max(s.Display.MinY + s.Display.Height * Highest, home.MaxY + s.Display.Height / 4)
            : Math.Min(s.Display.MaxY - s.Display.Height * Highest, home.MinY - s.Display.Height / 4);

        // Past one thing after another.
        var seat = home;
        for (var i = 0; i <= s.InTheWay.Count && !Free(seat, s); i++)
        {
            var over = s.InTheWay.Where(r => Touches(seat, r, s)).ToList();
            var y = down ? over.Max(r => r.MaxY) + gap : over.Min(r => r.MinY) - gap - size.Height;
            seat = new CGRect(seat.MinX, Math.Round(y), size.Width, size.Height);
        }
        if ((down ? seat.MaxY <= far && seat.MaxY <= s.Free.MaxY : seat.MinY >= far && seat.MinY >= s.Free.MinY) && Free(seat, s)) return seat;

        // Beside, on the side with the shorter way.
        var sides = new List<CGRect>();
        foreach (var r in s.InTheWay)
        {
            sides.Add(new CGRect(Math.Round(r.MinX - gap - size.Width), home.MinY, size.Width, size.Height));
            sides.Add(new CGRect(Math.Round(r.MaxX + gap), home.MinY, size.Width, size.Height));
        }
        var beside = sides.Where(r => r.MinX >= s.Free.MinX && r.MaxX <= s.Free.MaxX && Free(r, s))
            .OrderBy(r => Math.Abs(r.MidX - home.MidX)).ToList();
        // Nowhere: home. Kitte's own clicks go through the capsule anyway.
        return beside.Count > 0 ? beside[0] : home;
    }

    /// <summary>Does it cover something it must not?</summary>
    public static bool Free(CGRect seat, SeatSurroundings s) => !s.InTheWay.Any(r => Touches(seat, r, s));

    /// <summary>
    /// A window of another program that is always on top counts only when it is
    /// small: some programs keep a see-through one over the whole display.
    /// </summary>
    public static bool Counts(CGRect window, CGRect display) =>
        window.Width > 1 && window.Height > 1 && window.Width * window.Height <= display.Width * display.Height / 4;

    private static bool Touches(CGRect seat, CGRect r, SeatSurroundings s)
    {
        // (Half the gap, so that rounding cannot move it once more.)
        var near = Gap * s.Scale / 2;
        return seat.MinX < r.MaxX + near && r.MinX - near < seat.MaxX && seat.MinY < r.MaxY + near && r.MinY - near < seat.MaxY;
    }

    private static CGRect Inside(CGRect r, SeatSurroundings s)
    {
        var gap = Gap * s.Scale;
        return new(Math.Max(s.Free.MinX + gap, Math.Min(r.MinX, s.Free.MaxX - gap - r.Width)), Math.Max(s.Free.MinY + gap, Math.Min(r.MinY, Floor(s) - gap - r.Height)), r.Width, r.Height);
    }
}

/// <summary>Moves aside at once, goes back only when the way has been clear for a while.</summary>
public sealed class SeatKeeper
{
    private double? clearSince;
    public CGRect? Current { get; private set; }

    /// <summary>The capsule is not shown any more: next time it starts at home.</summary>
    public void Forget() { Current = null; clearSince = null; }

    /// <param name="now">Seconds, from any clock that only goes forward.</param>
    public CGRect Next(CGSize size, SeatSurroundings s, double now)
    {
        var wanted = Seat.Place(size, s);
        if (s.IsTab || Current is not { } seat) { clearSince = null; Current = wanted; return wanted; }
        // It grew or shrank at home: still at home. (At a side its middle moves.)
        if (seat == Seat.Home(seat.Size, s) && wanted == Seat.Home(size, s)) { clearSince = null; Current = wanted; return wanted; }
        // Elsewhere: around the same middle and from the same edge.
        seat = new CGRect(Math.Round(seat.MidX - size.Width / 2), Seat.HangsDown(s.Spot) ? seat.MinY : seat.MaxY - size.Height, size.Width, size.Height);
        var stays = Seat.Free(seat, s) && seat.MinX >= s.Free.MinX && seat.MaxX <= s.Free.MaxX && seat.MinY >= s.Free.MinY && seat.MaxY <= s.Free.MaxY;
        if (!stays || wanted == seat) { clearSince = null; Current = wanted; return wanted; }
        clearSince ??= now;
        if (now - clearSince >= Seat.Settle) { clearSince = null; seat = wanted; }
        Current = seat;
        return seat;
    }
}
