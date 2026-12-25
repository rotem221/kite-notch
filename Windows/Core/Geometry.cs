namespace Kitte.Core;

/// <summary>One physical display, in global points: physical pixels of the virtual
/// desktop, origin at the top-left of the main display, y grows downward (what
/// <c>GetMonitorInfo</c> returns and what <c>SendInput</c> positions are worked
/// out from).</summary>
public sealed record DisplayInfo
{
    public DisplayInfo(uint id, string name, CGRect frame, double scaleFactor = 1, bool isMain = false, double uiScale = 1)
    {
        Id = id;
        Name = name;
        Frame = frame;
        ScaleFactor = scaleFactor;
        IsMain = isMain;
        UiScale = uiScale;
    }

    public uint Id { get; init; }
    public string Name { get; init; }
    public CGRect Frame { get; init; }
    /// <summary>Pixels per global point. On Windows a global point is a pixel, so 1.</summary>
    public double ScaleFactor { get; init; }
    public bool IsMain { get; init; }
    /// <summary>How large the user has this display draw things (1.25, 1.5, 2…):
    /// the ratio between a pixel and WPF's own unit.</summary>
    public double UiScale { get; init; }

    public int PixelWidth => (int)Math.Round(Frame.Width * ScaleFactor, MidpointRounding.AwayFromZero);
    public int PixelHeight => (int)Math.Round(Frame.Height * ScaleFactor, MidpointRounding.AwayFromZero);
}

/// <summary>Image limits for screenshots sent to the model.</summary>
public sealed record ImageLimits
{
    public ImageLimits(int maxLongEdge = 1920, int maxVisualTokens = 4784, int patchSize = 28)
    {
        MaxLongEdge = maxLongEdge;
        MaxVisualTokens = maxVisualTokens;
        PatchSize = patchSize;
    }

    /// <summary>Longest edge in pixels. 1920 keeps requests with more than 20 images
    /// under the stricter per-image limit.</summary>
    public int MaxLongEdge { get; init; }
    /// <summary>Visual-token budget: ceil(w/28) * ceil(h/28). 4784 is the limit for
    /// models that accept high-resolution images.</summary>
    public int MaxVisualTokens { get; init; }
    public int PatchSize { get; init; }

    public static readonly ImageLimits Standard = new();

    public int VisualTokens(int width, int height)
    {
        double p = PatchSize;
        return (int)(Math.Ceiling(width / p) * Math.Ceiling(height / p));
    }
}

public static class ScreenshotSizing
{
    /// <summary>The largest size with the source's aspect ratio that fits
    /// <paramref name="limits"/>, never upscaling past the source.</summary>
    public static (int Width, int Height) Fit(int width, int height, ImageLimits limits)
    {
        if (width <= 0 || height <= 0) return (1, 1);
        double longest = Math.Max(width, height);
        var scale = Math.Min(1.0, limits.MaxLongEdge / longest);
        // Analytic first guess for the token budget, then step down.
        var area = (double)width * height * scale * scale;
        var budgetArea = (double)limits.MaxVisualTokens * (limits.PatchSize * limits.PatchSize);
        if (area > budgetArea) scale *= Math.Sqrt(budgetArea / area);
        int Scaled(int side) => Math.Max(1, (int)Math.Floor(side * scale));
        int w = Scaled(width), h = Scaled(height);
        while (limits.VisualTokens(w, h) > limits.MaxVisualTokens && w > 1 && h > 1)
        {
            scale *= 0.99;
            w = Scaled(width);
            h = Scaled(height);
        }
        return (w, h);
    }
}

/// <summary>Maps between a screenshot's pixel space (what the model sees and answers in)
/// and global screen points (where input events go).</summary>
public sealed record ScreenshotGeometry
{
    public ScreenshotGeometry(DisplayInfo display, int imageWidth, int imageHeight)
    {
        Display = display;
        ImageWidth = imageWidth;
        ImageHeight = imageHeight;
    }

    public DisplayInfo Display { get; init; }
    public int ImageWidth { get; init; }
    public int ImageHeight { get; init; }

    public double PointsPerPixelX => Display.Frame.Width / ImageWidth;
    public double PointsPerPixelY => Display.Frame.Height / ImageHeight;

    public bool Contains(CGPoint screenshotPoint) =>
        screenshotPoint.X >= 0 && screenshotPoint.Y >= 0 && screenshotPoint.X <= ImageWidth && screenshotPoint.Y <= ImageHeight;

    /// <summary>Where a click or a move lands: the picture's far edge is still on this
    /// display, not the first point of the one beside it.</summary>
    public CGPoint Landing(CGPoint p) => ToGlobal(new CGPoint(Math.Min(p.X, ImageWidth - 0.5), Math.Min(p.Y, ImageHeight - 0.5)));

    /// <summary>Screenshot pixel -> global point.</summary>
    public CGPoint ToGlobal(CGPoint p) => new(Display.Frame.MinX + p.X * PointsPerPixelX, Display.Frame.MinY + p.Y * PointsPerPixelY);

    /// <summary>Global point -> screenshot pixel.</summary>
    public CGPoint ToScreenshot(CGPoint g) => new((g.X - Display.Frame.MinX) / PointsPerPixelX, (g.Y - Display.Frame.MinY) / PointsPerPixelY);

    /// <summary>A <c>[x0, y0, x1, y1]</c> region in screenshot pixels -> global rect, clipped
    /// to the display. Corners may come in any order.</summary>
    public CGRect GlobalRect(CGRect fromScreenshotRegion)
    {
        var a = ToGlobal(new CGPoint(fromScreenshotRegion.MinX, fromScreenshotRegion.MinY));
        var b = ToGlobal(new CGPoint(fromScreenshotRegion.MaxX, fromScreenshotRegion.MaxY));
        return new CGRect(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y)).Intersection(Display.Frame);
    }
}

/// <summary>Where to put the floating panel so it does not cover what the agent is
/// about to touch. Works in any single coordinate system.</summary>
public static class PanelPlacement
{
    /// <summary>Returns a new origin for <paramref name="panel"/> inside <paramref name="screen"/>
    /// that keeps it clear of <paramref name="target"/> (inflated by <paramref name="margin"/>),
    /// or null when the panel is already clear.</summary>
    public static CGPoint? Avoid(CGRect panel, CGRect target, CGRect screen, double margin = 48, double inset = 16)
    {
        var danger = target.InsetBy(-margin, -margin);
        if (!panel.Intersects(danger)) return null;
        double w = panel.Width, h = panel.Height;
        CGPoint[] candidates =
        [
            new(screen.MaxX - w - inset, screen.MinY + inset),
            new(screen.MinX + inset, screen.MinY + inset),
            new(screen.MaxX - w - inset, screen.MaxY - h - inset),
            new(screen.MinX + inset, screen.MaxY - h - inset),
        ];
        var clear = candidates.Where(c => !new CGRect(c, panel.Size).Intersects(danger)).ToList();
        // Prefer the clear corner closest to where the panel is now.
        return clear.Count > 0
            ? clear.MinBy(c => c.DistanceTo(panel.Origin))
            : candidates.MaxBy(c => new CGRect(c, panel.Size).Center.DistanceTo(danger.Center));
    }
}
