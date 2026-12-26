namespace Kitte.Core;

/// <summary>The light that runs around the capsule when Kitte arrives and leaves
/// (<c>NotchMotion</c> on the Mac).
/// Arriving: it starts in the middle of the edge, opens to both sides with the
/// capsule, and fades. Leaving: the same way back, quicker.</summary>
public enum CapsuleMotion { Arriving, Leaving }

/// <param name="Reach">How much of the edge is lit, from its middle outwards (0…1).</param>
public readonly record struct CapsuleLight(double Reach, double Strength, double Spread);

public static class CapsuleMotions
{
    private const double FoldDelay = 0.06, Fold = 0.34, Unfold = 0.85;

    extension(CapsuleMotion)
    {
        /// <summary>Leaving: the capsule starts to fold after this, and is in after <c>Fold</c>.</summary>
        public static double FoldDelay => CapsuleMotions.FoldDelay;
        public static double Fold => CapsuleMotions.Fold;
        /// <summary>Arriving: how long the capsule takes to open.</summary>
        public static double Unfold => CapsuleMotions.Unfold;
    }

    /// <summary>Seconds from the first light to the last.</summary>
    public static double Length(this CapsuleMotion m) => m == CapsuleMotion.Arriving ? 1.9 : 0.55;

    /// <summary><paramref name="still"/>: with Windows' animations off the light only fades in and out in place.</summary>
    public static CapsuleLight Light(this CapsuleMotion m, double at, bool still = false)
    {
        var t = at;
        if (!(t > 0 && t < m.Length())) return new CapsuleLight(0, 0, 0);
        static double Ease(double x) { var c = Math.Clamp(x, 0, 1); return c * c * (3 - 2 * c); }
        if (m == CapsuleMotion.Arriving)
        {
            var reach = still ? 1 : 1 - Math.Pow(1 - Math.Min(1, t / 1.0), 3);
            return new CapsuleLight(reach, 0.95 * Ease(t / 0.45) * (1 - Ease((t - 0.75) / 1.1)), 0.35 + 0.5 * Ease(t / 0.6) - 0.4 * Ease((t - 0.7) / 1.1));
        }
        var back = Math.Clamp((t - FoldDelay) / (Fold + 0.06), 0, 1);
        return new CapsuleLight(still ? 1 : 1 - back * back, Ease(t / 0.1) * (1 - Ease((t - 0.36) / 0.19)), 0.55 - 0.3 * back);
    }
}
