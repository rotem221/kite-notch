using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Kitte.App;

/// <summary>Short animations of Kitte at work, drawn on a made-up Windows desktop with a
/// taskbar, the icon by the clock and the capsule above it: a pure function of
/// the time, so the same scene plays in the first-run pages and in the guide.
///
/// Drawn for Hebrew, from right to left, on 640×400; in English the whole scene is
/// its mirror image, words and pictures excepted. (<see cref="X"/> does it.)</summary>
public sealed class KitteScene : FrameworkElement
{
    public const double Wide = 640, High = 400;

    /// <summary>(The Mac's `permit` and `permitApps` show how to drag Kitte into a list of
    /// permissions. Windows has no such list.)</summary>
    public enum Kind { Talk, Text, Work, Tell, Teach, Follow, Approve, Loop }

    private readonly Kind kind;
    private double t;
    private DrawingContext d = null!;
    private bool hebrew = true;

    public KitteScene(Kind kind, double t)
    {
        this.kind = kind;
        this.t = t;
        Width = Wide;
        Height = High;
        ClipToBounds = true;
        // What is mirrored, is mirrored by hand.
        FlowDirection = FlowDirection.LeftToRight;
        IsHitTestVisible = false;
    }

    public double T { get => t; set { if (t == value) return; t = value; InvalidateVisual(); } }

    protected override void OnRender(DrawingContext drawing)
    {
        d = drawing;
        hebrew = Languages.Current == AppLanguage.Hebrew;
        Desktop();
        switch (kind)
        {
            case Kind.Talk: Talk(); break;
            case Kind.Text: Selected(); break;
            case Kind.Tell: Tell(); break;
            case Kind.Teach: Teach(); break;
            case Kind.Follow: Follow(); break;
            case Kind.Work: Work(); break;
            case Kind.Approve: Approve(); break;
            case Kind.Loop: Loop(); break;
        }
        d = null!;
    }

    // MARK: Time and place

    /// <summary>0 before <paramref name="a"/>, 1 after <paramref name="b"/>, eased between.</summary>
    private static double Smooth(double t, double a, double b)
    {
        var x = Math.Clamp((t - a) / (b - a), 0, 1);
        return x * x * (3 - 2 * x);
    }
    private double Smooth(double a, double b) => Smooth(t, a, b);

    private static Point Mix(Point a, Point b, double k) => new(a.X + (b.X - a.X) * k, a.Y + (b.Y - a.Y) * k);

    private double X(double x) => hebrew ? x : Wide - x;
    private Point At(Point p) => new(X(p.X), p.Y);
    private Rect R(double x, double y, double w, double h) => new(hebrew ? x : Wide - x - w, y, w, h);

    // MARK: Colours

    private static readonly Color ink = Theme.Ink, blue = Theme.Blue, light = Theme.Light, black = Theme.Black, green = Theme.Hex("#28A745"), orange = Theme.Hex("#FFB24A");
    private static readonly Dictionary<(Color, byte), Brush> brushes = [];

    private static Brush Fill(Color c, double opacity = 1)
    {
        var a = (byte)Math.Round(255 * Math.Clamp(opacity, 0, 1));
        if (brushes.TryGetValue((c, a), out var known)) return known;
        return brushes[(c, a)] = Ui.Frozen(new SolidColorBrush(Color.FromArgb(a, c.R, c.G, c.B)));
    }
    private static Pen Line(Color c, double width, double opacity = 1) => new(Fill(c, opacity), width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };

    // MARK: Shapes

    private void Faded(double opacity, Action draw)
    {
        if (opacity <= 0.003) return;
        if (opacity >= 0.997) { draw(); return; }
        d.PushOpacity(opacity);
        draw();
        d.Pop();
    }

    private void Sized(double scale, Point about, Action draw)
    {
        if (Math.Abs(scale - 1) < 0.001) { draw(); return; }
        d.PushTransform(new ScaleTransform(scale, scale, about.X, about.Y));
        draw();
        d.Pop();
    }

    private void Moved(double x, double y, Action draw)
    {
        if (x == 0 && y == 0) { draw(); return; }
        d.PushTransform(new TranslateTransform(x, y));
        draw();
        d.Pop();
    }

    private void Box(Rect r, Brush fill, double radius, Pen? line = null) => d.DrawRoundedRectangle(fill, line, r, radius, radius);

    /// <summary>A soft shadow, as a few light layers: an effect would draw the whole scene
    /// a second time, 30 times a second.</summary>
    private void Shade(Rect r, double radius, double spread, double down, double strength)
    {
        const int layers = 6;
        for (var i = layers; i >= 1; i--)
        {
            var o = spread * (i - 2) / layers;
            var one = new Rect(r.X - o, r.Y - o + down, Math.Max(1, r.Width + 2 * o), Math.Max(1, r.Height + 2 * o));
            d.DrawRoundedRectangle(Fill(ink, strength / layers), null, one, Math.Max(0, radius + o), Math.Max(0, radius + o));
        }
    }

    /// <summary>Along a line of points, as much of it as <paramref name="part"/> says.</summary>
    private void Trace(IReadOnlyList<Point> points, double part, Pen pen)
    {
        if (part <= 0.001 || points.Count < 2) return;
        double all = 0;
        for (var i = 1; i < points.Count; i++) all += (points[i] - points[i - 1]).Length;
        var left = all * Math.Min(1, part);
        var path = new StreamGeometry();
        using (var g = path.Open())
        {
            g.BeginFigure(points[0], false, false);
            for (var i = 1; i < points.Count && left > 0; i++)
            {
                var step = (points[i] - points[i - 1]).Length;
                g.LineTo(step <= left || step == 0 ? points[i] : points[i - 1] + (points[i] - points[i - 1]) * (left / step), true, true);
                left -= step;
            }
        }
        path.Freeze();
        d.DrawGeometry(null, pen, path);
    }

    // MARK: Words

    private enum Side { Middle, Lead, Trail }

    /// <param name="Hebrew">Drawn from its right side.</param>
    private sealed record Written(FormattedText Text, double Width, double Height, bool Hebrew);
    private static readonly Dictionary<(string, double, int, Color, double), Written> written = [];
    private static double writtenAt;

    private Written Write(string text, double size, FontWeight weight, Color color, double maxWidth = 0)
    {
        // Drawn letter by letter as they are typed: not kept for ever.
        var scale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (written.Count > 400 || scale != writtenAt) { written.Clear(); writtenAt = scale; }
        var key = (text, size, weight.ToOpenTypeWeight(), color, maxWidth);
        if (written.TryGetValue(key, out var known)) return known;
        var fromRight = text.HasHebrew();
        var f = new FormattedText(text, CultureInfo.InvariantCulture, fromRight ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            new Typeface(Theme.Font, FontStyles.Normal, weight, FontStretches.Normal), size, Fill(color), scale);
        if (maxWidth > 0) { f.MaxTextWidth = maxWidth; f.LineHeight = Math.Round(size * 1.35); }
        return written[key] = new(f, maxWidth > 0 ? maxWidth : f.WidthIncludingTrailingWhitespace, f.Height, fromRight);
    }

