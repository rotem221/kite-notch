namespace Kitte.Tests;

/// <summary>The Mac's NotchMotionTests, for the light around the capsule.</summary>
public sealed class CapsuleMotionTests
{
    [Test] public void StartsAndEndsDark()
    {
        foreach (var motion in Enum.GetValues<CapsuleMotion>())
            foreach (var still in new[] { false, true })
            {
                Same(motion.Light(0, still).Strength, 0);
                Same(motion.Light(motion.Length(), still).Strength, 0);
                Expect(motion.Light(motion.Length() - 0.01, still).Strength < 0.05);
                var steps = Enumerable.Range(0, (int)(motion.Length() * 120) + 1).Select(i => motion.Light(i / 120.0, still)).ToList();
                Expect(steps.Exists(l => l.Strength > 0.9));
                foreach (var l in steps) Expect(l.Reach is >= 0 and <= 1 && l.Strength is >= 0 and <= 1 && l.Spread is >= 0 and <= 1);
                // No flashes: the light never jumps between two frames.
                foreach (var (a, b) in steps.Zip(steps.Skip(1))) Expect(Math.Abs(a.Strength - b.Strength) < 0.2);
            }
    }

    [Test] public void OpensOutwardsAndClosesInwards()
    {
        Expect(CapsuleMotion.Arriving.Light(0.1).Reach < CapsuleMotion.Arriving.Light(0.5).Reach);
        Expect(CapsuleMotion.Leaving.Light(0.1).Reach > CapsuleMotion.Leaving.Light(0.4).Reach);
        Same(CapsuleMotion.Arriving.Light(0.1, still: true).Reach, 1);
    }

    [Test] public void TheWingsAreInBeforeTheLightIsOut() => Expect(CapsuleMotion.FoldDelay + CapsuleMotion.Fold < CapsuleMotion.Leaving.Length());
}
