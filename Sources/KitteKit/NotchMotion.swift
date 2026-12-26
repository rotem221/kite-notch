import Foundation

/// The light that runs around the notch when Kitte arrives and leaves.
/// Arriving: it starts under the notch, opens to both sides with the wings,
/// and fades. Leaving: the same way back, quicker.
public enum NotchMotion: Sendable, Equatable {
    case arriving, leaving

    public struct Light: Sendable, Equatable {
        /// How much of the edge is lit, from its middle outwards (0…1).
        public var reach: Double
        public var strength: Double
        public var spread: Double
    }

    /// Seconds from the first light to the last.
    public var length: Double { self == .arriving ? 1.9 : 0.55 }
    /// Leaving: the wings start to fold after this, and are in after `fold`.
    public static let foldDelay = 0.06
    public static let fold = 0.34
    /// Arriving: how long the wings take to open.
    public static let unfold = 0.85

    /// `still`: with Reduce Motion the light only fades in and out in place.
    public func light(at t: Double, still: Bool = false) -> Light {
        guard t > 0, t < length else { return Light(reach: 0, strength: 0, spread: 0) }
        func ease(_ x: Double) -> Double { let c = min(1, max(0, x)); return c * c * (3 - 2 * c) }
        switch self {
        case .arriving:
            let reach = still ? 1 : 1 - pow(1 - min(1, t / 1.0), 3)
            return Light(reach: reach, strength: 0.95 * ease(t / 0.45) * (1 - ease((t - 0.75) / 1.1)), spread: 0.35 + 0.5 * ease(t / 0.6) - 0.4 * ease((t - 0.7) / 1.1))
        case .leaving:
            let back = min(1, max(0, (t - Self.foldDelay) / (Self.fold + 0.06)))
            return Light(reach: still ? 1 : 1 - back * back, strength: ease(t / 0.1) * (1 - ease((t - 0.36) / 0.19)), spread: 0.55 - 0.3 * back)
        }
    }
}