    /// <summary>With the top left corner of the words there. (WPF draws words that run from
    /// right to left from their top right one.)</summary>
    private void Put(Written w, double left, double top) => d.DrawText(w.Text, new Point(w.Hebrew ? left + w.Width : left, top));

    /// <summary>The words with their middle, or the side they are read from, at <paramref name="p"/>
    /// (in the scene's own places).</summary>
    private void Print(string text, double size, FontWeight weight, Color color, Point p, Side side = Side.Middle, double opacity = 1)
    {
        if (text.Length == 0) return;
        var w = Write(text, size, weight, color);
        var x = X(p.X);
        // The side reading starts from is the right one in Hebrew.
        var endsHere = side == Side.Lead ? hebrew : !hebrew;
        var left = side == Side.Middle ? x - w.Width / 2 : endsHere ? x - w.Width : x;
        Faded(opacity, () => Put(w, left, p.Y - w.Height / 2));
    }

    private double WidthOf(string text, double size, FontWeight weight) => Write(text, size, weight, ink).Width;

    // MARK: Small pictures

    /// <summary>Someone speaking: a head, shoulders, and two waves on the side of the mouth.</summary>
    private void Speaker(Point c, double s, Color color)
    {
        var way = hebrew ? -1 : 1;
        var x = c.X - way * 0.12 * s;
        d.DrawEllipse(Fill(color), null, new Point(x, c.Y - 0.2 * s), 0.21 * s, 0.23 * s);
        var body = new StreamGeometry();
        using (var g = body.Open())
        {
            g.BeginFigure(new Point(x - 0.36 * s, c.Y + 0.46 * s), true, true);
            g.BezierTo(new Point(x - 0.34 * s, c.Y), new Point(x + 0.34 * s, c.Y), new Point(x + 0.36 * s, c.Y + 0.46 * s), true, false);
        }
        body.Freeze();
        d.DrawGeometry(Fill(color), null, body);
        for (var i = 0; i < 2; i++)
        {
            var r = (0.36 + 0.16 * i) * s;
            Trace([.. Enumerable.Range(0, 9).Select(k => (k / 8.0 - 0.5) * 1.5).Select(a => new Point(x + way * r * Math.Cos(a), c.Y - 0.2 * s + r * Math.Sin(a)))], 1, Line(color, 0.075 * s));
        }
    }

    private void Envelope(Point c, bool open, Color color)
    {
        var r = new Rect(c.X - 7.5, c.Y - 5.5, 15, 11);
        if (open)
        {
            d.DrawRoundedRectangle(null, Line(color, 1.4), new Rect(r.X, r.Y + 1, r.Width, r.Height), 2, 2);
            Trace([new(r.X + 0.5, r.Y + 1.5), new(c.X, r.Y - 4), new(r.Right - 0.5, r.Y + 1.5)], 1, Line(color, 1.4));
            return;
        }
        Box(r, Fill(color), 2);
        Trace([new(r.X + 1.5, r.Y + 2), new(c.X, c.Y + 1.5), new(r.Right - 1.5, r.Y + 2)], 1, Line(Colors.White, 1.3));
    }

    private void Film(Point c, Color color)
    {
        Box(new Rect(c.X - 8, c.Y - 6.5, 16, 13), Fill(color), 2.5);
        for (var i = 0; i < 3; i++) foreach (var x in new[] { c.X - 6.6, c.X + 4.6 }) Box(new Rect(x, c.Y - 5 + 4 * i, 2, 2), Brushes.White, 0.5);
        Box(new Rect(c.X - 3.4, c.Y - 4.6, 6.8, 9.2), Fill(Colors.White, 0.85), 1);
    }

    private void Paper(Point c, Color color)
    {
        Box(new Rect(c.X - 6.5, c.Y - 8.5, 13, 17), Fill(color), 2.5);
        for (var i = 0; i < 3; i++) Box(new Rect(c.X - 4, c.Y - 4 + 4 * i, 8, 1.6), Brushes.White, 0.8);
    }

    private void Hand(Point c, Color color)
    {
        for (var i = 0; i < 4; i++) Box(new Rect(c.X - 4.6 + 2.6 * i, c.Y - (i is 1 or 2 ? 7.5 : 6), 2.1, 9), Fill(color), 1);
        Box(new Rect(c.X - 4.6, c.Y - 1.5, 9.9, 8.5), Fill(color), 3.5);
        Trace([new(c.X - 7, c.Y + 0.2), new(c.X - 4, c.Y + 4)], 1, Line(color, 2.2));
    }

    private void Tick(Point c, double s, Color color) => Trace([new(c.X - 0.42 * s, c.Y + 0.02 * s), new(c.X - 0.1 * s, c.Y + 0.33 * s), new(c.X + 0.45 * s, c.Y - 0.32 * s)], 1, Line(color, 0.17 * s));

    private void KitteAt(Point c, double width, double height, Brush brush)
    {
        // (The same place in its box as `Ui.Kitte`.)
        var k = Math.Min(width / 350, height / 290) * 0.9;
        d.PushTransform(new MatrixTransform(k, 0, 0, k, c.X - (175 - 6) * k, c.Y - (145 - 8) * k));
        d.DrawGeometry(brush, null, Theme.KiteShape);
        d.Pop();
    }

    // MARK: The desktop

    private static readonly Brush sky = Ui.Frozen(new LinearGradientBrush([new(Theme.Hex("#E3F4FF"), 0), new(Theme.Hex("#BBD9FF"), 0.5), new(Theme.Hex("#8FB2FF"), 1)], new Point(0, 0), new Point(0.6, 1)));
    private static readonly (Geometry Shape, Brush Fill)[] dunes =
    [
        (Ui.Frozen(Geometry.Parse("M0,214 C120,150 250,178 372,214 C470,242 560,196 640,170 L640,400 L0,400 Z")), Fill(Theme.Hex("#A3C3FF"))),
        (Ui.Frozen(Geometry.Parse("M0,290 C130,236 236,226 360,272 C470,312 556,286 640,248 L640,400 L0,400 Z")), Fill(Theme.Hex("#7FA5FA"))),
        (Ui.Frozen(Geometry.Parse("M0,352 C150,300 300,304 430,334 C520,354 590,338 640,320 L640,400 L0,400 Z")), Fill(Theme.Hex("#5F86F2"))),
    ];
    private static readonly Color[] programs = [Theme.Hex("#1F5FE6"), Theme.Hex("#7A92BD"), Theme.Hex("#E2A33A"), Theme.Hex("#4B9C83"), Theme.Hex("#B2607F")];

