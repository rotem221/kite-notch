using System.Numerics;
using System.Runtime.CompilerServices;

namespace Kitte.Tests;

/// <summary>The kite that writes the name, and flies to its place in the capsule.</summary>
public sealed class KitteIntroTests
{
    private static string Folder([CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "..", "App", "Assets", "Intro");
    private static KitteIntro Real => Require(KitteIntro.Read(File.ReadAllBytes(Path.Combine(Folder(), "kitte-intro.json"))));
    private static readonly Vector2 Home = new(560, 760);
    private static readonly double Size = KitteIntro.SizeIn(22, 19) / 0.538;

    [Test] public void WritesTheWholeName()
    {
        var intro = Real;
        // K, i and its dot, t, t, e.
        Same(intro.Letters.Count, 6);
        var now = Require(intro.At(KitteIntro.Written, Home, Size));
        Same(now.Letters.Select(l => l.Letter).Order(), Enumerable.Range(0, 6));
        Expect(now.Words == 1 && now.Shown == 1 && now.Letters.All(l => !l.Clipped));
        Expect(Require(intro.At(0, Home, Size)).Letters.Count == 0);
    }

    [Test] public void TheKiteComesToRestInItsPlace()
    {
        var intro = Real;
        foreach (var home in new[] { Home, new Vector2(100, -120), new Vector2(480, 20) })
        {
            var now = Require(intro.At(KitteIntro.Lands, home, Size));
            Expect(Vector2.Distance(Vector2.Transform(KitteIntro.Kite, now.A.Place), home) < 0.1);
            // Upright, as large as in the capsule, and in its colour.
            Expect(Math.Abs(now.A.Place.M11 - Size) < 0.001 && Math.Abs(now.A.Place.M12) < 0.001);
            Same(now.A.Colour, 0x8FB0FFu);
            Expect(now.Words == 0 && now.Shown == 1 && now.Glow == 1);
            Expect(now.Tail.All(p => Vector2.Distance(p, home) < 30));
        }
        Expect(intro.At(KitteIntro.Over, Home, Size) is null);
    }

    [Test] public void NothingJumps()
    {
        var intro = Real;
        Vector2? before = null;
        for (var t = 0.0; t < KitteIntro.Over; t += 1 / 120.0)
        {
            var now = Require(intro.At(t, Home, Size));
            var at = Vector2.Transform(KitteIntro.Kite, now.A.Place);
            if (before is { } b) Expect(Vector2.Distance(at, b) < 40, $"at {t:0.00}");
            before = at;
        }
    }

    [Test] public void WithoutTheFileThereIsNoIntro()
    {
        Expect(KitteIntro.Read("{}"u8.ToArray()) is null);
        Expect(KitteIntro.Read("not a file"u8.ToArray()) is null);
        // The sound: 44 bytes that describe it, as the player takes for granted.
        var sound = File.ReadAllBytes(Path.Combine(Folder(), "kitte-intro.wav"));
        Expect(sound.AsSpan(36, 4).SequenceEqual("data"u8));
        Same(BitConverter.ToInt32(sound, 24), SoundDesign.SampleRate);
        Same(BitConverter.ToInt16(sound, 22), (short)2);
        Same(BitConverter.ToInt16(sound, 34), (short)16);
    }
}
