using System.Numerics;
using System.Text.Json;

namespace Kitte.Core;

/// <summary>The kite writes "Kitte" with its tail behind it, and flies to its own place (<c>KitteIntro</c>
/// on the Mac). Not a film: it is drawn from the official shapes of the logo, sharp in every
/// size. The motion is in <c>App/Assets/Intro/kitte-intro.json</c>: 60 moments a second; between two
/// moments everything moves in a straight line. This is what there is to draw at a moment;
/// <c>KitteIntroView</c> draws it. Without the file there is no intro, and nothing else changes.</summary>
public sealed class KitteIntro
{
    // The times of the sound, in seconds: the name is written (the capsule opens), the kite
    // sets off, it is in its place, and nothing of the intro is left.
    public const double Written = 2.75, Leaves = 3.1, Lands = 3.8, Over = 4.15;
    /// <summary>The middle of the kite in the logo's units, and the size the logo has there.</summary>
    public static readonly Vector2 Kite = new(169, 137);
    /// <summary>From the logo's units, for a kite in a box of this size.</summary>
    public static double SizeIn(double width, double height) => Math.Min(width / 350, height / 290) * 0.9;

    /// <summary>A shape at a moment. (Colours are 0xRRGGBB.)</summary>
    /// <param name="Letter">Which of <see cref="Letters"/>; of a wing nothing.</param>
    /// <param name="Clipped">It rises from behind the line it stands on.</param>
    public readonly record struct Pose(Matrix3x2 Place, uint Colour, int Letter = 0, bool Clipped = false);

    /// <param name="Words">How opaque the letters are.</param>
    /// <param name="Card">Moves all the letters together, with the line they are cut at.</param>
    /// <param name="Tail">Down one side, and back along the other.</param>
    /// <param name="Shown">How opaque the kite is.</param>
    /// <param name="High">How far it is above the card, for its shadow.</param>
    /// <param name="Glow">The light around it, as in the capsule.</param>
    public sealed record Picture(double Words, Matrix3x2 Card, IReadOnlyList<Pose> Letters, Pose A, Pose B, Vector2[] Tail, uint TailColour, double Shown, double High, double Shadow, double Glow);

    private sealed record Moment(double[] Card, double[] Kite, Vector2[] Tail, uint TailColour, Pose A, Pose B, Pose[] Letters);
    private readonly Moment[] moments;
    private readonly double rate;

    /// <summary>The middle of the card it was made on.</summary>
    public Vector2 Middle { get; }
    /// <summary>The line the letters stand on.</summary>
    public double Baseline { get; }
    /// <summary>The shapes, as in an SVG file.</summary>
    public string WingA { get; }
    public string WingB { get; }
    public IReadOnlyList<string> Letters { get; }

    private KitteIntro(JsonElement file)
    {
        rate = file.GetProperty("fps").GetDouble();
        var middle = Numbers(file.GetProperty("card").GetProperty("centre"));
        Middle = new((float)middle[0], (float)middle[1]);
        var shapes = file.GetProperty("shapes");
        Baseline = shapes.GetProperty("baseline").GetDouble();
        WingA = shapes.GetProperty("a").GetString()!;
        WingB = shapes.GetProperty("b").GetString()!;
        Letters = [.. shapes.GetProperty("letters").EnumerateArray().Select(l => l.GetString()!)];
        moments = [.. file.GetProperty("moments").EnumerateArray().Select(m => new Moment(
            Numbers(m.GetProperty("c")), Numbers(m.GetProperty("k")), Points(Numbers(m.GetProperty("t"))), Colour(m.GetProperty("tc")),
            PoseOf(m.GetProperty("a")), PoseOf(m.GetProperty("b")), m.TryGetProperty("l", out var l) ? [.. l.EnumerateArray().Select(PoseOf)] : []))];
    }

    /// <summary>Null when it cannot be read, or ends too early.</summary>
    public static KitteIntro? Read(ReadOnlyMemory<byte> json)
    {
        try
        {
            using var file = JsonDocument.Parse(json);
            var intro = new KitteIntro(file.RootElement);
            return intro.moments.Length > Leaves * intro.rate ? intro : null;
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException or FormatException) { return null; }
    }

    private static double[] Numbers(JsonElement list) => [.. list.EnumerateArray().Select(v => v.GetDouble())];
    private static uint Colour(JsonElement hex) => Convert.ToUInt32(hex.GetString()![1..], 16);
    /// <summary>(They are in tenths.)</summary>
    private static Vector2[] Points(double[] v) => [.. Enumerable.Range(0, v.Length / 2).Select(i => new Vector2((float)v[2 * i], (float)v[2 * i + 1]) / 10)];