    private const double Taskbar = 30;
    /// <summary>The capsule's middle: 9 above the taskbar.</summary>
    private const double Middle = High - Taskbar - 9 - 15;

    private void Desktop()
    {
        d.DrawRectangle(sky, null, new Rect(0, 0, Wide, High));
        if (!hebrew) d.PushTransform(new ScaleTransform(-1, 1, Wide / 2, 0));
        foreach (var (shape, fill) in dunes) d.DrawGeometry(fill, null, shape);
        if (!hebrew) d.Pop();
        if (kind == Kind.Loop) return;
        // The taskbar: a few programs in the middle, the clock at the end of the line.
        d.DrawRectangle(Fill(Theme.Hex("#EEF3FC"), 0.94), null, new Rect(0, High - Taskbar, Wide, Taskbar));
        d.DrawRectangle(Fill(Theme.Hex("#C9D6EE")), null, new Rect(0, High - Taskbar, Wide, 1));
        for (var i = 0; i < programs.Length; i++) Box(R(320 - 60 + 25 * i, High - Taskbar + 7, 17, 17), Fill(programs[i]), 4.5);
        Print("10:24", 10.5, FontWeights.Medium, ink, new Point(28, High - Taskbar / 2 + 0.5), opacity: 0.8);
        KitteAt(At(new Point(62, High - Taskbar / 2)), 21, 17.5, Fill(ink));
    }

    /// <summary>The capsule above the taskbar: the kite, the word for what it does, and its
    /// button or the bars of the voice.</summary>
    /// <param name="k">How far it has widened. At rest it is small, and the bars are still.</param>
    private void Capsule(double k, bool working, string? word = null)
    {
        word ??= working ? Say("עובד", "Working") : Say("מקשיב", "Listening");
        const double h = 30;
        var w = 74 + 102 * k;
        var r = R(320 - w / 2, Middle - h / 2, w, h);
        Shade(r, h / 2, 9, 3, 0.35);
        Box(r, Fill(black), h / 2);
        KitteAt(At(new Point(320 + w / 2 - 19, Middle)), 23, 19, Fill(Theme.Glow));
        Print(word, 12.5, FontWeights.Medium, Colors.White, new Point(320, Middle), opacity: Math.Clamp(2 * k - 1, 0, 1));
        var end = At(new Point(320 - w / 2 + 19, Middle));
        if (working)
        {
            d.DrawEllipse(Brushes.White, null, end, 9.5, 9.5);
            Box(new Rect(end.X - 3.6, end.Y - 3.6, 7.2, 7.2), Fill(black), 1.4);
        }
        else for (var i = 0; i < 4; i++)
        {
            var tall = 5 + 10 * k * Math.Abs(Math.Sin(t * 5 + i * 1.1));
            Box(new Rect(end.X - 9 + 5.2 * i, end.Y - tall / 2, 2.8, tall), Fill(light, 0.45 + 0.55 * k), 1.4);
        }
    }

    /// <summary>What Kitte says, over the capsule.</summary>
    private void Message(string text, double k)
    {
        if (k <= 0) return;
        var w = WidthOf(text, 14, FontWeights.Medium) + 34;
        const double h = 34, bottom = Middle - 15 - 8;
        var r = new Rect(320 - w / 2, bottom - h, w, h);
        Faded(k, () => Sized(0.6 + 0.4 * k, new Point(320, bottom), () =>
        {
            Shade(r, 16, 9, 3, 0.3);
            Tail(bottom);
            Box(r, Fill(black), 16);
            Print(text, 14, FontWeights.Medium, Colors.White, new Point(320, r.Y + h / 2));
        }));
    }

    /// <summary>The small tip that says whose words these are.</summary>
    private void Tail(double y)
    {
        var tip = new StreamGeometry();
        using (var g = tip.Open()) { g.BeginFigure(new Point(311, y - 1), true, true); g.QuadraticBezierTo(new Point(318, y), new Point(320, y + 6), true, true); g.QuadraticBezierTo(new Point(322, y), new Point(329, y - 1), true, true); }
        tip.Freeze();
        d.DrawGeometry(Fill(black), null, tip);
    }

    /// <summary>What the person says, along the top. (On the Mac at the bottom: here that is
    /// the capsule's place.)</summary>
    private void Said(string text, double from, double to, double gone)
    {
        var words = text.Words();
        var n = (int)Math.Ceiling(Smooth(from, to) * words.Count());
        if (n == 0) return;
        Faded(1 - Smooth(gone, gone + 0.35), () =>
        {
            var now = words.Take(n).Joined(" ");
            var w = WidthOf(now, 17, FontWeights.SemiBold);
            var r = new Rect(320 - (w + 60) / 2, 12, w + 60, 42);
            Shade(r, 21, 10, 4, 0.18);
            Box(r, Brushes.White, 21);
            // Its picture is where reading starts.
            Speaker(At(new Point(320 + (w + 60) / 2 - 24, 33)), 17, blue);
            Print(now, 17, FontWeights.SemiBold, ink, new Point(320 + (w + 60) / 2 - 41, 33), Side.Lead);
        });
    }

    /// <summary>An answer on the screen. A line may be a heading (#) or an item (-).</summary>
    private void Card(string text, double size, Point at, double from, double opacity = 1)
    {
        var k = Smooth(from, from + 0.35);
        if (k <= 0) return;
        List<(string Text, double Size, FontWeight Weight, bool Item)> lines = [.. text.Split('\n').Select(l => l.Starts("# ") ? (l[2..], size * 1.12, FontWeights.Bold, false) : l.Starts("- ") ? (l[2..], size * 0.9, FontWeights.Medium, true) : (l, size, FontWeights.SemiBold, false))];
        var w = lines.Max(l => WidthOf(l.Text, l.Size, l.Weight) + (l.Item ? 18 : 0)) + 44;
        var h = lines.Sum(l => l.Size * 1.5) + 22;
        var r = new Rect(at.X - w / 2, at.Y - h / 2, w, h);
        Faded(k * opacity, () => Sized(0.85 + 0.15 * k, at, () =>
        {
            Shade(r, 18, 14, 6, 0.35);
            Box(r, Fill(black), 18);
            var y = r.Y + 11;
            foreach (var l in lines)
            {
                var middle = y + l.Size * 0.75;
                if (lines.Count == 1) Print(l.Text, l.Size, l.Weight, Colors.White, new Point(at.X, middle));
                else
                {
                    var lead = at.X + w / 2 - 22;
                    if (l.Item) d.DrawEllipse(Fill(light), null, At(new Point(lead - 4, middle)), 3, 3);
                    Print(l.Text, l.Size, l.Weight, Colors.White, new Point(lead - (l.Item ? 18 : 0), middle), Side.Lead);
                }
                y += l.Size * 1.5;
            }
        }));
    }

