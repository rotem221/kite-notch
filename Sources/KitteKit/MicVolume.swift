import Foundation

/// How loud the Mac makes its microphone (System Settings › Sound › Input).
/// Apps for calls and dictation turn it down by themselves and leave it so;
/// then a voice comes in faint and the words are heard wrong.
public enum MicVolume {
    /// What Kitte offers to raise it to.
    public static let good = 0.8

    /// Turned down so far that it is worth offering to raise it. `nil` is a
    /// microphone whose loudness the Mac does not control.
    public static func isLow(_ level: Double?) -> Bool { level.map { $0 < 0.65 } ?? false }

    public static func percent(_ level: Double) -> Int { Int((level * 100).rounded()) }

    /// From the percent the brain sent; nil when it is not a loudness.
    public static func level(percent: Double) -> Double? {
        percent.isFinite && (1...100).contains(percent) ? percent / 100 : nil
    }
}