    /// <summary>Seven values are a wing of the kite. Nine are a letter: its number first, and at
    /// the end 1 while it rises from behind the line.</summary>
    private static Pose PoseOf(JsonElement e)
    {
        var v = e.EnumerateArray().ToArray();
        var i = v.Length == 9 ? 1 : 0;
        float N(int at) => (float)v[i + at].GetDouble();
        return new(new(N(0), N(1), N(2), N(3), N(4), N(5)), Colour(v[i + 6]), i == 1 ? v[0].GetInt32() : 0, i == 1 && v[8].GetInt32() == 1);
    }

    private static double Ease(double x) { var c = Math.Clamp(x, 0, 1); return c * c * (3 - 2 * c); }
    private static double Mix(double a, double b, double u) => a + (b - a) * u;
    private static uint Blend(uint a, uint b, double u)
    {
        uint Part(int by) => (uint)Math.Round(Mix((double)(a >> by & 255), b >> by & 255, u)) << by;
        return Part(16) | Part(8) | Part(0);
    }
    private static Pose Mix(Pose a, Pose b, double u) => a with { Place = Matrix3x2.Lerp(a.Place, b.Place, (float)u), Colour = Blend(a.Colour, b.Colour, u) };

    private (Moment M, Moment N, double U) MomentsAt(double time)
    {
        var x = Math.Clamp(time * rate, 0, moments.Length - 1);
        var i = (int)x;
        return (moments[i], moments[Math.Min(i + 1, moments.Length - 1)], x - i);
    }

    /// <summary>What there is to draw, in the points it was made in; nothing when it is over.</summary>
    /// <param name="home">The middle of the kite in the capsule, in the same points.</param>
    /// <param name="homeSize">Its size there (<see cref="SizeIn"/>).</param>
    public Picture? At(double time, Vector2 home, double homeSize)
    {
        if (time >= Over) return null;
        var (wm, wn, wu) = MomentsAt(Math.Min(time, Leaves));
        double C(int i) => Mix(wm.Card[i], wn.Card[i], wu);
        var card = Matrix3x2.CreateTranslation(-Middle) * Matrix3x2.CreateScale((float)C(2), (float)C(3)) * Matrix3x2.CreateTranslation(Middle + new Vector2(0, (float)C(4)));
        var letters = wm.Letters.Select(l => Mix(l, wn.Letters.Where(n => n.Letter == l.Letter).DefaultIfEmpty(l).First(), wu)).ToArray();

        var (m, n, u) = MomentsAt(time);
        Pose a = Mix(m.A, n.A, u), b = Mix(m.B, n.B, u);
        var tail = m.Tail.Zip(n.Tail, (p, q) => Vector2.Lerp(p, q, (float)u)).ToArray();
        var tailColour = Blend(m.TailColour, n.TailColour, u);
        // The flight was made to end with the nose up, in the middle over the card. Here it bends to the
        // kite's own place, and there the kite comes to rest as the capsule draws it.
        double bend = Ease((time - Leaves - 0.05) / 0.5), rest = Ease((time - 3.3) / (Lands - 3.3));
        if (bend > 0)
        {
            Moment last = moments[^1], calm = moments[(int)(Leaves * rate)];
            Vector2 end = Vector2.Transform(Kite, last.A.Place), now = Vector2.Transform(Kite, a.Place);
            var place = Vector2.Lerp(now + (home - end) * (float)bend, home, (float)rest);
            var angle = Math.Atan2(a.Place.M12, a.Place.M11);
            Matrix3x2 Settle(Matrix3x2 t)
            {
                var flat = t * Matrix3x2.CreateRotation((float)-angle);
                var still = Matrix3x2.CreateScale((float)homeSize);
                var r = Matrix3x2.Lerp(flat with { Translation = default }, still, (float)rest) * Matrix3x2.CreateRotation((float)(angle * (1 - rest)));
                return r with { Translation = place - Vector2.Transform(Kite, r) };
            }
            // The tail trails behind, and hangs as in the logo when the kite rests.
            Matrix3x2.Invert(a.Place, out var back);
            Matrix3x2.Invert(calm.A.Place, out var hung);
            a = a with { Place = Settle(a.Place), Colour = Blend(a.Colour, Light, rest) };
            b = b with { Place = Settle(b.Place), Colour = Blend(b.Colour, Light, rest) };
            tailColour = Blend(tailColour, Light, rest);
            tail = [.. tail.Zip(calm.Tail, (p, q) => Vector2.Transform(Vector2.Lerp(Vector2.Transform(p, back), Vector2.Transform(q, hung), (float)rest), a.Place))];
        }
        var gone = Ease((time - Lands) / (Over - Lands));
        return new(1 - Ease((time - Leaves - 0.05) / 0.4), card, letters, a, b, tail, tailColour, 1 - gone,
            Mix(m.Kite[1], n.Kite[1], u), Mix(m.Kite[2], n.Kite[2], u) * (1 - bend), rest);
    }

    /// <summary>The kite in the capsule while Kitte listens.</summary>
    private const uint Light = 0x8FB0FF;
}