    private static readonly Geometry pointer = CursorArrow.Path(new Rect(0, 0, 22, 22));
    /// <summary>Windows' own white arrow.</summary>
    private static readonly Geometry arrow = Ui.Frozen(Geometry.Parse("M0,0 L0,17.2 L4,13.5 L6.7,19.6 L9.6,18.3 L7,12.4 L12.4,12.2 Z"));

    /// <summary>Kitte's own pointer, its tip at <paramref name="p"/>. (An arrow lies to the right
    /// of its tip, also in the mirror image.)</summary>
    private void Pointer(Point p, double opacity, params double[] clicks) => Faded(opacity, () =>
    {
        p = At(p);
        foreach (var c in clicks)
        {
            var k = (t - c) / 0.5;
            if (k is < 0 or >= 1) continue;
            var r = 4 + 23 * k;
            d.DrawEllipse(null, new Pen(Fill(Theme.Hex("#6589FF"), 1 - k), 2.5), p, r, r);
        }
        Moved(p.X, p.Y, () =>
        {
            Moved(1.5, 3, () => d.DrawGeometry(Fill(ink, 0.18), Line(ink, 5, 0.1), pointer));
            d.DrawGeometry(Fill(ink), Line(Colors.White, 6), pointer);
            d.DrawGeometry(Fill(ink), null, pointer);
        });
    });

    /// <summary>The person's own mouse.</summary>
    private void Mouse(Point p, double click, double opacity) => Faded(opacity, () =>
    {
        p = At(p);
        Moved(p.X, p.Y, () => Sized(t > click && t < click + 0.15 ? 0.85 : 1, new Point(0, 0), () => d.DrawGeometry(Brushes.White, Line(Colors.Black, 1.3), arrow)));
    });

    /// <summary>A window as Windows draws it: its title where reading starts, its three
    /// buttons at the other end.</summary>
    private void Window(string title, double x, double y, double w, double h, Action inside, double opacity = 1, double down = 0) => Faded(opacity, () => Moved(0, down, () =>
    {
        var r = R(x, y, w, h);
        Shade(r, 9, 18, 7, 0.24);
        Box(r, Brushes.White, 9);
        d.PushClip(new RectangleGeometry(r, 9, 9));
        d.DrawRectangle(Fill(Theme.Hex("#EDF2FB")), null, new Rect(r.X, r.Y, r.Width, 28));
        d.Pop();
        Print(title, 12, FontWeights.SemiBold, ink, new Point(x + w - 14, y + 14), Side.Lead, 0.72);
        var pen = Line(ink, 1.1, 0.6);
        Point c = At(new Point(x + 17, y + 14)), m = At(new Point(x + 43, y + 14)), l = At(new Point(x + 69, y + 14));
        d.DrawLine(pen, new Point(c.X - 4, c.Y - 4), new Point(c.X + 4, c.Y + 4));
        d.DrawLine(pen, new Point(c.X - 4, c.Y + 4), new Point(c.X + 4, c.Y - 4));
        d.DrawRoundedRectangle(null, pen, new Rect(m.X - 4, m.Y - 4, 8, 8), 1.5, 1.5);
        d.DrawLine(pen, new Point(l.X - 4, l.Y), new Point(l.X + 4, l.Y));
        inside();
    }));

    // MARK: Scenes

    /// <summary>Kitte's pointer comes out of the capsule.</summary>
    private static readonly Point home = new(320, Middle - 6);

    private void Talk()
    {
        // At rest the capsule is small: the shortcut starts listening, and it widens.
        var press = t is > 0.95 and < 1.2;
        Faded(Smooth(0.1, 0.4) * (1 - Smooth(1.5, 1.8)), () =>
        {
            // (Keys are read from left to right in both languages.)
            string[] keys = ["Ctrl", "Alt", "L"];
            double[] wide = [74, 74, 50];
            var x = 320 - (wide.Sum() + 20) / 2;
            for (var i = 0; i < keys.Length; i++)
            {
                var r = new Rect(x, 168 + (press ? 3 : 0), wide[i], 48);
                Shade(r, 11, 8, press ? 2 : 5, 0.25);
                Box(r, Brushes.White, 11, press ? new Pen(Fill(blue), 2.5) : null);
                var w = Write(keys[i], 17, FontWeights.SemiBold, ink);
                Put(w, r.X + (r.Width - w.Width) / 2, r.Y + (r.Height - w.Height) / 2);
                x += wide[i] + 10;
            }
        });
        Capsule(Smooth(1.1, 1.45), t is > 3.6 and < 4.5);
        if (t < 3.6) Message(Say("מה עושים היום?", "What can I do for you?"), Smooth(1.3, 1.6)); else if (t < 4.6) Message(Say("עובד על זה…", "On it…"), 1);
        Card(Say("18 כפול 23 זה 414", "18 times 23 is 414"), 26, new Point(320, 178), 4.6);
        Said(Say("קייט, כמה זה 18 כפול 23?", "Kitte, what is 18 times 23?"), 1.9, 3.2, 4.4);
    }

    private static string[] Mails => [Say("המדפסת בקומה 2 לא עובדת", "Floor 2 printer is down"), Say("בקשה לעכבר חדש", "Request for a new mouse"), Say("אין גישה לתיקייה", "No access to a folder"), Say("עדכון תוכנה למחשב", "Software update needed")];
    private static string[] Tasks => [Say("לתקן את המדפסת", "Fix the printer"), Say("להזמין עכבר", "Order a mouse"), Say("לתת גישה לתיקייה", "Give folder access"), Say("לעדכן תוכנה", "Update the software")];

