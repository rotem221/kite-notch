namespace Kitte.Core.Support;

// Points, sizes and rectangles with the names and the exact behaviour they
// have in the Mac code. On Windows a "global point" is a physical pixel of the
// virtual desktop: origin at the main display's top-left, y grows downward.

public readonly record struct CGPoint(double X, double Y)
{
    public static readonly CGPoint Zero = new(0, 0);
    public double DistanceTo(CGPoint o) => Math.Sqrt((X - o.X) * (X - o.X) + (Y - o.Y) * (Y - o.Y));
}

public readonly record struct CGSize(double Width, double Height)
{
    public static readonly CGSize Zero = new(0, 0);
}

public readonly record struct CGRect(double X, double Y, double Width, double Height)
{
    public static readonly CGRect Zero = new(0, 0, 0, 0);
    /// <summary>No rectangle at all: what an empty intersection gives.</summary>
    public static readonly CGRect Null = new(double.PositiveInfinity, double.PositiveInfinity, 0, 0);

    public CGRect(CGPoint origin, CGSize size) : this(origin.X, origin.Y, size.Width, size.Height) { }

    public CGPoint Origin => new(X, Y);
    public CGSize Size => new(Width, Height);
    public double MinX => X;
    public double MinY => Y;
    public double MaxX => X + Width;
    public double MaxY => Y + Height;
    public double MidX => X + Width / 2;
    public double MidY => Y + Height / 2;
    public CGPoint Center => new(MidX, MidY);
    public double Area => Width * Height;
    public bool IsNull => double.IsPositiveInfinity(X) || double.IsPositiveInfinity(Y);
    public bool IsEmpty => IsNull || Width == 0 || Height == 0;

    /// <summary>The left and top edges are inside, the right and bottom are not.</summary>
    public bool Contains(CGPoint p) => !IsEmpty && p.X >= MinX && p.X < MaxX && p.Y >= MinY && p.Y < MaxY;
    public bool Contains(CGRect r) => Union(r) == this;
    public bool Intersects(CGRect r) => !Intersection(r).IsNull && !Intersection(r).IsEmpty;

    public CGRect Intersection(CGRect r)
    {
        if (IsNull || r.IsNull) return Null;
        double x0 = Math.Max(MinX, r.MinX), y0 = Math.Max(MinY, r.MinY), x1 = Math.Min(MaxX, r.MaxX), y1 = Math.Min(MaxY, r.MaxY);
        return x1 < x0 || y1 < y0 ? Null : new(x0, y0, x1 - x0, y1 - y0);
    }

    public CGRect Union(CGRect r)
    {
        if (IsNull) return r;
        if (r.IsNull) return this;
        double x0 = Math.Min(MinX, r.MinX), y0 = Math.Min(MinY, r.MinY), x1 = Math.Max(MaxX, r.MaxX), y1 = Math.Max(MaxY, r.MaxY);
        return new(x0, y0, x1 - x0, y1 - y0);
    }

    /// <summary>Smaller by dx on the left and on the right (larger when negative).</summary>
    public CGRect InsetBy(double dx, double dy) =>
        IsNull || Width - 2 * dx < 0 || Height - 2 * dy < 0 ? Null : new(X + dx, Y + dy, Width - 2 * dx, Height - 2 * dy);
    public CGRect OffsetBy(double dx, double dy) => IsNull ? this : this with { X = X + dx, Y = Y + dy };
    /// <summary>By hand: the text that C# makes for a record tells every property, and
    /// <see cref="Integral"/> is a rectangle too. Its text told its own, and so on without end,
    /// until the stack was full and Windows closed Kitte (December 25, 2026).
    /// RecordTextTests looks for another such type.</summary>
    public override string ToString() => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"({X}, {Y}, {Width}, {Height})");

    /// <summary>The smallest whole-number rectangle around it.</summary>
    public CGRect Integral
    {
        get
        {
            if (IsNull) return this;
            double x0 = Math.Floor(MinX), y0 = Math.Floor(MinY);
            return new(x0, y0, Math.Ceiling(MaxX) - x0, Math.Ceiling(MaxY) - y0);
        }
    }
}

/// <summary>x' = a·x + c·y + tx, y' = b·x + d·y + ty.</summary>
public readonly record struct CGAffineTransform(double A, double B, double C, double D, double Tx, double Ty)
{
    public static readonly CGAffineTransform Identity = new(1, 0, 0, 1, 0, 0);
    public static CGAffineTransform Translation(double x, double y) => new(1, 0, 0, 1, x, y);
    public static CGAffineTransform Scale(double x, double y) => new(x, 0, 0, y, 0, 0);
    public static CGAffineTransform Rotation(double radians) => new(Math.Cos(radians), Math.Sin(radians), -Math.Sin(radians), Math.Cos(radians), 0, 0);

    /// <summary>This one first, then <paramref name="t"/>.</summary>
    public CGAffineTransform Concatenating(CGAffineTransform t) => new(
        A * t.A + B * t.C, A * t.B + B * t.D,
        C * t.A + D * t.C, C * t.B + D * t.D,
        Tx * t.A + Ty * t.C + t.Tx, Tx * t.B + Ty * t.D + t.Ty);
    // As on the Mac, these happen before what is already there.
    public CGAffineTransform TranslatedBy(double x, double y) => Translation(x, y).Concatenating(this);
    public CGAffineTransform ScaledBy(double x, double y) => Scale(x, y).Concatenating(this);
    public CGAffineTransform RotatedBy(double radians) => Rotation(radians).Concatenating(this);

    public CGPoint Apply(CGPoint p) => new(A * p.X + C * p.Y + Tx, B * p.X + D * p.Y + Ty);
}
