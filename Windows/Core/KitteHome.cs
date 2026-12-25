namespace Kitte.Core;

/// <summary>Where Kitte can be seen (docs/PLACEMENT.md). The user chooses it in the first
/// run, and again in Settings. On the Mac the notch is the place.</summary>
public enum KitteHome
{
    /// <summary>In the taskbar, beside the clock.</summary>
    Taskbar,
    /// <summary>Always above the taskbar, or where the user dragged it.</summary>
    Floating,
    /// <summary>A tab at the upper edge of the display.</summary>
    Top,
    /// <summary>Only while something is going on.</summary>
    WhenNeeded,
}

public static class KitteHomes
{
    public static string Title(this KitteHome home) => home switch
    {
        KitteHome.Taskbar => Say("בשורת המשימות", "In the taskbar"),
        KitteHome.Floating => Say("צף על המסך", "Floating"),
        KitteHome.Top => Say("בראש המסך", "At the top"),
        _ => Say("רק כשצריך", "Only when needed"),
    };

    /// <summary>What settings of before there was a choice go on with: whoever took the capsule
    /// to a place of their own keeps it there.</summary>
    public static KitteHome After(CGPoint spot) => spot == Seat.Usual ? KitteHome.Taskbar : KitteHome.Floating;
}

/// <summary>A taskbar at the lower edge of a display, in physical pixels.</summary>
/// <param name="Taken">Everything on it: the buttons, and the clock with the icons beside it.</param>
/// <param name="ClockAtRight">Its clock is at the right end; in a right-to-left Windows it is at the left.</param>
public sealed record TaskbarLayout(CGRect Display, CGRect Bar, double Scale, bool ClockAtRight, ValueList<CGRect> Taken);

/// <summary>Kitte's place in a taskbar.</summary>
/// <param name="Middle">The middle of the resting capsule, in physical pixels.</param>
/// <param name="Height">Of the capsule, in units of 1/96 inch.</param>
/// <param name="Widest">How wide it may grow, in units.</param>
/// <param name="Grows">Away from the clock: -1 to the left, 1 to the right. The other edge stays.</param>
public sealed record TaskbarSlot(CGRect Display, double Scale, CGPoint Middle, double Height, double Widest, int Grows);

/// <summary>Finds the free place in a taskbar that is nearest to its clock. Windows gives
/// programs no place there: Kitte stands over an empty part of it, and never
/// over a button. Where there is no such part it floats above.</summary>
public static class TaskbarSeat
{
    /// <summary>The capsule at rest: the kite and the microphone.</summary>
    public const double Rest = 84;
    /// <summary>To the things beside it.</summary>
    public const double Gap = 8;
    /// <summary>With a word in it. (Longer ones stand above the taskbar.)</summary>
    public const double Widest = 250;
    /// <summary>Less room than this is none: a short word would push it onto a button.</summary>
    public const double Least = 160;
    /// <summary>Above and below it in the taskbar.</summary>
    private const double Edge = 5;

    public static TaskbarSlot? Slot(TaskbarLayout t)
    {
        var height = Math.Min(36, Math.Floor(t.Bar.Height / t.Scale) - 2 * Edge);
        if (height < 28 || t.Bar.Width <= 0) return null;
        // (Something that spans most of it is the bar itself, not a thing on it.)
        var taken = t.Taken.Where(r => r.Width > 0 && r.Width < t.Bar.Width * 0.75 && r.MaxX > t.Bar.MinX && r.MinX < t.Bar.MaxX).ToList();
        double gap = Gap * t.Scale, needed = Least * t.Scale + 2 * gap;
        // From the end of the clock inwards, one thing after another. Nothing before the
        // first of them: that end belongs to the clock.
        double? from = null;
        foreach (var r in t.ClockAtRight ? taken.OrderByDescending(r => r.MaxX) : taken.OrderBy(r => r.MinX))
        {
            var (near, far) = t.ClockAtRight ? (r.MaxX, r.MinX) : (r.MinX, r.MaxX);
            if (from is { } edge && Math.Abs(edge - near) is var room && (t.ClockAtRight ? near < edge : near > edge) && room >= needed) return Made(t, height, edge, room);
            from = from is { } f ? t.ClockAtRight ? Math.Min(f, far) : Math.Max(f, far) : far;
        }
        // After the last one, up to the other end.
        if (from is not { } last) return null;
        var rest = t.ClockAtRight ? last - t.Bar.MinX : t.Bar.MaxX - last;
        return rest >= needed ? Made(t, height, last, rest) : null;
    }

    private static TaskbarSlot Made(TaskbarLayout t, double height, double edge, double room)
    {
        var way = t.ClockAtRight ? -1 : 1;
        return new(t.Display, t.Scale, new(Math.Round(edge + way * (Gap + Rest / 2) * t.Scale), Math.Round(t.Bar.MidY)), height, Math.Min(Widest, Math.Floor(room / t.Scale - 2 * Gap)), way);
    }

    /// <summary>The capsule of this width (in units) there, in physical pixels.</summary>
    public static CGRect Frame(TaskbarSlot s, double width) =>
        new(s.Middle.X + (Slide(s.Grows, width) - width / 2) * s.Scale, s.Middle.Y - s.Height / 2 * s.Scale, width * s.Scale, s.Height * s.Scale);

    /// <summary>How far its middle is from where it is at rest, in units: it grows away from the clock.</summary>
    public static double Slide(int grows, double width) => grows * (width - Rest) / 2;

    /// <summary>The place above it for the line to write in, as a part of the free area (<see cref="Seat"/>).</summary>
    public static CGPoint Above(TaskbarSlot s) => new(Math.Clamp((s.Middle.X - s.Display.MinX) / s.Display.Width, 0, 1), 1);
}