    private void Work()
    {
        const double start = 2.4, step = 1.25;
        var (mails, tasks) = (Mails, Tasks);
        var n = mails.Length;
        // (Cut toward zero, as Swift's Int(…).)
        var done = Math.Clamp((int)((t - start - 0.95) / step + 1), 0, n);
        var i = Math.Clamp((int)((t - start) / step), 0, n - 1);
        var k = (t - start) / step - i;
        static Point Mail(int i) => new(452, 118 + 44 * i);
        static Point Job(int i) => new(206, 118 + 44 * i);
        var from = i == 0 ? home : Job(i - 1);
        var tip = t < start ? home : k < 0.45 ? Mix(from, Mail(i), Smooth(k, 0, 0.35)) : Mix(Mail(i), Job(i), Smooth(k, 0.45, 0.72));
        double[] clicks = [.. Enumerable.Range(0, n).SelectMany(j => new[] { start + step * (j + 0.36), start + step * (j + 0.74) })];
        var end = start + step * n + 0.2;
        Window(Say("דואר ומשימות (הדגמה)", "Mail and Tasks (demo)"), 70, 60, 500, 232, () =>
        {
            Print(Say("משימות", "Tasks"), 11, FontWeights.SemiBold, ink, new Point(312, 95), Side.Lead, 0.55);
            Print(Say("דואר נכנס", "Inbox"), 11, FontWeights.SemiBold, ink, new Point(556, 95), Side.Lead, 0.55);
            for (var j = 0; j < n; j++)
            {
                var y = 122 + 43 * j;
                if (j < done)
                {
                    Box(R(84, y - 18, 228, 36), Fill(blue, 0.1), 8);
                    d.DrawEllipse(null, new Pen(Fill(blue), 1.6), At(new Point(296, y)), 6, 6);
                    Print(tasks[j], 13, FontWeights.Medium, ink, new Point(282, y), Side.Lead);
                }
                Box(R(328, y - 18, 228, 36), j == i && t > start + 0.3 && done <= j ? Fill(blue, 0.22) : Fill(ink, 0.05), 8);
                Envelope(At(new Point(538, y)), j < done, j < done ? Colors.Gray : blue);
                Print(mails[j], 13, FontWeights.Normal, ink, new Point(523, y), Side.Lead, j < done ? 0.55 : 1);
            }
        }, 1 - 0.65 * Smooth(end, end + 0.4));
        Capsule(1, t > 1.9 && t < end);
        if (t > 1.9 && t < end) Message(Say($"מוסיף משימות · {Math.Min(n, done + 1)}/{n}", $"Adding tasks · {Math.Min(n, done + 1)}/{n}"), Smooth(1.9, 2.2));
        if (t > 1.9) Pointer(tip, 1 - Smooth(end, end + 0.3), clicks);
        Card(Say("# סיימתי\n- 4 מיילים נקראו\n- 4 משימות נוספו", "# Done\n- 4 emails read\n- 4 tasks added"), 21, new Point(320, 178), end + 0.1);
        Said(Say("קייט, תהפוך את המיילים למשימות", "Kitte, turn these emails into tasks"), 0.2, 1.5, 2.2);
    }

    // Text is marked with the person's own mouse, and changes in its place.
    private void Selected()
    {
        string[] longer = [Say("שלום לכולם, רציתי לעדכן אתכם שהמפגש", "Hi everyone, I wanted to let you know that"),
                           Say("שתכננו ליום שלישי נדחה בסוף ליום חמישי,", "the meeting we planned for Tuesday has been"),
                           Say("באותה שעה. נתראה!", "moved to Thursday, at the same time.")];
        var shorter = Say("המפגש נדחה ליום חמישי, באותה שעה.", "The meeting moved to Thursday, same time.");
        var other = Say("The meeting moved to Thursday, same time.", "La reunión pasa al jueves, a la misma hora.");
        const double first = 3.7, second = 7.2;
        string[] lines = t < first ? longer : [t < second ? shorter : other];
        // The mark runs along the lines, then stays on what replaced them.
        double Marked(int i) => t < first ? Smooth(0.35 + 0.4 * i, 0.75 + 0.4 * i) : 1;
        var hand = t < 0.35 ? new Point(508, 130) : t < 1.55
            ? new Point(508 - 290 * Smooth((t - 0.35) % 0.4, 0, 0.4), 130 + 30 * Math.Min(2, (int)((t - 0.35) / 0.4))) : new Point(350, 192);
        Window(Say("מכתב (הדגמה)", "Letter (demo)"), 110, 74, 420, 166, () => Faded(t < first ? 1 : t < second ? Smooth(first, first + 0.3) : Smooth(second, second + 0.3), () =>
        {
            for (var i = 0; i < lines.Length; i++)
            {
                var y = 126 + 30 * i;
                var w = WidthOf(lines[i], 17, FontWeights.Normal);
                var k = Marked(i);
                // (From where reading starts; a translation starts at the same side.)
                if (k > 0) d.DrawRectangle(Fill(blue, 0.28), null, R(508 - w * k, y - 12, w * k, 24));
                Print(lines[i], 17, FontWeights.Normal, ink, new Point(508, y), Side.Lead);
            }
        }));
        Capsule(1, t is > 2.7 and < first or > 6.2 and < second);
        if (t is > 2.7 and < first) Message(Say("כותב מחדש", "Rewriting"), Smooth(2.7, 2.95));
        if (t is > 6.2 and < second) Message(Say("מתרגם", "Translating"), Smooth(6.2, 6.45));
        Mouse(hand, 99, 1 - Smooth(2, 2.4));
        Said(Say("תקצר", "Make it shorter"), 1.8, 2.2, 3.4);
        Said(Say("ועכשיו באנגלית", "Now in Spanish"), 5.2, 5.8, 6.9);
    }

    // A download goes on behind the person's own work; Kitte says when it is done.
    private void Tell()
    {
        const double done = 6.9;
        var part = Math.Min(1, 0.32 + 0.68 * Math.Max(0, t) / done);
        var note = Say("רשימת קניות: עגבניות, בזיליקום, לחם, זיתים וגבינה.", "Shopping list: tomatoes, basil, bread, olives and cheese.");
        var typed = note.First((int)(Smooth(3.7, 6.7) * note.CharCount()));
        Window(Say("הורדות (הדגמה)", "Downloads (demo)"), 246, 64, 340, 122, () =>
        {
            Film(At(new Point(556, 112)), blue);
            Print("garden-video.mp4", 15, FontWeights.Medium, ink, new Point(540, 112), Side.Lead);
            Box(R(268, 131, 296, 8), Fill(ink, 0.1), 4);
            Box(R(564 - 296 * part, 131, 296 * part, 8), Fill(t > done ? green : blue), 4);
            Print(t > done ? Say("ההורדה הסתיימה", "Completed") : Say($"{(int)(part * 980)} מתוך 980 מ״ב", $"{(int)(part * 980)} of 980 MB"), 12, FontWeights.Normal, ink, new Point(564, 157), Side.Lead, 0.65);
        });
        var up = Smooth(3, 3.5);
        Window(Say("פתקים (הדגמה)", "Notes (demo)"), 62, 154, 330, 128, () =>
        {
            if (typed.Length > 0) Put(Write(typed, 15, FontWeights.Normal, ink, 290), R(82, 0, 290, 0).X, 194);
        }, up, 30 * (1 - up));
        Capsule(1, false);
        if (t is > 1.9 and < 3.4) Message(Say("אגיד לך", "I’ll tell you"), Smooth(1.9, 2.2) * (1 - Smooth(3.1, 3.4)));
        Card(Say("ההורדה הסתיימה", "The download is done"), 24, new Point(320, 128), done + 0.35);
        Said(Say("תגיד לי כשההורדה נגמרת", "Tell me when the download is done"), 0.2, 1.4, 2.4);
    }

