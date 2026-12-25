namespace Kitte.Core;

/// <summary>A coarse brightness grid of one video frame, for telling where the
/// screen changed between frames.</summary>
public sealed class LumaGrid : IEquatable<LumaGrid>
{
    public int Cols { get; }
    public int Rows { get; }
    public byte[] Values { get; }

    public LumaGrid(int cols, int rows, byte[] values)
    {
        if (values.Length != cols * rows) throw new ArgumentException($"{values.Length} values for {cols}x{rows}", nameof(values));
        Cols = cols;
        Rows = rows;
        Values = values;
    }

    /// <summary>Bounding box (0...1 in both axes, top-left origin) of the cells whose
    /// brightness moved by more than <paramref name="threshold"/>, or null when nothing did.</summary>
    public static CGRect? ChangedRect(LumaGrid a, LumaGrid b, int threshold = 10)
    {
        if (a.Cols != b.Cols || a.Rows != b.Rows) return new CGRect(0, 0, 1, 1);
        int minC = int.MaxValue, minR = int.MaxValue, maxC = -1, maxR = -1;
        for (var r = 0; r < a.Rows; r++)
            for (var c = 0; c < a.Cols; c++)
            {
                var i = r * a.Cols + c;
                if (Math.Abs(a.Values[i] - b.Values[i]) <= threshold) continue;
                minC = Math.Min(minC, c); maxC = Math.Max(maxC, c);
                minR = Math.Min(minR, r); maxR = Math.Max(maxR, r);
            }
        if (maxC < 0) return null;
        double w = a.Cols, h = a.Rows;
        return new CGRect(minC / w, minR / h, (maxC - minC + 1) / w, (maxR - minR + 1) / h);
    }

    public bool Equals(LumaGrid? other) => other is not null && other.Cols == Cols && other.Rows == Rows && other.Values.AsSpan().SequenceEqual(Values);
    public override bool Equals(object? obj) => Equals(obj as LumaGrid);
    public override int GetHashCode()
    {
        var h = new HashCode();
        h.Add(Cols);
        h.Add(Rows);
        h.AddBytes(Values);
        return h.ToHashCode();
    }
}

/// <summary>Recent changes on one display (normalized rects), so "has the screen
/// settled?" can ignore motion elsewhere, such as a video or a game playing
/// in another window. Not safe for several threads: who holds it locks it.</summary>
public sealed class ChangeLog(int capacity = 240)
{
    public sealed record Event(DateTime Time, CGRect Rect);
    private readonly List<Event> events = [];
    public IReadOnlyList<Event> Events => events;

    public void Add(CGRect rect, DateTime at)
    {
        events.Add(new Event(at, rect));
        if (events.Count > capacity) events.RemoveRange(0, events.Count - capacity);
    }

    public void Reset() => events.Clear();

    /// <summary>Time of the latest change that touches <paramref name="region"/> (normalized), or of
    /// any change when it is null. <paramref name="area"/>: smaller ones (a caret, a
    /// spinner) are passed over, as a share of the display.</summary>
    public DateTime LastChange(CGRect? region, double area = 0)
    {
        for (var i = events.Count - 1; i >= 0; i--)
            if ((region is not { } r || events[i].Rect.Intersects(r)) && events[i].Rect.Area >= area) return events[i].Time;
        return DateTime.MinValue;
    }

    /// <summary><paramref name="global"/> (a rect in global points) in the 0...1 space of <paramref name="display"/>.</summary>
    public static CGRect Normalize(CGRect global, CGRect display) => new(
        (global.MinX - display.MinX) / display.Width, (global.MinY - display.MinY) / display.Height,
        global.Width / display.Width, global.Height / display.Height);
}
