using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Kitte.App;

/// <summary>The motion and the sound of the intro, as they are in the program.</summary>
internal static class IntroFiles
{
    /// <summary>In the background: it is a large file. Null: there is no intro.</summary>
    public static Task<(KitteIntro? Intro, short[] Sound)> Read() => Task.Run<(KitteIntro?, short[])>(() =>
    {
        var motion = File("kitte-intro.json");
        // 44 bytes that describe it (16 bit, stereo, 44,100 a second), then the sound.
        var sound = File("kitte-intro.wav");
        return (motion is null ? null : KitteIntro.Read(motion), sound is { Length: > 48 } ? MemoryMarshal.Cast<byte, short>(sound.AsSpan(44, (sound.Length - 44) / 4 * 4)).ToArray() : []);
    });

    private static byte[]? File(string name)
    {
        try
        {
            if (Application.GetResourceStream(new Uri("Assets/Intro/" + name, UriKind.Relative)) is not { } found) return null;
            using var from = found.Stream;
            using var to = new MemoryStream();
            from.CopyTo(to);
            return to.ToArray();
        }
        catch (IOException) { return null; }
    }
}

/// <summary>Draws the intro (<see cref="KitteIntro"/>): anew for each picture of the screen while it
/// plays, and never after.</summary>
internal sealed class KitteIntroView : FrameworkElement
{
    /// <summary>One point of the motion, in units of the window.</summary>
    private const double Size = 0.538;

    private readonly KitteIntro intro;
    private readonly Point card;
    private readonly Func<Point> home;
    private readonly Geometry wingA, wingB;
    private readonly Geometry[] letters;
    private readonly ContainerVisual root = new();
    private readonly DrawingVisual words = new(), shadow = new(), kite = new();
    private readonly BlurEffect blur = new() { RenderingBias = RenderingBias.Performance };
    private readonly DropShadowEffect glow = new() { BlurRadius = 7, ShadowDepth = 0, Opacity = 0, Color = Theme.Halo, RenderingBias = RenderingBias.Performance };
    private Func<double>? clock;

    /// <param name="card">The middle of the card, and <paramref name="home"/> the middle of the kite in the capsule, in this element.</param>
    public KitteIntroView(KitteIntro intro, Point card, Func<Point> home)
    {
        (this.intro, this.card, this.home) = (intro, card, home);
        (wingA, wingB) = (Shape(intro.WingA), Shape(intro.WingB));
        letters = [.. intro.Letters.Select(Shape)];
        // The logo is never mirrored.
        FlowDirection = FlowDirection.LeftToRight;
        IsHitTestVisible = false;
        var place = new Matrix(1, 0, 0, 1, -intro.Middle.X, -intro.Middle.Y);
        place.Scale(Size, Size);
        place.Translate(card.X, card.Y);
        root.Transform = Ui.Frozen(new MatrixTransform(place));
        shadow.Effect = blur;
        foreach (var visual in new[] { words, shadow, kite }) root.Children.Add(visual);
        AddVisualChild(root);
        Unloaded += (_, _) => Stop();
        Draw(0);
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => root;

    /// <param name="time">Which moment it is now, in seconds.</param>
    public void Play(Func<double> time)
    {
        if (clock is null) CompositionTarget.Rendering += Step;
        clock = time;
    }

    private void Stop()
    {
        if (clock is null) return;
        clock = null;
        CompositionTarget.Rendering -= Step;
    }

    private void Step(object? sender, EventArgs e) => Frames.Run(() => { if (clock is { } now) Draw(now()); }, Stop);

    private void Draw(double time)
    {
        var at = home();
        var there = new Vector2((float)((at.X - card.X) / Size + intro.Middle.X), (float)((at.Y - card.Y) / Size + intro.Middle.Y));
        if (intro.At(time, there, KitteIntro.SizeIn(22, 19) / Size) is not { } now)
        {
            words.Opacity = shadow.Opacity = kite.Opacity = 0;
            Stop();
            return;
        }
        words.Opacity = now.Words;
        using (var dc = words.RenderOpen())
        {
            dc.PushTransform(To(now.Card));
            if (now.Words > 0)
                foreach (var letter in now.Letters)
                {
                    if (letter.Clipped) dc.PushClip(new RectangleGeometry(new Rect(0, 0, 4000, intro.Baseline)));
                    Fill(dc, letters[letter.Letter], letter);
                    if (letter.Clipped) dc.Pop();
                }
            dc.Pop();
        }
        var tail = Tail(now.Tail);
        kite.Opacity = now.Shown;
        // (An effect costs also when it is clear.)
        glow.Opacity = 0.8 * now.Glow;
        if (now.Glow > 0 != kite.Effect is not null) kite.Effect = now.Glow > 0 ? glow : null;
        using (var dc = kite.RenderOpen())
        {
            dc.DrawGeometry(Theme.Brush(Of(now.TailColour)), null, tail);
            Fill(dc, wingA, now.A);
            Fill(dc, wingB, now.B);
        }
        shadow.Opacity = now.High > 0.01 ? now.Shadow : 0;
        blur.Radius = 2.5 * (2.4 + 11 * now.High);
        using (var dc = shadow.RenderOpen())
        {
            if (shadow.Opacity <= 0) return;
            const uint dark = 0x14294D;
            dc.PushTransform(new TranslateTransform(7 * now.High, 20 * now.High));
            dc.DrawGeometry(Theme.Brush(Of(dark)), null, tail);
            Fill(dc, wingA, now.A with { Colour = dark });
            Fill(dc, wingB, now.B with { Colour = dark });
            dc.Pop();
        }
    }

    private static void Fill(DrawingContext dc, Geometry shape, KitteIntro.Pose pose)
    {
        dc.PushTransform(To(pose.Place));
        dc.DrawGeometry(Theme.Brush(Of(pose.Colour)), null, shape);
        dc.Pop();
    }

    private static MatrixTransform To(Matrix3x2 m) => new(m.M11, m.M12, m.M21, m.M22, m.M31, m.M32);
    private static Color Of(uint c) => Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c);
    // F1: filled as in an SVG file, so the hole in the "e" stays open.
    private static Geometry Shape(string path) => Ui.Frozen(Geometry.Parse("F1 " + path));

    /// <summary>Through the middles of the given points: down one side and back along the other.</summary>
    private static StreamGeometry Tail(Vector2[] v)
    {
        var half = v.Length / 2;
        Point At(int i) => new(v[i].X, v[i].Y);
        var shape = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var path = shape.Open())
        {
            path.BeginFigure(At(0), isFilled: true, isClosed: true);
            foreach (var first in new[] { 0, half })
            {
                if (first > 0) path.LineTo(At(first), isStroked: false, isSmoothJoin: false);
                for (var j = 1; j < half - 1; j++)
                {
                    Point p = At(first + j), q = At(first + j + 1);
                    path.QuadraticBezierTo(p, j == half - 2 ? q : new Point((p.X + q.X) / 2, (p.Y + q.Y) / 2), isStroked: false, isSmoothJoin: false);
                }
            }
        }
        return Ui.Frozen(shape);
    }
}