    // The person does it once with their mouse; then Kitte does it with its own.
    private void Teach()
    {
        double[] shown = [2.3, 3.1, 3.9], done = [9.0, 9.6, 10.2];
        string[] names = [Say("דוח חדש", "New report"), Say("השבוע שעבר", "Last week"), Say("שמירה כ-PDF", "Save as PDF")];
        static Point Place(int i) => new(452 - 132 * i, 152);
        var again = t > 6.9;
        var clicks = again ? done : shown;
        var n = clicks.Count(c => t > c);
        Point Way(double[] times, Point from)
        {
            var p = from;
            for (var i = 0; i < times.Length; i++) p = Mix(p, Place(i), Smooth(times[i] - 0.5, times[i] - 0.08));
            return p;
        }
        Window(Say("דוחות (הדגמה)", "Reports (demo)"), 104, 78, 432, 188, () =>
        {
            for (var i = 0; i < 3; i++)
            {
                var c = Place(i);
                Box(R(c.X - 60, c.Y - 19, 120, 38), i < n ? Fill(blue) : Fill(blue, 0.12), 10);
                Print(names[i], 13, FontWeights.SemiBold, i < n ? Colors.White : ink, c);
            }
            if (n != 3) return;
            var file = Say("דוח שבועי.pdf", "Weekly report.pdf");
            var w = WidthOf(file, 14, FontWeights.Medium);
            Paper(At(new Point(320 + w / 2 + 6, 215)), blue);
            Print(file, 14, FontWeights.Medium, ink, new Point(320 + w / 2 - 8, 215), Side.Lead);
        });
        Capsule(1, t is > 8.3 and < 10.5);
        if (t is > 1.7 and < 5.7) Message(Say("מסתכל ולומד", "Watching and learning"), Smooth(1.7, 2));
        if (t is > 8.3 and < 10.5) Message(Say("מכין את הדוח", "Making the report"), Smooth(8.3, 8.6));
        if (again) Pointer(Way(done, home), Smooth(8.3, 8.5) * (1 - Smooth(10.7, 11)), done);
        else Mouse(Way(shown, new Point(540, 250)), shown[Math.Max(0, n - 1)], 1 - Smooth(4.7, 5));
        Card(Say("למדתי איך להכין דוח", "I learned how to make a report"), 21, new Point(320, 92), 5.7, 1 - Smooth(6.7, 6.9));
        Card(Say("הדוח מוכן", "The report is ready"), 23, new Point(320, 92), 10.8);
        Said(Say("תראה איך אני מכין דוח", "Watch how I make a report"), 0.2, 1.3, 1.9);
        Said(Say("סיימתי", "I’m done"), 4.5, 4.8, 5.6);
        Said(Say("תכין את הדוח השבועי", "Make the weekly report"), 7.1, 8, 8.6);
    }

    // The person explains to someone else, and Kitte draws it on the board meanwhile.
    private void Follow()
    {
        const double up = -28;
        Point sun = new(462, 152 + up), cloud = new(214, 142 + up), sea = new(400, 262 + up);
        // What the hand is at: from, to, and where it goes meanwhile.
        (double A, double B, Point P, double Rx, double Ry)[] steps =
        [
            (3.4, 4.1, sun, 26, 26), (4.7, 5.5, sea, 120, 5), (6.5, 7.2, new(330, 206 + up), 14, 26),
            (7.7, 8.6, cloud, 44, 20), (9.6, 10.4, new(214, 196 + up), 30, 18),
        ];
        double Drawn(int i) => Smooth(steps[i].A, steps[i].B);
        var tip = home;
        foreach (var s in steps)
        {
            var there = new Point(s.P.X + s.Rx, s.P.Y);
            if (t >= s.B) { tip = there; continue; }
            if (t < s.A) tip = Mix(tip, there, Smooth(s.A - 0.45, s.A));
            else
            {
                var k = Smooth(s.A, s.B) * 2 * Math.PI;
                tip = new Point(s.P.X + s.Rx * Math.Cos(k), s.P.Y + s.Ry * Math.Sin(k));
            }
            break;
        }
        void Label(string text, Point p, double from) => Print(text, 14, FontWeights.SemiBold, ink, p, opacity: Smooth(from, from + 0.25));
        Window(Say("לוח ציור (הדגמה)", "Whiteboard (demo)"), 92, 62, 456, 230, () => { });
        d.DrawEllipse(Fill(Theme.Hex("#FFC83D"), 0.35 * Smooth(4, 4.3)), null, At(sun), 26, 26);
        Trace([.. Enumerable.Range(0, 61).Select(i => i / 60.0 * 2 * Math.PI).Select(a => At(new Point(sun.X + 26 * Math.Cos(a), sun.Y + 26 * Math.Sin(a))))], Drawn(0), Line(Theme.Hex("#F2A100"), 4));
        Label(Say("שמש", "Sun"), new(sun.X, sun.Y + 42), 4.15);
        Trace([.. Enumerable.Range(0, 61).Select(i => i / 60.0).Select(k => At(new Point(sea.X + 120 - 240 * k, sea.Y + 6 * Math.Sin(k * 5 * 2 * Math.PI))))], Drawn(1), Line(blue, 4));
        Label(Say("ים", "Sea"), new(sea.X, sea.Y + 20), 5.55);
        for (var i = 0; i < 3; i++)
        {
            var c = new Point(372 - 28 * i, 220 + up - 8 * i);
            var k = Smooth(6.5 + 0.2 * i, 6.8 + 0.2 * i);
            Trace([At(new(c.X, c.Y + 19)), At(new(c.X, c.Y - 19)), At(new(c.X - 6, c.Y - 11))], k, Line(light, 4));
            if (k > 0.95) Trace([At(new(c.X, c.Y - 19)), At(new(c.X + 6, c.Y - 11))], 1, Line(light, 4));
        }
        Label(Say("אדים", "Vapor"), new(344, 170 + up), 7.25);
        var shape = CloudAt(At(cloud), 96, 50);
        Filled(shape, Theme.Hex("#DCE8FF"), Smooth(8.4, 8.7));
        Trace(shape, Drawn(3), Line(ink, 4, 0.75));
        Label(Say("ענן", "Cloud"), new(cloud.X, cloud.Y + 4), 8.65);
        for (var i = 0; i < 4; i++)
        {
            var tall = 17 * Smooth(9.6 + 0.18 * i, 9.8 + 0.18 * i);
            if (tall > 0) Box(R(242 - 20 * i, 192 + up + 9 * (i % 2) - tall / 2, 4, tall), Fill(blue), 2);
        }
        Label(Say("גשם", "Rain"), new(cloud.X, 230 + up), 10.45);
        Capsule(1, t is > 2.1 and < 11.4);
        if (t is > 2.1 and < 11.4) Message(Say("מקשיב ומבצע", "Listening and working"), Smooth(2.1, 2.4));
        if (t > 2.6) Pointer(tip, Smooth(2.6, 2.9) * (1 - Smooth(11.2, 11.5)));
        Said(Say("קייט, תצייר את מה שאני מסביר", "Kitte, draw while I explain"), 0.2, 1.4, 1.9);
        Said(Say("אז השמש מחממת את הים", "So the sun warms the sea"), 2.6, 4.2, 5.2);
        Said(Say("והמים עולים והופכים לענן", "The water rises and makes a cloud"), 5.7, 7.4, 8.5);
        Said(Say("ואז יורד גשם", "And then it rains"), 9, 9.9, 11.2);
    }

    private void Filled(IReadOnlyList<Point> around, Color color, double opacity)
    {
        if (opacity <= 0) return;
        var shape = new StreamGeometry();
        using (var g = shape.Open()) { g.BeginFigure(around[0], true, true); g.PolyLineTo([.. around.Skip(1)], false, true); }
        shape.Freeze();
        d.DrawGeometry(Fill(color, opacity), null, shape);
    }

    /// <summary>A cloud as a line of points, for drawing a part of it.</summary>
    private static List<Point> CloudAt(Point c, double w, double h)
    {
        Point In(double x, double y) => new(c.X - w / 2 + w * x, c.Y - h / 2 + h * y);
        var points = new List<Point> { In(0.18, 1), In(0.82, 1) };
        void Curve(Point a, Point b, Point to)
        {
            var from = points[^1];
            for (var i = 1; i <= 16; i++)
            {
                double k = i / 16.0, m = 1 - k;
                points.Add(new Point(m * m * m * from.X + 3 * m * m * k * a.X + 3 * m * k * k * b.X + k * k * k * to.X, m * m * m * from.Y + 3 * m * m * k * a.Y + 3 * m * k * k * b.Y + k * k * k * to.Y));
            }
        }
        Curve(In(1.05, 1), In(1.05, 0.42), In(0.8, 0.42));
        Curve(In(0.78, -0.12), In(0.42, -0.12), In(0.36, 0.3));
        Curve(In(0.02, 0.18), In(-0.12, 1), In(0.18, 1));
        return points;
    }

    private void Approve()
    {
        var send = new Point(180, 212);
        const double asked = 3.2, approved = 5.2;
        const double w = 296, h = 84, bottom = Middle - 23;
        var yes = new Point(422, bottom - 26);
        var text = Say("היי דנה, אני מאחר בעשר דקות. מתחילים בלעדיי?", "Hi Dana, I’m ten minutes late. Can you start without me?");
        var typed = text.First((int)(Smooth(0.7, 2.3) * text.CharCount()));
        var sent = t > approved + 0.7;
        Window(Say("הודעה חדשה (הדגמה)", "New Message (demo)"), 120, 58, 400, 178, () =>
        {
            Print(Say("אל: דנה", "To: Dana"), 13, FontWeights.Normal, ink, new Point(502, 104), Side.Lead, 0.6);
            d.DrawRectangle(Fill(ink, 0.12), null, R(138, 118, 364, 1));
            Print(typed, 14, FontWeights.Normal, ink, new Point(502, 142), Side.Lead);
            Box(R(138, 197, 84, 30), Fill(sent ? green : blue), 15);
            Print(sent ? Say("נשלח", "Sent") : Say("שליחה", "Send"), 13, FontWeights.SemiBold, Colors.White, new Point(sent ? 174 : 180, 212));
            if (sent) Tick(At(new Point(205, 212)), 10, Colors.White);
        });
        Capsule(1, t > 0.3 && t < approved + 1, t is >= asked and < approved ? Say("מחכה לך", "Waiting for you") : null);
        if (t < asked) Message(Say("כותב לדנה", "Writing to Dana"), Smooth(0.3, 0.6));
        if (t is >= asked and < approved + 0.35)
        {
            var k = Smooth(asked, asked + 0.35) * (1 - Smooth(approved + 0.1, approved + 0.35));
            Faded(k, () => Sized(0.6 + 0.4 * k, new Point(320, bottom), () =>
            {
                var r = R(320 - w / 2, bottom - h, w, h);
                Shade(r, 17, 10, 4, 0.35);
                Tail(bottom);
                Box(r, Fill(black), 17);
                Hand(At(new Point(320 + w / 2 - 25, bottom - h + 23)), orange);
                Print(Say("שליחת הודעה לדנה", "Send a message to Dana"), 14, FontWeights.SemiBold, orange, new Point(320 + w / 2 - 41, bottom - h + 23), Side.Lead);
                Sized(t > approved && t < approved + 0.15 ? 0.92 : 1, At(yes), () => Box(R(yes.X - 34, yes.Y - 13, 68, 26), Fill(blue), 13));
                Print(Say("אשר", "Approve"), 13, FontWeights.Medium, Colors.White, yes);
                Box(R(yes.X - 34 - 8 - 58, yes.Y - 13, 58, 26), Fill(Colors.White, 0.18), 13);
                Print(Say("דחה", "Deny"), 13, FontWeights.Medium, Colors.White, new Point(yes.X - 71, yes.Y));
                Print(Say("או אמור ״כן״ / ״לא״", "or say “yes” / “no”"), 10.5, FontWeights.Normal, Colors.White, new Point(320 - w / 2 + 14, yes.Y), Side.Trail, 0.6);
            }));
        }
        Pointer(t < approved ? Mix(home, send, Smooth(2.4, 3)) : send, Smooth(0.3, 0.6) * (1 - Smooth(6.4, 6.7)), approved + 0.6);
        Mouse(Mix(new Point(560, 210), yes, Smooth(4.2, 5)), approved, Smooth(3.9, 4.2) * (1 - Smooth(5.7, 6)));
        Card(Say("ההודעה לדנה נשלחה", "Sent to Dana"), 22, new Point(320, 142), 6.2);
    }

    // See, think, act, check.
    private void Loop()
    {
        (string Title, string Detail)[] steps =
        [
            (Say("רואה", "Sees"), Say("צילום מסך וכפתורים", "Screenshot and buttons")), (Say("מחליט", "Decides"), Say("המוח בוחר צעד", "The brain picks a step")),
            (Say("פועל", "Acts"), Say("עכבר ומקלדת", "Mouse and keyboard")), (Say("בודק", "Checks"), Say("האם זה הצליח?", "Did it work?")),
        ];
        Point[] at = [new(490, 105), new(490, 295), new(150, 295), new(150, 105)];
        var phase = t / Kind.Loop.Seconds() * 4;
        var now = (int)phase % 4;
        var k = Smooth(phase - Math.Floor(phase), 0.45, 1);
        d.DrawRoundedRectangle(null, new Pen(Fill(Colors.White, 0.75), 4) { DashStyle = new DashStyle([0.5, 2.5], 0), DashCap = PenLineCap.Round }, new Rect(150, 105, 340, 190), 40, 40);
        Print(Say("לפני שליחה,", "Before sending,"), 13, FontWeights.Normal, ink, new Point(320, 178));
        Print(Say("תשלום או מחיקה", "paying or deleting"), 13, FontWeights.Normal, ink, new Point(320, 198));
        Print(Say("מבקש אישור", "it asks"), 15, FontWeights.Bold, ink, new Point(320, 221));
        var dot = At(Mix(at[now], at[(now + 1) % 4], k));
        d.DrawEllipse(Fill(blue, 0.25), null, dot, 14, 14);
        d.DrawEllipse(Fill(blue), null, dot, 8, 8);
        for (var i = 0; i < 4; i++)
        {
            var p = at[i];
            var r = R(p.X - 100, p.Y - 42, 200, 84);
            var color = i == now ? Colors.White : ink;
            Shade(r, 20, 10, 4, 0.18);
            Box(r, i == now ? Fill(blue) : Brushes.White, 20);
            Print(steps[i].Title, 19, FontWeights.Bold, color, new Point(p.X + 42, p.Y - 11), Side.Lead);
            Print(steps[i].Detail, 12, FontWeights.Normal, color, new Point(p.X + 42, p.Y + 13), Side.Lead, 0.75);
            var c = At(new Point(p.X + 68, p.Y));
            switch (i)
            {
                case 0:
                    d.DrawEllipse(null, new Pen(Fill(color), 2.4), c, 13, 8.5);
                    d.DrawEllipse(Fill(color), null, c, 4, 4);
                    break;
                case 1: for (var j = 0; j < 3; j++) d.DrawEllipse(Fill(color), null, new Point(c.X - 9 + 9 * j, c.Y + (j == 1 ? -5 : 4)), 3.6, 3.6); break;
                case 2: Moved(c.X - 9, c.Y - 9, () => d.DrawGeometry(Fill(color), null, pointer)); break;
                default: d.DrawEllipse(null, new Pen(Fill(color), 2.4), c, 11.5, 11.5); Tick(c, 12, color); break;
            }
        }
    }

    /// <summary>Kitte's icon as the taskbar shows it.</summary>
    public static FrameworkElement Icon(double side)
    {
        var kite = Ui.Kitte(side * 0.62, side * 0.52, Theme.Brush(Theme.Ink));
        kite.HorizontalAlignment = HorizontalAlignment.Center;
        kite.VerticalAlignment = VerticalAlignment.Center;
        var ground = Ui.Frozen(new LinearGradientBrush(Theme.Hex("#DDF5FF"), Theme.Hex("#6589FF"), new Point(0, 0), new Point(1, 1)));
        var box = Ui.Box(kite, ground, side * 0.23);
        box.Width = box.Height = side;
        box.FlowDirection = FlowDirection.LeftToRight;
        return box;
    }
}

public static class KitteScenes
{
    /// <summary>A moment that tells the story without motion (Windows' animations are off).</summary>
    public static double Still(this KitteScene.Kind kind) => kind switch
    {
        KitteScene.Kind.Talk => 5.6,
        KitteScene.Kind.Text => 4.4,
        KitteScene.Kind.Tell => 7.6,
        KitteScene.Kind.Teach => 4.4,
        KitteScene.Kind.Follow => 10.8,
        KitteScene.Kind.Work => 5.4,
        KitteScene.Kind.Approve => 4.2,
        _ => 0,
    };

    public static double Seconds(this KitteScene.Kind kind) => kind switch
    {
        KitteScene.Kind.Talk => 7,
        KitteScene.Kind.Text => 9.5,
        KitteScene.Kind.Tell => 9.5,
        KitteScene.Kind.Teach => 12.5,
        KitteScene.Kind.Follow => 12.5,
        KitteScene.Kind.Work => 10,
        KitteScene.Kind.Approve => 8,
        _ => 6,
    };

    public static KitteScene.Kind Scene(this Ability a) => a switch
    {
        Ability.Talk => KitteScene.Kind.Talk,
        Ability.Text => KitteScene.Kind.Text,
        Ability.Work => KitteScene.Kind.Work,
        Ability.Tell => KitteScene.Kind.Tell,
        Ability.Teach => KitteScene.Kind.Teach,
        Ability.Follow => KitteScene.Kind.Follow,
        _ => KitteScene.Kind.Approve,
    };
}

/// <summary>A scene that plays in a loop while it can be seen, or stands still when
/// Windows' animations are off.</summary>
public sealed class KitteScenePlayer : Decorator
{
    private readonly KitteScene.Kind kind;
    private readonly KitteScene scene;
    private TimeSpan? began, drawn;
    private bool running;
    private Window? window;

    public KitteScenePlayer(KitteScene.Kind kind, double width)
    {
        this.kind = kind;
        scene = new KitteScene(kind, Theme.Moves ? 0 : kind.Still());
        Width = width;
        Height = KitteScene.High * width / KitteScene.Wide;
        Clip = Ui.Frozen(new RectangleGeometry(new Rect(0, 0, Width, Height), 16, 16));
        Child = new Viewbox { Child = scene, Stretch = Stretch.Uniform, FlowDirection = FlowDirection.LeftToRight };
        IsVisibleChanged += (_, _) => Run(IsVisible);
        // (A window that is down in the taskbar is still "visible".)
        Loaded += (_, _) =>
        {
            if (window is not null) window.StateChanged -= Sized;
            window = Window.GetWindow(this);
            if (window is not null) window.StateChanged += Sized;
        };
        Unloaded += (_, _) =>
        {
            if (window is not null) window.StateChanged -= Sized;
            window = null;
            Run(false);
        };
    }

    private void Sized(object? sender, EventArgs e) => Run(IsVisible && window?.WindowState != WindowState.Minimized);

    private void Run(bool on)
    {
        on &= Theme.Moves;
        if (on == running) return;
        running = on;
        if (on) { began = null; CompositionTarget.Rendering += Step; } else CompositionTarget.Rendering -= Step;
    }

    /// <summary>30 times a second at most, whatever the display's own rate.</summary>
    private void Step(object? sender, EventArgs e) => Frames.Run(() => Picture(e), () => Run(false));

    private void Picture(EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        began ??= now;
        if (drawn is { } last && (now - last).TotalSeconds < 0.030) return;
        drawn = now;
        scene.T = (now - began.Value).TotalSeconds % kind.Seconds();
    }
}
